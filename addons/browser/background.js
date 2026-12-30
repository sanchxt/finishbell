// Tells Finishbell, an app on this PC, what this browser is busy with. Everything goes to that app through the browser's own channel for
// local programs. This extension makes no network requests, and never reads what you ask an AI or what it answers.
const api = globalThis.browser ?? chrome
const DEFAULTS = { agreed: false, downloads: true, answers: true, uploads: false }
let want = { ...DEFAULTS }, everywhere = false
// Nothing is watched before you have read what is passed on and agreed to it, and uploads only while every site is allowed.
const on = { get downloads() { return want.agreed && want.downloads }, get answers() { return want.agreed && want.answers }, get uploads() { return want.agreed && want.uploads && everywhere } }
const ready = api.storage.local.get(DEFAULTS).then(async (v) => {
  want = v; if (want.agreed) return
  // Firefox lists the kinds of data itself and asks while installing, so there it has been agreed to already. Other browsers do not know this field.
  if ((await api.permissions.getAll()).data_collection) { want.agreed = true; await api.storage.local.set({ agreed: true }) }
})
api.runtime.onInstalled.addListener(async (why) => { await ready; if (!want.agreed && (why.reason === "install" || why.previousVersion === "0.2.0")) api.tabs.create({ url: api.runtime.getURL("welcome.html") }) })
const quiet = () => { if (!on.uploads) for (const t of [...ups.keys()]) endUpload(t, true) }
api.storage.onChanged.addListener((c) => { for (const k in c) if (k in DEFAULTS) want[k] = c[k].newValue ?? DEFAULTS[k]; quiet() })

// ---- the app ----

let port = null, linked = false, idle = 0, failed = 0
const live = new Set() // what the app was told is running
function connect() {
  if (port) return port
  if (Date.now() - failed < 5000) return null
  try {
    const p = port = api.runtime.connectNative("app.finishbell.browser")
    p.onMessage.addListener((m) => { linked = true; if (m.op === "tab") front(m.tab) })
    p.onDisconnect.addListener(() => { void api.runtime.lastError; if (port === p) port = null; linked = false; live.clear(); failed = Date.now() })
  } catch { port = null; failed = Date.now() }
  return port
}
function tell(m) {
  const p = connect(); if (!p) return
  try { p.postMessage(m) } catch { port = null; return }
  if (m.op === "job") m.state && m.state !== "running" ? live.delete(m.id) : live.add(m.id); if (m.op === "drop") live.delete(m.id)
  // An open channel keeps a small helper running, so it is closed half an hour after the last thing worth telling.
  clearTimeout(idle); const rest = () => { if (live.size) idle = setTimeout(rest, 60000); else { port?.disconnect(); port = null; linked = false } }; idle = setTimeout(rest, 30 * 60000)
}
const job = (id, o) => tell({ op: "job", id, ...o }), drop = (id) => live.has(id) && tell({ op: "drop", id })
async function front(id) { try { const t = await api.tabs.update(id, { active: true }); await api.windows.update(t.windowId, { focused: true }) } catch { /* the tab is gone */ } }
async function watched(id) { try { const t = await api.tabs.get(id), w = await api.windows.get(t.windowId); return t.active && w.focused } catch { return false } }

const size = (b) => b >= 2 ** 30 ? (b / 2 ** 30).toFixed(1) + " GB" : Math.max(1, Math.round(b / 2 ** 20)) + " MB"
const base = (p) => p.split(/[\\/]/).pop()

// ---- downloads ----

const gets = new Map(); let polling = 0
api.downloads.onCreated.addListener(async (d) => { await ready; if (on.downloads && d.state === "in_progress") { gets.set(d.id, { since: Date.now(), last: d.bytesReceived, at: Date.now(), speed: 0 }); poll() } })
api.downloads.onChanged.addListener((c) => { if (c.state && gets.has(c.id)) poll() })
api.downloads.search({ state: "in_progress" }).then(async (l) => { await ready; if (on.downloads) for (const d of l) gets.set(d.id, { since: Date.now() - 4000, last: d.bytesReceived, at: Date.now(), speed: 0 }); if (gets.size) poll() })
async function poll() {
  clearTimeout(polling)
  for (const [id, g] of gets) {
    const key = "get" + id, [d] = await api.downloads.search({ id }), now = Date.now()
    if (!d || !on.downloads || d.state === "interrupted" && d.error === "USER_CANCELED") { drop(key); gets.delete(id); continue }
    if (d.state === "complete") { if (g.shown) job(key, { title: base(d.filename), detail: size(d.fileSize > 0 ? d.fileSize : d.bytesReceived), open: d.filename, state: "done" }); gets.delete(id); continue }
    if (d.state === "interrupted") { if (g.shown) job(key, { state: "failed", detail: d.canResume ? "Interrupted. You can resume it in the browser" : "The download failed" }); gets.delete(id); continue }
    if (d.paused) { if (g.shown) job(key, { detail: "Paused", eta: null }); g.at = now; g.last = d.bytesReceived; continue }
    const dt = (now - g.at) / 1000; if (dt >= 0.8) { const v = (d.bytesReceived - g.last) / dt; g.speed = g.speed ? g.speed * 0.7 + v * 0.3 : v; g.last = d.bytesReceived; g.at = now }
    tell({ op: "bytes", id: key, bytes: d.bytesReceived }) // so the app does not list the same file twice
    const total = d.totalBytes > 0 ? d.totalBytes : 0, left = total && g.speed > 0 ? (total - d.bytesReceived) / g.speed : null
    // Small and quick ones are over before you would look.
    if (!g.shown && now - g.since > 3000 && (total ? total > 15 << 20 && left > 3 : d.bytesReceived > 15 << 20)) g.shown = true
    if (g.shown) job(key, { title: base(d.filename) || "Download", icon: "download", state: "running", progress: total ? d.bytesReceived / total : null, eta: left, detail: `${size(d.bytesReceived)}${total ? " of " + size(total) : ""}  ·  ${size(g.speed)}/s` })
  }
  if (gets.size) polling = setTimeout(poll, 1000)
}

// ---- answers from AI chats ----

// Two signs that an answer is being written: the page's own Stop button, and its request for the answer still being open.
const SITES = {
  "chatgpt.com": ["ChatGPT", /\/backend-api\/(f\/)?conversation(\/resume)?$/], "claude.ai": ["Claude", /\/(retry_)?completion$/], "gemini.google.com": ["Gemini", /StreamGenerate$/], "aistudio.google.com": ["AI Studio", /GenerateContent$/],
  "www.perplexity.ai": ["Perplexity", /\/perplexity_ask$/], "grok.com": ["Grok", /\/conversations\/(new|[^/]+\/responses)$/], "copilot.microsoft.com": ["Copilot", null], "chat.deepseek.com": ["DeepSeek", /\/chat\/completion$/], "chat.mistral.ai": ["Le Chat", /\/api\/chat$/], "chat.qwen.ai": ["Qwen", /\/chat\/completions$/], "www.kimi.com": ["Kimi", /\/Chat$|\/completion\/stream$/],
}
const siteOf = (url) => { try { return SITES[new URL(url).hostname] } catch { return null } }
const chats = new Map() // tab → { reqs, button, since, shown, title }
const chat = (tab) => { let c = chats.get(tab); if (!c) chats.set(tab, c = { reqs: new Set(), button: false, since: 0, shown: false, title: "" }); return c }
const clean = (t, name) => (t ?? "").replace(new RegExp(`\\s*[-|–·]\\s*(${name}|Google Gemini|Claude)\\s*$`, "i"), "").replace(/^\(\d+\)\s*/, "").trim()
function write(tab, name) {
  const c = chat(tab), busy = c.button || c.reqs.size > 0; clearTimeout(c.end); c.name = name ?? c.name
  if (busy) { if (!c.since) { c.since = Date.now(); c.show = setTimeout(async () => { await named(tab, c); if (!c.since) return; c.shown = true; job("chat" + tab, { title: answer(c), icon: "answer", state: "running", detail: c.name, tab, elapsed: (Date.now() - c.since) / 1000 }) }, 8000) } return }
  if (c.since) c.end = setTimeout(async () => { // a tool call or a second part may follow at once
    clearTimeout(c.show); const shown = c.shown; c.since = 0; c.shown = false; if (!shown) return
    // Whoever is looking at it does not need to be told.
    await named(tab, c); if (await watched(tab)) drop("chat" + tab); else job("chat" + tab, { title: answer(c), detail: c.name + " has answered", state: "done", tab })
  }, 2000)
}
async function named(tab, c) { try { c.title = (await api.tabs.get(tab)).title ?? c.title } catch { /* closed */ } }
const answer = (c) => { const t = clean(c.title, c.name); return t && t.toLowerCase() !== c.name.toLowerCase() ? t : c.name + "’s answer" }
api.runtime.onMessage.addListener((m, from, reply) => {
  const tab = from.tab?.id
  if (m.op === "status") { ready.then(() => reply({ linked: !!connect() && linked, agreed: want.agreed })); return true }
  if (m.op === "follow") { follow(m.tab, m.kind).then(reply); return true }
  if (tab == null) return
  ready.then(() => {
    if (m.op === "answer" && on.answers) { const s = siteOf(from.url ?? from.tab.url); if (!s) return; const c = chat(tab); c.button = m.busy; c.title = m.title; write(tab, s[0]) }
    if (m.op === "files" && on.uploads) picked(tab, m.files)
    if (m.op === "page") page(tab, m)
  })
})
api.webRequest.onBeforeRequest.addListener((r) => { if (!on.answers || r.tabId < 0 || r.method !== "POST") return; const s = siteOf(r.url); if (s?.[1]?.test(new URL(r.url).pathname)) { chat(r.tabId).reqs.add(r.requestId); write(r.tabId, s[0]) } }, { urls: Object.keys(SITES).map((h) => `https://${h}/*`) })
const over = (r) => { const c = chats.get(r.tabId); if (c?.reqs.delete(r.requestId)) write(r.tabId) }
api.webRequest.onCompleted.addListener(over, { urls: Object.keys(SITES).map((h) => `https://${h}/*`) }); api.webRequest.onErrorOccurred.addListener(over, { urls: Object.keys(SITES).map((h) => `https://${h}/*`) })

// ---- uploads, on every site, only once you switch it on ----

const ups = new Map() // tab → { files, total, reqs, sent, range }
const upload = (tab) => { let x = ups.get(tab); if (!x) ups.set(tab, x = { files: [], total: 0, picked: 0, reqs: new Map(), sent: 0, bad: false, shown: false, since: 0 }); return x }
function picked(tab, files) { const x = upload(tab); if (!x.reqs.size && !x.shown) { x.files = []; x.total = 0; x.sent = 0; x.range = null } x.files.push(...files); x.total = x.files.reduce((n, f) => n + f.size, 0); x.picked = Date.now() }
const head = (l, n) => l?.find((h) => h.name.toLowerCase() === n)?.value
function sending(r) {
  if (!on.uploads || r.tabId < 0 || !/^(POST|PUT|PATCH)$/.test(r.method)) return
  const range = /^bytes (\d+)-(\d+)\/(\d+)$/.exec(head(r.requestHeaders, "content-range") ?? ""), x0 = ups.get(r.tabId)
  // A request counts as an upload only when it says which part of a file it carries, or follows a file you chose on that page.
  if (!range && !(x0?.total > 5 << 20 && Date.now() - x0.picked < 6 * 3600000)) return
  const x = upload(r.tabId); x.reqs.set(r.requestId, { at: Date.now(), to: range ? +range[2] + 1 : 0, size: +(head(r.requestHeaders, "content-length") ?? 0) || (range ? range[2] - range[1] + 1 : 0) })
  if (range) x.range = Math.max(+range[3], x.range ?? 0); clearTimeout(x.end); x.timer ??= setInterval(() => progress(r.tabId), 1000)
}
function sent(r, bad) { const x = ups.get(r.tabId), q = x?.reqs.get(r.requestId); if (!q) return; x.reqs.delete(r.requestId); if (!bad) x.sent += q.size; if (Date.now() - q.at > 1500 || q.size > 1 << 20) x.bad = bad; if (!x.reqs.size) { clearTimeout(x.end); x.end = setTimeout(() => endUpload(r.tabId), 6000) } }
function progress(tab) {
  const x = ups.get(tab); if (!x) return; const slow = [...x.reqs.values()].some((q) => Date.now() - q.at > 4000), total = x.range && !x.total ? x.range : x.total
  if (!x.shown && !slow && !(x.range && x.sent > 8 << 20)) return
  x.since ||= Date.now(); x.shown = true; const name = x.files.length === 1 ? x.files[0].name : x.files.length ? `${x.files.length} files` : "Upload"
  // A percentage only when the pieces add up to something; one single request does not say how far it is.
  const p = total && x.sent > 0 && x.sent < total * 1.02 ? Math.min(x.sent / total, 0.99) : null; job("up" + tab, { title: name, icon: "upload", state: "running", progress: p, detail: p ? `${size(x.sent)} of ${size(total)}` : total ? "Uploading " + size(total) : "Uploading", tab })
}
function endUpload(tab, quiet) { const x = ups.get(tab); if (!x) return; clearInterval(x.timer); clearTimeout(x.end); ups.delete(tab); if (x.shown) quiet ? drop("up" + tab) : job("up" + tab, { state: x.bad ? "failed" : "done", detail: x.bad ? "The upload stopped" : x.total ? size(x.total) + " uploaded" : "Uploaded", tab }) }
const ALL = { urls: ["<all_urls>"] }
try { api.webRequest.onSendHeaders.addListener(sending, ALL, ["requestHeaders", "extraHeaders"]) } catch { api.webRequest.onSendHeaders.addListener(sending, ALL, ["requestHeaders"]) }
// An answer to the request means its body has arrived, however long the page then keeps reading.
api.webRequest.onHeadersReceived.addListener((r) => sent(r, r.statusCode >= 400), ALL); api.webRequest.onErrorOccurred.addListener((r) => sent(r, true), ALL)
/** File names come from a small script on each page, registered only while uploads are switched on and allowed. */
async function pages() {
  await ready; everywhere = await api.permissions.contains({ origins: ["<all_urls>"] }); quiet(); const may = on.uploads, has = (await api.scripting.getRegisteredContentScripts({ ids: ["files"] }).catch(() => [])).length > 0
  if (may && !has) await api.scripting.registerContentScripts([{ id: "files", matches: ["<all_urls>"], js: ["files.js"], allFrames: true, runAt: "document_start" }]); if (!may && has) await api.scripting.unregisterContentScripts({ ids: ["files"] })
}
pages(); api.storage.onChanged.addListener(() => setTimeout(pages, 50)); api.permissions.onRemoved.addListener(pages); api.permissions.onAdded.addListener(pages)

// ---- one page you point at ----

const followed = new Map()
async function follow(tab, kind) {
  if (kind === "stop") { followed.delete(tab); drop("page" + tab); await api.scripting.executeScript({ target: { tabId: tab }, func: () => globalThis.__finishbellStop?.() }).catch(() => {}); return { on: false } }
  if (kind === "ask") return { on: followed.has(tab) }
  followed.set(tab, kind); // before the script runs, because it speaks at once
  try { await api.scripting.executeScript({ target: { tabId: tab }, func: (k) => { globalThis.__finishbellKind = k }, args: [kind] }); await api.scripting.executeScript({ target: { tabId: tab }, files: ["page.js"] }); return { on: true } } catch { followed.delete(tab); return { on: false, error: "Browsers do not let extensions see this page." } }
}
function page(tab, m) { if (!followed.has(tab)) return; const id = "page" + tab; if (m.state !== "running") followed.delete(tab); job(id, { title: m.title || "Page", icon: "page", state: m.state, progress: m.progress ?? null, detail: m.detail, tab }) }

api.tabs.onRemoved.addListener((t) => { const c = chats.get(t); clearTimeout(c?.show); clearTimeout(c?.end); chats.delete(t); drop("chat" + t); endUpload(t, true); followed.delete(t); drop("page" + t) })
api.tabs.onUpdated.addListener((t, c) => { if (c.status === "loading" && followed.has(t)) { followed.delete(t); drop("page" + t) } })
