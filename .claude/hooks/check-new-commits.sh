#!/bin/sh
# Tells Claude to run the two read-only checkers when DeltaPulse has commits they haven't seen.
# Usage: check-new-commits.sh <hook event name>   (hook input arrives on stdin)
#        check-new-commits.sh done <commit>       (records that a commit has been checked)
root=$(cd "$(dirname "$0")/../.." && pwd) || exit 0
repo="${DELTAPULSE_REPO:-$root}"
state="${DELTAPULSE_CHECK_STATE:-$root/.claude/commit-checks}"
mkdir -p "$state"

if [ "$1" = "done" ]; then
    commit=$(git -C "$repo" rev-parse --verify "$2^{commit}") || exit 1
    echo "$commit" > "$state/checked"
    echo "Recorded $commit as checked."
    exit 0
fi

input=$(cat)
# Subagents must not start more checks.
case "$input" in *'"agent_id"'*) exit 0 ;; esac

head=$(git -C "$repo" rev-parse HEAD 2>/dev/null) || exit 0
checked=$(cat "$state/checked" 2>/dev/null)
announced=$(cat "$state/announced" 2>/dev/null)
[ "$head" = "$checked" ] && exit 0
# Say it once per commit, but again in a new session in case the last one never finished.
[ "$head" = "$announced" ] && [ "$1" != "SessionStart" ] && exit 0

if [ -n "$checked" ] && git -C "$repo" merge-base --is-ancestor "$checked" "$head" 2>/dev/null; then
    range="$checked..$head"
    if [ -z "$(git -C "$repo" diff --name-only "$checked" "$head" -- . ':(exclude)*.md')" ]; then
        echo "$head" > "$state/checked"   # Documentation only.
        exit 0
    fi
else
    range="$head (no earlier checked commit in its history, so review all of src/)"
fi
echo "$head" > "$state/announced"

printf '{"hookSpecificOutput":{"hookEventName":"%s","additionalContext":"%s"}}\n' "$1" \
    "DeltaPulse has commits that have not been checked: $range. Every commit triggers the read-only subagents concurrency-checker and scraping-leak-checker. Run both now, side by side, as described in CLAUDE.md, then record the result from the repository root with: sh .claude/hooks/check-new-commits.sh done $head"
