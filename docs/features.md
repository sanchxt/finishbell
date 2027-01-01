# Everything Finishbell can do

The same list is in Settings > Features, with what is switched on for you.

## Your work

| | What you see |
| --- | --- |
| PowerShell, Git Bash | Commands over 20 seconds, by themselves |
| `finishbell <command>` | Progress, time left, result. Reads ffmpeg, Blender, npm, percentages and `12/40` counts |
| Your own scripts | Through a local API or `finishbell post` |
| Blender | Progress and the last frame |
| Unreal, Movie Render Queue | Progress and the last frame |
| Houdini | Progress and the last frame |
| ComfyUI | Steps, the picture as it forms, the finished one, why it failed |
| Training runs in Python | Steps, loss, time left |
| Any app that fills its taskbar button | Progress, done |
| After Effects | Renders: size, time, done, without a percentage. Also through `aerender` |
| Media Encoder | Percentage, files finished, failed |
| Premiere Pro | Direct exports: percentage, size, time left, done |
| DaVinci Resolve | Exports: size, time, done, and a percentage if it fills its taskbar button |
| HandBrake | Running, percentage, done, failed |
| OBS | Recording, streaming, a warning about lost frames |
| File copies, 7-Zip, WinRAR | Progress from the window title |
| Time left for repeated work | "About 2 min left, usually 6 min" |
| GitHub builds and deployments | How many are done, which one failed |

## Overnight

| | What it does |
| --- | --- |
| Stays awake | Keeps the PC, not the screen, awake while something runs. Optional on battery and with the lid closed |
| Holds a shutdown | Windows shows that work is running and asks you |
| Warns early | Battery, a waiting restart, little disk space |
| After a restart | What was cut off, and a button to start it again |
| Stuck work | A command that waits for an answer, or has gone quiet |
| After a usage limit | Says when it is over. Codex and others can go on by themselves; Claude Code already does |

## Downloads and installs

| | What you see |
| --- | --- |
| Chrome, Edge, Brave, Opera, Firefox | Size, speed, done, on any drive |
| Browser extension | Exact downloads, uploads, finished AI answers, a page you follow |
| Cloud folders | Files on their way up, and when they have arrived. Google Drive can't be followed |
| Models fetched by Ollama | Percentage, size, speed |
| Models from Hugging Face | Size and speed, without a percentage |
| Steam | Size, speed, time left, installing, ready |
| Installers (.msi) | Name, installed or failed |
| Installers with a window of their own | Name, progress, installed |
| Microsoft Store apps, Windows updates | Downloading, installing, installed or failed |

## Coding agents

| | What you can do |
| --- | --- |
| Claude Code, Codex | Follow, allow, deny, jump to the session, usage limits |
| Questions with choices | Pick one, or type your own answer |
| What a command would do | A line when it can't be undone, reaches outside the folder, or reads secrets |
| OpenCode, Qwen Code, Kilo Code | Follow, allow, deny |
| Cursor, Antigravity, GitHub Copilot, Gemini CLI, Droid | Follow. They ask in their own window |
| Orca, T3 Code | Whatever the agent inside them can do |

[More about agents](coding-agents.md)

## Music

| | What you can do |
| --- | --- |
| Apple Music | Cover, play, skip, volume, move the position |
| Browser tabs | The same |
| Spotify and other players | The same, where the player allows it |
| Lyrics | Line by line in the open island, and in the closed one if you like. For music apps |

Apple Music tells Windows that its position can't be changed. Finishbell therefore moves the slider in Apple Music's own window, which may be minimised but must be open.

## Search

Press Ctrl+Shift+Space, click the magnifier on the open island, or choose **Search** after right-clicking the island or the tray icon. Settings > Search changes the keys and switches off any part of it.

| | |
| --- | --- |
| Apps and open windows | Also by their first letters, or with a letter wrong |
| Files and folders | On all drives inside or fixed to this PC, by name. Words in any order, and a word may be from the folder. If nothing has that name, names with a letter wrong or swapped are shown. Yours come first, those of Windows, programs and tools last |
| Pictures | As pictures, the newest first |
| Words inside documents | From the index Windows keeps, so only where Windows looks |
| Sums and units | `18% of 2400`, `5 miles in km`. Enter copies the answer |
| Actions | `timer 10 tea`, mute, lock, stay awake, your scenes, and the pages of Windows settings |
| The web | The last line, with Google, Bing or DuckDuckGo. Nothing is sent before you choose it |

| Key | |
| --- | --- |
| Enter | Opens it |
| Ctrl+Enter | Shows it in its folder |
| Ctrl+C, Ctrl+Shift+C | Copies the file, or where it is |
| Ctrl+Shift+Enter | Runs an app as administrator |
| Right arrow | Looks inside a folder. Typing a path does the same |
| Tab | Changes between everything, apps, files, folders and images |

A file can also be dragged out, put on the shelf or sent to the phone. What you open moves up the next time you type the same letters.

The first search reads the names on your drives once, in the background. That takes a minute or so on an SSD several on a large hard disk and longer if it is busy, and you can search meanwhile. After that Windows' own log of changes keeps the list right. A drive where that log is switched off is read again every 12 hours. Network drives and USB sticks are not searched.

## At a glance

What the island shows when you open it and nothing is running. Each has its own switch in Settings > Open card.

| | |
| --- | --- |
| Time, date, battery | Battery only on a PC that has one |
| Weather | Now, and today's high and low, for a town you choose. While something runs it is a thin line below it, with the time. Off until you switch it on. From [Open-Meteo](https://open-meteo.com) |
| Next event | From Google, Outlook, iCloud or any calendar with a private iCal link, up to eight of them. No sign-in. A Join button for Meet, Teams, Zoom and others. Off until you switch it on |

The same can lie on your desktop as a small card: switch on **Desktop widget** under View in the tray menu or in Settings > Open card. Drag it where you like, on any screen. It shows the weather, the time and date, and your next events, each with its own switch. It stays behind your windows unless you keep it above them.

## Small pop-ups

Each has its own switch in Settings > Pop-ups, where you also choose how long they stay.

| | When |
| --- | --- |
| Volume | It changes, however you change it. While the island is open, it is a line at its bottom that you can drag. The pop-up from Windows can be hidden for the volume keys |
| Brightness | It changes on a laptop screen. Windows does not say when an external monitor changes |
| Microphone | It is muted or unmuted in Windows. Not by a button inside a meeting app |
| Charger and battery | Plugged in, unplugged, running low |
| Headphones and Bluetooth | Connected and disconnected, with the battery if the device tells Windows |

They stay away in full screen, while the island is open and while an agent waits for an answer.

## Phone and PC

Off until you switch it on in Settings > Sending. Scan the code on the island with the phone's camera: the page that opens sends and receives, and there is nothing to install.

| | |
| --- | --- |
| From the phone | Photos, files, text and links. Files go to Downloads\Finishbell, or a folder you choose, and onto the file shelf if it is on. Photos and videos can have a folder of their own, and the folder can open by itself when everything is here. Text waits on the island until you copy it |
| From the PC | Drop files on the island, pick them, send them from the shelf, or add what you copied |
| The link | Secret, for one phone, and gone after 10 minutes without a transfer, or as long as you choose |
| Asking first | If you like, accept or decline each time, with the names in front of you |

Both have to be on the same network, and what you send is not encrypted on the way. Use it on networks you trust.

## When it is done, and the rest

| | |
| --- | --- |
| Then… | Open the result, open a scene, sleep or shut down, with a minute to cancel |
| While you were away | What finished, what failed, who is waiting |
| Phone notices, allow or deny from the phone | Through ntfy or your own server. Set up by scanning a code |
| Live page for the phone | Progress, agents and the latest frame, on your own network |
| File shelf | Drop files on the island, drag them out or copy them |
| Your week | A picture of how long the PC worked, to copy or save |
| Position | Six places, or anywhere along the top or bottom of any screen with Ctrl and drag |
| Sounds | Off until you switch them on. Five of its own, or the ones from Windows, each with a version for done, needs you and failed. Mute them for a while or until you unmute, in Settings > Island or by right-clicking the island or the tray icon |
| Scenes | Save, open and close a set of windows |
| Timers | From the island or a terminal |
| Your data | Settings, lists and the log can be kept on any drive or folder: Settings > About. What is there already is moved along |
| Updates | From the tray menu, from Settings, from the message that says there is one, or by itself once nothing is running. Signed, and undone if something goes wrong half way |

## Not tested yet

- Spotify and other music players, and agents running inside Orca or T3 Code.
- `aerender`, the After Effects command line.
- A real sleep or shutdown at the end of a job, a real shutdown being held, and an agent going on by itself after a usage limit.
- The live page with a real phone through the Windows firewall.
- The pop-ups for brightness and the charger on a real laptop. They were tested with stand-ins.
- Four of the rules that say what a command would do: download and run, encoded PowerShell, shadow copies, and switching Defender off. Their examples alone set off Windows Defender.
