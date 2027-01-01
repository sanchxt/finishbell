# Privacy policy of the Finishbell browser extension

Last changed on 30 December 2026.

The extension tells the Finishbell app on your PC what your browser is busy with, so the app can show it. **It sends nothing over the internet**, and the makers of Finishbell receive nothing. There is no account, no analytics and no advertising.

## What it passes to the app

| | What | When |
| --- | --- | --- |
| Downloads | File name, folder, size, speed and progress | While "Downloads" is on |
| AI answers | Which chat site it is, the title of the tab, and whether an answer is being written or ready | While "AI answers" is on, on the sites listed below |
| A page you follow | Its title and its progress, or that it has changed | Only after you choose that page in the menu |
| Uploads | Names and sizes of files you choose or drop on a page, and how much has been sent | Only after you switch "Uploads" on and allow all websites |

In Chrome, Edge and similar browsers nothing is passed on until you agree on the page that opens after installing. Firefox asks while installing.

## What it looks at, but does not pass on

- **On chat sites:** whether the button that stops an answer is there, and when the request for an answer starts and ends. It does not read your questions or the answers.
- **On a page you follow for progress:** its text, to find a percentage or a progress bar.
- **On a page you follow for changes:** its text, to compare it with a moment ago. That happens inside the page.
- **While "Uploads" is on:** the type, size and part number of the requests your pages send. It does not open the files or read what is in the requests.

The chat sites are chatgpt.com, claude.ai, gemini.google.com, aistudio.google.com, perplexity.ai, grok.com, copilot.microsoft.com, chat.deepseek.com, chat.mistral.ai, chat.qwen.ai and kimi.com.

## What is kept

The extension keeps your switches, in the browser. Nothing else.

The app keeps the names of the last 40 things that finished, in `history.json` in its data folder on your PC (`%LOCALAPPDATA%\Finishbell`, unless you chose another), so it can tell you what happened while you were away. You can delete that file while the app is closed.

## Who gets it

Only the app on your PC. One thing can take it further, and it is off until you switch it on in the app: **phone notices**. They go through [ntfy](https://ntfy.sh) or a server of your own, and leave out file and page names unless you allow them. The app can also show its progress on a page for your phone, inside your own network. That is off until you switch it on as well.

Nothing is sold, used for advertising, or used for anything other than showing you what your browser is busy with. The use of information received from Google APIs will adhere to the [Chrome Web Store User Data Policy](https://developer.chrome.com/docs/webstore/program-policies/policies), including the Limited Use requirements.

## Stopping it

Switch off any part in the extension's menu, or remove the extension. Removing it also removes your switches.

## Questions

[Open an issue](https://github.com/sanchxt/finishbell/issues), or [write privately](../SECURITY.md) if it is about security. If this policy changes, the change is listed in the [history of this page](https://github.com/sanchxt/finishbell/commits/main/docs/extension-privacy.md).
