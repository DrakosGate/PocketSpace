# Ship Feats for Pocket Space

All six Feats are enabled on the flight branch under [#14](https://github.com/DrakosGate/PocketSpace/issues/14). The Workshop and round summary show the next design and progress. Return safely twice using different methods, from any owned ship on any available risk. The newest ship can also unlock the next design by beating High. Either route awards at most one ship per run.

Each hull starts at Low. To unlock Mid, finish Low with at least one boss cracked. Do the same on Mid to open High. A successful early warp can earn Feat progress. It never unlocks a difficulty. Previously recorded High wins retain access. Losing a ship leaves unlocks and completed methods intact.

## What the early hands suggest

The first three Duo runs were on Pocket, High Risk, before the support pass. Two were guided comparisons on 3557. Across 104 hands, 97 resulted in picks and seven were rerolled. The following counts cover first acquisition opportunities, including cache offers. A rerolled hand contributes no passes. Repeated offers within a round are related.

| Card | Competitive offers | Picked | Offered before 60 s | Lost to an upgrade, path or evolution |
|---|---:|---:|---:|---:|
| Magnet Coil | 12 | 0 | 1 | 10 |
| Ore Yield | 12 | 0 | 3 | 9 |
| Mine Layer | 12 | 0 | 3 | 10 |
| Damper Field | 10 | 0 | 2 | 9 |

Heavy Rounds and Overcharge were taken in all three runs. A first-rank card arriving late competes with the next step of a working build. The sample is too small to attribute these passes to weak numbers.

In the first [#11](https://github.com/DrakosGate/PocketSpace/issues/11) run on 3593, the [suggested opening](support-playtest.md) covered the first seven hands, including Magnet Coil. The pilot then took four of seven Coil upgrades, reaching rank five over Heavy Rounds and Fragmenting on the final pick. Phase Shield, Heavy Rounds and Overcharge each won once over a Coil upgrade. The pilot triggered 55 gravity bursts, cracked the boss at 251.3 s and lost four lives. The reference pilot lost one on that seed. The route works, though the automation understated the cost of surviving this run. We still need to see whether a pilot chooses Coil unprompted.

Overcharge reached rank five **in all four runs**, including all five offers in the new build. Three runs used the old cooldown rule. Keep tracking the new rule separately. Compare later ranks against a compatible support in the same hand. For aimed builds, record whether a pilot keeps taking Damper Field after seeing the delayed hit, then compare lives lost and boss times with an autonomous build on the same seed. The only Damper offer on 3593 lost to a prescribed pick.

**First experiment.** On alternate fresh, unguided runs, show one compatible support in a non-guaranteed slot during the first minute. Keep the owned upgrade, path pairs and rerolls intact. Show the effect on the current loadout. Hold item stats constant. Compare first acquisition per exposed run, investment in a second rank, use of the effect, and reuse when the prompt is removed. Check whether this crowds out other first picks. If players try Mine Layer or Magnet Coil but do not use it again, inspect arming time, charge frequency and extra hits before raising damage. If the offered card rarely fits the available build, adjust offer timing or explain the pairing earlier.

## Hauler

**Freight contracts.** Bank at least 100 ore after carrying one of Magnet Coil, Ore Yield or Cargo Hooks for at least 45 seconds. Finish a second qualifying run with a different one. Two distinct methods across two rounds complete the Feat. A run can count once. If the player carries multiple methods, retain all eligible options so their next run can match whichever combination works. Record progress on return, including an early warp. The threshold counts cargo accepted at base. A chest or completion bonus cannot make up a shortfall.

After one qualifying Cargo Hooks run, the prompt asks for Magnet Coil or Ore Yield. The game preserves every eligible method on a multi-support return. A second run carrying just one of those methods can then form a valid pair. No practice loadouts or guaranteed support offers are enabled.

For old logs the report estimates eligibility from pick timing and total payout. Both 3557 runs would qualify with Cargo Hooks. The 3593 run banked 5,859 ore with Magnet Coil and would complete the Feat alongside either of them. These are experienced-player results. Early-game ore income still needs testing.

For an additional check, pair consecutive seeds from 3557 through 3620 using the 320 existing matched drafts. A pair qualifies if both runs have a candidate and their combined set contains at least two methods. Pairing the same strategy on both seeds yielded **1 of 32** for Swarm, **8 of 32** for Siege and **4 of 32** for Lance. Pairing Siege on the first seed with Lance on the second yielded **19 of 32**, and reversing the order yielded **18 of 32**. These pilots already seek different supports. This checks whether a second strategy can help, without estimating how many new players will change their behaviour.

## Other hulls

Each row offers three ways to demonstrate a theme. Complete two different options in separate rounds. These thresholds are playtest values. Telemetry records the target hull, the three counters in table order, a bit for each eligible method and whether the Feat completed.

| Ship | Theme | Matching options |
|---|---|---|
| Interceptor | Brief, precise attack runs | Destroy ten rocks with direct Charged bolts, Choke pellets or Lance ticks. Auto-fire counts. |
| Carrier | Delegate the fight | Destroy ten rocks with Hunters, Swarm or Cluster Mines. |
| Destroyer | Break a formation | Hit three targets in one Torpedo blast, Fork chain or Nova pulse. |
| Swordfish | Close approaches | Break five rocks within 45 px with Wide Fan, Ring or a forward gun. Avoid rewarding collisions. |
| Turret | Hold a position | Inside the 38 px centre circle, break ten rocks with Sweep, Mine Layer or Orbit Drones. |

See the [matched flight results](flight-playtest.md). Measure time to the second distinct method, qualifying offers seen, successful attempts and voluntary reuse after unlock. If a card is selected once to satisfy a contract and then abandoned, the Feat exposed the tactic but the support still needs work. The current save tracks a contiguous ship count, so out-of-order unlocks would need a separate migration.
