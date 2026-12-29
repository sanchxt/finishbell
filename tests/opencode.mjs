// OpenCode is not installed here, so this plays its side twice: version 1 and version 2, with the events and calls each one defines.
import { pathToFileURL } from "node:url"
import fs from "node:fs"
const [file, home] = process.argv.slice(2); process.env.FINISHBELL_HOME = home
const { port, token } = JSON.parse(fs.readFileSync(home + "/api.json")), sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const api = (m, p, b) => fetch(`http://127.0.0.1:${port}${p}`, { method: m, headers: { authorization: "Bearer " + token }, body: b && JSON.stringify(b) }).then((r) => r.json())
const st = async (id) => { const s = await api("GET", "/v1/state"); return { asks: s.requests, a: s.agents.find((a) => a.id === id) } }
const until = async (f) => { for (let i = 0; i < 60; i++) { const v = await f(); if (v) return v; await sleep(100) } }
let bad = 0; const ok = (n, v, x) => { console.log((v ? "PASS " : "FAIL ") + n, v ? "" : JSON.stringify(x)); if (!v) bad++ }
const plug = (await import(pathToFileURL(file))).default, dir = "D:\\x\\open-demo"
ok("one file for both versions", plug.id && plug.server && plug.setup)

{ // ---- version 1 ----
  const replies = [], posts = [], h = await plug.server({ client: { _client: { post: async (o) => posts.push(o) }, postSessionIdPermissionsPermissionId: async (o) => replies.push(o) }, directory: dir }), ev = (type, properties) => h.event({ event: { type, properties } })
  await ev("session.status", { sessionID: "o1", status: { type: "busy" } }); await h["tool.execute.before"]({ tool: "edit", sessionID: "o1", callID: "c" }, { args: { filePath: dir + "\\app.ts" } })
  ok("v1: working", await until(async () => (await st("o1")).a?.doing === "Editing app.ts"), await st("o1"))
  ev("permission.asked", { id: "p1", sessionID: "o1", permission: "bash", patterns: ["npm run build"], metadata: {}, always: [] }); ok("v1: asks", await until(async () => (await st("o1")).asks === 1)); await sleep(1300); await api("POST", "/v1/test", { press: "allow" })
  ok("v1: allowed once", await until(() => replies.length === 1) && replies[0].body.response === "once" && replies[0].path.permissionID === "p1", replies)
  ev("permission.asked", { id: "p2", sessionID: "o1", permission: "bash", patterns: ["npm test"], metadata: {} }); await until(async () => (await st("o1")).asks === 1); await ev("permission.replied", { sessionID: "o1", requestID: "p2" }); ok("v1: answered there, card goes", await until(async () => (await st("o1")).asks === 0) && replies.length === 1)
  const type = async (t) => { await api("POST", "/v1/test", { press: "type" }); await sleep(900); return api("POST", "/v1/test", { typed: t }) }
  ev("question.asked", { id: "que_1", sessionID: "o1", questions: [{ question: "Which colour?", header: "Colour", options: [{ label: "Black", description: "Calm" }, { label: "White", description: "Bright" }] }, { question: "Which parts?", header: "Parts", multiple: true, options: [{ label: "Head", description: "" }, { label: "Foot", description: "" }] }] }); await until(async () => (await st("o1")).asks === 1); await sleep(1300)
  await type("Dark green, like the logo"); await sleep(1300); await api("POST", "/v1/test", { press: "opt1:1" }); await type("The menu")
  ok("a typed answer, and one beside a chosen one", await until(() => posts.length === 1) && posts[0].path.requestID === "que_1" && posts[0].url === "/question/{requestID}/reply" && JSON.stringify(posts[0].body.answers) === '[["Dark green, like the logo"],["Foot","The menu"]]', posts)
  ev("question.asked", { id: "que_2", sessionID: "o1", questions: [{ question: "Go on?", options: [{ label: "Yes", description: "" }], custom: false }] }); await until(async () => (await st("o1")).asks === 1); ok("no typing where only the choices count", !(await api("GET", "/v1/state")).hits.some((x) => x.id === "type"))
  await ev("question.replied", { sessionID: "o1", requestID: "que_2" }); ok("answered there, question goes", await until(async () => (await st("o1")).asks === 0) && posts.length === 1)
  await ev("session.idle", { sessionID: "o1" }); ok("v1: done", await until(async () => (await st("o1")).a?.state === "Done"), await st("o1"))
}
{ // ---- version 2 ----
  const replies = [], hooks = {}, queue = []; let wake = () => {}, off = 0
  const emit = (type, data) => { queue.push({ type, data }); wake() }
  const ctx = {
    location: { directory: dir }, permission: { reply: async (o) => replies.push(o) },
    session: { get: async ({ sessionID }) => ({ id: sessionID, location: { directory: sessionID === "elsewhere" ? "D:\\other" : dir }, parentID: sessionID === "kid" ? "n1" : undefined }), hook: async (n, f) => ((hooks["s:" + n] = f), { dispose: async () => off++ }) },
    tool: { hook: async (n, f) => ((hooks["t:" + n] = f), { dispose: async () => off++ }) },
    event: { async *subscribe({ signal }) { while (!signal.aborted) { while (queue.length) yield queue.shift(); await new Promise((r) => { wake = r; signal.addEventListener("abort", r, { once: true }) }) } } },
  }
  const end = await plug.setup(ctx)
  await hooks["s:prompt"]({ sessionID: "n1", prompt: { text: "Tidy the routes" } }); emit("session.execution.started", { sessionID: "n1" }); await sleep(400); await hooks["t:execute.before"]({ sessionID: "n1", tool: "shell", input: { command: "npm test" } })
  ok("v2: working", await until(async () => (await st("n1")).a?.doing === "Running npm test"), await st("n1")); emit("session.execution.started", { sessionID: "elsewhere" }); emit("session.execution.started", { sessionID: "kid" }); await sleep(600); ok("v2: other folders and helpers stay out", !(await st("elsewhere")).a && !(await st("kid")).a)
  emit("permission.asked", { id: "per_1", sessionID: "n1", action: "shell", resources: ["rm -r dist"], metadata: { command: "rm -r dist" } }); ok("v2: asks", await until(async () => (await st("n1")).asks === 1)); await sleep(1300); await api("POST", "/v1/test", { press: "deny" })
  ok("v2: denied", await until(() => replies.length === 1) && replies[0].decision === "reject" && replies[0].requestID === "per_1", replies)
  emit("session.execution.succeeded", { sessionID: "n1" }); ok("v2: done", await until(async () => (await st("n1")).a?.state === "Done"), await st("n1")); await end(); ok("v2: lets go when unloaded", off === 2)
}
console.log("failed:", bad); process.exit(0)
