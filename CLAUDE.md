# DeltaPulse

See `README.md` for what this is, how to run and test it, and how to add a bookmaker.

## Checks on every commit

Two read-only subagents review commits and report to the main agent. Every commit of code, whoever makes it, gets
looked at, but only the checks it needs are run.

A hook (`.claude/hooks/check-new-commits.sh`) says when there are commits nobody has looked at. It runs while
Claude Code is open in this folder, so commits made elsewhere are picked up at the next prompt or session. When it
speaks up, or right after you commit if it stays silent:

1. Read the commit messages and the full diff yourself, then decide which subagents it needs: one, both or neither.
   Judge by what the code does, not by file names.
   - `concurrency-checker`: anything that touches async code, tasks, threads, locks, queues, workers, background
     services, cancellation, startup or shutdown, shared or static state, service lifetimes, the stores, Redis
     scripts, or pushing updates to browsers.
   - `scraping-leak-checker`: anything that touches fetching, HTTP settings, retries, polling, HTML or JSON parsing,
     converting or matching odds, teams and markets, or that could affect memory: collections, caches, expiry,
     disposing, long-lived objects, event handlers.
   - Settings and package updates count if they change any of that behaviour.
   - Neither: for example wording, formatting, comments, renames, page styling, or tests that change no product code.
   - Not sure? Run it.
2. Run the ones you picked, side by side. They can't run git, so give each the commit messages, the changed files
   and the diff.
3. Check each finding against the code and report the real ones with what you'd fix. Fix problems in your own commit
   if they're part of the work you were asked to do. Don't fix older ones, or someone else's code, unasked.
4. Say in one line which checks ran, and which you skipped and why.
5. Record the commit, also when you skipped both: `sh .claude/hooks/check-new-commits.sh done <commit>`

Commits that only change `.md` files are skipped without asking.
