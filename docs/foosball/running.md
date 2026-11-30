# Foosball: running an analysis

How to go from a recording to an analysis you can watch in the desktop app. The overview is in the
[README](../../README.md#foosball).

## What you need

- The .NET 10 SDK.
- The detector model, fetched with the other models: `tools/models/download.sh` puts
  `foosball-yolo11n-v4.onnx` into `pretrained_models/`.
- A recording of the table taken from directly above, with the whole playfield in frame and a camera
  that doesn't move. The detector was trained on 1920×1080 at 240 fps from a phone. A lower frame
  rate works, but a fast shot then blurs and jumps further between frames.
- A table description in `configs/foosball/table.json`. The one in the repo is the small test table
  (playfield 585 × 342 mm, 6 rods of 3 figures). For another table, measure it and change the file.

Detection is about 10 times faster on an NVIDIA GPU. For the CUDA libraries, see
[MODELS.md](../MODELS.md#run-on-a-gpu). Without them it falls back to the CPU and logs why.

## 1. Calibrate the table

Calibration maps pixels to millimetres on the playfield, from the four corners of the playfield in the
first frame of the video. Get the frame, for example with `ffmpeg -i game.mp4 -frames:v 1 first.png`,
then read the corner pixels in any image viewer. The order is:

1. `(0,0)`: the corner at the start of the table's length
2. `(L,0)`: along the length from the first corner
3. `(L,W)`: diagonally opposite the first corner
4. `(0,W)`: across the width from the first corner

```bash
dotnet run --project src/PitchWise.Cli -c Release -- \
    foosball calibrate game.mp4 game.calib.json x1,y1 x2,y2 x3,y3 x4,y4
```

It also writes `calib.jpg` next to the calibration file, which draws the table model onto the frame.
Check that the lines fall on the playfield before you go on. Keep the name `game.calib.json` (the video name with
`.calib.json`), because both the `analyze` command and the app look for it there.

A calibration holds for as long as the camera stays put, so one is enough for every recording taken
from that position. Copy it under each video's name.

## 2. Analyse

Either from the command line:

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball analyze game.mp4
```

or in the desktop app: start it with `tools/run-app.sh` (this puts the CUDA libraries on the path),
click **Open foosball…** and choose the recording. If the recording has no analysis yet, the app runs
one and shows it as it goes, then opens the player. If it does, the player opens straight away, and
**Recompute** runs the analysis again, for example after a config change.

The analysis goes to a folder next to the video, `game.foosball/`:

| File | Contents |
|---|---|
| `world_state.jsonl` | What was seen in each frame: the ball and the figures in table coordinates |
| `render.mp4` | The video with the overlay |
| `session.json` | Which video the analysis belongs to |
| `calibration.json`, `table.json`, `engine.json`, `tracker.json` | Copies of the configs used, so the folder still describes that run after the configs change |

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

For a quick check of a new recording, use `--max-frames 500`.

Two more commands help when something goes wrong:

```bash
# detections only: draws the boxes and prints the share of frames with a ball
dotnet run --project src/PitchWise.Cli -c Release -- foosball detect game.mp4 boxes.mp4
# tracking only: draws the ball path and the rods and prints the share of measured, predicted and lost frames
dotnet run --project src/PitchWise.Cli -c Release -- foosball track game.mp4 track.mp4 --calib game.calib.json
```
