# Ship Feats for Pocket Space

All six Feats are enabled on the flight branch under [#14](https://github.com/DrakosGate/PocketSpace/issues/14). The Workshop and round summary show the next design and progress. Deliver Ore for Hauler. For later ships, return safely twice using different methods on any available Risk. The newest ship can also unlock the next design by beating High. Either route awards at most one ship per run.

Each hull starts at Low. To unlock Mid, finish Low with at least one boss cracked. Do the same on Mid to open High. A successful early warp can earn Feat progress. It never unlocks a difficulty. Previously recorded High wins retain access. Losing a ship leaves unlocks and Feat progress intact.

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

Deliver **200 Ore** from The Asteroid Belt to The Hold. One full shipment or several smaller trips count. Warping early works. The Workshop and summary show progress after the first delivery. Spending Ore at The Hold preserves progress.

Only Cargo accepted into storage counts. Exclude practice rocks at The Hold, overflow, completion bonuses, the Survivor Chest and Cargo lost with the Ship. No particular Support or minimum flight time is required.

A save with a qualifying delivery under the old two-method rule gets 100 Ore of progress, the minimum that rule guaranteed. Multiple methods on one delivery still earn a single credit. New logs record the accepted Cargo in `OreDelivered` and cumulative progress in `FeatProgress[0]`.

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
