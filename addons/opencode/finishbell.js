// Shows OpenCode sessions and permission requests in Finishbell.
// Installed into OpenCode's plugin folder by Finishbell > Settings, and removed the same way.
// OpenCode's own prompt stays on screen; whichever is answered first wins.
// Version 1 of OpenCode calls server(), version 2 calls setup().
import { spawn } from "node:child_process"

const HELPER = "__HELPER__"

/** Hands one event to the island. Resolves with its reply, or null when it has no opinion or is not running. */
function tell(event, holder) {
  return new Promise((done) => {
    let out = "", child
    try { child = spawn(HELPER, ["hook", "opencode"], { stdio: ["pipe", "pipe", "ignore"], windowsHide: true }) } catch { return done(null) }
    if (holder) holder.child = child
    child.on("error", () => done(null))
    child.stdout.on("data", (d) => (out += d))
    child.on("close", () => { try { done(out ? JSON.parse(out).hookSpecificOutput?.decision ?? null : null) } catch { done(null) } })
    child.stdin.on("error", () => {})
    child.stdin.end(JSON.stringify(event))
  })
}

/** OpenCode's permission, in the shape the island reads. Version 1 says permission and patterns, version 2 action and resources. */
function describe(p) {
  const m = p.metadata ?? {}, kind = p.permission ?? p.action, on = p.patterns ?? p.resources ?? [], list = on.join("\n")
  if (kind === "bash" || kind === "shell") return ["Bash", { command: m.command ?? list, description: m.description }]
  if (kind === "edit" && m.diff) return ["apply_patch", { command: m.diff, description: m.filepath }]
  if (kind === "webfetch") return ["WebFetch", { url: m.url ?? list }]
  if (kind === "websearch") return ["WebSearch", { query: m.query ?? list }]
  return [kind, { for: on, ...m }]
}

const TOOLS = { bash: "Bash", shell: "Bash", read: "Read", edit: "Edit", write: "Write", apply_patch: "apply_patch", grep: "Grep", glob: "Glob", webfetch: "WebFetch", websearch: "WebSearch", task: "Task", subagent: "Task", todowrite: "TodoWrite", question: "AskUserQuestion" }

/** What both versions share. answer(p, "once" | "reject") tells OpenCode what was chosen. */
function reporter(folder, answer) {
  const waiting = new Map(), last = new Map()
  let line = Promise.resolve() // one after the other, or "busy" could arrive after the tool it came before
  const say = (id, name, more) => (line = line.then(() => tell({ session_id: id, hook_event_name: name, cwd: folder(id), ...more })))
  const hold = async (p, tool_name, tool_input) => {
    const holder = {}; waiting.set(p.id, holder); await line; if (!waiting.has(p.id)) return
    const d = await tell({ session_id: p.sessionID, hook_event_name: "PermissionRequest", cwd: folder(p.sessionID), tool_name, tool_input }, holder)
    return waiting.delete(p.id) ? d : null // answered at the agent, or left to it
  }
  return {
    busy(id, prompt) { if (last.get(id) !== "busy" || prompt) { last.set(id, "busy"); say(id, "UserPromptSubmit", { prompt }) } },
    idle(id) { if (last.get(id) === "busy") { last.set(id, "idle"); say(id, "Stop") } },
    stopped(id) { last.set(id, "idle"); say(id, "Interrupt") },
    failed(id, why) { last.set(id, "idle"); say(id, "StopFailure", { last_assistant_message: why }) },
    ended(id) { last.delete(id); say(id, "SessionEnd") },
    tool(id, tool, args) { const a = args ?? {}; say(id, "PreToolUse", { tool_name: TOOLS[tool] ?? tool, tool_input: { ...a, file_path: a.filePath ?? a.file_path ?? a.path } }) },
    async ask(p) {
      const [tool_name, tool_input] = describe(p), d = await hold(p, tool_name, tool_input)
      try { if (d) await answer(p, d.behavior === "allow" ? "once" : "reject") } catch { /* it was answered there a moment earlier */ }
    },
    /** A question with choices. Answers go back in the order of the questions, chosen or typed. */
    async question(p, reply) {
      const d = await hold(p, "AskUserQuestion", { questions: p.questions }), a = d?.updatedInput?.answers
      try { if (a) await reply(p.id, p.questions.map((q) => [].concat(a[q.question] ?? []))) } catch { /* the same */ }
    },
    answered(id) { const h = waiting.get(id); waiting.delete(id); h?.child?.kill() }, // closes the card
    close() { for (const h of waiting.values()) h.child?.kill(); waiting.clear() },
  }
}

async function server({ client, directory }) {
  const children = new Set()
  const r = reporter(() => directory, (p, response) => client.postSessionIdPermissionsPermissionId({ path: { id: p.sessionID, permissionID: p.id }, body: { response } }))
  return {
    event: async ({ event }) => {
      const p = event.properties ?? {}, id = p.sessionID
      switch (event.type) {
        case "session.created": case "session.updated": if (p.info?.parentID) children.add(p.info.id); break
        case "session.status": if (p.status?.type === "busy" && !children.has(id)) r.busy(id); break
        case "session.idle": if (!children.has(id)) r.idle(id); break
        case "session.error": if (id && !children.has(id)) p.error?.name === "MessageAbortedError" ? r.stopped(id) : r.failed(id, p.error?.data?.message); break
        case "session.deleted": if (p.info?.id) r.ended(p.info.id); break
        case "permission.asked": r.ask(p); break
        case "permission.replied": r.answered(p.requestID ?? p.permissionID); break
        // The published client has no call for this, but the server has had one all along; it is what the agent's own window uses.
        case "question.asked": if (client._client?.post) r.question(p, (requestID, answers) => client._client.post({ url: "/question/{requestID}/reply", path: { requestID }, body: { answers }, headers: { "Content-Type": "application/json" } })); break
        case "question.replied": case "question.rejected": r.answered(p.requestID); break
      }
    },
    "tool.execute.before": async (input, output) => { if (!children.has(input.sessionID)) r.tool(input.sessionID, input.tool, output?.args) },
  }
}

async function setup(ctx) {
  const here = ctx.location?.directory ?? "", sessions = new Map(), stop = new AbortController()
  const r = reporter(() => here, (p, decision) => ctx.permission.reply({ sessionID: p.sessionID, requestID: p.id, decision }))
  // Every folder has its own copy of this plugin, and all of them hear about every session. Each reports only its own.
  const about = async (id) => {
    if (!sessions.has(id)) sessions.set(id, ctx.session.get({ sessionID: id }).then((s) => ({ mine: !s.location?.directory || s.location.directory === here, child: !!s.parentID }), () => { sessions.delete(id); return { mine: false, child: false } }))
    return sessions.get(id)
  }
  const off = [
    await ctx.session.hook("prompt", async (e) => { const s = await about(e.sessionID); if (s.mine && !s.child) r.busy(e.sessionID, e.prompt?.text) }),
    await ctx.tool.hook("execute.before", async (e) => { const s = await about(e.sessionID); if (s.mine && !s.child) r.tool(e.sessionID, e.tool, e.input) }),
  ]
  ;(async () => {
    for await (const { type, data: d } of ctx.event.subscribe({ signal: stop.signal, types: ["session.execution.started", "session.execution.succeeded", "session.execution.failed", "session.execution.interrupted", "session.deleted", "permission.asked", "permission.replied"] })) {
      const id = d?.sessionID; if (!id) continue
      if (type === "permission.replied") { r.answered(d.requestID); continue }
      if (type === "session.deleted") { sessions.delete(id); r.ended(id); continue }
      const s = await about(id); if (!s.mine) continue
      if (type === "permission.asked") r.ask(d)
      else if (s.child) continue
      else if (type.endsWith("started")) r.busy(id)
      else if (type.endsWith("succeeded")) r.idle(id)
      else if (type.endsWith("failed")) r.failed(id, d.error?.message)
      else r.stopped(id)
    }
  })().catch(() => {})
  return async () => { stop.abort(); r.close(); for (const o of off) await o?.dispose?.() }
}

export default { id: "finishbell", server, setup }
