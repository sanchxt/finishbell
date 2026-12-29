// Runs on AI chat pages only. It looks for one thing: is the button that stops an answer there? The conversation itself is never read.
(() => {
  const api = globalThis.browser ?? chrome; let last = null, named = ""
  const STOP = '[data-testid="stop-button"],[data-testid*="stop-gener" i],button[aria-label="Stop response" i],button[aria-label="Stop generating" i],button[aria-label="Stop answering" i],button[aria-label="Stop streaming" i],button[aria-label^="Stop generat" i],.send-button.stop'
  const seen = (e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== "hidden" }
  const look = () => { const busy = [...document.querySelectorAll(STOP)].some(seen); if (busy === last && (!busy || named === document.title)) return; if (last === null && !busy) { last = false; return } last = busy; named = document.title; try { api.runtime.sendMessage({ op: "answer", busy, title: document.title }) } catch { clearInterval(timer) } }
  const timer = setInterval(look, 700)
})()
