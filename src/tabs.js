// Data is queried on demand. Never collect browser history, private windows or internal pages.
let port;
function connect() {
  if (port) return;
  const channel = chrome.runtime.connectNative("local.trayrecall.tabs");
  port = channel;
  channel.onDisconnect.addListener(() => {
    if (port === channel) port = null;
    chrome.action.setBadgeText({text: "!"});
    chrome.action.setTitle({title: chrome.runtime.lastError?.message || "点击重新连接"});
  });
  channel.onMessage.addListener(async request => {
    try {
      if (request?.action === "fill") {
        const win = await chrome.windows.get(request.windowId, {populate: true});
        if (win.type !== "normal" || win.incognito) throw new Error("不能访问此窗口");
        const seen = new Set(win.tabs.map(t => t.url));
        let opened = 0;
        for (const address of request.tabs) {
          const u = new URL(address);
          if (!/^https?:$/.test(u.protocol) || u.username || u.password || seen.has(u.href)) continue;
          await chrome.tabs.create({windowId: win.id, url: u.href, active: false});
          seen.add(u.href);
          opened++;
        }
        if (channel === port) channel.postMessage({opened});
        return;
      }
      if (request?.action !== "snapshot") return;
      const wins = await chrome.windows.getAll({populate: true, windowTypes: ["normal"]});
      const windows = wins.filter(w => !w.incognito).map(w => {
        const active = w.tabs.find(t => t.active);
        const pages = w.tabs.filter(t => {
          if (!/^https?:\/\//i.test(t.url) || t.url.length > 8192) return false;
          const u = new URL(t.url);
          return !u.username && !u.password;
        });
        return {windowId: w.id, title: active?.title || "", activeTab: Math.max(0, pages.indexOf(active)), tabs: pages.map(t => t.url)};
      });
      if (channel === port) channel.postMessage({windows});
    } catch (e) {
      if (channel === port) channel.postMessage({windows: [], error: String(e)});
    }
  });
  channel.postMessage({browser: /Edg\//.test(navigator.userAgent) ? "msedge" : "chrome"});
  chrome.action.setTitle({title: "TrayRecall · 等待保存现场"});
  chrome.action.setBadgeText({text: ""});
}
chrome.action.onClicked.addListener(connect);
chrome.runtime.onInstalled.addListener(connect);
chrome.runtime.onStartup.addListener(connect);
connect();

