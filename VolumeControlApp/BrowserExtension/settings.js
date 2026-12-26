export function validateConfig(config, allowNeutral = false) {
    if (!config || !Number.isSafeInteger(config.revision) || (config.revision < 0 && !(allowNeutral && config.revision === -1))
        || typeof config.bypassed !== "boolean" || !Number.isFinite(config.gain) || config.gain < 0 || config.gain > 1
        || !Array.isArray(config.filters) || config.filters.length > 8
        || config.filters.some(f => !Array.isArray(f) || f.length !== 5 || !f.every(v => Number.isFinite(v) && Math.abs(v) <= 16)
            || Math.abs(f[4]) >= 1 || 1 + f[3] + f[4] <= 0 || 1 - f[3] + f[4] <= 0))
        throw new Error("Invalid EQ response");
    return config;
}
async function request(code, path, body) {
    if (!/^[0-9a-f]{64}$/.test(code)) throw new Error("Invalid pairing code");
    const response = await fetch(`http://127.0.0.1:38962/eq${path}`, {
        method: body ? "POST" : "GET", headers: { Authorization: `Bearer ${code}`, ...(body ? { "Content-Type": "application/json" } : {}) },
        body: body ? JSON.stringify(body) : undefined, cache: "no-store", redirect: "error", credentials: "omit", signal: AbortSignal.timeout(900)
    });
    if (!response.ok || !response.headers.get("content-type")?.startsWith("application/json")) throw new Error("Bridge unavailable");
    const reader = response.body.getReader(); let length = 0, text = ""; const decoder = new TextDecoder();
    try {
        while (true) { const item = await reader.read(); if (item.done) break; length += item.value.length;
            if (length > 8192) throw new Error("Response too large"); text += decoder.decode(item.value, { stream: true }); }
    } finally { await reader.cancel().catch(() => {}); }
    return JSON.parse(text + decoder.decode());
}
export async function readEqualizer(code, appliedRevision) {
    if (Number.isSafeInteger(appliedRevision) && appliedRevision >= 0) await request(code, "/status", { applied: appliedRevision });
    return JSON.stringify(validateConfig(await request(code, "")));
}
export async function reportStopped(code) { try { await request(code, "/stop", { stopped: true }); } catch {} }
