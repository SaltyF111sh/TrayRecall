const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const path = require("node:path");
const open = [];
const replies = [];
const windows = [
  {id: 71, type: "normal", tabs: [
    {url: "https://example.org/",active: true,title: "demo"},
    {url: "file:///D:/personal.txt"},
    {url: "chrome://settings"},
    {url: "https://user:pass@example.org/"}
  ]},
  {id: 89, type: "normal", incognito: true, tabs: [{url: "https://example.net/",active:true}]}
];
let send;
const noop = () => {};
const event = {addListener: noop};
const port = {
  onDisconnect: event,
  onMessage: {addListener: listener => send = listener},
  postMessage: response => replies.push(JSON.parse(JSON.stringify(response)))
};
const chrome = {
  action: {onClicked: event, setTitle: noop, setBadgeText: noop},
  runtime: {connectNative: () => port, onInstalled: event, onStartup: event},
  windows: {getAll: async () => windows, get: async id => windows.find(w=>w.id===id)},
  tabs: {create: async config => open.push(config)}
};
vm.runInNewContext(fs.readFileSync(path.join(__dirname,"../src/tabs.js"),"utf8"), {
  chrome, navigator:{userAgent:"Chrome/120 Edg/120"}, URL
});
(async () => {
  assert.equal(replies.shift().browser,"msedge");
  await send({action:"snapshot"});
  assert.deepEqual(replies.shift().windows,[{title:"demo",windowId:71,activeTab:0,tabs:["https://example.org/"]}]);
  await send({action:"fill",windowId:71,tabs:["https://example.org/","https://example.com/","https://example.com/","file:///x"]});
  assert.equal(replies.shift().opened,1);
  assert.equal(open[0].active,false);
  assert.equal(open[0].url,"https://example.com/");
  await send({action:"fill",windowId:89,tabs:["https://example.org/"]});
  assert.ok(replies.shift().error);
  assert.equal(open.length,1);
  console.log("PASS  browser script: scheme, private window, URL deduplication and fill");
})().catch(error=>{console.error(error);process.exitCode=1});

