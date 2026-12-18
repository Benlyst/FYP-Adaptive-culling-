# Benchmark Protocol

This is the operational version of Thesis Section 3.7.4. Follow it exactly for every data-collection session.

## 1. Before the session

- [ ] **Validate the project.** Run *Validate Project Setup* and resolve every check except the warnings you are deliberately keeping. Keep the following identical for all runs:
  - URP asset
  - Forward+
  - GPU Resident Drawer (Instanced Drawing)
  - GPU Occlusion enabled in the asset
  - BatchRendererGroup Variants = Keep All
  - Frame Timing Stats on
- [ ] **Fix the thresholds.** Calibrate them in `Assets/AdaptiveCulling/Settings/AdaptiveCullingSettings.asset` during prototyping, then freeze the asset. Report the values in the thesis (each run's JSON summary contains them).
- [ ] **Re-bake occlusion** if any scene was regenerated or edited.
- [ ] **Build** with *Build macOS Benchmark Player (Release)*. Record the scripting backend.

## 2. Machine state

- [ ] Plug the MacBook into power and set *Low Power Mode* to off.
- [ ] Close all other applications, and turn off notifications (Focus mode).
- [ ] Use the same display configuration for every session (built-in display only, or the same external monitor).
- [ ] Let the machine idle for about 2 minutes before starting.

## 3. Run

```bash
# Main benchmark: 309 runs, about 7.5 hours (the 10 December session took about 88 s per run)
Tools/run_benchmarks.sh

# Image check: every configuration against C1 at 10 fixed points per scene
Tools/run_benchmarks.sh -v    # automatically writes image_comparison.csv and diff images

# CPU-bound workload. Check cpu_bound_share_mean for C6 in summary.csv; raise the load if it stays at 0.
Tools/run_benchmarks.sh -s "Dense Dynamic" -x "-cpuLoad 4"

# Threshold sensitivity on the normal path (one value changed at a time)
Tools/run_benchmarks.sh -r 3 -g "C6" -s "Mixed" -x "-manyObjects 125"

# Held-out views: the same path in reverse, after the thresholds are frozen
Tools/run_benchmarks.sh -x "-reversePath"
```

Keep each experiment in its own results folder. During a run, leave the player window in front, the display awake and the pointer still: five runs on 10 December showed timing consistent with display pacing, although the cause remains unconfirmed.

| Parameter | Value | Reason |
|---|---|---|
| Repetitions | One per configuration in the scene (7 or 9) | Balanced run order, and averages out run-to-run variation (3.7.4) |
| Warm-up | 10 s | Exclude loading and first-frame spikes |
| Recording | 60 s | Camera covers the full path once |
| Cooldown | 15 s | Limit thermal build-up between runs |
| Resolution | 1920 × 1080, windowed, V-Sync off | Controlled variables (3.6.2) |
| Order | Configuration order rotated per repetition | Counterbalances order and thermal effects |

Each run launches the player fresh and writes two files to `Results/<session>/`:

- `<Scene>_<Cx>_runNN_<timestamp>.csv` — one row per frame.
- `<Scene>_<Cx>_runNN_<timestamp>.json` — device, settings and summary statistics.

`session.txt` records the machine and the parameters.

## 4. Analyse

Analysis runs automatically after the last trial. The driver checks Python packages before launching Unity and installs missing dependencies into .venv on first use. Choose a fresh output directory for each session. To regenerate a report without launching Unity, replace SESSION with the session folder name. This replaces generated files, so keep any manual Excel edits in a separate copy.

```bash
if [[ -x .venv/bin/python ]]; then source .venv/bin/activate; fi
python3 Tools/analysis/analyse_benchmarks.py Results/SESSION
```

The script writes to `Results/<session>/analysis/`:

- **`Benchmark Results - Adaptive Culling.xlsx`** — the original seven report tabs plus exclusions and embedded PNG charts. The workbook contains a snapshot of the analysis.
- **`runs.csv` and `runs_full.csv`** — included trials, with batch counts in the extended file.
- **`c6_method_share.csv`** — C6 frame shares pooled over all repetitions per scene.
- **`overall_comparison.csv`** — ranks and average changes over available scenes.
- **`summary.csv`** — mean ± SD over the runs for each scene × configuration:
  - mean, median, p95 and p99 frame time
  - 1% low FPS
  - CPU work and GPU time
  - triangles (omitted from summaries for any scene/configuration that used GPU occlusion, including C6) and draw calls
  - switches and decision cost
  - percentage change versus C1
- **`comparison_vs_best_fixed.csv`** — C6 against the best single method, the best fixed hybrid and the best fixed configuration overall, with Welch intervals scaled by the observed fixed mean and Holm adjustment across scenes within each baseline. These comparisons are exploratory because the same data select the fastest baseline. Use separate folders for different thresholds, loads and directions. Repeated without display-paced runs if there are any.
- **`not_applicable.csv`** — runs left out because their methods were not active.
- **Figures:** `frame_time_by_scene.png`, `p99_by_scene.png`, `triangles_by_scene.png`, and `timeline_<scene>.png` (the adaptive run with the active methods shaded).

## 5. Per-frame CSV columns

| Column | Meaning |
|---|---|
| `frame_ms` | Wall-clock frame time (`Time.unscaledDeltaTime`) |
| `cpu_frame_ms`, `cpu_main_ms`, `cpu_render_ms`, `gpu_ms` | FrameTimingManager. `cpu_frame_ms` includes waiting, so it is close to `frame_ms` |
| `cpu_work_ms`, `cpu_present_wait_ms` | CPU time spent working (the slower of the main and render threads, without the present wait), and the wait itself |
| `draw_calls`, `batches`, `setpass_calls`, `triangles` | ProfilerRecorder (−1 if unavailable) |
| `active_methods` | e.g. `F+GPU+P` |
| `evaluated`, `switched`, `decision_cost_ms` | Adaptive loop activity and cost |
| `objects_in_frustum`, `moving_in_frustum`, `occlusion_ratio`, `indoors`, `bottleneck` | Latest scene inputs |

## 6. Validity checks before reporting

- [ ] No JSON summary has `isEditor: true`.
- [ ] All runs in a comparison share the same `unityVersion`, resolution and `vSyncCount = 0`.
- [ ] Every scene × configuration has the same `n_runs` within its scene (7 or 9).
- [ ] `not_applicable.csv` contains only its header, and any display-paced runs are reported.
- [ ] `session.txt` names the tagged commit the player was built from.
- [ ] Spot-check one adaptive run per scene against the expected choice (ARCHITECTURE.md, test scenes).
