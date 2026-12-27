// Per-tab volume. Sends the list of open web tabs to VolumeControlApp on this computer and applies the volume it asks for.
const ENDPOINT = "http://127.0.0.1:38963/tabs";
const targets = new Map(); // tab id -> volume chosen in the app
let watched = null;        // tab selected in the app
let running = false;

export function startTabVolume() {
    chrome.alarms.create("tab-volume", { periodInMinutes: 0.5 });
    chrome.alarms.onAlarm.addListener(run);
    chrome.runtime.onStartup.addListener(run);
    chrome.runtime.onInstalled.addListener(run);
    chrome.tabs.onRemoved.addListener(id => { if (targets.delete(id)) void save(); });
    chrome.tabs.onUpdated.addListener((id, change) => {
        // A new page in the same tab starts at its own volume again.
        if (change.status === "loading" || change.status === "complete")
            void ready.then(() => { if (targets.has(id)) return callPage(id, targets.get(id)); });
    });
    void run();
}

const ready = chrome.storage.session.get("tabVolumes").then(({ tabVolumes }) => {
    for (const [id, volume] of tabVolumes ?? []) targets.set(id, volume);
});
const save = () => chrome.storage.session.set({ tabVolumes: [...targets] });
const wait = ms => new Promise(done => setTimeout(done, ms));

async function run() {
    if (running) return;
    running = true;
    try {
        await ready;
        while (true) {
            // Calling an extension API every round also keeps this worker alive.
            const tabs = await describeTabs();
            try { await exchange(tabs); }
            catch { watched = null; await wait(3000); }
        }
    } finally { running = false; }
}

async function describeTabs() {
    const tabs = (await chrome.tabs.query({})).filter(tab => /^https?:/.test(tab.url ?? "")).slice(0, 100);
    return Promise.all(tabs.map(async tab => {
        let volume = targets.get(tab.id) ?? null;
        if (!tab.discarded && (tab.id === watched || targets.has(tab.id))) {
            const actual = await callPage(tab.id, null);
            // Follow the volume when it was changed with the page's own control.
            if (actual?.adopted && targets.has(tab.id) && targets.get(tab.id) !== actual.volume) {
                targets.set(tab.id, actual.volume);
                void save();
            }
            volume = targets.get(tab.id) ?? actual?.volume ?? 1;
        }
        return { id: tab.id, title: (tab.title ?? "").slice(0, 120), audible: tab.audible === true, volume };
    }));
}

async function exchange(tabs) {
    // The app answers as soon as something changes, otherwise after a pause.
    const response = await fetch(ENDPOINT, {
        method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ browser: browserName(), tabs }),
        cache: "no-store", redirect: "error", credentials: "omit", signal: AbortSignal.timeout(15000)
    });
    if (!response.ok) throw new Error("App unavailable");
    const reply = await response.json();
    watched = Number.isInteger(reply.watch) ? reply.watch : null;
    const known = new Set(tabs.map(tab => tab.id));
    const changes = (Array.isArray(reply.set) ? reply.set : []).filter(item =>
        known.has(item?.id) && Number.isFinite(item.volume) && item.volume >= 0 && item.volume <= 1);
    for (const { id, volume } of changes) targets.set(id, volume);
    if (changes.length) {
        await Promise.all(changes.map(({ id, volume }) => callPage(id, volume)));
        void save();
    }
}

function browserName() {
    if (navigator.brave) return "brave";
    const brands = (navigator.userAgentData?.brands ?? []).map(item => item.brand).join("|");
    return /Edge/.test(brands) ? "msedge" : /Opera/.test(brands) ? "opera" : /Vivaldi/.test(brands) ? "vivaldi" : "chrome";
}

async function callPage(tabId, volume) {
    try {
        const results = await Promise.race([
            chrome.scripting.executeScript({ target: { tabId, allFrames: true }, world: "MAIN", injectImmediately: true, func: pageVolume, args: [volume] }),
            wait(800).then(() => [])
        ]);
        // This runs in the page's own world, so whatever comes back is untrusted.
        const found = results.map(item => item.result).filter(item => Number.isFinite(item?.volume) && item.volume >= 0 && item.volume <= 1)
            .map(item => ({ volume: item.volume, playing: item.playing === true, adopted: item.adopted === true }));
        return found.find(item => item.playing) ?? found[0] ?? null;
    } catch { return null; } // Store pages and error pages cannot be scripted.
}

// Runs inside the page. With null it only reports the current volume.
function pageVolume(volume) {
    const key = Symbol.for("VolumeControlApp.tabVolume");
    let state = window[key];
    if (!state && volume !== null) {
        state = { volume, adopted: false, detached: new Set(), userAt: 0, loadAt: 0, windowAt: 0, corrections: 0 };
        Object.defineProperty(window, key, { value: state });
        state.enforce = media => {
            if (Math.abs(media.volume - state.volume) < 0.005) return;
            const now = performance.now();
            // Never fight endlessly with a page that insists on its own value.
            if (now - state.windowAt > 1000) { state.windowAt = now; state.corrections = 0; }
            if (++state.corrections <= 20) media.volume = state.volume;
        };
        const onMedia = event => {
            const media = event.target;
            if (!(media instanceof HTMLMediaElement)) return;
            const now = performance.now();
            if (event.type === "loadstart") state.loadAt = now;
            // The user moved the page's own slider: accept it. Players restoring a saved volume are overruled.
            if (event.type === "volumechange" && now - state.userAt < 1000 && now - state.loadAt > 1500) {
                if (Math.abs(media.volume - state.volume) >= 0.005) { state.volume = media.volume; state.adopted = true; }
            } else state.enforce(media);
        };
        const mediaEvents = ["loadstart", "loadedmetadata", "play", "playing", "volumechange"];
        for (const type of mediaEvents) document.addEventListener(type, onMedia, true);
        for (const type of ["pointerdown", "pointermove", "pointerup", "keydown", "wheel"])
            window.addEventListener(type, event => { if (event.isTrusted && (type !== "pointermove" || event.buttons)) state.userAt = performance.now(); }, { capture: true, passive: true });
        // Players such as new Audio() are not in the document, so their events do not pass through it.
        const play = HTMLMediaElement.prototype.play;
        HTMLMediaElement.prototype.play = function (...args) {
            if (!this.isConnected && !state.detached.has(this)) {
                state.detached.add(this);
                for (const type of mediaEvents) this.addEventListener(type, onMedia);
            }
            state.enforce(this);
            return play.apply(this, args);
        };
    }
    const all = [...document.querySelectorAll("video, audio"), ...(state?.detached ?? [])];
    if (volume !== null) {
        state.volume = volume;
        state.adopted = false;
        state.userAt = 0;
        state.corrections = 0;
        for (const media of all) state.enforce(media);
    }
    const playing = all.find(media => !media.paused && !media.muted);
    const media = playing ?? all[0];
    if (!media && !state) return null;
    return { volume: state?.volume ?? media.volume, playing: Boolean(playing), adopted: Boolean(state?.adopted) };
}
