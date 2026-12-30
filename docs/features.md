# Everything Finishbell can do

The same list is in Settings > Features, with what is switched on for you.

**Real** means tried with the real program on one Windows 11 PC, on 28 December 2026 or shortly before. **Stand-in** means tested against files, messages or windows made to look like that program's own; the program itself was not run.

## Your work

| | What you see | Tested |
| --- | --- | --- |
| PowerShell, Git Bash | Commands over 20 seconds, by themselves | Real |
| `finishbell <command>` | Progress, time left, result. Reads ffmpeg, Blender, npm, percentages and `12/40` counts | Real |
| Your own scripts | Through a local API or `finishbell post` | Real |
| Blender | Progress and the last frame | Real |
| Unreal, Movie Render Queue | Progress and the last frame | Real, Unreal 5.8 rendering from the command line in a throwaway project. Switching it on in Settings was tried on a stand-in folder |
| Houdini | Progress and the last frame | Stand-in. It has not been run in Houdini |
| ComfyUI | Steps, the picture as it forms, the finished one, why it failed | Real, version 0.34. The sampler was a stand-in, as this PC has no model |
| Training runs in Python | Steps, loss, time left | Real, tiny runs with Transformers and Lightning on the processor |
| Any app that fills its taskbar button | Progress, done | Real reading of the Windows 11 taskbar, with a test window. Media Encoder for real |
| After Effects | Renders: size, time, done, without a percentage. Also through `aerender` | Real render queue (H.264 and lossless). `aerender` was not run |
| Media Encoder | Percentage, files finished, failed | Real, 2027 |
| Premiere Pro | Direct exports: percentage, size, time left, done | Real, 2027 (H.264) |
| DaVinci Resolve | Exports: size, time, done, and a percentage if it fills its taskbar button | Stand-in. Whether it does has not been seen |
| HandBrake | Running, percentage, done, failed | Stand-in |
| OBS | Recording, streaming, a warning about lost frames | Stand-in, in the wording of real logs |
| File copies, 7-Zip, WinRAR | Progress from the window title | Stand-in |
| Time left for repeated work | "About 2 min left, usually 6 min" | Real |
| GitHub builds and deployments | How many are done, which one failed | Stand-in, and the question asked once of a real project |

## Overnight

| | What it does | Tested |
| --- | --- | --- |
| Stays awake | Keeps the PC, not the screen, awake while something runs. Optional on battery and with the lid closed | Windows confirms the request. The PC was never actually left to fall asleep. The lid on a temporary power plan, on a PC without a lid |
| Holds a shutdown | Windows shows that work is running and asks you | The question Windows asks, sent by the test. No real shutdown |
| Warns early | Battery, a waiting restart, little disk space | Made-up numbers |
| After a restart | What was cut off, and a button to start it again | A pretended restart. Commands in Command Prompt, PowerShell and Git Bash and a Blender 5.3 animation really ran again. "Put windows back" and "Reopen" for an agent were not pressed |
| Stuck work | A command that waits for an answer, or has gone quiet | Real commands, with a shorter wait |
| After a usage limit | Says when it is over. Codex and others can go on by themselves; Claude Code already does | A log written after Codex's source code, not a real limit. That an agent really goes on was not tried |

## Downloads and installs

| | What you see | Tested |
| --- | --- | --- |
| Chrome, Edge, Brave, Opera, Firefox | Size, speed, done, on any drive | Real, in Edge. The others use the same kind of file |
| Browser extension | Exact downloads, uploads, finished AI answers, a page you follow | Real, in Chrome 159 and Edge 159 without a window, and in Zen 1.28, which is made from Firefox 162. The chat site was a stand-in under its real name. Not tried in Firefox itself or in Brave |
| Cloud folders | Files on their way up, and when they have arrived | Real Windows cloud folder made by the test. OneDrive, Dropbox and iCloud themselves were not tried. Google Drive can't be followed |
| Models fetched by Ollama | Percentage, size, speed | Stand-in that writes the way Ollama does |
| Models from Hugging Face | Size and speed, without a percentage | Stand-in |
| Steam | Size, speed, time left, installing, ready | Stand-in, in the wording of real logs |
| Installers (.msi) | Name, installed or failed | Real |
| Installers with a window of their own | Name, progress, installed | Stand-in |
| Microsoft Store apps, Windows updates | Downloading, installing, installed or failed | Stand-in, with copies of real records |

## Coding agents

| | What you can do | Tested |
| --- | --- | --- |
| Claude Code, Codex | Follow, allow, deny, jump to the session, usage limits | Real, in a terminal |
| Questions with choices | Pick one, or type your own answer | Real Claude Code. OpenCode 1 and Kilo Code with stand-ins. Typing was tested by sending the keys to the text field, not with a hand on the keyboard |
| What a command would do | A line when it can't be undone, reaches outside the folder, or reads secrets | 220 written examples. Four rules were left untested, because the examples alone set off Windows Defender: download and run, encoded PowerShell, shadow copies, switching Defender off |
| OpenCode, Qwen Code, Kilo Code | Follow, allow, deny | Stand-in |
| Cursor, Antigravity, GitHub Copilot, Gemini CLI, Droid | Follow. They ask in their own window | Stand-in |
| Orca, T3 Code | Whatever the agent inside them can do | Not tested |

[More about agents](coding-agents.md)

## Music

| | What you can do | Tested |
| --- | --- | --- |
| Apple Music | Cover, play, skip, volume, move the position | Real |
| Browser tabs | The same | Real, in Edge |
| Spotify and other players | The same, where the player allows it | Not tested |
| Lyrics | Line by line in the open island, and in the closed one if you like. For music apps | Real, with Apple Music |

Apple Music tells Windows that its position can't be changed. Finishbell therefore moves the slider in Apple Music's own window, which may be minimised but must be open.

## When it is done, and the rest

| | | Tested |
| --- | --- | --- |
| Then… | Open the result, open a scene, sleep or shut down, with a minute to cancel | Real, except the sleep and the shutdown themselves |
| While you were away | What finished, what failed, who is waiting | Real |
| Phone notices, allow or deny from the phone | Through ntfy or your own server. Set up by scanning a code | Stand-in server. The codes were read off the screen by a program, not by a phone |
| Live page for the phone | Progress, agents and the latest frame, on your own network | In a browser on the same PC, at the size of a phone. Not yet from a real phone, and not through the Windows firewall |
| File shelf | Drop files on the island, drag them out or copy them | Files handed over the way Windows does it. Dragging out was checked up to what is offered, not with a hand on the mouse |
| Your week | A picture of how long the PC worked, to copy or save | Real |
| Position | Six places, or anywhere along the top or bottom of any screen with Ctrl and drag | Real |
| Sounds | Off until you switch them on. Five of its own, or the ones from Windows, each with a version for done, needs you and failed. Mute them for a while or until you unmute, in Settings > Island or by right-clicking the island or the tray icon | Real |
| Scenes | Save, open and close a set of windows | Real |
| Timers | From the island or a terminal | Real |
| Updates | From the tray menu, from Settings, or by itself once nothing is running. Signed, and undone if something goes wrong half way | Real installer, on throwaway copies, from a stand-in download page |
