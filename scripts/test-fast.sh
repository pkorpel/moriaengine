#!/bin/sh
# Build the solution (Debug, and Release to check it compiles) and run generator and fast-tier tests.
# No server processes are needed for the tests; the pre-push hook runs this script.
#
#   scripts/test-fast.sh                # build + generator tests + fast tier
#   scripts/test-fast.sh <filter>       # extra filter for both fast-tier projects; generator tests still all run
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
. "$root/scripts/lean-build-env.sh"   # #1212: builds and test servers leave no idle MSBuild nodes or compiler server
command -v pwsh >/dev/null || { echo "test-fast: pwsh missing (build.ps1 needs PowerShell 7: brew install powershell, or see learn.microsoft.com/powershell for Linux)" >&2; exit 1; }

cd "$root/moriaengine"
pwsh ./build.ps1 -Configuration Debug >"${TMPDIR:-/tmp}/moria-build.$$.log" 2>&1 || {
  tail -40 "${TMPDIR:-/tmp}/moria-build.$$.log" >&2
  echo "test-fast: build failed (full log ${TMPDIR:-/tmp}/moria-build.$$.log)" >&2
  exit 1
}
# #1185: Release compiles too, so its #if branches can't break unnoticed again (an #error kept it from building until
# then). Compiled, not tested: the tier below runs on Debug.
pwsh ./build.ps1 -Configuration Release >"${TMPDIR:-/tmp}/moria-build.$$.log" 2>&1 || {
  tail -40 "${TMPDIR:-/tmp}/moria-build.$$.log" >&2
  echo "test-fast: Release build failed (full log ${TMPDIR:-/tmp}/moria-build.$$.log)" >&2
  exit 1
}
rm -f "${TMPDIR:-/tmp}/moria-build.$$.log"

filter="FullyQualifiedName!~SteamEngine.Tests.Protocol&FullyQualifiedName!~SteamEngine.Tests.Perf."
[ $# -ge 1 ] && filter="$filter&($1)"
cd "$root"
lean_build_shutdown_compiler   # #1212 - the builds are done, the tests compile nothing
dotnet test moriaengine/Tools/SteamEngine.Generators.Tests/SteamEngine.Generators.Tests.csproj --no-build -c Debug
dotnet test moriaengine/AuxiliaryServer.Tests/SteamEngine.AuxiliaryServer.Tests.csproj --no-build -c Debug --filter "$filter"
exec dotnet test moriaengine/Tests/SteamEngine.Tests.csproj --no-build -c Debug --filter "$filter"
