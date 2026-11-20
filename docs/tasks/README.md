# Tasks

The roadmap says what each milestone delivers; this folder cuts a milestone into tasks an agent can take one
at a time. Each task is one branch and one pull request. Read `AGENTS.md`, `docs/ARCHITECTURE.md` and the
documents a task names before starting it.

## How a task is worked

1. Branch from `main` with the task's branch name. A task that needs a Jourfold or TravelRepo change uses
   the same branch name there (CI builds against it).
2. Build the thing the task describes, with its tests, strings in `en` and `de`, and the documentation
   changes it lists. No mocks or TODOs in place of hard requirements; if something cannot be done, say so
   in the pull request.
3. Before opening the pull request: `dotnet build`, `dotnet test`, `dotnet format --verify-no-changes`, and
   the checks the task names. CI must be green on Ubuntu, Windows and macOS.
4. The pull request description lists what was built, what was decided along the way (small decisions
   inline, significant ones as an ADR in `docs/adr/`), and what is left for a later task.
5. Questions that block the task are collected and asked together at the end of the task's first working
   session, not one by one. Until answered, continue with the parts that do not depend on them; the task
   file says which assumption to make meanwhile.

## Definition of done, for every task

- The acceptance criteria in the task file hold, each verified by a test or a documented manual check.
- Nothing hard-coded that `docs/` says is configurable or templated.
- No user-facing string in code or XAML; `en` and `de` complete; the parity test passes.
- Nothing leaves the computer; tests need no network beyond package restore.
- `docs/` still matches the code. The README changes if the user can see the difference.

## Milestones

| Milestone | Folder | State |
| --- | --- | --- |
| 0.1 Skeleton and format | [0.1/](0.1/README.md) | released as 0.1.0 |
| 0.2 Collect | [0.2/](0.2/README.md) | ready to start |
| 0.3 Arrange and the first book | 0.3/ | to be written when 0.2 is done |
