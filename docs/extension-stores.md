# The browser extension in the stores

How to put the extension in the Chrome Web Store and on Firefox's add-on site, with every text the forms ask for. Edge, Brave, Vivaldi and Opera can install it from the Chrome Web Store.

```
python stores.py
```

makes the two packages in `dist/stores`. It uploads nothing. To test them, see the top of `tests/browser.mjs` and `tests/firefox.mjs`.

## Firefox

The app already knows the extension under its Firefox name, so this can go first.

1. Push [the privacy policy](extension-privacy.md), because the extension links to it.
2. Sign in at [addons.mozilla.org/developers](https://addons.mozilla.org/developers/) and choose **Submit a New Add-on**, then **On this site**.
3. Upload `finishbell-firefox-….zip`. It should pass with one warning, about Android. The extension is not offered there.
4. Platforms: Firefox only, not Android. Source code: **No**, nothing is minified or generated.
5. Fill in the texts below. License: **MIT**. Paste the text of the privacy policy: the form takes no link, and shows no tables. Leave "requires payment, non-free services or software" off, because Finishbell is free.
6. After submitting, open **Manage Listing** and add the icon (`addons/browser/icon128.png`) and pictures 1 to 3. Leave out the fourth: it shows the page that asks for consent, and Firefox asks while installing instead.

The name `extension@finishbell.local` can never be changed after this.

## Chrome

The item exists: its ID is `ciooakcehnonjbenmoejnldgbpaaiomd`, and the app knows it from version 0.2.0 on. This is how that was done, for another store or another account. The store gives the extension a name (an ID) of its own, and the app only talks to names it knows. So the app has to learn it first:

1. Register at the [developer dashboard](https://chrome.google.com/webstore/devconsole). There is a fee, paid once, and the account needs two-step verification.
2. **Add new item**, upload `finishbell-chrome-….zip`, and stop there. Copy the item ID, 32 letters. Do not submit it yet.
3. Add that ID to `Ids` in `src/Finishbell/Services/Browsers.cs`, next to the one that is there. Keep the old one, for people who added the folder by hand.
4. Make a [release of the app](releases.md) with it. Without it the extension from the store cannot connect, and the reviewer would see it fail.
5. Fill in the texts below and submit.

## The links

- https://chromewebstore.google.com/detail/finishbell/ciooakcehnonjbenmoejnldgbpaaiomd
- https://addons.mozilla.org/firefox/addon/finishbell/

They are in the README, in `docs/apps.md` and in `src/Finishbell/Services/Browsers.cs`, for the buttons in Settings. They work once each store has accepted the extension.

## A new version

Raise `version` in `addons/browser/manifest.json`, run `python stores.py`, and upload both packages. A change in what is passed on also has to go into `welcome.html`, the privacy policy, the Firefox part of the manifest and the answers below.

## Texts for both

**Name:** Finishbell

**Summary**

> Shows downloads, uploads and AI answers in the Finishbell island on this PC.

**Description**

> See what your browser is busy with, without keeping it open in front of you. This extension passes it to Finishbell, a free and open source app for Windows that shows what you are waiting on in a small island at the edge of your screen.
>
> You need the Finishbell app for Windows. Without it this extension does nothing. Get it at https://github.com/sanchxt/finishbell
>
> What it shows
> • Downloads, with progress, speed and time left
> • AI answers: says when one is ready in a tab you left. Works on 11 AI chat sites, listed in the privacy policy
> • Any page you choose: its progress, or a word when it changes
> • Uploads, if you switch them on
>
> What it passes on
> To do this it tells the app on your PC: the names, folders and sizes of your downloads; which AI chat site you use, the title of that tab and whether an answer is ready; the title and progress of a page you choose to follow; and, only if you switch uploads on, the names and sizes of files you send. It never reads your questions or the answers. The extension sends nothing over the internet, and has no account, analytics or advertising.
>
> Setting it up
> 1. Install Finishbell and open it.
> 2. In Settings, Connections, switch on "Browser extension".
> 3. Click the extension's icon. It should say "Connected to the app on this PC."

Never list the chat sites in the description. Chrome rejects that as keyword stuffing ("Yellow Argon"), as it did on 31 December 2026.

**Category:** Chrome: Workflow & Planning. Firefox: Download Management, and Alerts & Updates.

**Home page:** https://finishbell.eravue.com. Chrome still has https://github.com/sanchxt/finishbell, because its form is locked during a review. Change it with the next version.

**Support:** https://github.com/sanchxt/finishbell/issues

**Privacy policy:** https://github.com/sanchxt/finishbell/blob/main/docs/extension-privacy.md

**Pictures**, in `dist/stores` on the PC they were made on: four of 1280 × 800, and `small-promo.png` for Chrome's small tile.

## Chrome: the privacy tab

**Single purpose**

> Shows what the browser is busy with (downloads, uploads, AI answers being written, and a page the user chooses to follow) in the Finishbell app on the same PC.

**Why each permission is needed**

| | |
| --- | --- |
| `nativeMessaging` | Passes the progress to the Finishbell app on the same PC. This is the extension's only connection. It makes no network requests. |
| `downloads` | Reads name, size and progress of downloads to show them, with the time left, and to say when one is finished or has failed. It does not start, change or remove downloads. |
| `storage` | Keeps the user's switches (downloads, answers, uploads) and that they agreed to what is passed on. |
| `activeTab` | When the user clicks "Follow the progress on this page" or "Tell me when this page changes", gives access to that one page. |
| `scripting` | Puts the small script into the page the user chose to follow. Also registers the script that notes names and sizes of chosen files, only while the user has uploads switched on. |
| `webRequest` | Only watches, never blocks or changes. On the listed AI chat sites it sees when the request for an answer starts and ends. While the user has uploads switched on, it sees how much of an upload has been sent. It does not read what is in the requests. |
| Host permissions: 11 AI chat sites | To notice that an answer is being written, by the page's own Stop button and the open request, and to show the tab's title. Questions and answers are not read. |
| Optional host permission: all sites | Asked for only when the user switches "Uploads" on, because files can be sent on any site. Given back when it is switched off. |

**Remote code:** No.

**Data it uses.** Tick **Web history** (which chat site, and titles of tabs), **User activity** (downloads and uploads, and watching requests) and **Website content** (progress on a page the user follows). Chrome wants this told even though it only goes to an app on the same PC. Then tick all three promises below it; they are true.

## For the reviewer, in both stores

Chrome's field, under **Test instructions**, holds only 500 characters: steps 1 to 4, shortened.

> The extension needs the free Finishbell app on Windows 11. No account is needed.
>
> 1. Install FinishbellSetup.exe from https://github.com/sanchxt/finishbell/releases/latest. It needs no administrator rights. It is not code-signed yet, so Windows may warn: choose "More info", then "Run anyway".
> 2. In the app's Settings, Connections, switch on "Browser extension". This registers the native messaging host.
> 3. In Chrome, press "Agree and switch on" on the page that opened after installing. Click the extension's icon: it says "Connected to the app on this PC."
> 4. Download any file over 15 MB that takes more than a few seconds. It appears in the island at the top of the screen.
> 5. For a page: open one with a progress bar or a percentage, click the icon, then "Follow the progress on this page".
>
> The source is at https://github.com/sanchxt/finishbell/tree/main/addons/browser. The package holds the same files, not minified. Only fields of the manifest that the other browser uses are left out, by stores.py.
