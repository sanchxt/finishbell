# Releases and updates

## Once, before the first public download

```
./release.sh setup owner/repo
```

That is a GitHub project, which must be public but can hold nothing except the downloads. A web folder of your own works too: `./release.sh setup https://example.com/finishbell`.

It writes the address into the app and makes a signing key in `~/.finishbell/update-key.pem`.

- **Keep a copy of the key somewhere safe.** Without it, copies that are already installed can never be updated again.
- **Never put it online.** Whoever has it can send updates to everyone.

Copies built before this step do not know the address. They have to be installed over once by hand.

## Every release

```
./release.sh 0.2.0 "What is new, one thing per line"
```

It sets the version, builds, signs and checks the result, and leaves two files in `dist/release`: `FinishbellSetup.exe` and `update.json`. Nothing is uploaded. For GitHub it prints the command that publishes them. In a folder of your own, replace the installer first and `update.json` last.

## Moving to another address

The address is built into each copy, so a move takes one release:

1. Run `./release.sh setup` with the new address. The key stays the same.
2. Make the next release and publish it at the **old** address. Copies that update to it look at the new one from then on.
3. Put every release after that at the new address, and leave the last one at the old address for copies that were not switched on for a while.

## How a copy updates

1. It reads `update.json`, when asked or once a day if that is switched on.
2. The signature covers the version, the size, the SHA-256 of the installer and the notes. If anything was changed, or the version is not newer, it stops there.
3. It downloads the installer and compares it with the signed SHA-256, and again right before it starts.
4. It waits until no job, timer or agent is running. By itself it also waits while an app is full screen on any display. An update never takes focus. "Update now" in the tray menu skips the wait.
5. The installer unpacks everything next to the old files while Finishbell still runs. Then Finishbell closes, the files change places, and the new version starts. If a file cannot be replaced, all of them go back and the old version starts again.
6. Add-ons that were copied into Blender, ComfyUI, Unreal, Kilo and OpenCode are brought up to date.

When an update fails, it is not tried again by itself. The tray menu still offers it.

`tests/update.py` does all of this for real with throwaway copies.
