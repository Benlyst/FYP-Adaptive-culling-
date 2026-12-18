"""Build the session workbook from the same data used for the CSV reports."""
import json
from pathlib import Path

import pandas as pd
import xlsxwriter


def export_report(out: Path, runs, summary, comparisons, excluded, shares, labels):
    summary = summary.copy()
    summary.insert(2, "configuration", summary.config.map(labels))
    summary.insert(3, "rank", summary.groupby("scene").mean_ms_mean.rank(method="min"))
    summary.insert(4, "mean_fps", 1000 / summary.mean_ms_mean)
    scenes = summary.scene.unique().tolist()
    overall = summary.pivot(index="config", columns="scene", values="mean_ms_change_vs_C1_pct")[scenes]
    overall.columns = [f"{s} change_pct" for s in scenes]
    overall["average_change_pct"] = overall.mean(axis=1)
    overall["scenes_tested"] = summary.groupby("config").size()
    overall["wins"] = summary["rank"].eq(1).groupby(summary.config).sum()
    overall["average_rank"] = summary.groupby("config")["rank"].mean()
    overall.insert(0, "configuration", overall.index.map(labels))
    overall = overall.reset_index()
    overall.to_csv(out / "overall_comparison.csv", index=False)

    session = out.parent / "session.txt"
    notes = [
        ("Session", out.parent.name),
        ("Runs", f"{len(runs)} included, {len(excluded)} excluded. See Exclusions for details."),
        ("Frame time", "Lower is faster. Negative changes mean faster than the reference."),
        ("Overall", "Equal weight per available scene. C5 and C9 apply only to Indoor and Mixed."),
        ("C6 usage", "Share of all recorded C6 frames within each scene, pooled across runs."),
        ("Comparisons", "Exploratory. The same runs select the fastest fixed method and estimate the difference."),
        ("Missing values", "Blank cells indicate missing or inapplicable measurements. SD needs at least two runs."),
        ("Triangles", "Summary omits groups using GPU occlusion. Raw counters may undercount these draws."),
        ("Source", "Snapshot of the exported data. Re-run analysis after changing source files."),
    ]
    if session.exists():
        notes.extend(line.split("=", 1) for line in session.read_text().splitlines() if "=" in line)
    first = json.loads((out.parent / runs.iloc[0]["file"]).with_suffix(".json").read_text())
    for field in ("unityVersion", "isDevelopmentBuild", "isEditor", "graphicsDevice", "graphicsApi",
                  "vSyncCount", "manyObjectsInView", "manyMovingObjects", "highOcclusionRatio",
                  "hysteresisChecks", "gpuOcclusionCostCheck", "enableDistanceImmediately"):
        if field in first:
            notes.append((field, str(first[field])))
    notes.extend(labels.items())

    target = out / "Benchmark Results - Adaptive Culling.xlsx"
    temporary = target.with_suffix(".tmp.xlsx")
    with xlsxwriter.Workbook(str(temporary), {"strings_to_formulas": False, "strings_to_urls": False}) as book:
        title = book.add_format(dict(bold=True, font_size=15, font_color="white", bg_color="#16324B", valign="vcenter"))
        header = book.add_format(dict(bold=True, font_color="white", bg_color="#126D72", text_wrap=True, valign="vcenter"))
        formats = {}

        def table(name, caption, data):
            sheet = book.add_worksheet(name)
            sheet.hide_gridlines(2)
            sheet.freeze_panes(3, 1)
            sheet.merge_range(0, 0, 0, max(1, min(6, len(data.columns)-1)), caption, title)
            sheet.set_row(0, 32)
            if not len(data.columns):
                sheet.write(2, 0, "No applicable comparisons in this session.")
                return sheet
            sheet.set_row(2, 38)
            for col, key in enumerate(data.columns):
                width = max(15, min(32, len(key)+2))
                if key in ("file", "reason", "configuration", "baseline", "runs_used"):
                    width = 48 if key in ("file", "reason") else 30
                sheet.set_column(col, col, width)
                sheet.write(2, col, key.replace("_", " "), header)
            if len(data):
                sheet.autofilter(2, 0, 2+len(data), len(data.columns)-1)
            for row, values in enumerate(data.itertuples(index=False, name=None), 3):
                for col, (key, value) in enumerate(zip(data.columns, values)):
                    pattern = "General"
                    if pd.isna(value):
                        value = None
                    elif key == "share" or key.startswith("cpu_bound_share"):
                        pattern = "0.00%"
                    elif key.endswith("_pct"):
                        pattern = '0.00"%"'
                    elif key in ("p_value", "p_holm"):
                        pattern = "0.000E+00"
                    elif isinstance(value, float):
                        pattern = "0.000000" if "decision_cost" in key else "#,##0.000"
                    style = (row % 2, pattern)
                    if style not in formats:
                        formats[style] = book.add_format(dict(num_format=pattern, bg_color=("#EAF4F5" if row%2 else "#FFFFFF")))
                    sheet.write(row, col, value, formats[style])
            return sheet

        about = table("About", "Adaptive Hybrid Culling System   /   Benchmark results", pd.DataFrame(notes, columns=["Field", "Details"]))
        about.set_column(0, 0, 25)
        about.set_column(1, 1, 115)
        metrics = book.add_worksheet("Metrics")
        metrics.hide_gridlines(2)
        metrics.set_column(0, 10, 15)
        metrics.freeze_panes(1, 1)
        row = 0
        for key, caption in [("mean_ms", "Mean frame time (ms)"), ("p99_ms", "99th percentile (ms)"),
                             ("low1_fps", "1% low FPS"), ("cpu_work_ms", "CPU work (ms)"),
                             ("gpu_ms", "GPU time (ms)"), ("triangles", "Triangles per frame"),
                             ("draw_calls", "Draw calls"), ("switches", "Method switches"),
                             ("decision_cost_ms", "Decision cost per check (ms)")]:
            grid = summary.pivot(index="scene", columns="config", values=key+"_mean").reindex(scenes)
            metrics.merge_range(row, 0, row, 6, caption+"   /   Mean across runs", title)
            metrics.set_row(row, 26)
            metrics.write_row(row+1, 0, ["Scene", *grid.columns], header)
            number = book.add_format({"num_format": "0.000000" if key=="decision_cost_ms" else "#,##0.000"})
            for i, (scene, values) in enumerate(grid.iterrows(), row+2):
                metrics.write(i, 0, scene)
                metrics.write_row(i, 1, [None if pd.isna(x) else x for x in values], number)
            row += len(grid)+4
        table("Results Summary", "Results by scene and configuration", summary)
        table("C6 vs Best Fixed", "Adaptive performance against the fastest fixed methods", comparisons)
        table("Overall Comparison", "Change in mean frame time compared with C1", overall)
        table("C6 Method Usage", "Adaptive method usage by frame count", shares)
        table("Run Data", "Individual benchmark runs", runs)
        table("Exclusions", "Excluded runs", excluded)
        charts = book.add_worksheet("Charts")
        charts.hide_gridlines(2)
        for i, image in enumerate(sorted(out.glob("*.png"))):
            charts.insert_image(i*28, 0, str(image), {"x_scale": 0.95, "y_scale": 0.95})
    temporary.replace(target)
