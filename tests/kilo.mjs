// Kilo is not installed here, so this plays its side: the events it publishes, and the reply call its source defines.
import { pathToFileURL } from "node:url"
import fs from "node:fs"
const [file, home] = process.argv.slice(2)
process.env.FINISHBELL_HOME = home
const { port, token } = JSON.parse(fs.readFileSync(home + "/api.json"))
const api = (m, p, b) => fetch(`http://127.0.0.1:${port}${p}`, { method: m, headers: { authorization: "Bearer " + token }, body: b && JSON.stringify(b) }).then((r) => r.json())
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const replies = [], posts = [], until = async (f) => { for (let i = 0; i < 60; i++) { const v = await f(); if (v) return v; await sleep(100) } }, ok = (n, v, x) => console.log((v ? "PASS " : "FAIL ") + n, v ? "" : JSON.stringify(x))
const client = { _client: { post: async (o) => replies && posts.push(o) }, postSessionIdPermissionsPermissionId: async (o) => replies.push(o) }
const mod = await import(pathToFileURL(file)); const h = await mod.Finishbell({ client, directory: "D:\\x\\kilo-demo" })
const ev = (type, properties) => h.event({ event: { type, properties } })
const st = async () => { const s = await api("GET", "/v1/state"); return { req: s.requests, asks: s.requests, k: s.agents.find((a) => a.agent === "kilo") } }
await ev("session.status", { sessionID: "k1", status: { type: "busy" } }); await sleep(500)
await h["tool.execute.before"]({ tool: "edit", sessionID: "k1", callID: "c" }, { args: { filePath: "D:\\x\\kilo-demo\\app.ts" } }); await sleep(500)
console.log("working:", JSON.stringify(await st()))
ev("permission.asked", { id: "p1", sessionID: "k1", permission: "bash", patterns: ["npm run build"], metadata: {}, always: ["npm *"] }); await sleep(900)
console.log("asked:", (await st()).req); console.log("READY"); await sleep(3500)
console.log("reply sent to Kilo:", JSON.stringify(replies))
ev("permission.asked", { id: "p2", sessionID: "k1", permission: "bash", patterns: ["npm test"], metadata: {}, always: [] }); await sleep(900)
const before = (await st()).req; await ev("permission.replied", { sessionID: "k1", requestID: "p2", reply: "once" }); await sleep(700)
console.log("answered in Kilo: card", before, "->", (await st()).req, "replies", replies.length)
ev("permission.asked", { id: "p3", sessionID: "k1", permission: "bash", patterns: ["x"], metadata: { sandboxEscalation: true }, always: [] }); await sleep(700)
console.log("protected request left to Kilo:", (await st()).req === 0)
{
  const type = async (t) => { await api("POST", "/v1/test", { press: "type" }); await sleep(900); return api("POST", "/v1/test", { typed: t }) }
  ev("question.asked", { id: "que_1", sessionID: "k1", questions: [{ question: "Which colour?", header: "Colour", options: [{ label: "Black", description: "Calm" }, { label: "White", description: "Bright" }] }, { question: "Which parts?", header: "Parts", multiple: true, options: [{ label: "Head", description: "" }, { label: "Foot", description: "" }] }] }); await until(async () => (await st("k1")).asks === 1); await sleep(1300)
  await type("Dark green, like the logo"); await sleep(1300); await api("POST", "/v1/test", { press: "opt1:1" }); await type("The menu")
  ok("a typed answer, and one beside a chosen one", await until(() => posts.length === 1) && posts[0].path.requestID === "que_1" && posts[0].url === "/question/{requestID}/reply" && JSON.stringify(posts[0].body.answers) === '[["Dark green, like the logo"],["Foot","The menu"]]', posts)
  ev("question.asked", { id: "que_2", sessionID: "k1", questions: [{ question: "Go on?", options: [{ label: "Yes", description: "" }], custom: false }] }); await until(async () => (await st("k1")).asks === 1); ok("no typing where only the choices count", !(await api("GET", "/v1/state")).hits.some((x) => x.id === "type"))
  await ev("question.replied", { sessionID: "k1", requestID: "que_2" }); ok("answered there, question goes", await until(async () => (await st("k1")).asks === 0) && posts.length === 1)
}
await ev("session.idle", { sessionID: "k1" }); await sleep(500); console.log("done:", JSON.stringify((await st()).k)); process.exit(0)
