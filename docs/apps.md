# Other apps: what works where

Finishbell reads what these apps already show or write down. It installs nothing in them, except the add-ons for Blender, Unreal, Houdini and ComfyUI, and those only when you switch them on.

| App | What you see | How |
| --- | --- | --- |
| Windows file copies, 7-Zip, WinRAR and others | Progress, done | A percentage in the window title that counts up |
| Downloads in Chrome, Edge, Brave, Opera and Firefox | Size, speed, done | The unfinished file, on any drive of this PC, from 15 MB |
| Installers | Name, progress, installed | The progress bar in the installer's own window. One that runs as administrator shows without a percentage. Installers of the .msi kind come from Windows' own records |
| Microsoft Store apps, Windows updates | Downloading, installing, installed, failed | Windows' own records. The several Defender updates a day are left out |
| Adobe Media Encoder, also for exports sent from Premiere Pro and After Effects | Percentage, files finished, failed | Its own log, and its taskbar button for the percentage |
| Any app that fills its taskbar button while it works | Progress, done | Windows 11's taskbar tells screen readers how far each button is filled. Looked at every 15 seconds, and every 2 once something moves |
| HandBrake | Running, done, failed | Its own log. For a percentage, switch on "Show status in the title bar" in HandBrake |
| Exports made inside Premiere Pro | Percentage, size so far, time left, done | The video file it is writing, and the bar in its own "Encoding" window. The bar is measured in the picture Windows keeps of that window, also while it is covered. The picture is not kept |
| Exports made inside After Effects and DaVinci Resolve | Size so far, time, done | The video file the editor is writing. No percentage from After Effects, but once the same file has been exported a few times it says about how much is left |
| Steam | Size, speed, time left, installing, ready to play | Its own log, from 100 MB. The percentage is worked out from the speed Steam writes down once a minute, so it can be off by a few percent |
| OBS | Recording, streaming, saved. Warns you when a recording lost 2% of its frames or more | Its own log |
| GitHub | Builds, tests and deployments after you push, and which one failed | Your own `gh` program. Off until switched on. Works for projects you or an agent push from a tracked terminal or agent session |
| Epic Games Launcher, qBittorrent | Epic Games: progress, done, failed. qBittorrent: done | Their own logs, each through a [recipe](../addons/recipes/README.md) |
| Any other app | Done, or what its recipe says | "Tell me when it is done" watches how much the program works. It may be a little late rather than wrong. Or write a recipe for its window title or log |
| Blender | Progress and the last frame | A small add-on, or `finishbell` in front of the command |
| Unreal, Movie Render Queue | Progress and the last frame | A Python file in Documents\UnrealEngine\Python, and one line in the start-up file there. Unreal's Python plugin has to be on in the project |
| Houdini | Progress and the last frame | A package file in Documents\houdini20.5\packages, for each version found |
| ComfyUI | Steps, the picture as it forms, failures | A custom node folder. It adds no nodes. Restart ComfyUI after switching it on |
| Ollama | Percentage, size and speed of a model being fetched | How many bytes Ollama has written. Two models at once show less, because nobody can say which one the bytes went to |
| Hugging Face | Size and speed of a model being fetched | The unfinished files in its cache. Their full size is not written down, so there is no percentage |
| PowerShell and Git Bash | Any command over 20 seconds | One line in the shell's startup file, switched on in Settings |
| ffmpeg, After Effects' `aerender`, Remotion, Unreal's command line, npm, cargo and others | Progress where they print it, or where they tell the terminal with its progress code (OSC 9;4) | Through the terminal. The code is only seen with `finishbell` in front and output sent into a file or another program, because Windows Terminal keeps it to itself |

## Other machines

| | How |
| --- | --- |
| SSH servers, WSL | One Python file in `~/.finishbell` there, put in place when you add the machine and taken out when you remove it. It needs Python 3.6. It opens no port. What it sends can't open a file, a window or a program on this PC |
| Another PC | The link of its live page. Stopping a job there works once that PC lets phones do things |
| Klipper (Moonraker) | The printer's address, and a key if it asks for one |
| OctoPrint | Address and an API key |
| Prusa (PrusaLink) | Address and the password from the printer's screen |
| Bambu Lab | Address, serial number and access code, straight to the printer on your network |

## The browser extension

1. In Finishbell, Settings > Connections, switch on **Browser extension**.
2. Add the extension in each browser you use:
   - Chrome, Edge, Brave, Opera and Vivaldi: from the [Chrome Web Store](https://chromewebstore.google.com/detail/finishbell/ciooakcehnonjbenmoejnldgbpaaiomd). Edge and Opera may first ask whether to allow extensions from there.
   - Firefox 140 or newer: coming soon. Mozilla is still reviewing it.

Chrome, Edge and Brave then open a page that says what is passed on. Nothing is watched until you agree there. Firefox asks while installing.

It talks only to Finishbell on this PC. On chat pages it only notices that an answer is finished and passes on the tab's title, not the text. A page you follow for changes is compared inside the browser. Uploads need permission for all websites, which it asks for when you switch them on. [What it passes on, in full](extension-privacy.md).

## Not covered

- Uploads through Google Drive's own drive letter. It does not say which files have arrived.

- Image sequences exported from a video editor. Only video files are noticed.
- After Effects as a percentage. It neither fills its taskbar button nor lets anyone look into the file it is writing.
- Unreal's shader compiling and light building. Only Movie Render Queue.
- Progress on the taskbar of Windows 10, which does not pass it on.
- Xbox and other game stores, apart from Steam and Epic Games.
- Command Prompt (`cmd.exe`) by itself. Put `finishbell` in front of the command.
- Downloads inside other apps, such as a chat app. Windows does not reveal those. A recipe can help where the app writes a log.
- Installers that finish within about six seconds. They are over before they are worth a word.

## What has been tested

See [Everything it can do](features.md), which ends with what has not been tested yet.
