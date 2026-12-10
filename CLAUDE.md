# Pocket Space

## Git
- Use a simple one-line commit message (no body, no trailers). Don't push unless the user asks; releases go through `tools/release.sh` (see README "Releases"), only when the user asks for one.
- History must always be linear: never create merge commits. Bring in other branches (e.g. agent worktrees) with `git cherry-pick` or `git rebase`, then `git merge --ff-only`.
