# Recipes: teach Finishbell a new app

A recipe is one small text file. It tells Finishbell what an app's window title, or its own log file, looks like when work starts, moves and ends. Finishbell then shows that work on the island like any other.

A recipe can only read. It cannot run anything, change anything or send anything.

## Where they go

Put the file in the `recipes` folder inside your Finishbell data folder: Settings > Connections > Recipes > Open the folder. Its name has to end in `.json`. It is read again a few seconds after you save it. If something in it is wrong, Settings says what.

A file of your own with the same name as one that came with Finishbell takes its place.

## The quickest way to get one

Settings > Connections > Recipes > **Copy for an AI** copies this whole page. Paste it into an AI chat, name the app, and add a few lines from its log, or its window title while it is working. Save what comes back in the folder, and try it out with `finishbell recipe test`.

## By the window's title

For an app whose title changes while it works, such as `Exporting 42% - My song`:

```json
{
  "name": "Song Maker",
  "app": "SongMaker",
  "icon": "audio",
  "title": {
    "progress": "Exporting (?<percent>\\d+)% - (?<name>.+)",
    "failed": "Export failed"
  }
}
```

When the title stops matching for three seconds, the work counts as finished. If the last thing it said was less than 90%, it counts as called off instead. `"gone"` changes that: `"done"`, `"failed"` or `"stopped"`.

## By its own log

For an app that writes down what it does:

```json
{
  "name": "Encoder",
  "app": "encoder",
  "icon": "video",
  "after": 10,
  "log": {
    "file": "%APPDATA%\\Encoder\\logs\\*.log",
    "start": "Encoding started: (?<name>.+)",
    "total": "Frames to do: (?<all>\\d+)",
    "progress": "Frame (?<now>\\d+)",
    "why": "Error: (?<why>.+)",
    "done": "Encoding finished",
    "failed": "Encoding aborted",
    "stopped": "Cancelled by user"
  }
}
```

With a `*` in the file's name the newest one is read. Only what is added after Finishbell started is looked at, and work that is already under way.

## Every word

| Word | What it is |
| --- | --- |
| `name` | The app, as you want to read it. Needed |
| `about` | One line for the list in Settings |
| `app` | The name of its program in Task Manager > Details, without `.exe`. Several go in `[ ]`. Needed for `title`. With `log` it saves looking while the app is closed |
| `icon` | `task`, `video`, `render`, `audio`, `download`, `upload`, `build`, `test`, `package`, `train`, `copy` |
| `after` | Work that is over sooner than this many seconds is not shown. 5 unless you say so |
| `closed` | With `log`: what it means when the app closes in the middle. `failed` unless you say `stopped` or `done` |
| `log` | `file`, and patterns: `start`, `name`, `total`, `progress`, `why`, `stopped`, `failed`, `done` |
| `title` | `gone`, and the same patterns |

Each pattern is a [regular expression](https://regex101.com/) (.NET), where capitals do not matter. In JSON a backslash is written twice. A line of the log is held against all of them, in the order above.

Named parts pick out what to show. Any pattern may have any of them:

| Part | What it is |
| --- | --- |
| `(?<name>…)` | What is being worked on |
| `(?<percent>…)` | How far, 0 to 100 |
| `(?<now>…)` and `(?<all>…)` | How far, as two numbers. `all` may come from an earlier line |
| `(?<left>…)` | Time left: seconds, `mm:ss` or `h:mm:ss` |
| `(?<detail>…)` | A few words under the name |
| `(?<why>…)` | Why it failed |
| `(?<open>…)` | The full path of the result, for "Show in folder" |
| `(?<key>…)` | Tells several jobs apart when they run at once, such as an id on every line |

## Trying it out

```
finishbell recipe test my-app.json                          reads its newest log and says what it would have shown
finishbell recipe test my-app.json --log old.log            another log
finishbell recipe test my-app.json --title "Exporting 42%"  a window title; repeat --title for several, in order
finishbell recipe                                           all recipes, and what is wrong with them
```

## Sharing one

Recipes that work are welcome in [this folder](https://github.com/sanchxt/finishbell/tree/main/addons/recipes), and come with the next version for everybody. Open a pull request with the file, the version of the app you tried it with, and what `finishbell recipe test` said. Leave private names out of it.
