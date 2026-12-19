# Pocket Space balance review · 18 December 2026

**Recommendation** — Keep the high ceiling of accurate fire. Give players ways to turn a brief window of good aim into damage while they dodge. Preserve Swarm as coverage and Torpedo as a heavy weapon. Move the first meaningful interaction forward to the first relevant support pick.

This review covers gameplay at `9da4702`. There are 126,592 simulated runs in 2,807 scenarios and **no observations from human players**. The [proposed rules](support-synergies.md) are awaiting review. The [runner and report instructions](../tools/Balance/README.md) reproduce the measurements. All distances use canvas pixels.

## What aiming costs

The Pocket has one facing for both propulsion and guns. A player turning to escape gives up the opportunity to keep a Lance on target. Chain Arc spends no cooldown until a target is available. A blaster can send its entire live projectile allowance into empty space.

The table gives mean effective HP removed per second with a single level 5 weapon, 64 seeds per cell. All pilots auto-fire. Tracking turns toward targets without dodging. Balanced also dodges. Evade never turns to aim. Collect pursues nearby drops when safe. Slow samples steering four times per second. Bracket these as different control priorities, with no assumption that any one represents an average player.

| Pocket path | Track | Balanced | Evade | Collect | Slow | Evade as share of track |
|---|---:|---:|---:|---:|---:|---:|
| Lance | 17.91 | 16.41 | 2.12 | 8.42 | 14.28 | 12% |
| Twin | 10.63 | 9.95 | 3.87 | 6.82 | 7.63 | 36% |
| Charged | 9.57 | 8.63 | 3.31 | 5.26 | 5.90 | 35% |
| Choke | 4.22 | 3.55 | 1.60 | 2.05 | 2.24 | 38% |
| Sweep | 5.07 | 4.80 | 4.27 | 4.51 | 4.63 | 84% |
| Fork | 6.86 | 6.92 | 6.77 | 6.89 | 6.79 | 99% |
| Hunters | 5.04 | 5.00 | 4.82 | 4.91 | 4.96 | 96% |
| Swarm | 4.47 | 4.49 | 4.42 | 4.45 | 4.45 | 99% |

**The ranking reverses when steering becomes scarce.** In a second test the Pocket had a level 3 Blaster and two level 5 secondaries, with normal deaths at fixed level 14 pressure from 2:00 to 5:00 on Mid Risk. Both builds cost 12 weapon picks. No supports. Each row uses 64 matched seeds.

| Steering | Lance + Choke HP/s | Fork + Hunters HP/s | Lance + Choke survival | Fork + Hunters survival |
|---|---:|---:|---:|---:|
| Balanced | 23.35 | 19.38 | 10/64 | 8/64 |
| Collect | 15.55 | 17.48 | 13/64 | 3/64 |
| Evade | 6.11 | 16.92 | 28/64 | 13/64 |

With evasive steering the automatic pair gives 2.77× the output. Its survival was lower. The distinction matters because destroying large rocks creates smaller hazards and changes spawn pressure. This experiment cannot isolate why survival differs. In ordinary Mid Risk drafts the balanced pilot won the damage comparison by favouring aimed weapons (11.24 vs 9.21 HP/s), while survival was essentially tied (11 vs 12 of 96). A blanket aimed damage increase would disproportionately reward pilots already landing shots. Test shot timing and the value of one accurate hit first.

## Where individual upgrades lose value

Mid Risk numbers below are isolated, balanced steering, fresh hull, 64 seeds per weapon level. The last column counts boss cracks in 64 **invulnerable** High Risk trials. It measures ability to break the Motherlode in time, with survival held constant. The two numbers in each cell follow the printed path order.

| Pocket weapon | Paths A / B | L3 HP/s | L4 A / B | L5 A / B | Evolved HP/s | Boss A / B |
|---|---|---:|---:|---:|---:|---:|
| Blaster | Twin / Charged | 5.89 | 8.90 / 7.04 | 9.95 / 8.63 | 15.13 | 64 / 64 |
| Spread | Wide / Choke | 0.92 | 1.41 / 2.76 | 1.79 / 3.55 | 11.97* | 2 / 64 |
| Drones | Ring / Hunters | 0.62 | 0.63 / 2.65 | 1.04 / 5.00 | — | 0 / 5 |
| Seeker | Swarm / Torpedo | 2.00 | 3.34 / 1.98 | 4.49 / 2.40 | 13.77 | 0 / 41 |
| Beam | Sweep / Lance | 3.20 | 1.97 / 9.84 | 4.80 / 16.41 | 24.18 | 7 / 64 |
| Mines | Field / Charge | 0.59 | 1.36 / 1.03 | 1.60 / 1.22 | 7.66 | 0 / 1 |
| Chain | Fork / Overload | 3.02 | 5.27 / 4.89 | 6.92 / 5.29 | 21.37 | 39 / 22 |
| Nova | Repulsor / Chain Nova | 0.72 | 0.76 / 1.75 | 0.97 / 2.96 | 5.57 | 0 / 57 |

\* Flak Cannon was added after this review. Measured later with the same arsenal and boss trials (Pocket, 32 seeds from 101): 11.97 ± 0.16 HP/s balanced, between Siege Torpedo (11.01) and Gatling Pulse (14.94) on that run, with 12.73 tracking, 9.60 slow, 8.75 collecting and 5.48 evading (Gatling 4.98). It cracked the boss in 32/32 invulnerable High Risk trials at 21.46 HP/s (Gatling 20.32, Choke 8.20).

Evolutions were equipped directly without their gate passive to isolate the weapon. All six cracked the boss in at least 62/64 trials. Mining Beam averaged 1,162 ore in 90 seconds against Lance's 227. Storm Coil and Swarm Rack combine high damage with independent targeting. Test those three as potential outliers when making builds easier to assemble. Ring, Repulsor and Charge need defensive measures as well as damage. Even Torpedo + Charge survived 22/64 balanced Mid Risk build tests despite dealing only 10.22 HP/s.

### Why Torpedo disappoints

At level 5 it launched 35 times per 90 seconds and connected 34.08 times on average. Of 795.5 post-armour damage across all blast targets, **579.2 was wasted**. That is 72.8% overkill. Its 2.40 HP/s is barely above level 3. The explosion snapshots its targets before splitting rocks, so children escape it. The nearest-target rule can therefore spend a large warhead on a fragment.

Across 32 paired seeds, max Heavy Rounds changed Torpedo by −0.004 ± 0.024 HP/s, Critical by +0.037 ± 0.055, Incendiary by −0.007 ± 0.011 and Fragmenting by −0.015 ± 0.059. Here and below ± is one paired standard error. Extra damage has very little work to do. By comparison, Incendiary added 2.36 ± 0.06 to Swarm. Torpedo already has a useful specialist role against the boss, averaging a crack at 4:48 when successful. Both branches currently evolve into the same rack of eight small missiles, eliminating that choice. For Torpedo, 97.4% of launches connected by the cutoff. Excluding shots still in flight gives the report’s 98.2% contact rate.

### Cooldown, hit frequency and hidden limits

Mean HP/s **added** by each total Overcharge rank over zero, 32 paired seeds per path. Each column is cumulative.

| Path | L1 | L2 | L3 | L4 | L5 |
|---|---:|---:|---:|---:|---:|
| Twin | 0.21 | 0.21 | 0.52 | 0.52 | 0.45 |
| Torpedo | 0.22 | 0.34 | 0.67 | 1.02 | 1.37 |
| Swarm | 0.39 | 0.79 | 1.21 | 1.93 | 2.85 |
| Fork | 0.61 | 0.79 | 1.70 | 2.41 | 3.39 |

Overcharge helps almost every uncapped weapon and opens two Pocket evolutions. Five ranks shorten the interval to 60%, equivalent to 67% more ideal cycles. Fast Loader leaves 35% of the original interval when combined with those ranks. The Interceptor can reach 10% with Fast Cyclers and Targeting CPU. Real returns vary with the 60 Hz step, live bullet and mine limits, burst duration, beam downtime and target availability. With the permanent loader maxed, adding five Overcharge ranks took Fork from 8.95 to 16.34 HP/s and Twin from 10.53 to 10.37. A card preview of nominal cooldown alone hides that distinction.

* **Multipliers reinforce volume.** With both Heavy Rounds and Overcharge maxed, Swarm gained 5.23 HP/s. Of that, 1.10 ± 0.08 was beyond the sum of their separate gains. For Torpedo that interaction was 0.03 ± 0.03. This four-way comparison measures an extreme stack.
* **Ricochet is a major outlier.** Rank 3 added 7.74 ± 0.28 HP/s to Twin, 10.43 to Stream, 9.93 to Salvo and 15.63 to Quad. It added only 0.27 to Choke. Its first hit still requires aim. Keep a reward for accuracy while testing a damage falloff on later bounces. Piercing added 0.95 to Twin and 0.02 to Choke.
* **Mod roles differ.** Level 3 Incendiary nearly doubled Wide (+1.74). Cryo slowed targets but changed Twin by −0.39 HP/s. Evaluate it by hits avoided. Magnetised added 405 ore on Twin, with zero extra XP. Its global ore pull overlaps Cargo Hooks and Mining Beam. Critical and Fragmenting need tests by hits and wasted damage, especially on large single shots.
* **Impossible and capped cards.** The Carrier has no bolt or pellet source for Piercing or Ricochet. The anchored Turret skips the movement code that consumes Damper Field. Prioritising Damper on it lost 15.6 ± 3.7 survival points versus weapons first. Picket reaches eight drones with one Drone Bay rank at level 5, so rank two currently adds none there.

## What happens with normal draws

All 96 seeds per row start on a fresh Pocket in Mid Risk. Each strategy prioritises the named card when offered, then evolutions and weapon upgrades. The weapons row gives the common control. Counts include runs in which the preferred card never appeared. Ore is total units banked, including death losses and bonuses.

| Priority | HP/s | Survived / 96 | End level | Banked | Evolutions / run |
|---|---:|---:|---:|---:|---:|
| Weapons | 10.94 | 9 | 14.36 | 300 | 0.15 |
| Overcharge | 11.91 | 7 | 13.91 | 256 | 0.68 |
| Heavy Rounds | 10.74 | 10 | 14.56 | 300 | 0.04 |
| Magnet Coil | 10.48 | 11 | 15.42 | 407 | 0.16 |
| Prospector | 10.21 | 8 | 15.09 | 270 | 0.08 |
| Cargo Hooks | 10.55 | 12 | 14.23 | 445 | 0.12 |
| Ore Yield | 9.96 | 11 | 14.39 | 348 | 0.07 |
| Engine Tuning | 10.74 | 15 | 14.72 | 329 | 0.11 |
| Turn Servos | 10.25 | 9 | 14.68 | 298 | 0.07 |
| Damper Field | 9.86 | 9 | 14.23 | 281 | 0.07 |
| Spare Part | 11.37 | 27 | 15.34 | 445 | 0.09 |
| Phase Shield | 11.45 | 44 | 15.86 | 549 | 0.15 |
| Uniform random | 7.07 | 27 | 14.50 | 558 | 0.00 |

**Magnet Coil has a visibility problem as well as a build problem.** Its priority gained 1.05 ± 0.33 levels and 107 ± 45 banked ore over weapons first. Its direct damage contribution was zero. Adding unconditional damage risks compounding an already productive economy. Give it a situational conversion of pickups into control.

**Phase Shield is the stronger survival concern.** Its priority gained 36.5 ± 4.9 survival points. In the independent fixed builds, one charge and recharge raised survival by 33–55 points across all seven balanced Mid Risk pairs. The Overcharge difference of −2.1 ± 3.3 points is inconclusive. Of the 65 evolution picks under Overcharge priority, 60 were Gatling Pulse. Uniform random took zero evolutions. A design that comes alive only at evolution will be invisible to many builds.

## Hull and progression audit

Uniform random cards, balanced pilot, 96 runs per cell. Low and Mid show survival percentage. High shows the percentage that both cracked the Motherlode and survived. Each pair is **fresh / maximum** permanent progress including mastery and Mothership. Output values in the findings column use the isolated Mid Risk weapon trials. These are stress tests for one controller. For example, the Turret does not have to steer around hazards and this pilot handles heavy turning and ramming poorly.

| Ship | Low | Mid | High win | Main finding to check in play |
|---|---:|---:|---:|---|
| Pocket | 47 / 100 | 28 / 100 | 3 / 100 | Strong baseline for comparing alternative builds. Large progression swing. |
| Hauler | 70 / 100 | 15 / 100 | 0 / 100 | Plating priority gained 34 survival points. Rivet 6.95 vs Wrecker 4.66 HP/s. |
| Interceptor | 16 / 33 | 10 / 24 | 2 / 13 | Fast, fragile. Stream 9.32 vs Rail 8.79. Test accuracy and capped fire before raising speed. |
| Carrier | 64 / 100 | 13 / 100 | 0 / 94 | Picket drops from 4.35 at L3 to 3.73 at L4. Strike reaches 7.30. Drone Bay priority gained 0.80 HP/s but lost 11 survival points. |
| Destroyer | 5 / 98 | 0 / 92 | 0 / 70 | Multi-mount Salvo 10.42 vs Shell 6.30. Fire Control and Overcharge together lost 2.13 HP/s versus additive expectations on Salvo. |
| Swordfish | 42 / 97 | 2 / 67 | 0 / 6 | Volley 8.76 vs Barb 5.32. Serrated Bill redirects picks into ramming. Weapon-only output excludes ram damage. Test with a human ram specialist. |
| Turret | 100 / 100 | 81 / 100 | 29 / 100 | Quad 16.51 vs Rail 9.22. Citadel 35.20 and Lighthouse 29.49 are high-priority checks. |

The GDD's original average-player targets include 10–14 levels, 250–400 rocks and 85% survival. Random fresh Pocket Mid Risk reached 14.5 levels and 620 breaks with only 28% survival. Max reached 28.9 levels and 1,894 breaks with 100% survival. Revisit those targets with players before altering drop rates or global difficulty.

## Confidence and exclusions

Matched seeds align starting conditions. Kills, splits, particles and mods change subsequent random draws. Equal seeds do not guarantee identical later fields or card offers. The controlled suites use invulnerability and hold levelling fixed, so they cannot price defence or snowball effects. The build suite restores mortality. The draft suite restores natural progression. Aimed and autonomous policies are preferences, and a hull such as Carrier may have only one category. Auto-fire and Classic steering are common to these simulations. The bot has perfect knowledge of rock positions, with approximate leading and simple avoidance. It cannot measure frustration, touch precision, learning or the attention saved by homing.

The 32-seed support screen is exploratory. Reported errors describe variation under simulated seeds. With thousands of comparisons, small differences need replication on held-out seeds. The study covers all distinct weapons, paths, evolutions, passive priorities and mod ranks, with selected combinations. It does not exhaust every four-weapon build, Workshop purchase order or control scheme.
