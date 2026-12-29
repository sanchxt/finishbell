// Runs on pages only while "Uploads" is switched on. It notes the name and size of files you choose or drop, so the island can say what is
// being uploaded. The files are never opened.
(() => {
  const api = globalThis.browser ?? chrome
  const tell = (l) => { const files = [...l ?? []].filter((f) => f.size).map((f) => ({ name: f.name, size: f.size })).slice(0, 500); if (files.length) try { api.runtime.sendMessage({ op: "files", files }) } catch { /* the extension was updated */ } }
  addEventListener("change", (e) => { const i = e.composedPath()[0]; if (i instanceof HTMLInputElement && i.type === "file") tell(i.files) }, true)
  addEventListener("drop", (e) => tell(e.dataTransfer?.files), true)
})()
