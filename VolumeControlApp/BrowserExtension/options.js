import { readEqualizer } from "./settings.js";

const form = document.querySelector("form");
const input = document.querySelector("#code");
const status = document.querySelector("#status");
const button = form.querySelector("button");
const { pairingCode } = await chrome.storage.local.get("pairingCode");
input.value = pairingCode ?? "";

form.addEventListener("submit", async event => {
    event.preventDefault();
    const code = input.value.trim().toLowerCase();
    button.disabled = true;
    try {
        await readEqualizer(code);
        await chrome.storage.local.set({ pairingCode: code });
        status.textContent = "Đã lưu mã kết nối. Bây giờ bạn có thể bật EQ trên tab nhạc.";
    } catch {
        status.textContent = "Chưa kết nối được. Mở VolumeControlApp và bấm Lấy mã kết nối để lấy lại mã.";
    } finally {
        button.disabled = false;
    }
});
