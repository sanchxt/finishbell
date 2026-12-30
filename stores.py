"""Packs the browser extension for the stores, into dist/stores. It uploads nothing.   usage: python stores.py

Both packages hold the same files. Only the manifest differs, because each browser complains about the other's fields:
  chrome   without "key" (the store gives a name of its own and refuses ours the first time) and without Firefox's part
  firefox  without "key", the service worker and the lowest Chrome version
What to do with them is in docs/extension-stores.md."""
import copy, json, pathlib, zipfile

root = pathlib.Path(__file__).resolve().parent; src = root / "addons" / "browser"; out = root / "dist" / "stores"
whole = json.loads((src / "manifest.json").read_text("utf-8")); files = sorted(f for f in src.iterdir() if f.is_file() and f.name != "manifest.json")
chrome, firefox = copy.deepcopy(whole), copy.deepcopy(whole)
for k in ("key", "browser_specific_settings"): del chrome[k]
del chrome["background"]["scripts"]
for k in ("key", "minimum_chrome_version"): del firefox[k]
del firefox["background"]["service_worker"]

out.mkdir(parents=True, exist_ok=True)
for name, manifest in (("chrome", chrome), ("firefox", firefox)):
    path = out / f"finishbell-{name}-{whole['version']}.zip"
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("manifest.json", json.dumps(manifest, indent=2, ensure_ascii=False)); z.write(root / "addons" / "LICENSE", "LICENSE")
        for f in files: z.write(f, f.name)
    print(path.relative_to(root), f"{path.stat().st_size / 1024:.0f} KB")
