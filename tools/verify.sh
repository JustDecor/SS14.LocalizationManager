#!/usr/bin/env bash
# Restore, build and test the solution. Output is also saved to VERIFY-REPORT.txt.
# Run: bash tools/verify.sh
cd "$(dirname "$0")/.." || exit 2
exec > >(tee VERIFY-REPORT.txt) 2>&1

echo "Date: $(date -Is)"
echo "dotnet: $(dotnet --version)"

failed=()
run() {
    name="$1"; shift
    echo; echo "=== $name ==="
    "$@"
    code=$?
    echo "--- $name exit code: $code"
    [ $code -ne 0 ] && failed+=("$name")
    return 0
}

run restore dotnet restore SS14.LocalizationManager.sln
run build dotnet build SS14.LocalizationManager.sln -c Release --no-restore
run test dotnet test SS14.LocalizationManager.sln -c Release --no-build

echo
if [ ${#failed[@]} -eq 0 ]; then
    echo "VERIFY: SUCCESS"
    exit 0
fi
echo "VERIFY: FAILED steps: ${failed[*]}"
exit 1
