# Flight progression playtest

19 December 2026 · [Flight controls and warnings](https://github.com/DrakosGate/PocketSpace/issues/13) · [Ship Feats](https://github.com/DrakosGate/PocketSpace/issues/14) · [Bosses](https://github.com/DrakosGate/PocketSpace/issues/15) · [Rewards](https://github.com/DrakosGate/PocketSpace/issues/16) · [Recovery](https://github.com/DrakosGate/PocketSpace/issues/17)

**Watch boss entry and contact first.** Boss contact ended 31 of 41 failed High Risk runs and 30 of 37 failed Mid Risk runs. A full shield cannot save the pilot from a boss. Before changing damage or healing, watch whether a player can read the incoming path, turn while coasting, then find a safe gap on a phone.

## Matched results

Each row uses the same 12 seeds, 3621 through 3632, with five automated Pocket drafting policies per seed. The field was 286 × 407, with directional steering and manual fire. Low uses a fresh save. Mid and High use a fully upgraded Pocket with one rank in each mastery and no fleet upgrades. Each attempt starts independently. The reference came from the single-hull build before flight progression. The candidate uses game commit `8195898`.

| Risk | Survived before | Survived now | All bosses cracked now | Median ore banked by survivors before | Median now |
|---|---:|---:|---:|---:|---:|
| Low | 9/60 | 16/60 | 19/60 | 457 | 341 |
| Mid | 27/60 | 23/60 | 23/60 | 657 | 747 |
| High | 13/60 | 19/60 | 19/60 | 657 | 897 |

All bosses can be defeated before a fatal hit in the last minute. Cracking at least one boss and surviving the timer clears that risk. The same seeds reproduce each build separately. Spawn timing, the card pool and encounters changed together, so the comparison does not isolate any one of them. The automated pilot cannot judge readability or thumb travel. Its drafting policies favour specific routes.

The Low bonus stayed at 10%. Mid now gives 25% and High 50% when the timer ends. At 99 units of each of six ores, the longer runs in The Belt pay 747 and 897 with the three-unit chest, assuming room at The Hold. This separates the payouts. Shorter trips still look more efficient per minute. Keep a close eye on whether the ship unlock and extra payout justify staying after the hold fills.

## Recovery

Repeat the same 60 High attempts with Repair Bots rank three as the only extra purchase. Average repair was 25.7 hull HP per attempt. Survivors increased from 19 to 20. Both sets lost 31 ships on boss contact. Keep 0.25 HP/s per rank after six quiet seconds as a starting point.

In the three main profiles, Life Steal appeared on a hand with a recorded choice in 95 of 180 runs. Eleven runs took it. It restored 267.1 HP in total. The five policies predate the new support. A player's voluntary picks and passes will be more useful for tuning its appeal. Compare actual healing, missing HP at first offer and the competing pick before changing the cap.

## Hauler on a fresh save under the previous rule

| Plan | Returned safely | Median ore on return | Earned a qualifying method |
|---|---:|---:|---:|
| Start warp at 90 s | 42/60 | 112.5 | 4/60 |
| Start warp at 180 s | 33/60 | 175 | 15/60 |
| Finish Low | 16/60 | 341 | 7/60 |

These results used the previous requirement of two 100 Ore deliveries with different Supports carried for 45 seconds. The current [Hauler Feat](ship-feats.md#hauler) counts 200 Ore delivered to The Hold across safe returns. Measure accepted Cargo separately from total payout on the next playtest.

## Controls and warnings in The Belt

Brake is the large square at bottom right. Auto Fire sits to its left. Hold the smaller diamond above Brake to escape. The guns fall silent on return to The Hold. The next launch restores the Auto Fire setting for The Belt.

Red chevrons mark the exact edge where a rock enters. Width indicates size and brightness increases on approach. Wrapping rocks warn at the opposite edge. Comets make one pass. Check the tips against the actual entry, including near the controls.

The summary separates Stow, Bonus and Banked Ore. On Low Risk, 99 Iron in Stow earns 10 more on completion, for 109 Iron at The Hold if storage permits. Only the 99 delivered counts toward Hauler.

## First human checks

1. Try an unguided Low run. Check whether the launch prompt, Brake and the next Feat are discoverable. Record any accidental thrust or seed edits.
2. On a damaged ship, watch the left hull arc and the right shield arc during a quiet stretch. A full layer should leave one dot. After a resume, verify the shield continues from the saved value.
3. For an aimed comparison, use the same seed and upgrades twice. Hold Brake to turn without thrust and line up Charged, Choke or Lance while drifting. Check that letting go restores thrust with the stick still tilted. Try a free-moving automatic route in the other run. Record the first boss contact, missed warnings and any awkward simultaneous presses.
4. On Mid, watch the safe lane between Splitjaw's shots. On High, check whether the Crown's three lanes remain readable over the HUD. The [evolution actives](evolution-actives.md) are still a design proposal.

Use the [balance runner](../tools/Balance/README.md) with `match <profile> 3621 12`, appending `90` or `180` for the extraction checks. Keep the automated records separate from the player's four historical runs in the workbook.
