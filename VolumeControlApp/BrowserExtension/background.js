import { startTabVolume } from "./tab-volume.js";

startTabVolume();

let pendingAction = Promise.resolve();

chrome.action.onClicked.addListener(tab => {
    pendingAction = pendingAction.then(() => toggleCapture(tab)).catch(() => Promise.allSettled([
        chrome.action.setBadgeText({ tabId: tab.id, text: "!" }),
        chrome.action.setTitle({ tabId: tab.id, title: "Không mở được âm thanh của tab này. Thử lại trên trang đang phát nhạc." })
    ]));
});

async function toggleCapture(tab) {
    const { pairingCode } = await chrome.storage.local.get("pairingCode");
    if (!pairingCode) {
        await chrome.runtime.openOptionsPage();
        return;
    }

    // Other tabs keep their EQ; the button only switches the tab it was pressed on.
    if (await isCaptured(tab.id)) {
        await chrome.runtime.sendMessage({ target: "audio", type: "stop", tabId: tab.id });
        await setBadge(tab.id, false);
        return;
    }

    const path = "offscreen.html";
    const contexts = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [chrome.runtime.getURL(path)] });
    if (contexts.length === 0) {
        await chrome.offscreen.createDocument({ url: path, reasons: ["USER_MEDIA"],
            justification: "Xử lý và phát lại âm thanh trực tiếp của tab người dùng chọn." });
    }

    const streamId = await chrome.tabCapture.getMediaStreamId({ targetTabId: tab.id });
    const result = await chrome.runtime.sendMessage({ target: "audio", type: "start", streamId, pairingCode, tabId: tab.id });
    if (!result?.ok)
        throw new Error("Tab audio processing failed");
    await setBadge(tab.id, true);
}

async function isCaptured(tabId) {
    return (await chrome.tabCapture.getCapturedTabs())
        .some(item => item.tabId === tabId && (item.status === "active" || item.status === "pending"));
}

// The browser clears a tab's badge when it opens another page, while the EQ keeps running.
chrome.tabs.onUpdated.addListener((tabId, change) => {
    if (change.status !== "complete") return;
    void isCaptured(tabId).then(captured => captured && chrome.runtime.sendMessage({ target: "audio", type: "report", tabId })).catch(() => {});
});

// Tabs that already have EQ go on with a newly entered code.
chrome.storage.onChanged.addListener((changes, area) => {
    if (area === "local" && changes.pairingCode?.newValue)
        void chrome.runtime.sendMessage({ target: "audio", type: "code", pairingCode: changes.pairingCode.newValue }).catch(() => {});
});

chrome.tabCapture.onStatusChanged.addListener(info => {
    if (info.status === "stopped" || info.status === "error")
        void setBadge(info.tabId, false).catch(() => {});
});

chrome.runtime.onMessage.addListener((message, sender) => {
    if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("offscreen.html") || sender.tab || message?.target !== "background" || message.type !== "audio-status"
        || !Number.isInteger(message.tabId))
        return;

    const states = {
        active: ["EQ", "EQ đang áp dụng cho tab này"],
        bypass: ["OFF", "Tab đang phát âm gốc"],
        retry: ["…", "Đang kết nối lại với VolumeControlApp"],
        lost: ["!", "Mất kết nối · Tab đang phát âm gốc"]
    };
    const state = states[message.state];
    if (state)
        void Promise.allSettled([
            chrome.action.setBadgeText({ tabId: message.tabId, text: state[0] }),
            chrome.action.setTitle({ tabId: message.tabId, title: state[1] })
        ]);
});

async function setBadge(tabId, enabled) {
    await chrome.action.setBadgeText({ tabId, text: enabled ? "EQ" : "" });
    await chrome.action.setTitle({ tabId, title: enabled ? "Tắt EQ cho tab này" : "Bật EQ cho tab này" });
}
