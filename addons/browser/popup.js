const api = globalThis.browser ?? chrome, $ = (id) => document.getElementById(id)
const status = async (n = 0) => { const r = await api.runtime.sendMessage({ op: "status" }).catch(() => null); if (r?.linked) $("state").textContent = "Connected to the app on this PC."; else if (n < 6) setTimeout(() => status(n + 1), 300); else { $("state").textContent = "Finishbell is not connected. Open it, then Settings, Connections, and switch on “Browser extension”."; $("state").className = "err" } }
api.storage.local.get({ downloads: true, answers: true, uploads: false }).then((v) => {
  for (const k in v) { const i = $(k); i.checked = v[k]; i.onchange = async () => { if (k === "uploads" && i.checked && !await api.permissions.request({ origins: ["<all_urls>"] })) { i.checked = false; return } await api.storage.local.set({ [k]: i.checked }); if (k === "uploads" && !i.checked) api.permissions.remove({ origins: ["<all_urls>"] }).catch(() => {}) } }
})
api.tabs.query({ active: true, currentWindow: true }).then(async ([t]) => {
  if (!t) return; const draw = (on, error) => { $("change").hidden = on; $("progress").querySelector("b").textContent = on ? "Stop following this page" : "Follow the progress on this page"; const s = $("progress").querySelector("small"); s.textContent = error ?? (on ? "It is in the island now" : "Any percentage or progress bar"); s.className = error ? "err" : "" }
  let on = (await api.runtime.sendMessage({ op: "follow", tab: t.id, kind: "ask" })).on; draw(on)
  const go = async (kind) => { const r = await api.runtime.sendMessage({ op: "follow", tab: t.id, kind }); on = r.on; draw(on, r.error) }; $("progress").onclick = () => go(on ? "stop" : "progress"); $("change").onclick = () => go("change")
})
status()
