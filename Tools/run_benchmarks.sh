#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Unattended benchmark driver (Thesis Section 3.7.4).
#
# Runs every scene with every configuration that applies to it, closing and
# relaunching the player for each run. The configuration order is rotated on
# every repetition (a cyclic Latin square). Each configuration occupies each
# position equally often only when the number of repetitions is a multiple of
# the number of configurations, so that number is the default for each scene.
#
# Portal configurations (C5, C9) run only in scenes with portal cells.
#
# Usage:
#   Tools/run_benchmarks.sh [-a path/to/AdaptiveCulling.app] [-o results_dir]
#                           [-r runs] [-w warmup_s] [-d duration_s] [-c cooldown_s]
#                           [-s "Dense Open Dynamic Indoor Mixed"]
#                           [-g "C4 C6 C8"]             only these configurations
#                           [-x "-cpuLoad 4"]           extra player arguments
#                           [-v]                        image check instead of benchmark
#
# Extra player arguments: -reversePath, -cpuLoad MS, -manyObjects N,
# -manyMoving N, -highOcclusion 0..1, -hysteresis N
# ---------------------------------------------------------------------------
set -euo pipefail

APP="Builds/macOS/AdaptiveCulling.app"
OUT="Results/$(date +%Y%m%d_%H%M%S)"
RUNS=""
WARMUP=10
DURATION=60
COOLDOWN=15
SCENES="Dense Open Dynamic Indoor Mixed"
PORTAL_SCENES="Indoor Mixed"
ONLY=""
EXTRA=""
VISUAL=0
WIDTH=1920
HEIGHT=1080

while getopts "a:o:r:w:d:c:s:g:x:v" opt; do
  case "$opt" in
    a) APP="$OPTARG" ;;
    o) OUT="$OPTARG" ;;
    r) RUNS="$OPTARG" ;;
    w) WARMUP="$OPTARG" ;;
    d) DURATION="$OPTARG" ;;
    c) COOLDOWN="$OPTARG" ;;
    s) SCENES="$OPTARG" ;;
    g) ONLY="$OPTARG" ;;
    x) EXTRA="$OPTARG" ;;
    v) VISUAL=1 ;;
    *) sed -n '2,22p' "$0"; exit 1 ;;
  esac
done

# Prints the configurations to run in scene $1.
configs_for() {
  local all="C1 C2 C3 C4 C6 C7 C8" config result=""
  case " $PORTAL_SCENES " in
    *" $1 "*) all="C1 C2 C3 C4 C5 C6 C7 C8 C9" ;;
  esac
  for config in $all; do
    if [[ -z "$ONLY" || " $ONLY " == *" $config "* ]]; then result="$result $config"; fi
  done
  echo "$result"
}

if [[ ! -d "$APP" ]]; then
  echo "Player not found: $APP (build it via Tools ▸ Adaptive Culling ▸ Build macOS Benchmark Player)" >&2
  exit 1
fi

EXECUTABLE_NAME=$(/usr/libexec/PlistBuddy -c "Print :CFBundleExecutable" "$APP/Contents/Info.plist")
BIN="$APP/Contents/MacOS/$EXECUTABLE_NAME"
# Prepare the report tools before starting a multi-hour session.
if [[ -d "$OUT" && -n "$(ls -A "$OUT")" ]]; then
  echo "Output directory already contains files. Choose a fresh -o directory: $OUT" >&2
  exit 2
fi
PYTHON=python3
if [[ -x .venv/bin/python ]]; then PYTHON=.venv/bin/python; fi
CHECK='import numpy, pandas, matplotlib.pyplot, scipy.stats, PIL.Image, xlsxwriter'
if ! "$PYTHON" -c "$CHECK" 2>/dev/null; then
  echo "Preparing the project Python environment for automatic exports..."
  if [[ ! -x .venv/bin/python ]]; then python3 -m venv .venv; fi
  PYTHON=.venv/bin/python
  "$PYTHON" -m pip install -r Tools/analysis/requirements.txt
  "$PYTHON" -c "$CHECK"
fi
mkdir -p "$OUT/logs"
OUT_ABS=$(cd "$OUT" && pwd)

if [[ "$VISUAL" == 1 ]]; then
  for scene in $SCENES; do
    echo "Image check: $scene"
    "$BIN" -scene "$scene" -visualCheck -outputDir "$OUT_ABS" -quit \
      -screen-fullscreen 0 -screen-width "$WIDTH" -screen-height "$HEIGHT" \
      -logFile "$OUT_ABS/logs/${scene}_visual.log"
  done
  "$PYTHON" Tools/analysis/compare_images.py "$OUT_ABS"
  exit 0
fi

TOTAL=0
MAX_RUNS=0
for scene in $SCENES; do
  n=$(configs_for "$scene" | wc -w)
  if [[ "$n" -eq 0 ]]; then continue; fi
  reps=${RUNS:-$n}
  TOTAL=$(( TOTAL + n * reps ))
  if (( reps > MAX_RUNS )); then MAX_RUNS=$reps; fi
  if (( reps % n != 0 )); then
    echo "Note: $scene has $n configurations but $reps repetitions, so the run order is not fully balanced." >&2
  fi
done

if (( TOTAL <= 0 )); then echo "No applicable runs selected." >&2; exit 2; fi
COUNT=0
echo "Benchmark: $TOTAL runs → $OUT_ABS"
{
  echo "date=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "machine=$(sysctl -n machdep.cpu.brand_string 2>/dev/null || uname -m)"
  echo "macos=$(sw_vers -productVersion 2>/dev/null || true)"
  echo "runs=${RUNS:-one per configuration} warmup=$WARMUP duration=$DURATION cooldown=$COOLDOWN resolution=${WIDTH}x${HEIGHT}"
  for scene in $SCENES; do echo "configs_$scene=$(configs_for "$scene")"; done
  echo "extra=$EXTRA"
  echo "commit=$(git describe --always --dirty --tags 2>/dev/null || echo none)"
} > "$OUT_ABS/session.txt"

for (( run = 1; run <= MAX_RUNS; run++ )); do
  for scene in $SCENES; do
    # shellcheck disable=SC2206  # splitting on spaces is intended
    configs=( $(configs_for "$scene") )
    n=${#configs[@]}
    if (( n == 0 || run > ${RUNS:-$n} )); then continue; fi

    for (( i = 0; i < n; i++ )); do
      config=${configs[$(( (i + run - 1) % n ))]}
      COUNT=$(( COUNT + 1 ))
      printf "[%3d/%3d] run %d  %-8s %s\n" "$COUNT" "$TOTAL" "$run" "$scene" "$config"

      # shellcheck disable=SC2086  # EXTRA holds several arguments
      "$BIN" \
        -scene "$scene" -cullingConfig "$config" -run "$run" \
        -warmup "$WARMUP" -duration "$DURATION" -outputDir "$OUT_ABS" -quit $EXTRA \
        -screen-fullscreen 0 -screen-width "$WIDTH" -screen-height "$HEIGHT" \
        -logFile "$OUT_ABS/logs/${scene}_${config}_run${run}.log"

      sleep "$COOLDOWN"
    done
  done
done

echo "Exporting tables, charts and workbook..."
if ! "$PYTHON" Tools/analysis/analyse_benchmarks.py "$OUT_ABS"; then
  echo "Raw results retained. Retry the export without rerunning Unity:" >&2
  printf '%q Tools/analysis/analyse_benchmarks.py %q\n' "$PYTHON" "$OUT_ABS" >&2
  exit 1
fi
echo "Done. Open $OUT_ABS/analysis/Benchmark Results - Adaptive Culling.xlsx"
