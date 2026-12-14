export async function readEqualizer(code) {
    if (!/^[0-9a-f]{32}$/.test(code))
        throw new Error("Invalid pairing code");

    const response = await fetch(`http://127.0.0.1:38962/eq/${code}`, {
        cache: "no-store", redirect: "error", signal: AbortSignal.timeout(900)
    });
    if (!response.ok)
        throw new Error("Connection to VolumeControlApp failed");

    const config = await response.json();
    if (!Number.isFinite(config.gain) || config.gain < 0 || config.gain > 1 || !Array.isArray(config.filters)
        || config.filters.length > 8 || config.filters.some(filter => !Array.isArray(filter) || filter.length !== 5 || !filter.every(Number.isFinite)))
        throw new Error("Invalid EQ response");

    return JSON.stringify(config);
}
