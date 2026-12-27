import { readEqualizer, reportStopped } from "./settings.js";

const NEUTRAL = '{"gain":1,"filters":[],"revision":-1,"bypassed":true}';
const sessions = new Map(); // tab id -> tab with EQ
let context;                // one audio engine and one connection to the app serve all tabs
let code;
let settings;               // last settings sent to the tabs
let desired = { revision: -1, state: "retry" };
let timer;

chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("background.js") || sender.tab || message?.target !== "audio")
        return false;

    if (message.type === "report") {
        const session = sessions.get(message.tabId);
        if (session?.status) send(session);
        return false;
    }
    if (message.type === "code") {
        if (isCode(message.pairingCode)) code = message.pairingCode;
        return false;
    }
    if (message.type !== "start" && message.type !== "stop")
        return false;
    const operation = message.type === "start" ? start(message.streamId, message.pairingCode, message.tabId) : stop(message.tabId);
    operation.then(() => reply({ ok: true }), () => reply({ ok: false }));
    return true;
});

const isCode = value => typeof value === "string" && /^[0-9a-f]{64}$/.test(value);

async function start(streamId, pairingCode, tabId) {
    if (typeof streamId !== "string" || streamId.length > 2048 || !isCode(pairingCode) || !Number.isInteger(tabId) || tabId < 0) throw new Error("Invalid capture request");
    await stop(tabId);
    const stream = await navigator.mediaDevices.getUserMedia({
        audio: { mandatory: { chromeMediaSource: "tab", chromeMediaSourceId: streamId } }, video: false
    });

    const session = { stream, tabId, appliedRevision: -1 };
    sessions.set(tabId, session);
    code = pairingCode;
    try {
        if (!context) {
            context = new AudioContext({ sampleRate: 48000 });
            await context.audioWorklet.addModule("equalizer.js");
        }
        session.source = context.createMediaStreamSource(stream);
        session.node = new AudioWorkletNode(context, "volume-control-equalizer", { outputChannelCount: [2] });
        session.node.port.onmessage = event => {
            if (!Number.isSafeInteger(event.data?.appliedRevision)) return;
            session.appliedRevision = event.data.appliedRevision;
            if (session.appliedRevision === desired.revision) reportStatus(session, desired.state);
        };
        if (settings) session.node.port.postMessage(JSON.parse(settings));
        session.source.connect(session.node).connect(context.destination);
        await context.resume();
        for (const track of stream.getAudioTracks())
            track.addEventListener("ended", () => { if (sessions.get(tabId) === session) void stop(tabId); }, { once: true });
        if (timer === undefined) void sync();
    } catch (error) {
        await stop(tabId);
        throw error;
    }
}

async function sync() {
    timer = null; // running
    let json;
    try {
        // The app is told what every tab has applied, so the slowest one counts.
        json = await readEqualizer(code, Math.min(...[...sessions.values()].map(session => session.appliedRevision)));
        const config = JSON.parse(json);
        desired = { revision: config.revision, state: config.bypassed ? "bypass" : "active" };
    } catch {
        json = NEUTRAL;
        desired = { revision: -1, state: "lost" };
    }
    if (sessions.size === 0) { timer = undefined; return; }
    const changed = json !== settings;
    settings = json;
    for (const session of sessions.values()) {
        if (changed) session.node?.port.postMessage(JSON.parse(json));
        reportStatus(session, desired.state === "lost" || session.appliedRevision === desired.revision ? desired.state : "retry");
    }
    timer = setTimeout(sync, 150);
}

function reportStatus(session, state) {
    if (session.status === state) return;
    session.status = state;
    send(session);
}

function send(session) {
    void chrome.runtime.sendMessage({ target: "background", type: "audio-status", tabId: session.tabId, state: session.status }).catch(() => {});
}

async function stop(tabId) {
    const session = sessions.get(tabId);
    if (!session) return;
    sessions.delete(tabId);
    for (const track of session.stream.getTracks())
        track.stop();
    session.source?.disconnect();
    session.node?.disconnect();
    session.node?.port.postMessage("stop");
    if (sessions.size > 0) return;

    if (timer) { clearTimeout(timer); timer = undefined; }
    settings = undefined;
    const old = context;
    context = undefined;
    void reportStopped(code);
    await old?.close();
}
