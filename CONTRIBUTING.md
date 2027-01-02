# Contributing

Thank you for helping. Small fixes can go straight to a pull request. For anything bigger, [open an issue](https://github.com/sanchxt/finishbell/issues/new/choose) first, so you don't spend an evening on something that doesn't fit.

## Without writing code

- **Try it with a real app.** [docs/features.md](docs/features.md) lists what Finishbell knows, and what has not been tested yet. "It works with Resolve 20" is a useful issue too.
- **Try it on another PC**: a laptop, Windows 10, another graphics card, mixed screen scaling.
- **Report what confused you**, in the app or in these pages.

## Build it

You need Windows 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer, and Git Bash. The first build downloads the packages it needs.

| | |
| --- | --- |
| `./build.sh` | A development build |
| `./publish.sh` | The real thing: `dist/app` and `dist/FinishbellSetup.exe` |
| `./shaders.sh` | Only after changing `island.hlsl` |
| `python stores.py` | The browser extension, packed for the browser stores |
| `tests/dev.sh` | Builds and starts a test copy. Needs Python |

Use `tests/dev.sh` while you work. The test copy keeps its settings in `.scratch` and can't reach your real agent settings. It can run beside an installed Finishbell, but both sit in the same spot, so move one.

To try a change to the browser extension, switch on **Browser extension** in Settings > Connections and load `addons/browser` yourself. In Chrome: `chrome://extensions`, **Developer mode**, **Load unpacked**. In Firefox: `about:debugging`, **This Firefox**, **Load Temporary Add-on**, then pick `manifest.json`. Firefox forgets it when it closes.

## Where things are

| | |
| --- | --- |
| `src/Finishbell/Island` | The island itself: cards, input, layout |
| `src/Finishbell/Render` | Drawing and springs |
| `src/Finishbell/Services` | Everything it watches or talks to, one file per subject |
| `src/Finishbell/Settings` | The settings window and the phone page |
| `src/Cli`, `src/Setup` | The `finishbell` command, and the installer |
| `addons` | Blender, Unreal, Houdini, ComfyUI, browsers, shells, agents, Python, recipes for more apps, and the helper for other machines |
| `tests` | Scripts that drive a running test copy |

You may not need the app's code at all: [the local API](docs/api.md) lets any script or plugin show its progress, and a [recipe](addons/recipes/README.md) is a small text file that teaches Finishbell another app. New recipes are very welcome.

## Tests

The tests are scripts that talk to the test copy started by `tests/dev.sh`. Run the ones that touch what you changed, for example:

```
tests/dev.sh
python tests/risk.py
```

**Some of them move your mouse, click and open windows**, so don't run those while you are using the PC. Most scripts say at the top what they do. A few need more, such as Pillow, ffmpeg or Blender.

## What fits

- **Calm first.** One or two things at a time, and a thin line when there is nothing.
- **White on black.** Colour comes only from people's own content, and red only when something failed.
- **It never takes focus**, except for the search and a text field somebody clicks, and never approves anything by itself. There is no "always allow", on purpose.
- **Nothing goes online by itself.** A feature that needs the internet is off until someone switches it on, and says what it sends.
- **Light at rest.** If it watches something, measure what that costs.

Left out on purpose: a mascot, chat, notes, dictation and a clipboard list.

The open card shows the time, the weather and the next event, and small pop-ups say what just changed. They are there for a glance: each has its own switch, and none of them should grow into an app of its own.

The search opens only when asked for, and its list of files is in memory only while it is open. Whatever is added to it has to answer within the time of a key press.

## Sending a change

1. Fork the project and make a branch.
2. Keep it to one subject, and match the code around it.
3. In the pull request, say what changed, why, and **how you tested it**: with the real app, or with a stand-in. Add a picture if it can be seen.
4. If it changes what people can do, update the page in `docs` as well.

If an AI wrote part of it, that's fine. Read it, run it, and be ready to explain it.

By sending a change you agree that it is shared under the license of the part it belongs to: [GPL-3.0](LICENSE) for the app, [MIT](addons/LICENSE) for `addons/`.
