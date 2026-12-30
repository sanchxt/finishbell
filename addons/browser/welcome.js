// Shown once, right after installing. Until "Agree" is pressed the extension watches nothing.
const api = globalThis.browser ?? chrome, $ = (id) => document.getElementById(id)
const say = (...parts) => { $("ask").hidden = true; $("state").hidden = false; $("state").replaceChildren(...parts) }
const link = (text, href) => Object.assign(document.createElement("a"), { textContent: text, href, target: "_blank" })
async function started(n = 0) {
  const r = await api.runtime.sendMessage({ op: "status" }).catch(() => null)
  if (r?.linked) say("It is on, and connected to the app. You can close this page.")
  else if (n < 8) setTimeout(() => started(n + 1), 300)
  else say("It is on, but the app does not answer. Open Finishbell, then Settings, Connections, and switch on “Browser extension”. Don’t have the app yet? ", link("Get Finishbell for Windows", "https://github.com/sanchxt/finishbell/releases/latest"))
}
$("yes").onclick = async () => { await api.storage.local.set({ agreed: true }); say("It is on. Looking for the app…"); started() }
$("no").onclick = () => say("Nothing is switched on. Click the Finishbell icon in the toolbar whenever you change your mind.")
api.storage.local.get({ agreed: false }).then((v) => { if (v.agreed) started() })
