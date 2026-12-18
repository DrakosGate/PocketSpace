# Support playtest · first playable pass

> Historical build for #11. The [current elite playtest](elite-playtest.md) uses a different evolution requirement. On 3593 the first six picks remain valid. Siege requires maximum Heavy Rounds and at least one minute of flight.

**Try Pocket on High Risk with Starting Cache 3.** Hold Launch at the wormhole for half a second and enter **3593**. Use Directional controls and auto-fire to match the reference settings. Take the following seven picks without rerolling.

1. Seeker Missiles from the cache, then Seeker Missiles again
2. Torpedo, then Heavy Rounds
3. Seeker Missiles to reach level five
4. Magnet Coil, then Siege Torpedo

Collect the turquoise spark drops. Six lit pips under the ship mean the next impact away from the ship will draw rocks together. Look for the second ring catching fragments. On the same seed the reference pilot used 46 gravity bursts, broke 3,137 targets, cracked the boss at 248.8 s and finished with one life lost. The opening was selected for access to the combo. The pilot's flight path and later choices affect the outcome.

For a comparison, repeat the seed with Seeker → Seeker → Swarm and prioritise Overcharge. Keep auto-fire and Phase Shield priority consistent. To try aimed fire, take Beam Laser from the same starting cache, choose Lance and look for Damper Field and Cargo Hooks. Try turning away immediately after connecting. In particular, watch for moments when you still feel obliged to keep aiming instead of dodging.

## What the cards do

| Decision | How to use it |
|---|---|
| Torpedo with Heavy Rounds | Pass up to two small interceptors on the way to a target. At level five, take Siege Torpedo. Overkill powers a delayed blast that catches fragments and skips boss parts. |
| Torpedo with Magnet Coil | Choose a route through ore. Each rank extends the pull by 4 px, starting at 44 px. The charge waits through close impacts and locks for three seconds after use. |
| Swarm with Overcharge | Keep pressure on scattered targets. Swarm Rack now fires six missiles per salvo. All percentage fire rate upgrades add together. Five Overcharge ranks give 1.40× ideal rate. Projectile limits still apply. |
| Direct hits with Damper Field | A bolt, pellet or forward beam plants a delayed burst. Turn away to dodge. Sweep, bounced shots and autonomous fire cannot prime one. Auto-fire on a forward gun works. |
| Turn Servos | Point at the priority target to guide missiles and Hunters for 1.25 s. A direct break of a large rock passes the mark to one child. Turn Servos also unlocks Gatling Pulse on Pocket. |

The [current rules](../GDD.md#82-passive-ship-upgrades-in-round-stack-to-max-level-5) give the limits. The [original design](support-synergies.md) includes ideas still awaiting trials, including more ways to spend ore and alternative defensive builds.

## What changed in testing

The [December baseline](balance-baseline.md) showed a large cost to aiming while dodging. Two subsequent player runs on 3557 reinforced the concern. The Swarm Rack run lost one life and the Mining Beam run lost five. The runs differed in auto-fire, defence and other picks, so they motivated the test without establishing a cause.

The fixed suite compares combat revision `1a439ad` to `dd4dbe0`. It ran the same 90 seconds of Mid Risk on Pocket, with invulnerability, fixed levels and no Workshop, for 64 seeds starting at 1001. The old build ran 3,968 trials and the prototype ran 4,736. Effective damage per second excludes overkill, rams and volatile explosions. These rows use level five unless evolved.

| Weapon and steering | Old, alone | New, alone | New, Overcharge 1 | New, alternative 1 |
|---|---:|---:|---:|---:|
| Torpedo, balanced | 2.39 | 4.07 | 4.39 | **4.53** Magnet Coil |
| Siege, balanced | — | 8.09 | 8.64 | **8.83** Magnet Coil |
| Swarm, balanced | 4.44 | 4.44 | **4.76** | 4.56 Heavy Rounds |
| Swarm Rack, balanced | 13.70 | 10.04 | **10.93** | 10.06 Heavy Rounds |
| Charged, evading | 3.36 | 3.36 | 3.36 | **3.92** Damper Field |
| Choke, evading | 1.49 | 1.49 | 1.58 | **1.87** Damper Field |
| Lance, evading | 2.08 | 2.08 | 2.23 | **2.37** Damper Field |

Standalone evolutions are artificial controls. The first 32 seeds informed tuning, so the averages include tuning seeds. Small gaps need replication. The Coil gain on balanced Torpedo was 0.46 HP/s over no support, with paired standard error 0.05. Heavy Rounds improved it by only 0.08 HP/s. The proposal's target of two independent 15% improvements remains open.

The broader checks covered 9,312 arsenal trials and 1,440 boss trials across the available weapons. In 32 Pocket seeds, level three Seeker dealt 2.01 HP/s. Level four Torpedo reached 3.13 and Swarm 3.35. In isolated High Risk boss tests, level five Torpedo cracked the boss 32/32 times, Swarm 0/32, Siege 32/32 and Swarm Rack 27/32. These are invulnerable single-weapon tests from 210 to 300 s.

## Full drafts with Duo settings

The runner played five priorities across seeds 3557–3620, using the second Duo run's progression, High Risk, 286×407, Directional steering and auto-fire. These three priorities share the same rules for defence and starter upgrades. Each row includes all 64 seeds, even when cards for the target evolution never appeared. A win requires both the boss and survival.

| Priority | Wins | Target evolved | Mean lives lost | Effective HP/s | Mean banked ore |
|---|---:|---:|---:|---:|---:|
| Swarm, Overcharge, Heavy Rounds | 62 | 32 | 1.66 | 32.62 | 2,550 |
| Torpedo, Heavy Rounds, Magnet Coil | 61 | 31 | 1.86 | 33.29 | 3,122 |
| Lance, Cargo Hooks, Damper Field | 56 | 29 | 2.69 | 44.50 | 5,183 |

The two historical priorities were also retained for comparison. They use different defensive preferences. The one-win gap between missile strategies gives little reason to rank them. Aimed fire delivered more damage and cargo while costing more lives. The next question for touch play is whether the delayed burst creates enough time to dodge. Check deaths and shield use alongside damage. Monitor Torpedo's boss advantage and how often Heavy Rounds earns a pick before the evolution.

[Reproduction commands and log fields](../tools/Balance/README.md#compare-the-support-prototype) cover both simulations and local recording. Live playtest logs stay on the phone until copied. Start a fresh round for a complete log. A resumed round lacks the earlier decision history.
