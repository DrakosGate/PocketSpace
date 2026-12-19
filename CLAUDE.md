# Pocket Space

## Git
- Every task that changes repository files must end with a local commit unless the user explicitly asks otherwise. Follow the [commit-task skill](.claude/skills/commit-task/SKILL.md).
- Use a simple one-line commit message (no body, no trailers). Don't push unless the user asks; releases go through the Release workflow (`.github/workflows/release.yml`, major/minor/patch bump) or `tools/release.sh`, only when the user asks for one.
- History must always be linear: never create merge commits. Bring in other branches (e.g. agent worktrees) with `git cherry-pick` or `git rebase`, then `git merge --ff-only`.

## Skills

Write project skills for Claude first in `.claude/skills/<name>/SKILL.md`. Codex reads the same files through the `.agents/skills` symlink.
