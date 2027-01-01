# How Finishbell updates itself

Updates come from the [releases on GitHub](https://github.com/sanchxt/finishbell/releases). Nothing is looked up unless you ask, or switch on the daily check in Settings > About.

1. It reads `update.json` from the newest release, when asked or once a day if that is switched on. If there is a newer version, the island says so, with an **Update** button.
2. The signature covers the version, the size, the SHA-256 of the installer and the notes. If anything was changed, or the version is not newer, it stops there.
3. It downloads the installer and compares it with the signed SHA-256, and again right before it starts.
4. It waits until no job, timer or agent is running. By itself it also waits while an app is full screen on any display. An update never takes focus. "Update to … now" in the tray menu skips the wait.
5. The installer unpacks everything next to the old files while Finishbell still runs. Then Finishbell closes, the files change places, and the new version starts. If a file cannot be replaced, all of them go back and the old version starts again.
6. Add-ons that were copied into Blender, ComfyUI, Unreal, Kilo and OpenCode are brought up to date.

When an update fails, it is not tried again by itself. The tray menu still offers it.

`tests/update.py` does all of this for real with throwaway copies.
