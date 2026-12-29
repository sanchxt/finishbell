// Put into one page, and only when you ask for it in the extension's menu. It follows the progress shown there, or waits for the page to change.
(() => {
  globalThis.__finishbellStop?.()
  const api = globalThis.browser ?? chrome, kind = globalThis.__finishbellKind, say = (state, detail, progress) => { try { api.runtime.sendMessage({ op: "page", state, detail, progress, title: document.title.replace(/^\s*[([]?\d{1,3}(\.\d+)?\s?%[)\]]?\s*[-–|:]?\s*/, "") }) } catch { stop() } }
  let timer = 0; const stop = globalThis.__finishbellStop = () => clearInterval(timer)
  const shown = (e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 }, num = (t) => { const m = /(?:^|[^\d.,])(\d{1,3}(?:[.,]\d+)?)\s?%/.exec(t ?? ""); const v = m ? parseFloat(m[1].replace(",", ".")) : NaN; return v >= 0 && v <= 100 ? v / 100 : null }
  if (kind === "change") {
    // Clocks and counters tick all the time, so digits do not count as a change.
    const text = () => (document.querySelector("main") ?? document.body).innerText.replace(/\d+/g, "#").replace(/\s+/g, " ").trim(), first = text(); say("running", "Waiting for it to change")
    timer = setInterval(() => { const now = text(); if (now === first || Math.abs(now.length - first.length) < 3 && [...now].filter((c, i) => c !== first[i]).length < 3) return; stop(); say("done", "The page has changed") }, 2000); return
  }
  const find = () => {
    const t = num(document.title); if (t !== null) return t
    for (const e of document.querySelectorAll("progress,[role=progressbar]")) { if (!shown(e)) continue; const max = e instanceof HTMLProgressElement ? e.max : +(e.getAttribute("aria-valuemax") ?? 100), v = e instanceof HTMLProgressElement ? e.hasAttribute("value") ? e.value : NaN : e.hasAttribute("aria-valuenow") ? +e.getAttribute("aria-valuenow") : NaN; if (v >= 0 && max > 0) return Math.min(v / max, 1) }
    const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT); let n, k = 0; while ((n = w.nextNode()) && k++ < 20000) if (n.data.length < 40 && n.data.includes("%")) { const v = num(n.data); if (v !== null && shown(n.parentElement)) return v } return null
  }
  let last = null, gone = 0, moved = false; const look = () => {
    const v = find(); if (v === null) { if (last !== null && moved && ++gone >= 4) { stop(); say("done", "The progress is gone from the page") } else if (last === null) say("running", "Looking for progress on the page"); return }
    gone = 0; if (last !== null && v !== last) moved = true; if (v !== last || !moved) say(v >= 1 && moved ? "done" : "running", v >= 1 && moved ? "Done" : "", v); if (v >= 1 && moved) stop(); last = v
  }
  look(); timer = setInterval(look, 1000)
})()
