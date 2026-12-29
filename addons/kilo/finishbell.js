// Shows Kilo Code sessions and permission requests in Finishbell.
// Installed into Kilo's plugin folder by Finishbell > Settings, and removed the same way.
// Kilo's own prompt stays on screen; whichever is answered first wins.
import { spawn } from "node:child_process"

const HELPER = "__HELPER__"

/** Hands one event to the island. Resolves with its reply, or null when it has no opinion or is not running. */
function tell(event, holder) {
  return new Promise((done) => {
    let out = "", child
    try { child = spawn(HELPER, ["hook", "kilo"], { stdio: ["pipe", "pipe", "ignore"], windowsHide: true }) } catch { return done(null) }
    if (holder) holder.child = child
    child.on("error", () => done(null))
    child.stdout.on("data", (d) => (out += d))
    child.on("close", () => { try { done(out ? JSON.parse(out).hookSpecificOutput?.decision ?? null : null) } catch { done(null) } })
    child.stdin.on("error", () => {})
    child.stdin.end(JSON.stringify(event))
  })
}

/** Kilo's permission, in the shape the island reads. */
function describe(p) {
  const m = p.metadata ?? {}, list = (p.patterns ?? []).join("\n")
  if (p.permission === "bash") return ["Bash", { command: m.command ?? list, description: m.description }]
  if (p.permission === "edit" && m.diff) return ["apply_patch", { command: m.diff, description: m.filepath }]
  if (p.permission === "webfetch") return ["WebFetch", { url: m.url ?? list }]
  if (p.permission === "websearch") return ["WebSearch", { query: m.query ?? list }]
  return [p.permission, { for: p.patterns, ...m }]
}

const TOOLS = { bash: "Bash", read: "Read", edit: "Edit", write: "Write", grep: "Grep", glob: "Glob", webfetch: "WebFetch", websearch: "WebSearch", task: "Task", todowrite: "TodoWrite", question: "AskUserQuestion" }

export const Finishbell = async ({ client, directory }) => {
  const children = new Set(), waiting = new Map(), last = new Map()
  const base = (id, name, more) => ({ session_id: id, hook_event_name: name, cwd: directory, ...more })
  let line = Promise.resolve() // one after the other, or "busy" could arrive after the tool it came before
  const say = (event) => (line = line.then(() => tell(event)))

  async function ask(p) {
    // Kilo marks these as needing an answer in Kilo itself.
    if (p.metadata?.skillShell === true || p.metadata?.sandboxEscalation === true) return
    const [tool_name, tool_input] = describe(p), holder = {}
    waiting.set(p.id, holder); await line; if (!waiting.has(p.id)) return
    const d = await tell(base(p.sessionID, "PermissionRequest", { tool_name, tool_input }), holder)
    if (!waiting.delete(p.id) || !d) return // answered in Kilo, or left to Kilo
    await client.postSessionIdPermissionsPermissionId({ path: { id: p.sessionID, permissionID: p.id }, body: { response: d.behavior === "allow" ? "once" : "reject" } }).catch(() => {})
  }

  /** A question with choices. Answers go back in the order of the questions, chosen or typed. */
  async function question(p) {
    if (!client._client?.post) return // the published client has no call for this, but the server has; it is what Kilo's own window uses
    const holder = {}; waiting.set(p.id, holder); await line; if (!waiting.has(p.id)) return
    const d = await tell(base(p.sessionID, "PermissionRequest", { tool_name: "AskUserQuestion", tool_input: { questions: p.questions } }), holder), a = d?.updatedInput?.answers
    if (!waiting.delete(p.id) || !a) return
    await client._client.post({ url: "/question/{requestID}/reply", path: { requestID: p.id }, body: { answers: p.questions.map((q) => [].concat(a[q.question] ?? [])) }, headers: { "Content-Type": "application/json" } }).catch(() => {})
  }

  return {
    event: async ({ event }) => {
      const p = event.properties ?? {}
      switch (event.type) {
        case "session.created": case "session.updated":
          if (p.info?.parentID) children.add(p.info.id); break
        case "session.status":
          if (p.status?.type === "busy" && !children.has(p.sessionID) && last.get(p.sessionID) !== "busy") { last.set(p.sessionID, "busy"); say(base(p.sessionID, "UserPromptSubmit")) } break
        case "session.idle":
          if (!children.has(p.sessionID)) { last.set(p.sessionID, "idle"); say(base(p.sessionID, "Stop")) } break
        case "session.error":
          if (p.sessionID && !children.has(p.sessionID)) { last.set(p.sessionID, "idle"); say(base(p.sessionID, "StopFailure", { last_assistant_message: p.error?.data?.message })) } break
        case "session.deleted": if (p.info?.id) say(base(p.info.id, "SessionEnd")); break
        case "permission.asked": ask(p); break
        case "question.asked": question(p); break
        case "permission.replied": case "question.replied": case "question.rejected": {
          const h = waiting.get(p.requestID); waiting.delete(p.requestID); h?.child?.kill(); break // closes the card
        }
      }
    },
    "tool.execute.before": async (input, output) => {
      if (children.has(input.sessionID)) return
      const a = output?.args ?? {}
      say(base(input.sessionID, "PreToolUse", { tool_name: TOOLS[input.tool] ?? input.tool, tool_input: { ...a, file_path: a.filePath ?? a.file_path } }))
    },
  }
}
