import { readEqualizer, reportStopped } from "./settings.js";

let current;

chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("background.js") || sender.tab || message?.target !== "audio" || !["start", "stop"].includes(message.type))
        return false;

    const operation = message.type === "start" ? start(message.streamId, message.pairingCode, message.tabId) : stop();
    operation.then(() => reply({ ok: true }), () => reply({ ok: false }));
    return true;
});

async function start(streamId, code, tabId) {
    if (typeof streamId !== "string" || streamId.length > 2048 || !/^[0-9a-f]{64}$/.test(code) || !Number.isInteger(tabId) || tabId < 0) throw new Error("Invalid capture request");
    await stop();
    const stream = await navigator.mediaDevices.getUserMedia({
        audio: { mandatory: { chromeMediaSource: "tab", chromeMediaSourceId: streamId } }, video: false
    });

    const session = { stream, code, tabId, appliedRevision: -1, lastSuccess: Date.now() };
    current = session;
    try {
        session.context = new AudioContext({ sampleRate: 48000 });
        await session.context.audioWorklet.addModule("equalizer.js");
        const node = new AudioWorkletNode(session.context, "volume-control-equalizer", { outputChannelCount: [2] });
        node.port.onmessage = event => {
            if (Number.isSafeInteger(event.data?.appliedRevision)) {
                session.appliedRevision = event.data.appliedRevision;
                if (session.appliedRevision === session.desiredRevision)
                    reportStatus(session, session.desiredStatus);
            }
        };
        session.context.createMediaStreamSource(stream).connect(node).connect(session.context.destination);
        await session.context.resume();
        for (const track of stream.getAudioTracks())
            track.addEventListener("ended", () => { if (current === session) void stop(); }, { once: true });

        const sync = async () => {
            if (current !== session)
                return;
            let json;
            try {
                json = await readEqualizer(code, session.appliedRevision);

                const config = JSON.parse(json);
                session.lastSuccess = Date.now();
                session.desiredRevision = config.revision ?? -1;
                session.desiredStatus = config.bypassed ? "bypass" : "active";
                reportStatus(session, session.appliedRevision === session.desiredRevision ? session.desiredStatus : "retry");
            } catch {
                json = '{"gain":1,"filters":[],"revision":-1,"bypassed":true}';
                reportStatus(session, "lost");
                session.appliedRevision = -1;
            }
            if (current !== session)
                return;
            if (json !== session.lastSettings) {
                node.port.postMessage(JSON.parse(json));
                session.lastSettings = json;
            }
            session.timer = setTimeout(sync, 150);
        };
        void sync();
    } catch (error) {
    await stop();
        throw error;
    }
}

function reportStatus(session, state) {
    if (session.status === state || !Number.isInteger(session.tabId))
        return;
    session.status = state;
    void chrome.runtime.sendMessage({ target: "background", type: "audio-status", tabId: session.tabId, state }).catch(() => {});
}

async function stop() {
    const session = current;
    current = undefined;
    if (!session)
        return;
    clearTimeout(session.timer);
    for (const track of session.stream.getTracks())
        track.stop();
    void reportStopped(session.code);
    if (session.context)
        await session.context.close();
}
