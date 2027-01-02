<p align="center"><img src="docs/media/hero.png" alt="Finishbell showing a Blender render, with the frame it just finished" width="100%"></p>

<h1 align="center">Finishbell</h1>
<p align="center">Everything you're waiting on, at the top of your screen.<br>A calm, floating island for Windows. Free and open source.</p>

<p align="center">
<a href="https://github.com/sanchxt/finishbell/releases/latest"><b>Download</b></a> ·
<a href="https://finishbell.eravue.com">Website</a> ·
<a href="docs/features.md">Everything it does</a> ·
<a href="CONTRIBUTING.md">Contribute</a> ·
<a href="https://github.com/sanchxt/finishbell/issues/new/choose">Report a problem</a> ·
<a href="https://buymeacoffee.com/sanchxt">Buy me a coffee</a>
</p>

## What is this?

You start a render, an export, a build or a coding agent. Then you wait, and keep switching windows to check on it.

Finishbell puts all of it in one small island at the edge of your screen: what is running, how long is left, what failed, and who needs an answer from you. The rest of the time it shows your music. When nothing is happening, it's a thin line that opens to the time, your battery and, if you like, the weather and your next meeting.

No account, no analytics, no cloud. It runs on your PC.

![Approving a command from Claude Code in the island](docs/media/approve.gif)

## What it does

**Shows your work**
- **3D renders** in Blender, Unreal and Houdini, with the frame that just finished.
- **Video exports** from Premiere Pro, Media Encoder, After Effects, DaVinci Resolve and HandBrake.
- **Any command.** Put `finishbell` in front of it, or let it pick up long ones in PowerShell and Git Bash by itself.
- **Downloads, installs, file copies, cloud uploads, OBS recordings** and builds on GitHub.
- **Any other window.** Choose "Tell me when it is done", or [teach it the app](addons/recipes/README.md) with a small text file.
- **Your other machines**: servers over SSH, WSL, a second PC and 3D printers.
- **AI on your PC**: ComfyUI, training runs in Python, models from Ollama and Hugging Face.

```
finishbell npm run build
finishbell ffmpeg -i in.mov out.mp4
finishbell timer 10m Tea
```

**Looks after it overnight**
- Runs a list of commands one after the other, now or tonight, with another try for the ones that fail.
- Keeps the PC awake while something runs, and warns you early about a waiting restart, a full disk or a low battery.
- After a restart, lists what was cut off, with a button to start it again. Blender goes on from the frame it was on.
- Notices work that is stuck, or waiting for an answer in a window you can't see.
- Opens the result, sleeps or shuts down when it is done.
- Tells you what happened while you were away: on the PC, on your phone, or in Discord, Slack or Telegram.
- When something fails, copies what went wrong for you, or opens your coding agent with it.

**Your phone as a second island**
- Scan a code: progress, the newest frame and your agents, on your own network, with nothing to install.
- If you allow it, also stop a job, answer an agent, set a timer, change the music, pass text both ways, look at the screen or send the PC to sleep.

**Keeps up with coding agents**
- Follows Claude Code, Codex, Cursor, GitHub Copilot, Gemini CLI, OpenCode, Kilo Code and others.
- Lets you read the whole command and allow or deny it, for the agents that support it. Nothing is ever approved without you.

**Finds anything on your PC**
- Press Ctrl+Shift+Space and type a few letters: apps, files, folders, pictures and open windows, on every drive, in the time of a key press.
- The same line does sums and units, starts a timer, opens Windows settings and looks inside documents.

**Everyday things, each with its own switch**
- Open it for the time, date and battery, the weather, and your next event with a button to join the meeting.
- A small desktop widget with the same, if you like, wherever you drag it.
- Send files, photos and text between your phone and your PC by scanning a code. Nothing to install on the phone.
- Small pop-ups for volume, brightness, the microphone, the charger, and headphones that connect.

**And the rest**
- Music from any app or browser tab, with lyrics if you want them.
- Scenes: save a set of windows and bring them all back at once.
- A shelf for files, timers, and a [browser extension](docs/apps.md#the-browser-extension) for [Chrome, Edge and Brave](https://chromewebstore.google.com/detail/finishbell/ciooakcehnonjbenmoejnldgbpaaiomd) (Firefox is coming soon).

| | |
| --- | --- |
| ![Music in the island](docs/media/music.png) | ![Two things at once](docs/media/split.png) |

**[Here is the full list](docs/features.md)**, with more detail on [apps](docs/apps.md) and [coding agents](docs/coding-agents.md).

## Install

1. Download `FinishbellSetup.exe` from the [latest release](https://github.com/sanchxt/finishbell/releases/latest).
2. Run it. It installs just for you and needs no administrator rights.
3. Choose what to connect in the welcome window. You can change it later in Settings.

The installer is not signed yet, so Windows may warn you the first time: choose **More info**, then **Run anyway**.

Made for Windows 11. Windows 10 should work but has not been tested.

**Update** from the tray icon with **Check for updates**, or let it happen by itself in Settings > About. **Uninstall** from Windows Settings > Apps. That also takes Finishbell out of your agents' settings and your terminal's startup file.

## How to use it

| | |
| --- | --- |
| Rest the pointer on it | Opens |
| Click | Opens and stays open |
| Hold | Jumps to the app or session |
| Scroll | Volume |
| Drag sideways | Next or previous track |
| Ctrl and drag | Moves it, along the top or bottom of any screen |
| Ctrl+Alt+M | Opens it from anywhere |
| Ctrl+Shift+Space | Searches this PC. You can choose other keys |
| Ctrl+Alt+Y, Ctrl+Alt+N | Allow or deny, while a request is showing |

It hides when something is fullscreen, and never takes your keyboard unless you click into its text field or open the search.

You can also [show your own scripts in the island](docs/api.md).

## Private, and light

Out of the box the app makes no internet connections of its own. These do, and each is off until you switch it on:

- **Phone notices** go through [ntfy](https://ntfy.sh) or a server of your own, and leave out file and project names unless you allow them. Answering from the phone is a separate switch, because the command itself then travels too.
- **Discord, Slack or Telegram** get the same short notices if you connect one, also without names unless you allow them.
- **GitHub builds** are asked for through your own `gh` program, only after you push.
- **Lyrics** come from [lrclib.net](https://lrclib.net). The song's title, artist, album and length are sent there, for music apps only, never for browser tabs.
- **Weather** comes from [Open-Meteo](https://open-meteo.com). Twice an hour it is asked about the town you chose, not about where you are.
- **Your calendar** is read from the private link you paste, every 15 minutes, straight from Google, Outlook or wherever it lives. The link is kept encrypted on your PC.
- **Your other machines** are asked straight from this PC, over SSH or your own network. Nothing goes through a service of ours.
- **Updates**: once a day it can look for a new version. Nothing about you is sent, and only an update signed with the right key is installed. [How it works](docs/updates.md).

**Search** works on your PC alone. The names and dates of your files are kept in a list in the app's data folder, and in memory only while you search. No file is opened for it. The last line can search the web: choosing it opens your browser, and nothing is sent while you type.

The live page for the phone, and sending files to and from it, work between your PC and your phone on your own network, never through the internet. Both are off until you switch them on. The live page is encrypted with the code you scan; the files you send are not. Leave both off on networks you share with strangers.

At rest it uses less than 0.6% of one processor core and 24 MB of memory, [measured on one PC](docs/performance.md).

## Something wrong, or missing?

[Open an issue](https://github.com/sanchxt/finishbell/issues/new/choose) and pick the form that fits:

- **Something is broken.** Say what you did, what you expected and what happened. The version is in Settings > About, and **Open folder** there shows the log, `log.txt`.
- **An app or agent you'd like to see in it**, or any other idea.

Please search the [open issues](https://github.com/sanchxt/finishbell/issues) first. Read through the log and your screenshots before you post them: they can show file names, commands and folders.

Found a security problem? Please don't open an issue. [Report it privately](SECURITY.md).

## Contribute

You don't have to write code. The most useful thing right now is **trying Finishbell with the apps you use** and telling me what happened. [The list](docs/features.md) shows what it knows.

To build it you need Windows 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer, and Git Bash:

```
git clone https://github.com/sanchxt/finishbell
cd finishbell
./publish.sh
```

The app lands in `dist/app` and the installer in `dist/FinishbellSetup.exe`. [CONTRIBUTING.md](CONTRIBUTING.md) has the rest: a test copy that leaves your real settings alone, how the code is laid out, and how to send a change.

## Support it

Finishbell is free, and nothing in it is locked. If it saves you some waiting, you can help keep it going:

<a href="https://buymeacoffee.com/sanchxt"><b>☕ Buy me a coffee</b></a>

Starring the project and telling someone who renders overnight helps just as much.

## License

The app is [GPL-3.0](LICENSE): use it, study it, change it and share it. If you share a changed version, share its source under the same license. The add-ons in `addons/` are [MIT](addons/LICENSE), so you can use them in your own tools. [Third-party parts](THIRD-PARTY-NOTICES.md) keep their own licenses.

The Finishbell name and icon are not part of the license. Please give your own version a different name.

---

Not affiliated with Apple, Anthropic, OpenAI, Google, GitHub, Cursor, Orca, OpenCode, Alibaba, Factory, Kilo Code, Adobe, Blackmagic Design, Valve, the OBS Project, the Blender Foundation, Epic Games, SideFX, Comfy Org, Ollama, Hugging Face, ntfy, Discord, Slack, Telegram, Bambu Lab, Prusa, OctoPrint or Klipper.
