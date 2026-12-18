#!/usr/bin/env python3
"""
Analyse benchmark output produced by the Unity BenchmarkLogger (Thesis Section 3.7).

For every run the per-frame CSV is reduced to run-level metrics (mean / median / p95 / p99
frame time, 1% low FPS, CPU work and GPU time, triangles, draw calls, switches, decision cost).
Runs are then aggregated per scene × configuration across repetitions (mean ± SD, n = runs),
and each configuration is compared with the C1 frustum-only baseline.

Two kinds of run are handled separately:
  * Not applicable: a fixed configuration whose methods did not stay as requested (portal culling in a
    scene without portal cells). These measure a different configuration, so they are listed in
    not_applicable.csv and left out of everything else.
  * Display-paced: the timing pattern suggests possible display pacing
    (two fast frames, then one long wait, every 8.3 ms at 120 Hz). They are kept in the main
    results, and the comparison is repeated without them.

Outputs (written to <results_dir>/analysis/):
    runs.csv, runs_full.csv       applicable runs and extended counters, respectively
    c6_method_share.csv           pooled C6 frame shares per scene
    overall_comparison.csv        available-scene rankings and changes from C1
    Benchmark Results - Adaptive Culling.xlsx   session workbook with charts
    not_applicable.csv            runs left out, with the reason
    summary.csv                   one row per scene × configuration
    comparison_vs_best_fixed.csv  adaptive (C6) vs the best fixed single method, the best fixed
                                  hybrid and the best fixed configuration overall, with 95%
                                  confidence intervals (Welch) and Holm-adjusted p-values;
                                  repeated without display-paced runs
    frame_time_by_scene.png       grouped bar chart, mean frame time ± SD
    p99_by_scene.png              grouped bar chart, p99 frame time ± SD
    triangles_by_scene.png        grouped bar chart, mean triangles drawn (excluding GPU occlusion,
                                  including affected C6 results)
    timeline_<scene>.png          C6 frame time over the path with the active methods shaded

Usage:
    python3 analyse_benchmarks.py <results_dir> [--refresh-hz 120]
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import numpy as np
import pandas as pd

try:
    import matplotlib

    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
except ImportError:  # pragma: no cover
    plt = None

try:
    from scipy import stats
except ImportError:  # pragma: no cover
    stats = None

CONFIG_LABELS = {
    "C1": "C1 Frustum only",
    "C2": "C2 Baked occlusion",
    "C3": "C3 GPU occlusion",
    "C4": "C4 Distance",
    "C5": "C5 Portal",
    "C6": "C6 Adaptive",
    "C7": "C7 Baked + distance",
    "C8": "C8 GPU + distance",
    "C9": "C9 Baked + distance + portal",
}
CONFIG_ORDER = list(CONFIG_LABELS)
SINGLE_METHODS = ["C1", "C2", "C3", "C4", "C5"]
FIXED_HYBRIDS = ["C7", "C8", "C9"]
# Unity's triangle counter does not see draws whose size is decided on the GPU, so these report far too
# few triangles and are left out of the triangle chart. C6 is affected only while it uses GPU occlusion.
GPU_OCCLUSION = ["C3", "C8"]
# Methods that must be active for a fixed configuration to measure what its name says.
EXPECTED_METHODS = {
    "C1": "F",
    "C2": "F+BAKED",
    "C3": "F+GPU",
    "C4": "F+DIST",
    "C5": "F+P",
    "C7": "F+BAKED+DIST",
    "C8": "F+GPU+DIST",
    "C9": "F+BAKED+DIST+P",
}
SCENE_ORDER = ["Dense", "Open", "Dynamic", "Indoor", "Mixed"]
# A run is reported as display-paced when the pattern covers more than this many seconds.
PACED_LIMIT_S = 1.0


def display_paced_seconds(time_s: np.ndarray, frame_ms: np.ndarray, refresh_hz: float) -> float:
    """
    Seconds during which frames were released at the display's refresh rate.

    The pattern is a long frame, then at least one short one, with the long frames exactly one
    refresh period apart. Slow rendering does not look like this: its frames are all long.
    """
    slow = np.flatnonzero(frame_ms > 3.0 * np.median(frame_ms))
    if len(slow) < 2:
        return 0.0
    period_ms = 1000.0 / refresh_hz
    gaps_ms = np.diff(time_s[slow]) * 1000.0
    paced = (np.diff(slow) >= 2) & (np.abs(gaps_ms - period_ms) < 0.1 * period_ms)
    return float(gaps_ms[paced].sum() / 1000.0)


def run_metrics(csv_path: Path, refresh_hz: float) -> dict:
    """Reduce one per-frame CSV to run-level metrics."""
    frames = pd.read_csv(csv_path)
    ft = frames["frame_ms"].to_numpy(dtype=float)
    ft_sorted = np.sort(ft)
    worst = ft_sorted[-max(1, int(np.ceil(len(ft_sorted) * 0.01))):]

    def mean_of_valid(column: str, valid) -> float:
        values = frames[column]
        values = values[valid(values)]
        return float(values.mean()) if len(values) else np.nan

    # cpu_frame_ms covers the whole frame including waits, so it only repeats the frame time.
    # Logs made before cpu_work_ms existed fall back to the slower of the two CPU threads.
    if "cpu_work_ms" in frames:
        cpu_work = frames["cpu_work_ms"].mean()
    else:
        cpu_work = frames[["cpu_main_ms", "cpu_render_ms"]].max(axis=1).mean()

    decisions = frames.loc[frames["evaluated"] == 1, "decision_cost_ms"]
    methods = frames["active_methods"].astype(str)

    return {
        "frames": len(ft),
        "mean_ms": ft.mean(),
        "median_ms": np.percentile(ft, 50),
        "p95_ms": np.percentile(ft, 95),
        "p99_ms": np.percentile(ft, 99),
        "max_ms": ft.max(),
        "sd_ms": ft.std(ddof=1) if len(ft) > 1 else 0.0,
        "mean_fps": 1000.0 / ft.mean(),
        "low1_fps": 1000.0 / worst.mean(),
        "cpu_work_ms": cpu_work,
        "gpu_ms": mean_of_valid("gpu_ms", lambda v: v > 0),
        "triangles": mean_of_valid("triangles", lambda v: v >= 0),
        "batches": mean_of_valid("batches", lambda v: v >= 0) if "batches" in frames else np.nan,
        "draw_calls": mean_of_valid("draw_calls", lambda v: v >= 0),
        "switches": int(frames["switched"].sum()),
        "decision_cost_ms": decisions.mean() if len(decisions) else np.nan,
        "main_methods": methods.mode().iloc[0],
        "methods_vary": methods.nunique() > 1,
        "uses_gpu_occlusion": bool(methods.str.contains("+GPU", regex=False).any()),
        "cpu_bound_share": float((frames["bottleneck"] == "Cpu").mean()) if len(decisions) else np.nan,
        "paced_s": display_paced_seconds(frames["time_s"].to_numpy(dtype=float), ft, refresh_hz),
    }


def load_runs(results_dir: Path, refresh_hz: float) -> pd.DataFrame:
    rows = []
    settings = set()
    for csv_path in sorted(results_dir.glob("*.csv")):
        summary_path = csv_path.with_suffix(".json")
        if not summary_path.exists():
            continue  # not a run file (e.g. a previous analysis output)
        meta = json.loads(summary_path.read_text())
        settings.add(tuple(meta.get(k) for k in (
            "manyObjectsInView", "manyMovingObjects", "highOcclusionRatio", "hysteresisChecks",
            "gpuOcclusionCostCheck", "enableDistanceImmediately")))
        if len(settings) > 1:
            sys.exit("Mixed decision settings. Analyse each sensitivity test in a separate folder.")
        row = {
            "scene": meta["scene"],
            "config": meta["configurationCode"],
            "run": meta["runIndex"],
            "file": csv_path.name,
            "is_editor": meta.get("isEditor", False),
            "development_build": meta.get("isDevelopmentBuild", False),
            "reverse_path": meta.get("reversePath", False),
            "cpu_load_ms": meta.get("cpuLoadMs", 0.0),
        }
        row.update(run_metrics(csv_path, refresh_hz))
        rows.append(row)

    if not rows:
        sys.exit(f"No run files (*.csv + *.json) found in {results_dir}")

    runs = pd.DataFrame(rows)
    if runs["is_editor"].any():
        print("WARNING: some runs were recorded in the Editor; the methodology requires standalone builds.")
    if len(runs[["reverse_path", "cpu_load_ms"]].drop_duplicates()) > 1:
        sys.exit("This folder mixes path directions or CPU loads; analyse them in separate folders.")
    return runs


def split_not_applicable(runs: pd.DataFrame) -> tuple[pd.DataFrame, pd.DataFrame]:
    """Separates fixed runs whose methods were not the ones the configuration stands for."""
    expected = runs["config"].map(EXPECTED_METHODS)
    invalid = expected.notna() & ((runs["main_methods"] != expected) | runs["methods_vary"])
    excluded = runs.loc[invalid, ["scene", "config", "run", "file"]].copy()
    excluded["reason"] = "ran as " + runs.loc[invalid, "main_methods"] + " instead of " + expected[invalid]
    excluded.loc[runs.loc[invalid, "methods_vary"], "reason"] = "fixed methods changed during run"
    return runs[~invalid].reset_index(drop=True), excluded


def summarise(runs: pd.DataFrame) -> pd.DataFrame:
    metrics = ["mean_ms", "median_ms", "p95_ms", "p99_ms", "low1_fps", "cpu_work_ms", "gpu_ms",
               "triangles", "draw_calls", "switches", "decision_cost_ms", "cpu_bound_share", "paced_s"]
    runs = runs.copy()
    # Never average a partial set of comparable runs into a scene bar.
    affected = runs.groupby(["scene", "config"])["uses_gpu_occlusion"].transform("any")
    runs.loc[affected, "triangles"] = np.nan
    grouped = runs.groupby(["scene", "config"])
    summary = grouped[metrics].agg(["mean", "std"])
    summary.columns = [f"{m}_{s}" for m, s in summary.columns]
    summary["n_runs"] = grouped.size()
    summary = summary.reset_index()

    baseline = summary["scene"].map(summary[summary["config"] == "C1"].set_index("scene")["mean_ms_mean"])
    summary["mean_ms_change_vs_C1_pct"] = (summary["mean_ms_mean"] - baseline) / baseline * 100.0
    return sort_frame(summary)


def welch(adaptive: pd.Series, fixed: pd.Series) -> dict:
    """Difference in means with its 95% Welch confidence interval and p-value."""
    difference = adaptive.mean() - fixed.mean()
    result = {"difference_ms": difference, "difference_pct": difference / fixed.mean() * 100.0}
    if stats is None or len(adaptive) < 2 or len(fixed) < 2:
        return result

    va, vf = adaptive.var(ddof=1) / len(adaptive), fixed.var(ddof=1) / len(fixed)
    if va + vf == 0:
        return result
    se = np.sqrt(va + vf)
    df = (va + vf) ** 2 / (va ** 2 / (len(adaptive) - 1) + vf ** 2 / (len(fixed) - 1))
    half = stats.t.ppf(0.975, df) * se
    result.update({
        "ci_low_pct": (difference - half) / fixed.mean() * 100.0,
        "ci_high_pct": (difference + half) / fixed.mean() * 100.0,
        "p_value": 2.0 * stats.t.sf(abs(difference / se), df),
    })
    return result


def holm(p_values: pd.Series) -> pd.Series:
    """Holm-Bonferroni adjustment, because one test is made per scene."""
    ordered = p_values.dropna().sort_values()
    adjusted, highest = {}, 0.0
    for i, (index, p) in enumerate(ordered.items()):
        highest = max(highest, min(1.0, p * (len(ordered) - i)))
        adjusted[index] = highest
    return pd.Series(adjusted, dtype=float).reindex(p_values.index)


def compare_adaptive(runs: pd.DataFrame, label: str) -> pd.DataFrame:
    """C6 against the fastest fixed configuration (lowest mean frame time) of each kind, per scene."""
    rows = []
    for baseline, configs in (("best single method", SINGLE_METHODS),
                              ("best fixed hybrid", FIXED_HYBRIDS),
                              ("best fixed overall", SINGLE_METHODS + FIXED_HYBRIDS)):
        for scene, scene_runs in runs.groupby("scene"):
            fixed = scene_runs[scene_runs["config"].isin(configs)]
            adaptive = scene_runs[scene_runs["config"] == "C6"]
            if fixed.empty or adaptive.empty:
                continue
            best = fixed.groupby("config")["mean_ms"].mean().idxmin()
            best_runs = fixed[fixed["config"] == best]
            row = {
                "runs_used": label,
                "baseline": baseline,
                "scene": scene,
                "best_fixed": best,
                "n_adaptive": len(adaptive),
                "n_fixed": len(best_runs),
                "best_fixed_mean_ms": best_runs["mean_ms"].mean(),
                "adaptive_mean_ms": adaptive["mean_ms"].mean(),
            }
            row.update(welch(adaptive["mean_ms"], best_runs["mean_ms"]))
            row["p99_difference_pct"] = (adaptive["p99_ms"].mean() / best_runs["p99_ms"].mean() - 1.0) * 100.0
            rows.append(row)

    table = pd.DataFrame(rows)
    if "p_value" in table:
        table["p_holm"] = table.groupby("baseline")["p_value"].transform(holm)
    return table


def sort_frame(frame: pd.DataFrame) -> pd.DataFrame:
    scene_rank = {s: i for i, s in enumerate(SCENE_ORDER)}
    config_rank = {c: i for i, c in enumerate(CONFIG_ORDER)}
    return (frame.assign(_s=frame["scene"].map(scene_rank).fillna(99), _c=frame["config"].map(config_rank).fillna(99))
                 .sort_values(["_s", "_c"], kind="stable").drop(columns=["_s", "_c"]).reset_index(drop=True))


def grouped_bar(summary: pd.DataFrame, metric: str, ylabel: str, out_path: Path, scale: float = 1.0) -> None:
    scenes = [s for s in SCENE_ORDER if s in set(summary["scene"])] + \
             sorted(set(summary["scene"]) - set(SCENE_ORDER))
    configs = [c for c in CONFIG_ORDER if c in set(summary["config"])]
    width = 0.8 / max(1, len(configs))
    x = np.arange(len(scenes))

    fig, ax = plt.subplots(figsize=(11, 5))
    for i, config in enumerate(configs):
        data = summary[summary["config"] == config].set_index("scene").reindex(scenes)
        ax.bar(x + (i - (len(configs) - 1) / 2) * width, data[f"{metric}_mean"] * scale, width,
               yerr=data[f"{metric}_std"].fillna(0) * scale, capsize=2, label=CONFIG_LABELS.get(config, config))
    ax.set_xticks(x)
    ax.set_xticklabels(scenes)
    ax.set_ylabel(ylabel)
    ax.grid(axis="y", alpha=0.3)
    ax.legend(ncol=3, fontsize=8)
    fig.tight_layout()
    fig.savefig(out_path, dpi=200)
    plt.close(fig)


def adaptive_timeline(results_dir: Path, runs: pd.DataFrame, scene: str, out_path: Path) -> None:
    # Prefer a run that was not limited by the display.
    candidates = runs[(runs["scene"] == scene) & (runs["config"] == "C6")].sort_values(["paced_s", "run"])
    if candidates.empty:
        return
    frames = pd.read_csv(results_dir / candidates.iloc[0]["file"])

    fig, ax = plt.subplots(figsize=(11, 4))
    ax.plot(frames["time_s"], frames["frame_ms"], linewidth=0.6, color="#333333", label="Frame time")

    # Shade each contiguous span by the active method set.
    methods = frames["active_methods"].astype(str).to_numpy()
    times = frames["time_s"].to_numpy()
    palette = plt.get_cmap("tab10")
    colours: dict[str, tuple] = {}
    start = 0
    for i in range(1, len(methods) + 1):
        if i < len(methods) and methods[i] == methods[start]:
            continue
        label = methods[start]
        first = label not in colours
        colour = colours.setdefault(label, palette(len(colours) % 10))
        ax.axvspan(times[start], times[i - 1], color=colour, alpha=0.18, label=label if first else None)
        start = i

    ax.set_xlabel("Time along camera path (s)")
    ax.set_ylabel("Frame time (ms)")
    ax.set_title(f"{scene}: adaptive system (C6), run {int(candidates.iloc[0]['run'])}")
    ax.legend(fontsize=8, loc="upper right")
    ax.grid(alpha=0.3)
    fig.tight_layout()
    fig.savefig(out_path, dpi=200)
    plt.close(fig)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results_dir", type=Path)
    parser.add_argument("--refresh-hz", type=float, default=120.0, help="display refresh rate (default 120)")
    args = parser.parse_args()

    results_dir = args.results_dir.expanduser().resolve()
    out_dir = results_dir / "analysis"
    out_dir.mkdir(exist_ok=True)

    if stats is None:
        print("WARNING: SciPy unavailable. Confidence intervals and p-values omitted.")
    runs, excluded = split_not_applicable(sort_frame(load_runs(results_dir, args.refresh_hz)))
    excluded.to_csv(out_dir / "not_applicable.csv", index=False)
    if not excluded.empty:
        print(f"Left out {len(excluded)} runs that did not run their own configuration (not_applicable.csv):")
        print(excluded.groupby(["scene", "config", "reason"]).size().to_string(), "\n")
    if runs.empty:
        sys.exit("No applicable runs to analyse.")

    paced = runs["paced_s"] > PACED_LIMIT_S
    if paced.any():
        print(f"Display-paced for more than {PACED_LIMIT_S:.0f} s (kept; comparison repeated without them):")
        print(runs.loc[paced, ["scene", "config", "run", "paced_s", "p99_ms"]].round(2).to_string(index=False), "\n")

    summary = summarise(runs)
    comparisons = [compare_adaptive(runs, "all")]
    if paced.any():
        comparisons.append(compare_adaptive(runs[~paced], "without display-paced"))
    comparison = pd.concat([c for c in comparisons if not c.empty], ignore_index=True) \
        if any(not c.empty for c in comparisons) else pd.DataFrame()

    from benchmark_report import export_report
    # Pool frame counts across repetitions, as in the original December workbook.
    counts = []
    for run in runs.loc[runs["config"] == "C6"].itertuples():
        methods = pd.read_csv(results_dir / run.file, usecols=["active_methods"])["active_methods"]
        counts.extend((run.scene, method, count) for method, count in methods.value_counts().items())
    shares = pd.DataFrame(counts, columns=["scene", "active_methods", "frames"])
    if not shares.empty:
        shares = shares.groupby(["scene", "active_methods"], sort=False, as_index=False)["frames"].sum()
        shares["share"] = shares["frames"] / shares.groupby("scene")["frames"].transform("sum")
    else:
        shares["share"] = np.nan
    shares[["scene", "active_methods", "share"]].to_csv(out_dir / "c6_method_share.csv", index=False)
    runs.to_csv(out_dir / "runs_full.csv", index=False)
    runs.drop(columns="batches").to_csv(out_dir / "runs.csv", index=False)
    summary.to_csv(out_dir / "summary.csv", index=False)
    comparison.to_csv(out_dir / "comparison_vs_best_fixed.csv", index=False)

    if plt is not None:
        grouped_bar(summary, "mean_ms", "Mean frame time (ms)", out_dir / "frame_time_by_scene.png")
        grouped_bar(summary, "p99_ms", "99th percentile frame time (ms)", out_dir / "p99_by_scene.png")
        grouped_bar(summary[~summary["config"].isin(GPU_OCCLUSION)], "triangles",
                    "Triangles drawn per frame (millions)", out_dir / "triangles_by_scene.png", 1e-6)
        for scene in sorted(runs["scene"].unique()):
            adaptive_timeline(results_dir, runs, scene, out_dir / f"timeline_{scene}.png")
    else:
        print("matplotlib not installed; charts skipped.")

    export_report(out_dir, runs, summary, comparison, excluded, shares, CONFIG_LABELS)
    pd.set_option("display.width", 200)
    pd.set_option("display.max_columns", 30)
    print(summary[["scene", "config", "n_runs", "mean_ms_mean", "mean_ms_std", "p99_ms_mean",
                   "low1_fps_mean", "triangles_mean", "mean_ms_change_vs_C1_pct"]].round(3).to_string(index=False))
    if not comparison.empty:
        print("\nAdaptive (C6) vs the best fixed configurations:")
        print(comparison.round(4).to_string(index=False))
        if "ci_low_pct" in comparison:
            print("\nAn interval that includes 0 means no difference was shown, not that the two are equal.")
    print(f"\nWritten to {out_dir}")


if __name__ == "__main__":
    main()
