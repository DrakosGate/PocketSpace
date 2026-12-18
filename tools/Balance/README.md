# Pocket Space balance tools

Use the same game simulation and round log for automated experiments and local desktop playtests. The harness uses .NET 10, with Python 3.10+ and its standard library for reporting. Run these commands from the repository root. [Baseline interpretation](../../docs/balance-baseline.md) and [proposed changes](../../docs/support-synergies.md) are checked in. Raw logs and generated reports belong in ignored output directories.

## Reproduce the December baseline

```sh
dotnet build tools/Balance -c Release
runner=tools/Balance/bin/Release/net10.0/Balance.dll
out=tools/Balance/bin/runs
mkdir -p "$out"
dotnet "$runner" arsenal 64 > "$out/arsenal.jsonl"
dotnet "$runner" boss 64 > "$out/boss.jsonl"
dotnet "$runner" draft 96 > "$out/draft.jsonl"
dotnet "$runner" support 32 > "$out/support.jsonl"
dotnet "$runner" build 64 > "$out/build.jsonl"
python3 tools/Balance/report.py --source simulation --out tools/Balance/bin/baseline "$out"/*.jsonl
```

Open `tools/Balance/bin/baseline/index.html` in a browser. The report is self-contained. Choose a ship and pilot, click a column to sort, or hover over a support cell for its paired standard error. In the first view, change Compare to see all levels and evolutions. The CSV files include combined supports and paired differences rounded to three decimal places.

The runner accepts a suite, seed count, optional first seed (101) and optional worker count (half the logical processors up to six). For a quick smoke run use `dotnet "$runner" all 1 101 2`. Keep comparison versions in different directories. The runner writes only records to stdout. Parallel completion order varies. Match by trial and seed. No save system is attached. Reload the project after editing tuning data so the output copy is updated.

| Suite | December runs | Conditions |
|---|---:|---|
| arsenal | 18,240 | 285 scenarios × 64. Mid Risk from 120–210 seconds. Single weapons on first eligible hull, shared max paths and evolutions repeated on other eligible hulls. Balanced pilot across ranks and evolutions, five pilots on each distinct max path. |
| boss | 2,816 | 44 × 64. High Risk from 210–300 seconds. One max path or evolution, balanced pilot. The boss spawns at 240. |
| support | 59,456 | 1,858 × 32. Same field as arsenal. All slotted passive ranks and mod ranks for each distinct level 5 path on its first hull, plus selected paired and permanent cooldown stacks. |
| build | 26,880 | 420 × 64. Pocket, 120–300 seconds. Two sectors, seven fixed pairs, five pilots, with and without selected rank-one supports. Normal mortality. Add 13 levels' worth of director budget and disable further levelling. |
| draft | 19,200 | 200 × 96. Full rounds and normal progression, including all hulls and sectors. Pilot chooses when a real hand opens. No rerolls. Uniform random includes both fresh and max Workshop, mastery and fleet. Other strategies are fresh. |

All experiments run at 60 Hz on a 480×270 field with Classic steering, auto-fire and the 300 s speed ramp. The two field suites stop with ReturnEarly to preserve that ramp. In arsenal, support and boss, invulnerability prevents contact and the game stays at level 1. Only draft has natural level-ups. The fixed suites raise the XP threshold but still count gained XP. Skip survival comparisons for invulnerable trials and use collected ore for field tests.

Tracking leads the target and never dodges. Balanced prioritises predicted close approaches except on ramming and anchored hulls. Evade coasts with occasional thrust when safe and never aims deliberately. Collect prioritises nearby drops over aiming. Slow updates every 15 ticks and omits leading. None is calibrated to human skill. Trials share an initial seed. The order of later combat events can diverge.

Draft priorities use the named passive whenever offered, then evolution, then owned weapon, new weapon and other cards. Aimed and auto prioritise their category over ordinary weapon upgrades, favour evolutions and break ties randomly. Aimed includes forward blaster, spread and beam families, including their branches. Auto includes all others. This coarse preference does not capture the difference between Sweep and Lance. Use the path tests for that. The independent policy RNG does not consume game RNG.

## Record local player rounds

```sh
mkdir -p tools/Balance/bin/playtest
dotnet run --project src/PocketSpace.Desktop -c Release -- --balance-log "$PWD/tools/Balance/bin/playtest/session.jsonl"
python3 tools/Balance/report.py --source player --out tools/Balance/bin/player-report tools/Balance/bin/playtest/session.jsonl
```

Use a dedicated, writable JSONL file per build. Launch without the flag to switch recording off. Inform playtesters and get their consent before asking for exported files. This is a local desktop option. It writes no player identity, keystrokes, device identifiers or network requests. No mobile data collection is enabled. A failed write reports an error and leaves the game running. One line is appended per ended round, including early returns and losses. Exiting mid-run or restoring a snapshot excludes that run. Track this potential bias when interpreting success rates. Each record contains the assembly version, which can be shared by uncommitted data edits. Keep separate builds and hot-reloaded sessions in separate logs.

Use `--source demo` for the desktop autopilot, `test` for test switches and `simulation` for the runner. The report filters to the requested source, rejects mixed versions and duplicate simulation seeds, and never joins players across sessions. Player data yields CSVs only. Playtesters decide whether to share their files.

## Read the results

* **outcomes.csv** gives per-run means. Survival requires reaching the end. Win additionally requires cracking the boss. CrackAt is mean round-clock time on successes. Breaks includes all causes. DPS uses actual HP removed by weapons, burns and fragments per second played, excluding volatile blasts and rams. The log retains those separately. Damage blocked by the Motherlode and armour is excluded. Overkill is excess post-armour damage. ContactPct uses connected projectiles divided by connected plus expired unhit. Unresolved shots at the cutoff are excluded. Beams, drones, chains and novas do not have projectile accuracy. HP/s counts crit bonuses in the originating hit.
* **effects.csv** gives mean within-seed differences and paired standard errors. Support and build trials subtract no support on the same hull, with the same permanent state. Draft priority subtracts weapons-first, except auto subtracts aimed. Interaction is both effects minus A alone minus B alone plus neither. A positive interaction can be mathematically multiplicative. Changes to percentages are percentage points.
* **minutes.csv** gives mean output per original run in each active minute, with zero contribution after a death. Its damage includes environmental and ram sources. The minute index starts at zero.
* **choices.csv** counts each offer, choice and reroll by minute. In desktop logs it also includes the pre-decision build. Rerolled offers count as passed. Pick is the zero-based selected index in the original log, or null for a reroll. A path or evolution has its result ID in the third field of the offer. Multiple choices in one run are correlated.
* **builds.csv** compares all runs still present at minutes 1–4 with a given weapon path, with and without a particular passive or mod by that point. A weapon's row marked any is the whole group. Ranks are pooled. Builds overlap. Player groups are split by hull, risk, controls, auto-fire, viewport and ten-level permanent progress bands. This reduces the advantage of being able to assemble more upgrades simply by staying alive longer. It cannot control for pilot skill. Treat any row with fewer than 20 observations on either side as sparse. Even larger player samples are associations, never a reason on their own to nerf a build.

Run the analysis checks with `python3 -B tools/Balance/test_report.py`. The actual round logs include the per-source counters, impact cause and lost protection, starting configuration, exact upgrades, decision history and final build. Iterating through them makes it possible to test hypotheses omitted by the summary tables.
