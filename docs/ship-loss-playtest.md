# Single-hull playtest

19 December 2026 · [PocketSpace #12](https://github.com/DrakosGate/PocketSpace/issues/12)

## What a pilot risks

Destruction ends the run immediately. The active hull, its Workshop equipment, every paint purchase for that hull and all cargo are lost. Banked ore, unlocked designs, mastery, fleet research, Ore Storage and other ships survive. A free Pocket is always available. The Workshop previews a missing hull without buying it. Hold to replace it with Iron from the shared reserves at The Hold.

| Ship | Stow per Ore | Replacement iron | With Salvage Crew III |
|---|---:|---:|---:|
| Pocket | 99 | 0 | 0 |
| Hauler | 198 | 80 | 56 |
| Interceptor | 99 | 60 | 42 |
| Carrier | 149 | 140 | 98 |
| Destroyer | 124 | 120 | 84 |
| Swordfish | 99 | 90 | 63 |
| Turret | 99 | 100 | 70 |

Salvage Crew discounts replacement by 10 percentage points per rank, up to 30%. Cargo Bays add 50 Stow per Ore before the ship multiplier, twice. Ore Storage raises the shared limit from 999 per Ore to 3,996 in three steps. Unlocking Ships adds no storage. Older saves pool all balances and retain any excess above the cap. Further deposits only fill available space. The survival bonus and chest are applied at base and count against that limit.

Mastery still requires a maxed tree to buy further ranks. Earned ranks remain active on a replacement. Each rank costs 32% more than the previous one before rounding. All hulls use the same mastery price curve so even the final rank fits a fully expanded bank.

## What the numbers say

The first fresh-save Duo run ended at 4:53, level 17, with one Motherlode cracked. The post-run bank held 291 iron, 50 copper, 30 silver, 11 gold, 7 crystal and 3 plasma. Those 392 units could fund eight different starter upgrades under the old rules. Hub pickups can contribute to banked iron. The save cannot reconstruct that run's missing draft history or exact pre-loss cargo.

Keep starter prices for the next playtest. On the new rules a successful early warp paid for two or three starter ranks. Destruction banked nothing. Test a return with iron full and a second attempt aimed at defeating the boss. Compare the next purchase, risk taken and ore left behind.

| Pocket profile | Old finishes | New finishes | Median payout on a new finish |
|---|---:|---:|---:|
| Fresh, Low Risk | 49/60 | 9/60 | 457 |
| Upgraded, Mid Risk | 60/60 | 27/60 | 657 |
| Upgraded, High Risk | 60/60 | 13/60 | 657 |

| Fresh Low Risk strategy | Reached The Hold | Median Ore on return | Mean ore per attempt |
|---|---:|---:|---:|
| Start warp at 1:30 | 39/60 | 117 | 73 |
| Start warp at 3:00 | 31/60 | 171 | 96 |
| Stay to 5:00 | 9/60 | 457 | 68 |

Each row uses seeds 3621–3632 and the five Pocket draft policies in `tools/Balance/MatchedRound.cs`. The playfield is 286 × 407 with directional steering and manual fire. The upgraded profile has a full Pocket Workshop and one rank per mastery. Both profiles omit fleet research. These are paired bot trials. The same seed can diverge once choices or collisions differ. Completion is surviving the clock, even if the boss escaped.

Elite contact and boss collisions each ended 18 of the 51 failed fresh attempts. Boss contact ended 37 of the 47 failed High Risk attempts. Check whether a human can see and dodge those approaches before tuning gun damage. Mid and High survivors often filled every stack. The next economy question is how much later stages reward the extra risk once the hold is full.

## What to inspect on Duo

* Start without equipment. At full hull a green dot sits on the left of the ship. After damage a curved meter shows the remaining fraction for 2.5 seconds. Earn Phase Shield and a plate to check the blue and yellow indicators. Gun hits and collision damage draw from the earned layers. A large rock still destroys a vulnerable ship.
* Tap an upgrade to inspect it. Hold the tile to buy one rank. Slide off to cancel. Repeat on Fleet, Mastery and Paint.
* Save in the middle of a draft, resume and finish. Check that the attempt ID stays the same and earlier decisions remain in the history. Compare `Collected`, `Banked`, `HoldOverflow` and `BaseOverflow` by outcome. A legacy resume with missing history is marked partial.
