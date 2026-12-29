# Coding agents: what works where

Connect and disconnect in Settings > Connections. Connecting backs up the agent's config first, adds only Finishbell's own entries, and leaves your own hooks alone. Disconnecting takes out only what was added.

| | In a terminal | In the desktop app |
| --- | --- | --- |
| **Claude Code** | Status, questions, allow and deny, jump to the terminal | The same for sessions on this PC. **Not possible:** sessions that run in the cloud, because they never reach your computer |
| **Codex** | Status, allow and deny, jump to the terminal | Status, and allow and deny where Codex runs its hooks. **Not possible:** prompts Codex shows without calling a hook ([64284](https://github.com/openai/codex/issues/64284), [62039](https://github.com/openai/codex/issues/62039), [64534](https://github.com/openai/codex/issues/64534), [39835](https://github.com/openai/codex/issues/39835)) |
| **Kilo Code** | Status, allow and deny | The VS Code extension loads the same plugin |
| **OpenCode** 1 and 2 | Status, allow and deny | Not tried |
| **Qwen Code** | Status, allow and deny | Not applicable |
| **Cursor** | Status, done | The same in the editor. **Not possible:** allow and deny. Cursor has no hook for its own prompt |
| **Antigravity** | Status, done | The same in the app and the editor. It asks in its own window |
| **GitHub Copilot** | Status, done, tells you when it needs you | Its command line only. You answer in its terminal |
| **Gemini CLI**, **Droid** | Status, done, tells you when it needs you | You answer in its terminal |
| **T3 Code**, **Orca** | Not applicable | They run your own agents, so those agents' connections cover them |

## What has been tested

| | How |
| --- | --- |
| Claude Code in a terminal | The real program (2.1.353), driven end to end against a stand-in model |
| Codex in a terminal | The real program (0.162.1), driven end to end against a stand-in model |
| Claude Code desktop | The protocol the desktop app uses, with the real Claude Code. The app's own window was not driven |
| Codex desktop | Not tested |
| Kilo Code | The plugin against a stand-in for Kilo. Kilo itself was not installed |
| Cursor, Antigravity, GitHub Copilot, Gemini CLI, Qwen Code, Droid | The messages their documentation describes, sent the way they send them. None of the programs themselves was run |
| OpenCode | The plugin against stand-ins for versions 1 and 2. OpenCode itself was not installed |
| T3 Code, Orca | Not tested. Based on their public source code and documentation |
| Usage limits | With made-up numbers in the documented format |

| Questions, typed answers | The real Claude Code got the typed text word for word. OpenCode 1 and Kilo Code against stand-ins, with the reply call from their source code |

Music was tested with a web page playing in Microsoft Edge, through Windows' own media controls. Spotify and Apple Music use the same controls but were not tried. Blender 5.3 was tested with real renders, from the terminal and from its own window.

## Good to know

- **Codex asks you to review the new hooks once**, the next time it starts. Choose to trust them, or the island stays silent.
- **Claude Code asks in both places at once.** Answer in either; the other goes away.
- **Questions** from Claude Code, OpenCode 1 and Kilo Code can be answered in the island: pick a choice, or click **Type your own answer**. Enter sends, Shift+Enter makes a new line, Esc goes back. That text field is the only thing in Finishbell that takes your keyboard, and only once you click it. Codex, Qwen Code and OpenCode 2 only take answers in their own window.
- **Some prompts can only be answered in the agent's own window**: when Claude wants to use an app, the whole screen, a website or a folder, and when a plan is ready. They come with choices of their own, such as "Allow for this session", and Claude does not accept an answer from anywhere else. Finishbell says what is wanted and takes you there.
- **Codex waits for the island before asking in the terminal.** Bring its terminal to the front and the question moves there at once.
- **"Jump to session" in the Claude desktop app** brings the app forward. It has no documented link to a particular session. Codex desktop opens the exact thread.
- **Claude usage limits** come from the terminal's status line, so they stay empty if you only use the desktop app.

## Approval safety

- The card shows the whole command and the folder. A command too long to show in full can't be allowed until you have scrolled to its end. Hidden characters are made visible.
- Allow does nothing for a moment after the card appears, so a click meant for something else can't approve it.
- A command that can't be undone, reaches outside the folder or reads secrets gets a line saying so, and Allow takes a little longer to wake up. No line does not mean a command is safe: it only knows common ones.
- There is no "always allow".
- Nothing is ever approved without your click or your shortcut.
- If Finishbell is closed, hidden by a fullscreen app, or you don't answer in time, the agent asks you itself as usual.

### From your phone

Off by default, in Settings > Away. While you are away, the notice shows the whole command and the folder, with **Allow once** and **Deny**.

- Each button carries its own secret and works for that one question only. An old notice can't answer a new question.
- A command too long to read in a notice can only be denied from the phone.
- The command travels through the notice service, and anyone who can open your topic can see it and press the buttons. Keep the topic to yourself, or run your own ntfy server.
- Tested against a stand-in for ntfy, not yet with a real phone.
