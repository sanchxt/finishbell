# Show your own work in the island

## From a terminal

```
finishbell npm run build
finishbell run --title "Trailer" ffmpeg -i in.mov out.mp4
finishbell timer 10m Tea
```

The command runs exactly as it would without `finishbell`: same output, same exit code, same Ctrl+C. If Finishbell isn't running, the command simply runs. Percentages, `12/40` style counts, ffmpeg and Blender are read from the output. With nothing to read, the island shows elapsed time.

Choose what happens when it is done with `--then open`, `sleep`, `shutdown`, `queue` or `scene:Name`:

```
finishbell run --then open ffmpeg -i in.mov out.mp4
```

Before you leave, `finishbell check` says whether everything will get done, and `finishbell awake 4h` (or `90m`, `on`, `off`) keeps the PC awake.

Something is already running? `finishbell attach ffmpeg`, or a process number, follows it until it ends.

One after the other:

```
finishbell queue add --tries 3 blender -b shot1.blend -a
finishbell queue add blender -b shot2.blend -a
finishbell queue start --at 23:00 --end sleep
```

`finishbell queue` shows the list. `stop`, `clear` and `remove 2` do what they say. `start --after` waits for what is running now.

An app it does not know yet can be taught with a [recipe](../addons/recipes/README.md).

Scenes work from a terminal too: `finishbell scene list`, `save Work`, `open Work`, `close`.

From a script that knows its own progress:

```
finishbell post export --title "Export" --progress 0.4 --detail "Scene 3"
finishbell done export
finishbell fail export --detail "Out of disk space"
```

## From code

A small HTTP server listens on `127.0.0.1` only. The port and a secret token are in `%LOCALAPPDATA%\Finishbell\api.json`, which stays there even when the app's data is kept in another folder. Send the token as `Authorization: Bearer <token>`. Requests that come from a web page are refused.

```python
import json, os, urllib.request
info = json.load(open(os.path.expandvars(r"%LOCALAPPDATA%\Finishbell\api.json")))

def show(**fields):
    urllib.request.urlopen(urllib.request.Request(
        f"http://127.0.0.1:{info['port']}/v1/activities", method="POST",
        data=json.dumps(fields).encode(),
        headers={"Authorization": f"Bearer {info['token']}", "Content-Type": "application/json"}))

show(id="export", title="Export", icon="video", progress=0.4, detail="Scene 3")
show(id="export", state="done")
```

### Training runs in Python

A small package does the above for you. Settings > Connections > "Training runs in Python" copies the command that installs it into the Python you train with.

```python
from finishbell import track, Job

for batch in track(loader, "Training"):       # any loop
    ...

with Job("Fine-tune") as job:                  # or by hand
    job.update(step / total, loss=loss, picture="samples/latest.png")
```

With Transformers: `from finishbell.huggingface import FinishbellCallback`, then `Trainer(..., callbacks=[FinishbellCallback()])`. With Lightning the same from `finishbell.lightning`. When Finishbell is closed, or the script runs on another machine, every call does nothing.

| Call | What it does |
| --- | --- |
| `POST /v1/activities` | Adds or updates one activity |
| `GET /v1/activities` | Lists them |
| `DELETE /v1/activities/<id>` | Removes one |
| `POST /v1/activities/<id>/stop` | Stops it, if it can be stopped |
| `POST /v1/watch` | `{"pid": 1234}`. Says when that program is done |
| `GET /v1/queue`, `POST /v1/queue` | The queue. `{"op": "add", "command": "npm test", "dir": "D:\\app"}` |
| `POST /v1/timer` | `{"seconds": 600, "title": "Tea"}` |
| `GET /v1/scenes` | Lists the scenes and says which one is open |
| `POST /v1/scenes` | `{"op": "open", "name": "Work"}`. `op` is `save`, `open`, `close`, `rename` (with `to`) or `delete` |
| `POST /v1/open` | Opens the island. `{"focus": "job:export"}` picks what it shows |
| `POST /v1/search` | Opens the search. `{"text": "invoice"}` types something into it |

Fields of an activity. Only `id` matters; send the rest when they change.

| Field | Meaning |
| --- | --- |
| `id` | Your name for it, up to 100 characters |
| `title`, `detail` | The two lines of text |
| `progress` | 0 to 1. Leave it out when you don't know |
| `eta` | Seconds left. Worked out from `progress` when you leave it out |
| `icon` | `blender`, `video`, `build`, `download`, `copy`, `archive`, `ai`, `game`, `record`, `cloud` |
| `preview` | Path of an image on this PC, shown large in the open card |
| `open` | Path of the file or folder to open when it's done |
| `pid` | Process to watch. If it disappears, the activity is marked as failed |
| `then` | What to do when it is done: `open`, `sleep`, `shutdown` or `scene:Name` |
| `key` | Something that is the same each time this work runs, such as its folder and command. The island then learns how long it usually takes. Only a fingerprint of it is kept |
| `note` | One line shown when it is done, instead of how long it took |
| `link` | An `https` address to open from the card |
| `asks` | What it is waiting for somebody to answer, such as `Overwrite? y/n`. Empty once answered |
| `stop` | `true` if it may be stopped. Finishbell then sends Ctrl+C to `pid`, or lets the `finishbell` command do it |
| `again` | `{"command": "npm test", "dir": "D:\\app", "shell": "cmd"}`, for the button that runs it again |
| `elapsed` | Seconds it has already been running, if you noticed it late |
| `state` | `running`, `done` or `failed` |
| `log` | Last lines of output, shown when something fails |
