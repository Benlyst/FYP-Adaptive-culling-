# Architecture

This document maps the implementation to the design in Thesis Chapter 3.

## Control loop (Figure 3.1)

```
            every N frames (temporal coherence, 3.5.4)
┌──────────────┐   SceneMetrics   ┌────────────────┐  raw decision  ┌──────────────────────────┐
│ SceneMonitor │ ───────────────▶ │ DecisionEngine │ ─────────────▶ │ HysteresisCullingSelector│
└──────────────┘                  │  (Table 3.6)   │                │ (switch after K checks)  │
       ▲                          └────────────────┘                └────────────┬─────────────┘
       │                                                                         │ filtered set
       │                                                                         ▼
       │    frame / CPU / GPU / draw calls     ┌────────────────┐     ┌─────────────────────────┐
       └────────────────────────────────────── │ BenchmarkLogger │ ◀── │ CullingMethodController │ ─▶ Unity
                                               └────────────────┘     └─────────────────────────┘
```

`AdaptiveCullingController` runs this loop. In a fixed configuration (C1–C5, C7–C9) the loop is skipped and the controller applies a single, constant method set.

## Scene inputs (3.5.2) — `SceneMonitor`

| # | Input | How it is measured |
|---|---|---|
| 1 | Objects in view after frustum culling | AABB test of the cached renderer bounds against the camera frustum (`GeometryUtility.TestPlanesAABB`). This is independent of Unity's own culling, so the active occlusion method cannot bias it. |
| 2 | Moving objects | Objects carrying a `DynamicObject` component that are in the frustum and moving faster than a speed threshold. |
| 3 | Camera indoors | The camera position lies inside a `PortalCell`. |
| 4 | Occlusion level | Rays are cast to a deterministic stride sample of the in-frustum objects. The ratio is the fraction blocked by an occluder before reaching the object's bounding sphere. |
| 5 | CPU vs GPU frame time | Window average from `FrameTimingManager`, classified as CPU-bound, GPU-bound or balanced using a ratio threshold. |

## Decision rules (Table 3.6) — `DecisionEngine`

- **Frustum** is always on.
- **Portal** is on when the camera is indoors.
- **Occlusion** applies when occlusion is high. At most one method is chosen:
  - **GPU occlusion** if the CPU is the bottleneck, or if there are many moving objects and the cost check passes.
  - **No occlusion method** if there are many moving objects but the cost check fails. It fails when the GPU is already the bottleneck, unless many objects are in view and distance culling cannot remove them (`gpuOcclusionCostCheck`). In the 10 December benchmark, GPU occlusion cost about 7% on top of distance culling over the same stretch of the Dynamic path.
  - **Baked occlusion** otherwise, including when no clear bottleneck exists, because it has the lower runtime cost (3.4.2).
- **Distance** is on whenever there are many objects in view, on its own when occlusion is low or alongside the occlusion method when occlusion is high. It is cheap and removes distant small objects that occlusion would not hide.
- If a method is not available (for example, no baked data), the engine falls back to the other occlusion method. The decision records why it was made (`DecisionReason`).

The engine is a pure C# class, so every rule is covered by EditMode tests (`DecisionEngineTests`).

## Overhead control (3.5.4)

- **Temporal coherence:** the scene is evaluated every `checkIntervalFrames` frames (default 30).
- **Hysteresis:** a new choice must win `hysteresisChecks` consecutive evaluations (default 8) before it is applied.
  - Hysteresis is applied separately to three channels: occlusion (none/baked/GPU), distance and portal.
  - This means flicker in one input does not delay an unrelated switch, such as entering a building.
  - Distance culling is the exception: it switches on at the first check that asks for it and needs the full count only to switch off (`enableDistanceImmediately`). Waiting left crowded views unculled at 3–5 ms per frame in the Mixed scene.
- **Measured overhead:** every evaluation is timed (`decision_cost_ms` in the logs). The baselines are not monitored unless `monitorInFixedConfigurations` is enabled.

## Applying methods — `CullingMethodController`

| Method | Unity API |
|---|---|
| Baked occlusion | `Camera.useOcclusionCulling` (requires baked Umbra data) |
| GPU occlusion | `UniversalRenderPipelineAsset.gpuResidentDrawerEnableOcclusionCullingInCameras` |
| Distance | `DistanceCullingSystem`: a `CullingGroup` with one distance band (80 m) over the `SmallProps` renderers, hiding those beyond it. `Camera.layerCullDistances` is not used because it does not apply to objects drawn by the GPU Resident Drawer, which GPU occlusion requires. |
| Portal | `PortalCullingSystem.SetCullingActive` → `Renderer.forceRenderingOff` per cell |

Portal and distance culling both hide renderers through `RendererVisibility`, which keeps a hide reason per renderer so neither method can un-hide something the other is hiding.

Only public APIs are used (no engine modification, 1.5). The controller records the original camera and URP state and restores it on exit, so play mode never leaves the URP asset modified.

## Portal culling

`PortalCullingSystem` implements cell-and-portal visibility (Teller & Séquin, 1991) with screen-space rectangle narrowing (Luebke & Georges, 1995):

1. Starting from the camera's cell, each portal is projected to the viewport and intersected with the current clip rectangle.
2. Traversal continues into the neighbouring cell only while that intersection is non-empty.
3. The contents of unreached cells are hidden.

Shared structure (walls, roofs) is never assigned to a cell.

## Test scenes (3.6.1)

The scenes are generated procedurally from fixed seeds, so every regeneration produces identical content (3.6.2).

| Scene | Content | Expected adaptive choice |
|---|---|---|
| Dense | 28×28 city blocks (12–90 m towers) and about 6,300 street props, with a street-level path | Occlusion (baked or GPU, depending on the bottleneck) |
| Open | 1.6 km field, about 8,000 props and 12 mesas, with a low flyover | Distance |
| Dynamic | 8-lane highway with about 360 moving cars and trucks (moving occluders) | Distance when GPU-bound; GPU occlusion when CPU-bound |
| Indoor | 4×4 rooms with doorways and about 2,400 furniture items, entered from outside | Portal, plus occlusion inside |
| Mixed | Field → highway → city → building | Switches along the path |

## Benchmark pipeline (3.7)

The benchmark follows the procedure in 3.7.4:

1. `BenchmarkBootstrap` loads the scene named by `-scene`.
2. `BenchmarkRunner` applies the configuration, disables V-Sync and holds the camera at the start of the path during the warm-up.
3. The runner then plays the path over the recording duration.
4. `BenchmarkLogger` buffers the frame data in memory, so no file I/O happens during measurement.
5. At the end of the run the logger writes a CSV and a JSON summary containing the device, settings and statistics.

`run_benchmarks.sh` runs each scene with the configurations that apply to it. It rotates the configuration order on each repetition (a cyclic Latin square) and uses as many repetitions as there are configurations, so each one takes every position once. It pauses between runs to reduce thermal effects.

## Known limitations and items to verify on the target Mac

1. **GPU occlusion runtime toggle.** Changing `gpuResidentDrawerEnableOcclusionCullingInCameras` at runtime should take effect without a rebuild. Confirm this with the Rendering Debugger (*GPU Resident Drawer ▸ Occlusion*). Also check for a one-frame spike on switching; any spike is captured in the logs.
2. **Draw-call counters in release players.** `ProfilerRecorder` render counters may be unavailable in non-development players. When they are, the logger writes `-1`. If that happens, use a Development build for the draw-call metric and state this in the thesis.
3. **Tile-based GPU timing.** FrameTimingManager GPU times on Apple GPUs can be inflated. Treat CPU and GPU frame times as relative indicators. In the Open scene the reported GPU time (1.42 ms) was longer than the frame itself (0.75 ms), so part of the "GPU-bound" classification may come from this.
4. **Triangle counter and GPU occlusion.** The counter does not see draws whose size is decided on the GPU. Exclude C3, C8 and any scene where C6 used GPU occlusion from the corresponding triangle comparisons.
5. **Display pacing.** For part of some runs macOS limited the window to the 120 Hz refresh rate. `analyse_benchmarks.py` reports these runs.
6. **Baked occlusion data.** Baked data must be re-baked after any change to a scene. The *Bake Occlusion* menu marks each scene as having data. Without data, C2 falls back to frustum culling and logs a warning.
