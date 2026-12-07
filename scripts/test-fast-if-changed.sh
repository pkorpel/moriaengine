#!/bin/sh
# Run the fast tier when the selected push changes moriaengine, including deletions.
set -eu

if [ -n "${PRE_COMMIT_FROM_REF:-}" ] && [ -n "${PRE_COMMIT_TO_REF:-}" ]; then
  if git diff --quiet --no-renames "$PRE_COMMIT_FROM_REF" "$PRE_COMMIT_TO_REF" -- moriaengine/; then
    echo "No moriaengine changes; fast tests skipped"
    exit 0
  else
    result=$?
    [ "$result" -eq 1 ] || exit "$result"
  fi
fi

exec scripts/test-fast.sh
