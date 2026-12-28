# DeltaPulse

See `README.md` for what this is, how to run and test it, and how to add a bookmaker.

## Checks on every commit

Every commit of code, whoever makes it, triggers two read-only subagents that report to the main agent:

- `concurrency-checker`: races, ordering, locking, cancellation, shutdown
- `scraping-leak-checker`: fetching and parsing errors, memory and resource leaks

A hook (`.claude/hooks/check-new-commits.sh`) says when there are unchecked commits. It runs while Claude Code is
open in this folder, so commits made elsewhere are picked up at the next prompt or session. When it speaks up, or
right after you commit if it stays silent:

1. Run both side by side. They can't run git, so give each one the commit messages, the changed files and the diff.
2. Check each finding against the code and report the real ones with what you'd fix. Fix problems in your own commit
   if they're part of the work you were asked to do. Don't fix older ones, or someone else's code, unasked.
3. Record the commit: `sh .claude/hooks/check-new-commits.sh done <commit>`

Commits that only change `.md` files are skipped.
