# Elite playtest

[Issue #12](https://github.com/DrakosGate/PocketSpace/issues/12) · gameplay commit `8a9e190` · iOS playtest build `2612191018` with progress reset

## Start fresh if you want to test progression

From Home Base open **Pause → Settings → Reset Progress**. The confirmation defaults to **Cancel**. Confirming resets all ore banks, Workshop levels, paint, ship unlocks, statistics and the queued seed. The game starts again with Pocket, keeping controls, preferences and local playtest files. This cannot be undone. The comparison below uses a developed save with Starting Cache 3.

## A two-minute comparison

Hold Launch on High Risk. Use **3626** with Pocket, Starting Cache 3, Directional and auto-fire. Both routes start with level two Seeker Missiles. Check the first hunter at 1:00 and the shielded gunner at 2:00. You can warp home after either encounter.

* **Piercing route.** Take two Pulse Blaster upgrades, Turn Servos, Chain Arc, Piercing, Charged, two more Piercing ranks, Seeker, Torpedo and the last Blaster rank. The reference pilot defeated the first hunter in **5.0 seconds**.
* **Rate route.** Take one Pulse Blaster upgrade, Overcharge, Turn Servos, Chain Arc and Phase Shield, then prioritise Overcharge. The reference pilot had Overcharge at rank five before the first hunter. It took **21.8 seconds** to defeat that hunter.

This seed was selected for the contrast. The two openings differ in several ways. The timing gap belongs to the complete drafts. Changing picks, rerolls or the Workshop can change which cards appear. Pay attention to how long you can safely keep aiming, whether the yellow bar makes Piercing worth a slot and whether you can read the shot warning while steering.

## Encounter rules

| Risk | End | Motherlodes arrive |
|---|---|---|
| Low | 5:00 | 4:00 |
| Mid | 10:00 | 4:00 and 9:00 |
| High | 15:00 | 4:00, 9:00 and 14:00 |

Each boss gets the last minute of its stage. Unbroken bosses withdraw without a reward. The ship, loadout, cargo and current lives continue. Unlocking the next hull still requires surviving High Risk with the newest hull and cracking at least one Motherlode. Feats remain a proposal.

* **Hunters** pursue at 1:00, 2:00 and 3:00 within each stage, with at most two active. The first closes for contact. Gunners keep their distance. The three stages give hunters 85, 165 and 245 hull. Each kill grants one bonus choice without changing XP or level.
* **Yellow armour** reduces each hit by 1.5 until the 40-point plate breaks. Weak hits still wear it down. Piercing bolts, pellets and beams remove plating at four times raw damage.
* **Blue shields** absorb 40 damage and take 40% damage from beams, chains and pulses. They block burning, chilling, marking and priming. Three quiet seconds start recovery at six points per second, even from empty. Later hunters can have both layers. Shields take the hit first.
* **Enemy fire** locks direction for 0.85 seconds before launch. Look for four short dashes, then a coral bolt. Shots fly straight, leave at the edge and stop at the first rock. Rocks destroyed by enemy shots grant no rewards or fragments. Gunfire and pellets intercept bolts. At most four hostile bolts can be active.
* **Ship bars** show shield in blue, armour in yellow and hull in green. Gun hits cost 24 from a hunter or 32 from a boss. Pocket starts with 24 shield, 20 armour and 100 hull. Hauler has 45 armour and 135 hull. Shields recover four points per second after six quiet seconds. Armour and hull reset on respawn.
* **Rocks** use the existing separate Phase Shield charges and armour plates. An unprotected Pocket loses a life on a small rock. A Hauler starts each life with a collision plate. A large rock destroys any vulnerable ship, even through a plate, charge or head-on ram. The director avoids placing a new rock on the ship across a wrapped edge.
* **Torpedo and Siege** reacquire the highest current hull HP on each steering step. Larger radius then shorter distance decide ties. Protected cores and offscreen targets are excluded. The other Seekers still follow Turn Servos marks.
* **Evolution** requires the correct path, the maximum weapon rank and the partner's actual maximum rank. Cargo Hooks has only one rank. A one-minute minimum also excludes early evolutions from fast drafts. This supersedes the seven-pick Siege opening on 3593.

## Results on new seeds

The local balance runner played seeds 3621–3632 with each of five draft policies on High Risk, using the 286 × 407 playfield, Directional controls and auto-fire. The same pilot played each set with the recorded Workshop settings and with no permanent upgrades. The two endpoint profiles cover 120 runs, including failed drafts. Each row describes a draft priority. Some pilots never received their preferred weapon or evolution.

| Draft priority | Upgraded finishes | Fresh finishes | Upgraded lives lost per run | Median elite kill time, upgraded | Median elite kill time, fresh |
|---|---:|---:|---:|---:|---:|
| Rack | 12/12 | 1/12 | 1.83 | 8.4 s | 14.6 s |
| Beam | 12/12 | 1/12 | 1.17 | 7.6 s | 15.7 s |
| Swarm | 12/12 | 1/12 | 1.42 | 10.3 s | 19.0 s |
| Siege | 12/12 | 2/12 | 0.83 | 7.5 s | 16.3 s |
| Lance with Damper priority | 12/12 | 1/12 | 1.92 | 7.8 s | 12.1 s |

All 60 upgraded runs cracked three bosses and defeated all 540 hunters. The fresh pilots finished six runs and defeated 285 of 301 hunters they encountered. Medians include defeated hunters only. Survival is saturated for the upgraded pilot. The gap between profiles reflects the entire Workshop, including extra lives and starting choices. This does not isolate a single upgrade. No pilot evolved in the first minute.

**Permanent defence is the strongest lead.** Two additional sets of 60 runs used the same seeds, pilot and combat rules. With only Starting Cache 3, 11 of 60 finished. Adding Spare Parts 3, Phase Shield Core 3 and Respawn Shielding 3 raised that to 60 of 60. The group still lost 146 lives across those 60 runs. The full Workshop lost 86. These four profiles cover 240 simulated runs in total.

Test the three defensive upgrades individually before changing them. With the current tuning, the extra survivability can hide differences between weapons. In player runs, compare lives lost, first evolution, time to kill by defence, incoming gun hits and passes over Piercing. The simulation pilot already steers toward targets and reacts every frame. Human aiming and phone readability still need a playtest.

The [balance tools](../tools/Balance/README.md) produce the per-hand, per-elite and whole-round reports. Keep player exports separate from simulation logs. Earlier Duo rounds used a shorter ruleset.
