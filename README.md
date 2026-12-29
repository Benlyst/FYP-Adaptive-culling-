# Adaptive Hybrid Culling System for Unity

Final Year Project 2 — Adrian Chua, Xiamen University Malaysia
Supervisor: Geetha Kanaparan

This is a prototype of an adaptive culling system for Unity 6.3 LTS (URP). It monitors scene conditions at runtime and switches between frustum, baked occlusion, GPU occlusion, distance and portal culling. It also includes a reproducible benchmark that compares the adaptive system (C6) against each method used on its own (C1–C5) and against fixed combinations of methods (C7–C9).

| | |
|---|---|
| Engine | Unity 6000.3 LTS, Universal Render Pipeline, Forward+, GPU Resident Drawer |
| Target | macOS (Apple Silicon, Metal) |
| Methodology | Thesis Chapter 3 (system design 3.5, test scenes 3.6, benchmarking 3.7) |

## Repository layout

```
Assets/AdaptiveCulling/
  Runtime/                      AdaptiveCulling.Runtime assembly
    Core/                       CullingMethod flags, configurations C1–C9, SceneMetrics
    Decision/                   DecisionEngine (Table 3.5), hysteresis, settings asset
    Monitoring/                 SceneMonitor (5 inputs, 3.5.2), FrameTimingSampler, DynamicObject
    Culling/                    CullingMethodController (applies methods via public Unity APIs)
    Culling/Portals/            PortalCell, Portal, PortalCullingSystem
    Controller/                 AdaptiveCullingController (orchestrator, Figure 3.2)
    Benchmark/                  BenchmarkRunner, BenchmarkLogger, statistics, CLI arguments
    CameraPath/                 Arc-length camera path (controlled variable, 3.6.2)
    SceneTools/                 LinearMover (deterministic traffic)
    UI/                         DemoOverlay (presentation view), DiagnosticsHud (details)
  Editor/                       AdaptiveCulling.Editor assembly
    ProjectSetupValidator.cs    Tools ▸ Adaptive Culling ▸ Validate Project Setup
    SceneGeneration/            Seeded generator for the five test scenes
    BenchmarkBuildTools.cs      Occlusion baking and macOS player builds
  Tests/EditMode/               NUnit tests for the decision rules, hysteresis and statistics
Tools/
  run_benchmarks.sh             Unattended runs: scenes × applicable configurations, balanced order
  analysis/analyse_benchmarks.py  Aggregates CSVs and produces Chapter 4 tables and figures
  analysis/compare_images.py    Compares screenshots of each configuration with C1
docs/
  ARCHITECTURE.md               Design and how it maps to the thesis
  BENCHMARK_PROTOCOL.md         Step-by-step experimental procedure
```

## Getting started

1. **Open the project** in Unity 6000.3 LTS.
2. **Validate the setup** with *Tools ▸ Adaptive Culling ▸ Validate Project Setup*, then click **Apply recommended settings** (this also sets BatchRendererGroup Variants = Keep All).
3. **Generate the scenes** with *Tools ▸ Adaptive Culling ▸ Generate Benchmark Scenes ▸ High Detail*. Primitive and Medium detail are also available; the triangle counts are written to `Assets/AdaptiveCulling/Scenes/SceneStats.txt`. This creates the Bootstrap, Dense, Open, Dynamic, Indoor and Mixed scenes and registers them in Build Settings.
4. **Bake occlusion** with *Tools ▸ Adaptive Culling ▸ Bake Occlusion For Benchmark Scenes*.
5. **Press Play** in any scene. The HUD shows the scene inputs and the active methods.
   The keys are listed under *Live demo*.
6. **Run the tests** in *Window ▸ General ▸ Test Runner ▸ EditMode*.

## Live demo

Build with *Tools ▸ Adaptive Culling ▸ Build macOS Demo App*, then open `Builds/Demo/Adaptive Culling Demo.app` and choose a scene. The same view also appears when pressing Play in a test scene.

| Key | Action |
|---|---|
| 1–9 | Switch configuration (C5 and C9 only in Indoor and Mixed) |
| Space | Pause or resume the camera |
| ← → | Move along the path in 5% steps |
| V | Compare every configuration at the current view |
| M | Show or hide the culling map |
| R | Restart the path |
| F | Full screen |
| H | Hide the overlay |
| F1 | Detailed HUD (B and C start benchmark runs while it is open) |
| Esc | Back to the scene menu |

The overlay never runs during command-line benchmarks. Its live numbers are for illustration only.

## Running the benchmark

```bash
# In Unity: Tools ▸ Adaptive Culling ▸ Build macOS Benchmark Player (Release)
caffeinate -di Tools/run_benchmarks.sh -r 5   # 195 runs, then automatic export
```

The first run needs internet access if Python packages are missing. The driver installs them into the project’s .venv before running Unity. Each session keeps its raw CSVs, JSON summaries and logs in a fresh Results folder. Open `analysis/Benchmark Results - Adaptive Culling.xlsx` there for the report, including charts. The separate `-v` experiment automatically compares screenshots.

See [docs/BENCHMARK_PROTOCOL.md](docs/BENCHMARK_PROTOCOL.md) for the full procedure.

## Configurations

| Code | Configuration | Methods |
|---|---|---|
| C1 | Frustum only (baseline) | F |
| C2 | Baked occlusion | F + BAKED |
| C3 | GPU occlusion | F + GPU |
| C4 | Distance culling | F + DIST |
| C5 | Portal culling | F + P |
| C6 | **Adaptive hybrid** | chosen at runtime |
| C7 | Fixed hybrid: baked + distance | F + BAKED + DIST |
| C8 | Fixed hybrid: GPU + distance | F + GPU + DIST |
| C9 | Fixed hybrid: baked + distance + portal | F + BAKED + DIST + P |

C5 and C9 apply only to scenes with portal cells (Indoor, Mixed).
