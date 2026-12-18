#!/usr/bin/env python3
"""
Image-correctness check: compare every configuration's screenshots with C1 (frustum culling only).

Input:  <dir>/<Scene>_pNN_<Cx>.png, written by the player with -visualCheck
        (Tools/run_benchmarks.sh -v -o <dir>).
Output: <dir>/image_comparison.csv   one row per scene, point and configuration
        <dir>/diff/*.png             changed pixels in white, for images above the report limit

A pixel counts as changed when any colour channel differs by more than --tolerance (0-255).

Usage:
    python3 compare_images.py <dir> [--tolerance 8] [--report-above 0.1]
"""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

import numpy as np
import pandas as pd
from PIL import Image

NAME = re.compile(r"^(?P<scene>.+)_p(?P<point>\d+)_(?P<config>C\d+)\.png$")


def load(path: Path) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.int16)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--tolerance", type=int, default=8)
    parser.add_argument("--report-above", type=float, default=0.1, help="changed pixels (%%) above which a diff image is saved")
    args = parser.parse_args()

    images: dict[tuple[str, int], dict[str, Path]] = {}
    for path in sorted(args.directory.glob("*.png")):
        match = NAME.match(path.name)
        if match:
            images.setdefault((match["scene"], int(match["point"])), {})[match["config"]] = path
    if not images:
        sys.exit(f"No screenshots found in {args.directory}")

    diff_dir = args.directory / "diff"
    diff_dir.mkdir(exist_ok=True)
    rows = []
    for (scene, point), configs in sorted(images.items()):
        if "C1" not in configs:
            print(f"WARNING: {scene} point {point} has no C1 image; skipped.")
            continue
        reference = load(configs["C1"])
        for config, path in sorted(configs.items()):
            if config == "C1":
                continue
            image = load(path)
            if image.shape != reference.shape:
                print(f"WARNING: {path.name} has a different size from C1; skipped.")
                continue
            difference = np.abs(image - reference).max(axis=2)
            changed = difference > args.tolerance
            percent = changed.mean() * 100.0
            rows.append({"scene": scene, "point": point, "config": config,
                         "changed_pct": percent, "mean_abs_difference": difference.mean()})
            if percent > args.report_above:
                Image.fromarray((changed * 255).astype(np.uint8)).save(diff_dir / path.name)

    if not rows:
        sys.exit("Nothing to compare.")
    table = pd.DataFrame(rows)
    table.to_csv(args.directory / "image_comparison.csv", index=False)
    summary = table.groupby(["scene", "config"])["changed_pct"].agg(["mean", "max"]).round(3)
    print("Changed pixels compared with C1 (%):")
    print(summary.to_string())


if __name__ == "__main__":
    main()
