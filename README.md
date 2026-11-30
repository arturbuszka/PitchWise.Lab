# PitchWise — Vision & Game State

[![CI](https://github.com/arturbuszka/PitchWise.Lab/actions/workflows/ci.yml/badge.svg)](https://github.com/arturbuszka/PitchWise.Lab/actions/workflows/ci.yml)

Game analysis from video in .NET, with no Python at runtime. It covers two kinds of game:

- **Foosball**, the current focus: a camera over the table tracks the ball, the rods and the figures.
- **Football broadcasts**: a port of the SoccerNet Game State Reconstruction baseline.

![A foosball recording in the desktop app: ball trail, tracked figures and the mini table](docs/images/foosball-player.jpg)

## Foosball

The aim is a statistics system for 1v1 foosball in a bar. A camera over the table records the game,
and guests see the score and live stats on a TV. The plan, the hardware and the build steps are in
[docs/foosball/ARCHITECTURE.md](docs/foosball/ARCHITECTURE.md) (in Polish).

Working now, offline on a recording from above (tested on a small table, filmed with a phone at 240 fps):

- a YOLO11n detector for the ball and the figures, trained on our own frames
  ([dataset on Roboflow](https://universe.roboflow.com/arturs-workspace-7c7md/smartfoosball), [eval](docs/foosball/eval.md))
- table calibration from the four playfield corners
- ball tracking, with the path predicted through short occlusions
- rod tracking, with each figure placed on its rod
- a player in the desktop app with toggleable layers: ball, trail, figures, table outline and a mini table

Quickstart, with the .NET 10 SDK:

```bash
tools/models/download.sh          # all models, the foosball detector included, into pretrained_models/

# the app asks for the playfield corners once per camera position, then analyses
tools/run-app.sh                  # Open foosball…, pick game.mp4: click the 4 corners, then watch the analysis run
# or from the command line:
dotnet run --project src/PitchWise.Cli -c Release -- foosball calibrate game.mp4 game.calib.json x1,y1 x2,y2 x3,y3 x4,y4
dotnet run --project src/PitchWise.Cli -c Release -- foosball analyze game.mp4  # into game.foosball/
```

The corner order, the options and the output files are in [docs/foosball/running.md](docs/foosball/running.md).

## Football broadcast analysis

From a raw football broadcast (1080p, main camera), the pipeline reconstructs the *game state*:
every person's position in pitch coordinates, plus their role (player, goalkeeper or referee), team
and jersey number.

It is a .NET port of the SoccerNet
[Game State Reconstruction](https://www.soccer-net.org/tasks/game-state-reconstruction) baseline
([sn-gamestate](https://github.com/SoccerNet/sn-gamestate) +
[TrackLab](https://github.com/TrackingLaboratory/tracklab)), which is written in Python. Here the
neural networks run through ONNX Runtime, and the tracker is my own
[StrongSort.Net](https://github.com/arturbuszka/StrongSort.NET) package.

[PitchWise.Platform](https://github.com/arturbuszka/PitchWise.Platform) is the related backend, which
handles live ingest, uploads, highlight reels and HLS delivery. It has no vision code of its own and
isn't connected to this pipeline yet. The planned link is the `analyze` command, run as a separate
process.

### Results

GS-HOTA on 10 SoccerNet-GSR `valid` sequences that were held out from tuning, scored with a .NET port
of the official metric:

| Variant | GS-HOTA |
|---|---:|
| Position, role, team and number | 31.5% |
| Without jersey numbers | 47.2% |
| Position and identity only | 57.7% |

Jersey numbers cost the most: the OCR weights are a substitute for the original baseline's, because
its export toolchain needs a much older Python and PyTorch. Measurements, diagnoses and experiments
are in [docs/eval-baseline.md](docs/eval-baseline.md) (in Polish).

### Quickstart

Needs the .NET 10 SDK.

```bash
dotnet build PitchWise.slnx
dotnet test PitchWise.slnx        # tests that need the dataset and models report as skipped

tools/models/download.sh          # about 750 MB, into pretrained_models/

# Run the pipeline on the first 100 frames of any video, on the CPU.
dotnet run --project src/PitchWise.Cli -c Release -- -c configs/cpu.yaml track match.mp4 out.mp4 pretrained_models 100
```

CPU runs take seconds per frame. See [docs/MODELS.md](docs/MODELS.md) for GPU setup, the dataset,
and where each model comes from.

All commands, the output of `analyze` (for programs that run the pipeline as a separate process) and
debugging on the GPU are in [docs/football.md](docs/football.md).

## Desktop app

An internal tool for watching, debugging and tuning the analysis.

```
dotnet run --project src/PitchWise.App      # or tools/run-app.sh, for the GPU
```

**Foosball:** **Open foosball…** takes a recording. It opens the player from the screenshot above, or
runs the analysis first if there isn't one yet, after asking for the playfield corners if the
recording has no calibration. See [docs/foosball/running.md](docs/foosball/running.md).

**Football:** queue a video, watch it run, then browse the result. Pick a source, queue it, and open
the job once it finishes:

- **Frame sequence** — a folder of numbered images, used in place (no copy). This is what the
  SoccerNet data is: `data/SoccerNetGS/valid/SNGS-021/img1`.
- **Video file** — frames are extracted into the job's own folder.
- **SoccerNet video** — a video folder with `Labels-GameState.json`; also loads ground truth, which
  enables the comparison radar.

Four panels over one analysis: the video with the overlay and radar (each layer toggleable), an event
timeline whose markers seek to the frame, match statistics, and a debug/tuning tab with the raw
detections, a tracklet inspector, the job log, and sliders over every `EngineConfig` threshold that
re-derive the timeline and stats in milliseconds.

Jobs live in `PitchWise/workspaces` under the local application data folder (`%LOCALAPPDATA%` on Windows, `~/.local/share` on Linux), one self-describing folder each (`manifest.json`
plus artifacts), so discovery is a directory scan and a job survives being copied elsewhere.

Two things worth knowing:

- **Playback reads the frames on disk, not the video.** Seeking an H.264 file lands on the nearest
  keyframe, and since the overlay is keyed by `image_id`, an approximate seek would draw the wrong
  players. Deleting a job's frames reclaims the disk and falls back to the video, which the player
  labels as approximate.
- **Analysis runs one job at a time**, because `PipelineConfig.BuildPipeline` sets the static ONNX
  provider. The GPU is the bottleneck anyway.

## Structure

Foosball:

- `src/PitchWise.Foosball` — table model, configs and the analysis folder format
- `src/PitchWise.Foosball.Vision` — frame sources, YOLO detector, table calibration, ball and rod tracking
- `tools/training` — dataset and YOLO training (Python, offline only)

Football:

- `src/PitchWise.Tracking` — tracking-framework core (port of `tracklab`)
- `src/PitchWise.GameState` — football modules (port of `sn_gamestate`) + `PipelineConfig`

Shared:

- `src/PitchWise.Engine` — dependency-free rule and world-state engine; foosball feeds it the rods as players
- `src/PitchWise.Cli` — command-line entry point, `foosball …` commands included
- `src/PitchWise.App.Core` — desktop view-models, workspace and playback (no UI framework)
- `src/PitchWise.App` — Avalonia desktop app

`PitchWise.Cli` and `PitchWise.App` are peers: both are composition roots over the same libraries,
and neither references the other. How each football part maps to the original Python code is in
[docs/PORT_STATUS.md](docs/PORT_STATUS.md).

## Tests

```bash
dotnet test PitchWise.slnx
```

Tests that need the SoccerNet frames and ONNX models report as skipped when those are missing.

## License

**GPL-3.0** — see [LICENSE](LICENSE) and [NOTICE](NOTICE). Model weights have their own licenses,
listed in [docs/MODELS.md](docs/MODELS.md).
