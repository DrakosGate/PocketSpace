# Pocket Space

## Git
- Commits stay local (never push) and use a simple one-line message (no body, no trailers).
- History must always be linear: never create merge commits. Bring in other branches (e.g. agent worktrees) with `git cherry-pick` or `git rebase`, then `git merge --ff-only`.
