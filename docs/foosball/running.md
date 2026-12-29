# Foosball: running an analysis

How to go from a recording to an analysis you can watch in the desktop app. The overview is in the
[README](../../README.md#foosball).

## What you need

- The .NET 10 SDK.
- The detector model, fetched with the other models: `tools/models/download.sh` puts
  `foosball-yolo11n-v4-736.onnx` into `pretrained_models/`.
- A recording of the table taken from directly above, with the whole playfield in frame and a camera
  that doesn't move. The detector was trained on 1920×1080 at 240 fps from a phone. A lower frame
  rate works, but a fast shot then blurs and jumps further between frames.
- A table description in `configs/foosball/table.json`. The one in the repo is the small test table
  (playfield 585 × 342 mm, 6 rods of 3 figures). For another table, measure it and change the file.

Detection is about 10 times faster on an NVIDIA GPU. For the CUDA libraries, see
[MODELS.md](../MODELS.md#run-on-a-gpu). Without them it falls back to the CPU and logs why.

## 1. Calibrate the table

Calibration maps pixels to millimetres on the playfield, from the four corners of the playfield. It is
saved next to the video as `game.calib.json` (the video name with `.calib.json`), where both the app
and the `analyze` command look for it.

The **Left** end of the table, x = 0 in every output, is the yellow team's goal. Which side of the
frame it is on depends on how the camera was set up.

### In the app

Open the recording with **Open foosball…**. If it has no calibration, the app shows a frame of it and
asks for the corners, where the mat meets the wall:

1. two corners at the yellow (L) goal, in either order
2. two corners at the red (R) goal, in either order

While you calibrate, a loupe takes the place of the job list on the left (the **Loupe** box switches it
off). It magnifies the frame under the pointer, and after a click the corner you placed. The arrow keys
move that corner by one pixel (with Shift, by five), and once all four are placed a click moves the
nearest one. When the
corners make a table, the app draws the playfield outline and the rod lines in green. Check that they
fall on the table, then click **Save and analyse**.

If another recording in the same folder has a calibration, a **Use …** button loads its corners. That
calibration is still right as long as the camera hasn't moved since, and the green lines show at once
whether it moved. **Calibrate** above the player or the live view clicks the corners again.

### From the command line

Get a frame, for example with `ffmpeg -i game.mp4 -frames:v 1 first.png`, then read the corner pixels
in any image viewer. The order is:

1. `(0,0)`: a corner at the yellow (L) goal
2. `(L,0)`: the corner at the red (R) goal on the same long side
3. `(L,W)`: diagonally opposite the first corner
4. `(0,W)`: the other corner at the yellow goal

Go round so that the turn from the first to the third corner is clockwise on screen, as the app does.
Otherwise the table comes out mirrored across its width.

```bash
dotnet run --project src/PitchWise.Cli -c Release -- \
    foosball calibrate game.mp4 game.calib.json x1,y1 x2,y2 x3,y3 x4,y4
```

It also writes `calib.jpg` next to the calibration file, which draws the table model onto the frame.
Check that the lines fall on the playfield before you go on.

## 2. Analyse

Either from the command line:

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball analyze game.mp4
```

or in the desktop app: start it with `tools/run-app.sh` (this puts the CUDA libraries on the path),
click **Open foosball…** and choose the recording. If the recording has no analysis yet, the app runs
one, after the calibration if there isn't one, and shows it as it goes, then opens the player.
**Stop** ends a run early. Before **Analyse**, `first … s` limits a run to the start of the recording,
for a quick check. The app doesn't write `render.mp4` unless **Write render.mp4** is ticked: its player
draws the overlay itself, and encoding the video takes half the time of a run (about 19 instead of 10
frames per second on a GTX 1660 Ti). If it does, the player opens straight away, and
**Recompute** runs the analysis again, for example after a config change.

The analysis goes to a folder next to the video, `game.foosball/`:

| File | Contents |
|---|---|
| `world_state.jsonl` | What was seen in each frame: the ball and the figures in table coordinates |
| `render.mp4` | The video with the overlay, for watching outside the app; not written with `--no-render` or by the app unless asked |
| `session.json` | Which video the analysis belongs to |
| `calibration.json`, `table.json`, `engine.json`, `tracker.json` | Copies of the configs used, so the folder still describes that run after the configs change |

## A live match

`PitchWise.Foosball.Host` runs all evening: it plays matches from the camera, one after another, and serves the
scoreboard for the TV and a page to choose the players. It needs an NVIDIA GPU to keep up, and ffmpeg to record the matches.

1. Calibrate the camera's picture. Do it again whenever the camera or the table has moved, even by a centimetre:

   ```bash
   mkdir -p data/foosball
   dotnet run --project src/PitchWise.Cli -c Release -- foosball camera --seconds 5 --snapshot data/foosball/camera.png
   dotnet run --project src/PitchWise.Cli -c Release -- \
       foosball calibrate data/foosball/camera.png data/foosball/camera.calib.json x1,y1 x2,y2 x3,y3 x4,y4
   ```

2. Start the program, with the CUDA libraries on the path:

   ```bash
   export LD_LIBRARY_PATH="$(ls -d ~/cuda12-libs/lib/python3*/site-packages/nvidia/*/lib | paste -sd:)"
   dotnet run --project src/PitchWise.Foosball.Host -c Release
   ```

3. Open the scoreboard on the TV, connected to this computer over HDMI as a second screen (extended, not mirrored).
   A profile of its own keeps it apart from the Firefox you use on the laptop (Alt+F4 closes it):

   ```bash
   mkdir -p ~/.cache/pitchwise/tv-firefox
   firefox --new-instance --profile ~/.cache/pitchwise/tv-firefox --kiosk --kiosk-monitor 1 http://localhost:5000
   ```

   The number is the monitor; try 0 if it opens on the laptop's screen.

4. Open `http://localhost:5000/players` in an ordinary window on the laptop and choose who plays yellow and who red.

5. Start a match with the button on either page. On the TV page Space and Enter do the same, once that window has been
   clicked: the keyboard goes to the window used last. The players' page has no such keys, so typing a nick never starts
   a match. The button also ends a match early, on a second press within 4 seconds.

The TV page shows the score, the last shot, the fastest shot of the match, the evening's fastest shots and who won the most
matches. Between matches the last score stays, until someone starts the next one or changes the players. Both pages need
no internet and may be closed, refreshed or opened late at any time: they get the whole current state when they connect,
and the match does not depend on them.

### Replays

After each goal the TV plays its clip once, in slow motion, with the score above the picture, and goes back to the
scoreboard. It begins 2 to 4 s after the goal, when the clip is saved, and takes about 6 s. A newer goal takes the place of
the one being shown. After the goal that ends a match the page says at once who won; the replay follows, and the next match
can be started from then on.

Space, Enter or a click puts the replay away; the keys still do what they always do. A page refreshed during a replay shows
the scoreboard, and so does one whose video does not play. If the replays run into the game, make them shorter or faster
with the `replay...` settings in `live.json`; `"replay": false` turns them off and keeps the clips. A longer
`clipSecondsBefore` makes them begin later. The page can get only the clips from the matches folder, no other file.

### Players

A match may be played without choosing anyone, or with only one player; a side without a nick is shown as its color and
saved without a name. The players stay for the next match, so for a rematch just start it, but the next guests have to
change them. After a restart of the program nobody is chosen. A change during a match corrects that match, all of it, so
a nick can be added after the start.

A nick has up to 16 characters: letters (Latin, Greek, Cyrillic), digits, spaces and `- _ .`; Ala and ala are one person.
The last 200 are remembered in `nicks.json` in the matches folder. To remove one, stop the program and delete its line.

Who played is saved in the match's folder in `players.json`, and with the statistics in `result.json`. To correct a match
later, edit its `players.json` and run `foosball stats` on the folder. The one with more goals wins, also when time or the
button ended the match; a draw is nobody's win.

### Saved matches

A match ends at `goalsToWin` goals, after `maxMinutes`, with the button, or on Ctrl+C, which also ends the program; the
match is saved in every case. These settings are in `configs/foosball/live.json`. Each match gets a folder in `data/matches/`
with the files of an analysis and `match.avi`, every frame of the camera at 120 fps, about 1 GB a minute. Times in
`world_state.jsonl` and `result.json` are positions in that recording. `"record": false` turns it off; then, or when
recording fails during the match, a match from the camera has no `session.json`.
Each goal also gets a video in the match's folder, `clips/goal-01.mp4` and so on, from 2 s before the ball crosses the line
to 1 s after it, or to the end of the match. They are 120 fps, for slow motion, about 6 MB each, and any browser plays them.
`clips/clips.json` lists them with the time and side of the goal; `foosball stats` leaves both alone. `"clips": false` turns
them off, and the replays with them; the length and quality are the `clip...` settings in `live.json`.

If the camera fails, the page says that the match broke off, the log says why, and the next match can be started once the
camera is back. The folder keeps `world_state.jsonl`; `foosball stats` makes the result from it.

The evening's ranking is read from the matches saved in `data/matches/` since `eveningStartHour`, so it survives a
restart. To take a match out of it, move its folder elsewhere.

`url` in `live.json` lets only this computer open the page. `http://0.0.0.0:5000` lets in the whole network, but the
buttons have no password, so anyone there could start and end matches and change the players.

`--video <recording>` plays an MJPEG recording in place of the camera, at its own speed, to try things out without
playing. Its calibration is `<recording>.calib.json`, or the one given with `--calib`. The first match starts by itself,
and the button plays the recording again. These matches go to `data/matches-video/`, so they stay out of the ranking of
the real ones; with `record` on, the 2-minute test recording takes about 2 GB each time.

## Options

These go after the command. `detect` takes only `--detector`, `--stride` and `--max-frames`.

| Option | Default | Meaning |
|---|---|---|
| `--calib <json>` | `<video>.calib.json` | Calibration file |
| `--table <json>` | `configs/foosball/table.json` | Table dimensions and rods |
| `--detector <json>` | `configs/foosball/detector.json` | Model path, input size, confidence thresholds, GPU on or off |
| `--engine <json>` | `configs/foosball/engine.json` | Ball filter and game rules |
| `--tracker <json>` | `configs/foosball/tracker.json` | Ball and rod tracking |
| `--stride <n>` | 1 | Process every n-th frame |
| `--max-frames <n>` | 0 (all) | Stop after n processed frames |
| `--no-render` | off | `analyze` only: skip `render.mp4`, about twice as fast |

For a quick check of a new recording, use `--max-frames 500`.

Two more commands help when something goes wrong:

```bash
# detections only: draws the boxes and prints the share of frames with a ball
dotnet run --project src/PitchWise.Cli -c Release -- foosball detect game.mp4 boxes.mp4
# tracking only: draws the ball path and the rods and prints the share of measured, predicted and lost frames
dotnet run --project src/PitchWise.Cli -c Release -- foosball track game.mp4 track.mp4 --calib game.calib.json
```
