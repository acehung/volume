import { readEqualizer } from "./settings.js";

let current;

chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id || message.target !== "audio")
        return false;

    const operation = message.type === "start" ? start(message.streamId, message.pairingCode) : stop();
    operation.then(() => reply({ ok: true }), () => reply({ ok: false }));
    return true;
});

async function start(streamId, code) {
    await stop();
    const stream = await navigator.mediaDevices.getUserMedia({
        audio: { mandatory: { chromeMediaSource: "tab", chromeMediaSourceId: streamId } }, video: false
    });

    const session = { stream };
    current = session;
    try {
        session.context = new AudioContext({ sampleRate: 48000 });
        await session.context.audioWorklet.addModule("equalizer.js");
        const node = new AudioWorkletNode(session.context, "volume-control-equalizer", { outputChannelCount: [2] });
        session.context.createMediaStreamSource(stream).connect(node).connect(session.context.destination);
        await session.context.resume();
        for (const track of stream.getAudioTracks())
            track.addEventListener("ended", () => { if (current === session) void stop(); }, { once: true });

        const sync = async () => {
            if (current !== session)
                return;
            let json;
            try { json = await readEqualizer(code); }
            catch { json = '{"gain":1,"filters":[]}'; }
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

async function stop() {
    const session = current;
    current = undefined;
    if (!session)
        return;
    clearTimeout(session.timer);
    for (const track of session.stream.getTracks())
        track.stop();
    if (session.context)
        await session.context.close();
}
