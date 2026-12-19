# Pocket Space balance tools

Use the same game simulation and round log for automated experiments and local desktop and iPhone playtests. The harness uses .NET 10, with Python 3.10+ and its standard library for reporting. Run these commands from the repository root. [Baseline interpretation](../../docs/balance-baseline.md), [prototype results](../../docs/support-playtest.md) and [elite playtest results](../../docs/elite-playtest.md) are checked in. Raw logs and generated reports belong in ignored output directories.

## Maintain the balance spreadsheet

For each balance pass, update [changes.json](changes.json) under the PocketSpace GitHub issue number. Keep one entry per issue with the date, commits, reason, affected weapons and supports. Include old and new behaviour per item in `changes`. Use `partners` to list the weapons a support affects. Use `shared` for an inherited rule that did not require editing the item's own behaviour or progression. Preserve explicit historical IDs so a new weapon never inherits credit for an old change. Use the catalogue to catch omissions.

```sh
tools/Balance/tracker.sh
dotnet tools/Balance/bin/Release/net10.0/Balance.dll catalog
```

The tracker uses .NET 10, Python 3.10+ and the Codex Node runtime with Artifact Tool. Set `CODEX_NODE_ROOT` if that runtime is in a custom location. The first command refreshes the workbook in `outputs/pocketspace-support-20261219/`. The spreadsheet is generated. Keep durable edits in the ledger or the game data. Regenerate after adding rows so the formulas, filters and validation cover the new records. Without logs it generates a separate coverage workbook.

For a local player review, put one complete JSONL export per build in `tools/Balance/bin/track/logs/` using its original `player-*.jsonl` name, or pass the files to the script in chronological order. Replace older copies of the same log. The workbook rejects overlapping exports, keeps repeated seeds and separates runs by file order and line. Raw logs, previews and the personal workbook stay outside Git. No data uploads or background syncing.

For suggested routes, save a local `player-<build>.guidance.json` beside the log. Map the round number within that file (starting at 1) to the selected seed and optional opening item IDs. For example, `{"1":{"seed":3593,"opening":["seeker","seeker","seeker/torpedo","passive/heavy","seeker","passive/magnet","siege"]}}` marks the first seven hands of the first round. The tracker checks every pick before separating Suggested from Later in Choices. A seed with no opening list labels a Comparison. Unmarked runs have no annotation. The same seed can be played freely on another attempt.

* **Coverage** counts GitHub issues per item. Direct includes evolution recipes, changes to behaviour and numeric tuning. Shared means an inherited rule only. Untouched means no change recorded since tracking began with #10. The catalogue includes all weapon paths, evolutions, passive cards, mods and the seven fire rate loaders.
* **Issues** holds one row per GitHub key. **Changes** is the filterable list of affected items. For an issue affecting an item in both ways, the direct entry takes precedence.
* **Encounters** records stage, defence and reward rules by issue. Add system changes under the issue's `encounters` field. **Rounds** maps the run labels to builds and conditions. It includes the round limit, first evolution, boss count, elite kills and incoming gun hits. Older logs have no elite or gun data. New builds include hull regeneration, Life Steal healing, the [next Feat](../../docs/ship-feats.md), method outcome and full-return bonus. Hauler progress shows delivered Ore and the running total out of 200. Historical runs retain their original method masks or estimates from pick timing and payout. **Ore** lists Stow, Bonus and Banked by resource. Chest Ore is part of the Bonus. Older records without a breakdown show n.a.
* **Simulation** is a separate aggregate of automated runs. The #12 comparison covers five policies per seed per Workshop profile. For a new simulation, use the ledger fields for seeds and risk. Each result row holds profile, runs, survivors, all scheduled bosses cracked, mean elapsed seconds, elite kills, elite appearances, lives lost, gun hits and hostile shots fired. The spreadsheet calculates survival. Cracking all three bosses can precede a death in the final minute.
* **Modules** lists each Module, source, price and slot cost. **Traders** links the previous visit to the next launch, including total Ore paid and taken, fitted copies, Beacon Elites, and boss salvage for that run. Unseen means the Trader was present but the barter screen was never opened. Passed means the screen opened and the Module stayed on sale. Older builds show Unrecorded. Traded Ore never counts as delivered.
* **Choices** separates cache, first offers, paths, upgrades and evolutions. Pick rate uses picked and passed cards only. The first minute excludes rerolled and single-card hands. Lost to upgrade counts passes in favour of an upgrade, path or evolution.
* **Exploration** compares acquisition in the last eight runs. A pick takes priority over an earlier pass. No offer means there was no acquisition opportunity, including when the ship did not carry the item or it started equipped. Check Choices for upgrades. Keep prescribed seed routes separate from free play when drawing conclusions.

## Compare the support prototype

Run the fixed suite for a controlled comparison. Use a local playtest file as `PROFILE` for full rounds on the same settings.

```sh
dotnet build tools/Balance -c Release
runner=tools/Balance/bin/Release/net10.0/Balance.dll
out=tools/Balance/bin/synergies
mkdir -p "$out"
dotnet "$runner" synergy 64 1001 > "$out/field.jsonl"
dotnet "$runner" match "$PROFILE" 3557 64 > "$out/full.jsonl"
python3 -B tools/Balance/report.py --source simulation --out "$out" "$out/field.jsonl" "$out/full.jsonl"
```

The 74 fixed scenarios use the arsenal timing on Pocket, balanced and evade pilots, one weapon and named supports. The standalone evolved weapons are controls. In a live draft, each evolution requires its passive. Open `index.html` for the support and matched-draft tables. `effects.csv` includes paired deltas and standard errors. Player and matched logs also have `rounds.csv`. Pull damage counts only enemies drawn in from outside the original blast. Marked hits count missile contacts and Hunter hits on a marked target, including hits that might have landed without the mark. Older logs default to zero for these new counters.

## Reproduce the December baseline

Use revision `1a439ad` for the original combat rules with the seeded runner. The prototype adds a weapon and changes the counts below.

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

These suites run at 60 Hz on a 480×270 field with Classic steering and auto-fire. Drafts run the full sector length. Fixed trials keep a single 300 s stage. The two field suites stop with ReturnEarly to preserve that ramp. In arsenal, support and boss, invulnerability prevents contact and the game stays at level 1. Only draft has natural level-ups. The fixed suites raise the XP threshold but still count gained XP. Skip survival comparisons for invulnerable trials and use collected ore for field tests.

Tracking leads the target and never dodges. Balanced prioritises predicted close approaches except on ramming and anchored hulls. Evade coasts with occasional thrust when safe and never aims deliberately. Collect prioritises nearby drops over aiming. Slow updates every 15 ticks and omits leading. None is calibrated to human skill. Trials share an initial seed. The order of later combat events can diverge.

Draft priorities use the named passive whenever offered, then evolution, then owned weapon, new weapon and other cards. Aimed and auto prioritise their category over ordinary weapon upgrades, favour evolutions and break ties randomly. Aimed includes forward blaster, spread and beam families, including their branches. Auto includes all others. This coarse preference does not capture the difference between Sweep and Lance. Use the path tests for that. The independent policy RNG does not consume game RNG.

## Play a seed against the bot

Fly to an unlocked wormhole. **Hold Launch for half a second** to depart. A short tap never launches. For a specific run, tap **Tap to set seed** in the flight prompt, enter a number from 0 to 2147483647 or use **Last**, then choose **Set**. The number replaces the prompt until departure. **Back** deletes one digit at a time and closes an empty keypad without changing the queued seed. **Random** followed by **Set** clears the selection. The keyboard or gamepad Back action at the wormhole opens the keypad.

A seed applies to one new round. Rewards, upgrades and saves work normally. Desktop also accepts `--round-seed 3557` independently of `--lockstep`.

For the December Pocket comparison, use **High Risk**, Starting Cache 3 and seed **3557**. The cache offers level 2 Seeker Missiles and level 2 Beam Laser. Keep the controls, playfield and permanent upgrades the same between runs. Try Beam Laser first. The bot picked Beam Laser, Beam Laser, Lance, Heavy Rounds, Beam Laser, Chain Arc, Chain Arc, Cargo Hooks and Mining Beam through its first evolution. Try Seeker Missiles on the repeat. This seed was chosen to make both builds available. Draw conclusions about overall balance from a broader sample.

To prepare an opening in advance, use a previous local player log as the settings profile. The runner reads the last player round in the file and uses the current game code and data. It reproduces the ship, sector, permanent levels, canvas dimensions, control scheme and initial auto-fire setting. Use the same build and tuning for the actual comparison. In manual mode the bot holds fire during flight.

```sh
dotnet build tools/Balance -c Release
runner=tools/Balance/bin/Release/net10.0/Balance.dll
out=tools/Balance/bin/seed-3557
mkdir -p "$out"
dotnet "$runner" match "$PROFILE" 3557 > "$out/bot.jsonl"
dotnet "$runner" match "$PROFILE" 3621 12 90 > "$out/warp-90.jsonl"
python3 tools/Balance/report.py --source simulation --seed 3557 --out "$out/bot" "$out/bot.jsonl"
python3 tools/Balance/report.py --source player --seed 3557 --out "$out/player" "$PLAYTEST"
```

Set `PROFILE` to the reference player JSONL and `PLAYTEST` to the new player JSONL. An optional count after the first seed runs consecutive seeds. On Pocket, `match` plays five full rounds per seed. The original `rack` and `beam` strategies retain their old priorities. The `salvo`, `siege` and `echo` strategies prioritise Swarm, Torpedo and Lance respectively with the same defensive and starter priorities. Other hulls use the ordinary weapons-first pilot. The bot uses the real card offers without rerolls. Matched flights restore fitted Ship and Hold Modules from the recorded starting loadout. Check the actual builds in **rounds.csv**, which keeps each attempt separate. The aggregate player report groups selected seeds separately from random rounds. Earlier logs without seeds remain readable and are excluded when filtering by seed.

The seed fixes the opening field and independent card stream. Identical choices with the same eligible pool and rerolls give the same offers. Choices change the eligible pool. Steering, kills, pickups and combat consume different random draws and change later encounters. A seed cannot replay another pilot's inputs. Background saves preserve stream positions. Restored runs still lack complete telemetry.

The optional fourth argument after `match` starts charging warp at that round second. The pilot keeps flying during the charge and can die before reaching home. `WarpAt` is zero for a full attempt. `AffordableFirstLevels` counts distinct starter upgrades the banked payout alone funds using the game's cheapest-first rule. It assumes a fresh tree and excludes previously banked ore.

See the [single-hull playtest](../../docs/ship-loss-playtest.md) for the profiles, results and shop recommendation.

## Record on iPhone

Install a signed development build with `tools/build-ios.sh --playtest --out <dedicated-output-directory>`. The script replaces its output directory, so use a new, dedicated path. The corresponding MSBuild property is `-p:PlaytestTelemetry=true`. The regular build omits recording and the playtest file-sharing settings. Only distribute recording-enabled builds to testers who agree to local logging.

Start a new round normally. The app adds one line after a death, a completed round or an early return. Find the file after the first recorded result under **Files → On My iPhone → Pocket Space → Playtests → player-<build>.jsonl**. The app writes locally and never uploads logs. Use an ordinary build to stop recording.

The iPhone playtest also writes a separate `partial-<build>-<run-id>.json` at launch, every five seconds of round time, after picks and rerolls, on backgrounding and on orderly exit. Each atomic replacement keeps the latest checkpoint readable through an interrupted write. An unexpected stop can lose play since the last successful checkpoint. A partial may still be live and does not count in win rates or the tracker. A normal finish publishes the result before removing that attempt's checkpoint. Match by `Round.RunId` because a seed can have many attempts.

Backgrounding saves the playtest history alongside the game snapshot in `run.playtest`. Resume Run checks that it matches the saved simulation and continues that attempt, including earlier offers and picks. With a legacy save or missing history, later choices are still logged. The record remains partial with `MissingOpening`, `Start` and, once the round ends, `EndOutcome`. The game can resume even if the optional history is unavailable.

### Sync from a paired Mac

Run `python3 tools/Balance/sync_iphone.py --device "$DEVICE"` with the paired iPhone name or UDID. Add `--choices` to summarize the latest attempt's picks, passes, forced cards and rerolled offers. The command lists the app's Playtests folder once and downloads only changed or missing files. It never launches the game or changes the phone. A changed build log transfers as one file. The tool refuses to overwrite a divergent local history.

Finished exports go to `tools/Balance/bin/track/logs/` and checkpoints go to `tools/Balance/bin/track/partials/`. The summary reflects the files on the phone, including the most recent result of each kind. The local archive retains older exports and checkpoints. A finished record takes precedence over a checkpoint with the same run ID. Run the tracker separately when a workbook refresh is needed.

The iOS file includes the app version and build number. Keep each build separate. Pass the exported file to the same report command as desktop, for example `python3 tools/Balance/report.py --source player --out tools/Balance/bin/iphone-report path/to/player-123.jsonl`. For a manual copy of one build use the development app container.

```sh
xcrun devicectl device copy from --device "$DEVICE" --domain-type appDataContainer \
  --domain-identifier nz.drake.pocketspace --source "Documents/Playtests/player-$BUILD.jsonl" \
  --destination "player-$BUILD.jsonl"
```

For simulator QA, `SIMCTL_CHILD_POCKETSPACE_DEMO=1` on a playtest build uses a separate temporary save and writes `tmp/PocketSpaceDemo/demo-<build>.jsonl` at six times speed. The automated run is labelled demo and excluded from player reports. Do not set this variable for normal play.

## Record on desktop

```sh
mkdir -p tools/Balance/bin/playtest
dotnet run --project src/PocketSpace.Desktop -c Release -- --balance-log "$PWD/tools/Balance/bin/playtest/session.jsonl"
python3 tools/Balance/report.py --source player --out tools/Balance/bin/player-report tools/Balance/bin/playtest/session.jsonl
```

Use a dedicated, writable JSONL file per build. Launch without the flag to switch recording off. Inform playtesters and get their consent before asking for exported files. Neither platform logs player identity, keystrokes or device identifiers. A failed write reports an error and leaves the game running. One line is appended per ended round, including early returns and losses. A resumed round can carry its original decisions. Exclude partial histories from full-run comparisons. Each record contains the assembly version, which can be shared by uncommitted data edits. Keep separate builds and hot-reloaded sessions in separate logs.

`HoldCapacity` and `BaseCapacity` apply to each ore type. `HoldOverflow` counts units that could not fit aboard. `BaseOverflow` counts units lost to the bank limit after applying any survival rewards. A destroyed ship banks nothing. The legacy impact code `life` still denotes a destroyed hull so old and new logs can be compared.

Use `--source demo` for the autopilot, `test` for test switches and `simulation` for the runner. The report filters to the requested source, rejects mixed versions and duplicate simulation seeds, and never joins players across sessions. Player data yields CSVs only. Playtesters decide whether to share their files.

## Read the results

* **outcomes.csv** gives per-run means. Survival requires reaching the end. Win additionally requires High Risk and at least one cracked boss. Bosses counts all cracks. FirstEvolution is the round clock of the first successful evolution, blank on runs without one. CrackAt is mean round-clock time on successes. Breaks includes all causes. DPS uses actual HP removed by weapons, burns and fragments per second played, excluding volatile blasts and rams. The log retains those separately. Damage blocked by the Motherlode and armour is excluded. Overkill is excess post-armour damage. ContactPct uses connected projectiles divided by connected plus expired unhit. Unresolved shots at the cutoff are excluded. Beams, drones, chains and novas do not have projectile accuracy. HP/s counts crit bonuses in the originating hit.
* **effects.csv** gives mean within-seed differences and paired standard errors. Support and build trials subtract no support on the same hull, with the same permanent state. Draft priority subtracts weapons-first, except auto subtracts aimed. Interaction is both effects minus A alone minus B alone plus neither. A positive interaction can be mathematically multiplicative. Changes to percentages are percentage points.
* **minutes.csv** gives mean output per original run in each active minute, with zero contribution after a death. Its damage includes environmental and ram sources. The minute index starts at zero.
* **choices.csv** counts each offer by minute and includes the pre-decision build for device and desktop logs. Picked, Passed, Rerolled and Only are mutually exclusive. Only records a single available card. PickPct uses Picked divided by Decided and is blank when there were no competing offers. A null pick in the original log is a reroll. The result ID of a path or evolution is in the third field. Multiple choices in one run are correlated.
* **hands.csv** shows each offered card with time, prior build, run, hand, action and the card actually selected. **exploration.csv** groups those opportunities by run, item and stage and lists what won competing hands. Join to **rounds.csv** by Run in the same report directory. These detailed files are available for player and matched runs. OreDelivered and HaulerProgress track the first unlock. HaulerTrial is only for the earlier Support experiment. The Elite column in hands.csv marks the bonus hand, including any reroll of it.
* **elites.csv** lists the spawn time, active defences on arrival, weapon flag, defeat time, shield recoveries and time to kill. An empty defeat time counts as an unresolved encounter. FirstEvolution in rounds.csv uses all weapon families. The original five-minute profile can still supply the ship, controls and Workshop for a match. The game applies the current sector length. Artificial fixed-weapon trials run one stage with hunters disabled to avoid bonus cards changing the test loadout.
* **builds.csv** compares all runs still present at every full minute before the sector ends with a given weapon path, with and without a particular passive or mod by that point. A weapon's row marked any is the whole group. Ranks are pooled. Builds overlap. Player groups are split by hull, risk, controls, auto-fire, viewport and ten-level permanent progress bands. This reduces the advantage of being able to assemble more upgrades simply by staying alive longer. It cannot control for pilot skill. Treat any row with fewer than 20 observations on either side as sparse. Even larger player samples are associations, never a reason on their own to nerf a build.

Run the analysis checks with `python3 -B tools/Balance/test_report.py`. The actual round logs include the per-source counters, impact cause and lost protection, starting configuration, exact upgrades, decision history and final build. Iterating through them makes it possible to test hypotheses omitted by the summary tables.
