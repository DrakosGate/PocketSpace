---
name: commit-task
description: Use before completing any PocketSpace task that changes repository files, even when the user does not explicitly request a commit.
---

# Commit the completed task

Every task that changes PocketSpace must end with a local Git commit unless the user explicitly asks to leave the work uncommitted. Skip empty commits for read-only tasks or work already committed.

- Verify the changes and review both staged and unstaged diffs. Commit only the task's changes, preserving unrelated edits and their staging state.
- Follow the [project Git rules](../../../CLAUDE.md#git). Never push unless the user asks.
- Check the resulting commit and working tree. Report the short commit hash when all task changes are committed. If the commit is blocked, leave the task open and explain what remains uncommitted and why.
