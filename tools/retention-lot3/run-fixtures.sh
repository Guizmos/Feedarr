#!/usr/bin/env bash
set -euo pipefail
umask 077

filter='FullyQualifiedName~Lot3_'
if [[ ${1:-} == --snapshot && $# -ge 2 && $# -le 3 ]]; then
  export FEEDARR_LOT3_SNAPSHOT
  FEEDARR_LOT3_SNAPSHOT=$(cd "$2" && pwd -P)
  if [[ ${3:-} == --purge-clone ]]; then
    export FEEDARR_LOT3_PURGE_CLONE=yes
  else
    [[ $# -eq 2 ]] || exit 2
    export FEEDARR_LOT3_PURGE_CLONE=no
  fi
  filter='FullyQualifiedName~Lot3Snapshot_Replay'
elif [[ $# -ne 0 ]]; then
  printf '%s\n' 'Usage: run-fixtures.sh [--snapshot /offline/reference [--purge-clone]]' >&2
  exit 2
fi

root=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
fixture="$root/tools/retention-lot3/RetentionLot3Fixture.cs"
ref=${FEEDARR_LOT3_REF:-62ab93fd56db62fd521041483414e2305056e30e}
work=$(mktemp -d "${TMPDIR:-/tmp}/feedarr-lot3-fixtures.XXXXXX")
mkdir "$work/repo"
git -C "$root" archive "$ref" | tar -xf - -C "$work/repo"
cp "$fixture" "$root/tools/retention-lot3/RetentionLot3Snapshot.cs" "$work/repo/src/Feedarr.Api.Tests/"

# Time the existing maintenance phases in this disposable checkout only.
python3 - "$work/repo" <<'PY'
from pathlib import Path
import sys
root = Path(sys.argv[1]) / 'src/Feedarr.Api/Services'
path = root / 'HistoryMaintenanceState.cs'
source = path.read_text()
target = 'public sealed class HistoryMaintenanceReport\n{'
assert source.count(target) == 1
path.write_text(source.replace(target, target + '\n    internal Dictionary<int,double> Lot3PhaseMs { get; } = new();'))
path = root / 'RetentionService.Maintenance.cs'
source = path.read_text()
start = '            switch (phase)\n            {'
end = '        state.NextPhase = (first + 1) % phaseCount;'
assert source.count(start) == source.count(end) == 1
source = source.replace(start, '            var lot3Stamp = System.Diagnostics.Stopwatch.GetTimestamp();\n' + start)
boundary = '            }\n        }\n' + end
assert source.count(boundary) == 1
source = source.replace(boundary, '            }\n            report.Lot3PhaseMs[phase] = System.Diagnostics.Stopwatch.GetElapsedTime(lot3Stamp).TotalMilliseconds;\n        }\n' + end)
path.write_text(source)
PY

printf 'Fixture reports in %s\n' "$work"
cd "$work/repo"
export FEEDARR_LOT3_OUTPUT="$work/results.jsonl"
cache=${FEEDARR_LOT3_NUGET_CACHE:-${NUGET_PACKAGES:-"$HOME/.nuget/packages"}}
[[ -d "$cache" ]] || { printf 'NuGet cache missing: %s\n' "$cache" >&2; exit 1; }
project=src/Feedarr.Api.Tests/Feedarr.Api.Tests.csproj
dotnet restore "$project" --source "$cache" -p:NuGetAudit=false | tee "$work/restore.log"
dotnet test "$project" -c Release --no-restore --filter "$filter" | tee "$work/test.log"
