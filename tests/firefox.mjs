// The packed Firefox extension in a real Firefox, or a browser made from it, without a window and with a profile of its own. The chat site is a
// stand-in served under its real name; a proxy here answers for every address, so nothing leaves this PC.
// usage: node firefox.mjs [path to firefox.exe or zen.exe] [uploads]
// Needs python stores.py, and a copy started by dev.sh with the extension connected. Run it alone, like browser.mjs.
import { spawn, execFileSync } from "node:child_process"; import https from "node:https"; import http from "node:http"; import net from "node:net"; import fs from "node:fs"; import path from "node:path"; import { fileURLToPath } from "node:url"
const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), ".."), S = path.join(ROOT, ".scratch"), HOME = path.join(S, "home"), UPLOADS = process.argv.includes("uploads")
const EXE = process.argv.slice(2).find((a) => a.endsWith(".exe")) ?? ["C:\\Program Files\\Mozilla Firefox\\firefox.exe", "C:\\Program Files\\Zen Browser\\zen.exe"].find((f) => fs.existsSync(f))
const sleep = (ms) => new Promise((r) => setTimeout(r, ms)), ok = (n, v, x) => console.log((v ? "PASS " : "FAIL ") + n, v ? "" : JSON.stringify(x) ?? "")
const app = async (method, p, body) => { const i = JSON.parse(fs.readFileSync(path.join(HOME, "api.json"))); return new Promise((done, bad) => { const r = http.request({ host: "127.0.0.1", port: i.port, path: p, method, headers: { Authorization: "Bearer " + i.token, "Content-Type": "application/json" } }, (a) => { let t = ""; a.on("data", (d) => (t += d)); a.on("end", () => done(t ? JSON.parse(t) : null)) }); r.on("error", bad); r.end(body ? JSON.stringify(body) : undefined) }) }
const jobs = async () => (await app("GET", "/v1/activities")).filter((j) => j.id.startsWith("br-")), until = async (f, t = 15) => { const e = Date.now() + t * 1000; let r; while (Date.now() < e) { r = await f(); if (r) return r; await sleep(150) } return null }
const job = (icon, f = () => true, t) => until(async () => (await jobs()).find((j) => j.icon === icon && f(j)), t)

// ---- the pages ----
const MB = 1 << 20, page = (b, t = "Test") => `<!doctype html><title>${t}</title><meta charset=utf-8><body>${b}`
const CHAT = page(`<main></main><script>async function ask(ms) { const r = await fetch("/backend-api/conversation?ms=" + ms, { method: "POST", body: "{}" }); await r.text() }</script>`, "Trip to Lisbon - ChatGPT")
const UP = page(`<a id=get href="/big.zip">get</a><input type=file id=f><script>
  async function parts() { const F = f.files[0], n = 4 * ${MB}; for (let a = 0; a < F.size; a += n) { const b = Math.min(a + n, F.size); await fetch("/slow-up", { method: "PUT", headers: { "Content-Range": "bytes " + a + "-" + (b - 1) + "/" + F.size }, body: F.slice(a, b) }) } }</script>`)
const web = https.createServer({ key: fs.readFileSync(path.join(S, "key.pem")), cert: fs.readFileSync(path.join(S, "cert.pem")) }, (q, a) => {
  const u = new URL(q.url, "https://x"); if (u.pathname === "/backend-api/conversation") { a.writeHead(200, { "Content-Type": "text/event-stream" }); a.write("data: a\n\n"); setTimeout(() => a.end("data: b\n\n"), +u.searchParams.get("ms")); return }
  if (u.pathname === "/big.zip") { const total = 60 * MB, step = 0.5 * MB; a.writeHead(200, { "Content-Type": "application/zip", "Content-Disposition": "attachment; filename=\"Texture pack.zip\"", "Content-Length": total }); let n = 0; const t = setInterval(() => { if (n >= total || a.destroyed) { clearInterval(t); a.end(); return } a.write(Buffer.alloc(step)); n += step }, 250); return }
  if (u.pathname === "/slow-up") { let m = 0; q.on("data", (d) => { if ((m += d.length) < MB / 2) return; m = 0; q.pause(); setTimeout(() => q.resume(), 130) }); q.on("end", () => { a.writeHead(200); a.end("ok") }); return }
  a.writeHead(200, { "Content-Type": "text/html" })
  if (u.pathname === "/render") a.end(page(`<main>Export <span id=p>3%</span></main><script>let v=3;setInterval(()=>{ if (v<100) p.textContent=(v=Math.min(100,v+9))+"%" }, 700)</script>`, "Queue")); else a.end(q.headers.host.startsWith("chatgpt") ? CHAT : UP)
}).listen(0, "127.0.0.1"); await new Promise((r) => web.once("listening", r))
const OURS = /^(chatgpt\.com|files\.test):443$/, proxy = http.createServer((q, a) => { a.writeHead(502); a.end() }).on("connect", (q, c) => { c.on("error", () => {}); if (!OURS.test(q.url)) { c.end("HTTP/1.1 502 No\r\n\r\n"); return } const s = net.connect(web.address().port, "127.0.0.1", () => { c.write("HTTP/1.1 200 OK\r\n\r\n"); s.pipe(c).pipe(s) }); s.on("error", () => c.destroy()) }).listen(0, "127.0.0.1"); await new Promise((r) => proxy.once("listening", r))

// ---- the browser ----
const prof = fs.mkdtempSync(path.join(S, "fox-")), dl = path.join(prof, "dl"), ext = path.join(prof, "ext"), ID = "extension@finishbell.local", UUID = "5f1f9f1e-2c53-4b0e-9d6a-0f1b5e0a7c11"; fs.mkdirSync(dl); fs.mkdirSync(ext)
const M = JSON.parse(fs.readFileSync(path.join(ROOT, "addons", "browser", "manifest.json"))); execFileSync("C:\\Windows\\System32\\tar.exe", ["-xf", path.join(ROOT, "dist", "stores", `finishbell-firefox-${M.version}.zip`), "-C", ext])
if (UPLOADS) { const f = path.join(ext, "manifest.json"), m = JSON.parse(fs.readFileSync(f)); m.host_permissions = ["<all_urls>"]; delete m.optional_host_permissions; fs.writeFileSync(f, JSON.stringify(m)) } // only a person can allow all sites
const prefs = { "network.proxy.type": 1, "network.proxy.http": "127.0.0.1", "network.proxy.http_port": proxy.address().port, "network.proxy.ssl": "127.0.0.1", "network.proxy.ssl_port": proxy.address().port, "network.trr.mode": 5, "app.update.enabled": false, "app.update.auto": false, "datareporting.policy.dataSubmissionEnabled": false, "toolkit.telemetry.enabled": false, "browser.shell.checkDefaultBrowser": false, "browser.aboutwelcome.enabled": false, "zen.welcome-screen.seen": true,
  "browser.download.folderList": 2, "browser.download.dir": dl, "browser.download.useDownloadDir": true, "browser.helperApps.neverAsk.saveToDisk": "application/zip", "extensions.webextensions.uuids": JSON.stringify({ [ID]: UUID }), "extensions.background.idle.timeout": 8000 } // Firefox stops a quiet extension after 30 seconds; 8 finds out sooner whether ours survives a long download
fs.writeFileSync(path.join(prof, "user.js"), Object.entries(prefs).map(([k, v]) => `user_pref(${JSON.stringify(k)}, ${JSON.stringify(v)});`).join("\n"))
const spare = net.createServer().listen(0, "127.0.0.1"); await new Promise((r) => spare.once("listening", r)); const port = spare.address().port; await new Promise((r) => spare.close(r))
const b = spawn(EXE, ["--headless", "--no-remote", "--profile", prof, `--remote-debugging-port=${port}`], { stdio: "ignore", env: { ...process.env, FINISHBELL_HOME: HOME, MOZ_CRASHREPORTER_DISABLE: "1", MOZ_REMOTE_ALLOW_SYSTEM_ACCESS: "1" } })
const ws = await until(() => new Promise((r) => { const w = new WebSocket(`ws://127.0.0.1:${port}/session`); w.onopen = () => r(w); w.onerror = () => r(null) }), 25); if (!ws) { console.log("FAIL the browser did not start"); b.kill(); process.exit(1) }
let seq = 0; const waits = new Map(); ws.onmessage = (e) => { const m = JSON.parse(e.data); if (m.id) { waits.get(m.id)?.(m); waits.delete(m.id) } }
const bidi = (method, params = {}) => new Promise((done, bad) => { const id = ++seq; waits.set(id, (m) => m.type === "error" ? bad(new Error(`${method}: ${m.error} ${m.message}`)) : done(m.result)); ws.send(JSON.stringify({ id, method, params })) })
const run = async (context, expression) => { const r = await bidi("script.evaluate", { expression, target: { context }, awaitPromise: true, userActivation: true }); if (r.type === "exception") throw new Error(r.exceptionDetails.text); return r.result }
const js = async (c, x) => { const r = await run(c, `Promise.resolve(${x}).then((v) => JSON.stringify(v))`); return r.value === undefined ? undefined : JSON.parse(r.value) }
const tab = async (url) => { const { context } = await bidi("browsingContext.create", { type: "tab" }); await bidi("browsingContext.navigate", { context, url, wait: "complete" }); return context }
// The extension's own pages may only be opened by the browser itself, so its window is asked to.
const own = async (name) => {
  const url = `moz-extension://${UUID}/${name}`, { contexts } = await bidi("browsingContext.getTree", { "moz:scope": "chrome" }), w = contexts.find((c) => c.url.endsWith("/browser.xhtml")) ?? contexts[0]
  await run(w.context, `void gBrowser.addTab(${JSON.stringify(url)}, { triggeringPrincipal: Services.scriptSecurityManager.getSystemPrincipal() })`)
  return until(async () => (await bidi("browsingContext.getTree")).contexts.find((c) => c.url === url)?.context, 8)
}
try {
  const { capabilities: c } = await bidi("session.new", { capabilities: { alwaysMatch: { acceptInsecureCerts: true } } }); console.log(path.basename(EXE), c.browserName, c.browserVersion)
  const { extension } = await bidi("webExtension.install", { extensionData: { type: "path", path: ext } }); ok("the package loads, under its fixed name", extension === ID, extension); await sleep(1500)
  const menu = await own("popup.html"); ok("the menu says it is connected", await until(() => js(menu, "document.getElementById('state').textContent.startsWith('Connected')"), 8), await js(menu, "document.getElementById('state').textContent"))
  ok("the kinds of data were agreed to while installing", (await js(menu, "browser.permissions.getAll()")).data_collection?.length === 3 && await js(menu, "browser.storage.local.get('agreed').then((v) => v.agreed)"), await js(menu, "browser.permissions.getAll()"))
  const files = await tab("https://files.test/")
  if (UPLOADS) {
    await js(menu, "browser.storage.local.set({ uploads: true })"); await sleep(1000); const u = await tab("https://files.test/"), big = path.join(prof, "Final cut.mp4"); fs.writeFileSync(big, Buffer.alloc(24 * MB))
    await bidi("input.setFiles", { context: u, element: { sharedId: (await run(u, "document.getElementById('f')")).sharedId }, files: [big] }); run(u, "void parts()"); const j = await job("upload", (y) => y.progress > 0.3 && y.progress < 0.95, 20); ok("a real upload in pieces: name and percentage", j?.title === "Final cut.mp4" && /of 24 MB/.test(j.detail), await jobs()); ok("its end", await job("upload", (y) => y.state === "done", 22), await jobs())
  } else {
    const chat = await tab("https://chatgpt.com/c/1"); await run(files, "void document.getElementById('get').click()"); let j = await job("download", (x) => x.progress > 0.1, 15); ok("a download, with its name, progress and time left", j && j.title === "Texture pack.zip" && /of 60 MB/.test(j.detail) && j.remaining > 0, j ?? await jobs())
    await bidi("browsingContext.activate", { context: files }); run(chat, "void ask(11000)"); j = await job("answer", (x) => x.state === "running", 12); ok("a long answer shows, with the chat's title", j?.title === "Trip to Lisbon" && j.detail === "ChatGPT", j ?? await jobs()); j = await job("answer", (x) => x.state === "done", 12); ok("and says so when it is ready", j?.detail === "ChatGPT has answered", j ?? await jobs())
    j = await job("download", (x) => x.state === "done", 30); ok("a download longer than Firefox lets a quiet extension live still ends, with the file to open", j && fs.existsSync(j.open), j ?? await jobs())
    await bidi("browsingContext.close", { context: chat }); const p = await tab("https://chatgpt.com/render"), t = await js(menu, "browser.tabs.query({ url: 'https://chatgpt.com/*' }).then((l) => l[0].id)"), r = await js(menu, `browser.runtime.sendMessage({ op: "follow", tab: ${t}, kind: "progress" })`); ok("a page can be followed", r?.on, r); ok("it shows", await job("page", (y) => y.title === "Queue" && y.progress > 0.1, 8), await jobs()); ok("and ends", await job("page", (y) => y.state === "done", 14), await jobs()); void p
  }
  await bidi("browser.close").catch(() => {}); ok("closing the browser ends what it was doing", await until(async () => !(await jobs()).some((y) => y.state === "running"), 10), await jobs())
} catch (e) { console.log("FAIL", e.message) } finally { b.kill(); web.closeAllConnections(); web.close(); proxy.close(); for (const j of await jobs()) await app("DELETE", "/v1/activities/" + encodeURIComponent(j.id)); await sleep(1500); try { fs.rmSync(prof, { recursive: true, force: true }) } catch { } process.exit() }
