# Football: commands, the `analyze` output and debugging

Details for the football broadcast pipeline. The overview, results and quickstart are in the
[README](../README.md#football-broadcast-analysis).

## Commands

```
# full pipeline on any video (requires ONNX models in pretrained_models/):
dotnet run --project src/PitchWise.Cli -- track match.mp4 out.mp4 [models_dir] [max_frames] [start_seconds]
# pipeline + match statistics as JSON:
dotnet run --project src/PitchWise.Cli -- stats match.mp4 out.json [models_dir] [max_frames] [start_seconds]
# pipeline + GS-HOTA metric vs dataset ground truth:
dotnet run --project src/PitchWise.Cli -- eval <SoccerNetGS_path> valid SNGS-021 [models_dir] [max_frames]
# render ground truth to mp4 (ellipses + minimap):
dotnet run --project src/PitchWise.Cli -- render <SoccerNetGS_path> valid SNGS-021 out.mp4
# for other programs, see "The analyze command":
dotnet run --project src/PitchWise.Cli -- analyze match.mp4 out_dir [models_dir] [max_frames]
```

Module parameters are configured in `configs/soccernet.yaml` (the Hydra equivalent; use the `-c other.yaml`
flag to switch). Modules with `enabled: auto` turn on when their ONNX models are present in `models_dir`.

`track` assembles the pipeline from the modules whose models are available: `yolo11m.onnx` (required) →
`prtreid-soccernet-baseline.onnx` (teams / roles) → StrongSORT → `nbjw_kp/lines.onnx`
(homography + minimap) → `mmocr_det/rec.onnx` (numbers).

## The `analyze` command

This is the entry point for programs that run the pipeline as a separate process:

```bash
dotnet run --project src/PitchWise.Cli -c Release -- analyze match.mp4 out_dir pretrained_models 200
```

`models_dir` and `max_frames` are optional, and a `max_frames` of 0 means the whole video. It writes
three files into `out_dir`:

| File | Contents |
|---|---|
| `result.json` | Statistics and events. Written last, so its presence means the run finished. |
| `world_state.jsonl` | A header line, then what the pipeline saw in each frame |
| `render.mp4` | The video with the overlay, in MPEG-4 Part 2, which browsers generally don't play |

Progress goes to stdout as lines like `PROGRESS 0.42`, mixed with log lines, so read only the lines
that start with `PROGRESS`. A failure gives a non-zero exit code. A missing video or missing models
currently end as an unhandled exception (exit code 134), with a stack trace and no `result.json`.

Example `result.json`, shortened to one player:

```json
{
  "schema_version": 1,
  "fps": 25,
  "stats": {
    "frames_processed": 200,
    "duration_seconds": 7.96,
    "controlled_seconds": 2.52,
    "loose_seconds": 5.44,
    "team_a": { "possession_pct": 100, "passes": 0, "turnovers": 0, "pass_accuracy_pct": 0 },
    "team_b": { "possession_pct": 0, "passes": 0, "turnovers": 0, "pass_accuracy_pct": 0 },
    "players": [
      {
        "player_id": -15,
        "track_id": 13,
        "team": "B",
        "distance_meters": 33.5,
        "top_speed_kmh": 42.7,
        "avg_speed_kmh": 19.7,
        "sprints": 0,
        "time_on_pitch_seconds": 7.6
      }
    ]
  },
  "events": []
}
```

Each item in `events` has `type`, `timestamp_seconds`, `confidence`, `label`, `player_id` and `team`.
Passes and possession changes are counted in `stats`, not listed as events, so a short clip often has
none. A breaking change to this file raises `schema_version`.

In `world_state.jsonl`, each frame line has the frame number `f`, the time `t` in seconds from the
start of the video, and the `ball` and players `p`, in metres from the centre of the pitch. Both have
a confidence `c`. Players also have an `id`, a role `r` (0 player, 1 goalkeeper, 2 referee) and a team
`tm` (0 unknown, 1 A, 2 B). A negative `id` is a short-lived tracker identity, which doesn't survive a
re-track.

## Debugging

### Debug the CLI on a few frames

The whole pipeline takes seconds per frame on a CPU, so debug on a few. A synthetic test video
has no people in it, but it exercises the whole path from decoding to `result.json`:

```bash
mkdir -p data/debug
ffmpeg -f lavfi -i testsrc2=size=1920x1080:rate=25:d=2 -c:v libx264 -pix_fmt yuv420p data/debug/testsrc2.mp4
dotnet run --project src/PitchWise.Cli -- -c configs/cpu.yaml analyze data/debug/testsrc2.mp4 data/debug/out pretrained_models 5
```

To check detection or tracking, use a video with players in it. Everything in `data/` is ignored by git.

In VS Code, with the C# extension, start **CLI: analyze 5 frames (CPU)** from the Run and Debug view.
It builds the code and creates the test video first.

### GPU and the CUDA libraries

Install the libraries as described in [MODELS.md](MODELS.md#run-on-a-gpu). In a terminal,
set the library path and leave out `-c configs/cpu.yaml`:

```bash
export LD_LIBRARY_PATH="$(ls -d ~/cuda12-libs/lib/python3*/site-packages/nvidia/*/lib | paste -sd:)"
dotnet run --project src/PitchWise.Cli -- analyze data/debug/testsrc2.mp4 data/debug/out pretrained_models 5
```

The log shows `running on CUDA (device 0)` for each model, or `falling back to CPU` with the reason.

In VS Code, run the task **write CUDA env file** once. It saves the path to `.vscode/cuda.env`, which
is ignored by git and read by **CLI: analyze 5 frames (GPU)** and **Desktop app (GPU)**.
