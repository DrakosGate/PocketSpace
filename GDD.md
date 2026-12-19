# Pocket Space — Game Design Document and Implementation Plan

> The [elite playtest for #12](docs/elite-playtest.md) supersedes the original timing, combat, boss and evolution rules below on the support design branch. Low, Mid and High Risk last 5, 10 and 15 minutes respectively.

Working title: **Pocket Space**. Status: Draft v0.2. Phases 1-3 are implemented; Phase 4 is next.

---

## 1. Overview

A pixel-art, vector-style take on classic Asteroids with a Vampire Survivors-like run loop. The player pilots a small craft (rotate + thrust, inertia, screen wrap), shoots asteroids, and mines them for resources and XP. Each Mining round lasts 5 minutes. XP levels up the craft in-round (3 random cards). Resources are carried home and spent on permanent upgrades.

**Tech:** C#, RocketWerkz Brutal packages (SDL for window/input/gamepad/touch; Vulkan for rendering).
**Platforms:** Windows, macOS, Linux, Android.

### 1.1 Pillars

1. **Classic feel first.** Rotate/thrust/inertia/wrap must feel like the 1979 original. Everything else layers on top of that without changing the core handling.
2. **One stick, one button.** Every platform plays with direction + a single fire input. No extra buttons, ever. Menus and level-up cards use the same inputs.
3. **Breaking rocks is the reward.** Splitting, sparks, ore drops, and XP vacuum must be juicy and readable.
4. **Short runs, permanent growth.** 5-minute rounds, a meaningful upgrade purchase after each one.
5. **Readable chaos.** Low-res vector line art, strict palette, clear silhouettes per asteroid type even when the screen is crowded.

### 1.2 Non-goals (initially)

Multiplayer, story, procedural levels beyond the single arena, microtransactions, online leaderboards.

---

## 2. Core Loop

```
                +------------------------------------------+
                |       HOME BASE HUB (fly the ship)       |
                |  [Interact] base -> permanent upgrades   |
                |  [Interact] wormhole -> LAUNCH (3 tiers) |
                +--------------------+---------------------+
                                     |
                                     v
   +-----------------------------------------------------------------+
   |                      MINING ROUND (5:00)                        |
   |                                                                 |
   |  fly + shoot --> asteroid breaks --> drops ore + XP orbs        |
   |       ^                                    |                    |
   |       |                         collect (fly into / magnet)     |
   |       |                                    |                    |
   |       |                 XP bar fills --> LEVEL UP --> pick 1/3  |
   |       |                 (weapon / weapon level / ship passive)  |
   |       +------------------------------------+                    |
   |  difficulty escalates with time (more, richer, faster rocks)    |
   +-------------+---------------------------------+-----------------+
                 |                                 |
  Survive 5:00 or hold Interact 5 s      Last life lost (destroyed)
                 |                                 |
                 v                                 v
        Return Home: keep all ore       Partial ore kept (see 9.1)
                 \_______________________________/
                                 |
                                 v
                            HOME BASE
```

In-round state (weapons, levels, passives, XP) is discarded at round end. Only resources and permanent upgrades persist.

---

## 3. Controls

All gameplay input maps to an abstract `InputState { Turn; Thrust; Fire; Interact; Pause; ... }` produced by the platform layer. The simulation never reads devices directly.

Movement semantic (all platforms) depends on the **Controls** setting (hub pause -> Settings, saved; default **Classic**):

- **Classic:** **Move.X** = rotate (left/right), **Move.Y positive** = thrust. Down = nothing. No reverse thrust, matching the original.
- **Directional:** the input direction (stick, D-pad, WASD / arrows as 8 directions, or the touch stick) is a target heading.
  The ship turns toward it the short way round at the classic turn rate and thrusts along its facing, scaled by the
  tilt (digital = 1) and by max(0, cos(angle to the target)), so it starts moving as it comes round and never thrusts
  backwards. Inertia, drag and max speed are the same as Classic; releasing coasts. A 0.15 dead zone applies; with no
  input there is no turn and no thrust. `ShipSteering` in `PocketSpace.Game` does both, for every input device.

**Input mode (Phase 6a):** the last input type used wins. Any key or gamepad input -> controller mode (touch overlay
hidden, controller prompts); any touch -> touch mode (stick circle, pause and Interact buttons, touch prompts). The
switch is instant: the touch that switches can steer but never fires, taps or presses Interact, switching to controller
mode lets go of every finger, and button presses shorter than a frame are latched so none are lost. A mouse, pen or
trackpad never counts as touch.

| Platform | Rotate | Thrust | Shoot | Interact / flee | Menus / cards |
|---|---|---|---|---|---|
| Keyboard | A / D (arrows) | W (up) | Space | R | A/D move selection, W/S for lists, Space/Enter confirm |
| Gamepad (incl. handheld built-in controls) | Left stick X, D-pad | Left stick up, D-pad up | A (South); right trigger is an alternate fire | Y (North) | Stick to select, A confirm; B back; Start or Back/Select pause |
| Touch | Virtual stick X | Virtual stick up | Tap/hold the right half | Small on-screen button, bottom-right | Tap a card / button |

(Rotate / Thrust columns are the Classic scheme; in Directional the same inputs give the heading.) On Android the
system Back button / gesture opens and closes the pause menu and quits from the title.

Details:

- **Keyboard:** WASD + Space, R to interact. Arrow keys alias WASD. Esc/P = pause (system key, not a gameplay button).
- **Gamepad:** one thumbstick (left) with a 0.25 radial deadzone and rescale. Stick up = thrust, scaled analog 0..1. Rotate is analog (turn rate scales with deflection, capped). A fires; the right trigger is an alternate fire (threshold 0.35). Y = interact. Start = pause. Rumble optional later.
- **Touch:** Virtual stick is a **circle** anchored where the left thumb lands in the left ~40% of the screen (floating) with a faded default position as a hint. Drag within the circle to steer; clamp at radius. Any additional finger tapping/holding elsewhere fires (hold = auto-fire at weapon rate). Multi-touch tracked by finger id: first touch in the stick zone owns the stick; every other touch is a shoot touch. Minimum touch target 48dp equivalent. A pause icon sits in a corner (the only UI button besides cards).
- **Interact (decided):** one button, context-sensitive. In the **hub** (10.1), pressing it near the base station opens the upgrades (Workshop) and near the wormhole launches a round; a prompt with the active device's glyph (`[R]` keycap, `(Y)` button, or the touch button icon) appears while in range. In a **round**, **holding it for 5.0 s warps home** (the flee, see 7.1). The touch Interact button is a small circle in the bottom-right corner; a finger that lands on it holds Interact and never counts as a fire press or a menu tap.
- **Firing rule (decided, Phase 3):** holding Fire shoots the primary Pulse Blaster at its cadence. While Fire is held, each secondary weapon fires as soon as it is off cooldown, then goes back on cooldown. **Nothing fires while Fire is not held** (cooldowns keep ticking, so weapons are ready when Fire is pressed again). Continuous weapons follow the same rule: the beam is cut on release, and orbiting drones keep circling but only deal contact damage while Fire is held. See 8.1 and section 17 Q2/Q3. **AUTO FIRE** (Settings, off by default) treats Fire as always held in play (hub and rounds), so every weapon fires as soon as it is off cooldown; menus, cards and the Workshop still need a real Fire press. In touch play a small AUTO FIRE button (a ring with three bolts, lit while on) sits left of the Interact button whenever that button is shown; a press switches the setting and saves it, and that finger never fires or taps. With AUTO FIRE on, the right half has nothing to hold, so the touch stick can start wherever the first finger lands (except on the Interact and AUTO FIRE buttons).

---

## 4. Ship Handling (reference tuning, all data-driven)

Logical render resolution: **480x270** at 16:9; other aspect ratios get a canvas sized to fill the window (section 14.4). World = the render target; edges wrap.

> Note: pixel distances and speeds in this document were authored for 320x180. The implementation runs at 480x270 and scales them by 1.5x (counts such as the threat budget are unchanged). The scaled values live in `data/*.json`.

| Param | Value |
|---|---|
| Rotation speed | 270 deg/s (stick analog scales it) |
| Thrust accel | 140 px/s^2 |
| Max speed | 180 px/s (soft clamp) |
| Drag | 0.15/s (light; original had none, a little helps pad play) |
| Bullet speed | 280 px/s (+ inherits 0 ship velocity by default) |
| Bullet life | 0.9 s |
| Fire cooldown | 0.28 s |
| Lives | 3 (see 9); 2.0 s invulnerability after respawn |
| Ship collision | circle, radius 4 px |

Rendering the ship: a triangle/chevron line sprite, with a flickering thrust flame while thrusting. Rotation at pixel resolution is done by rotating the vector line endpoints (not sprite rotation), then rasterised with nearest-neighbour friendly lines (Bresenham-style or 1px thin quads pixel-snapped).

---

## 5. Asteroids

### 5.1 Size classes and splitting (Phase 1)

Large -> 2 Medium -> each 2 Small -> destroyed. Splitting inherits the parent's velocity plus a random divergence impulse. Smaller = faster.

| Size | Radius (px) | Speed (px/s) | Splits into | Base score* |
|---|---|---|---|---|
| Large | 14 | 15–30 | 2 x Medium | 20 |
| Medium | 8 | 30–55 | 2 x Small | 50 |
| Small | 4 | 55–90 | none | 100 |

*Score is optional; it is a cheap early readout of progress in Phase 1.

Shapes are generated procedurally: N-gon (8–12 vertices) with radial jitter, with a per-type signature (see below). Slow random spin.

### 5.2 Asteroid types (Phase 2+)

Type determines resource, HP, tint, and behaviour. Size multiplies the base HP and the drop amounts. HP is "hits" at 1 damage per basic bullet; weapons deal more damage as they level.

| Type | Drops | Base HP (L / M / S) | Base rarity weight | Visual | Behaviour |
|---|---|---|---|---|---|
| Rock (Iron) | Iron | 3 / 2 / 1 | 100 | Grey-brown outline | Drifts straight. The baseline. |
| Copper | Copper | 4 / 3 / 2 | 28 | Orange outline | Drifts straight. |
| Silver | Silver | 6 / 4 / 2 | 14 | Pale blue-white, sparkle pixels | Faster; drifts straight. |
| Gold | Gold | 8 / 5 / 3 | 7 | Yellow, glints | Fast; drifts straight. |
| Crystal | Crystal | 10 / 6 / 3 | 3 | Cyan, faceted | Splits into 3 instead of 2; fragments scatter in a burst. |
| Volatile | Plasma (rare) | 5 / 3 / 1 | 3 (from 3:00) | Magenta, pulsing | Explodes on death (damaging ring, hurts player and chips nearby rocks). |
| Dense (Hazard) | Iron x3 | 20 / 12 / 6 | 4 (from 1:00) | Dark, thick double outline | Slow, tanky; bullets only chip it. Rewards high DPS builds. |
| Comet (rare event) | Bundle: Gold 2, Silver 2, Crystal 2, Plasma 1 | 10 (always Medium) | 1.2 (from 0:40) | White head with a cyan core ring, glowing cyan/white tail (streak + particles) | Fast (`speedMul` 3.4); one straight pass across the screen, never wraps, then leaves. No children. 12 XP. Lethal on contact like any rock. |

Rarity weights are the **base** spawn weights; they shift with elapsed round time (section 7). Names and exact count of types are tunable. Phase 2 ships Iron + Copper + Gold as a vertical slice; the rest follow in Phase 3-4.

**Movement (decided, Phase 6a):** every type moves in a straight line (`"behaviour": { "kind": "straight" }` for all of
them in `asteroids.json`), so paths are predictable. Types differ in speed, HP, drops and on-death effects. The `sine`,
`erratic` and `homing` behaviour kinds still exist in code (and are tested) but the shipped data doesn't use them.

**Implemented (Phase 4):** all seven types are in `asteroids.json`, each with a distinct colour and outline style:
- **Silver** (`speedMul` 1.25, glints): faster than Iron.
- **Crystal** (from 2:00, `style: facets`): near-regular 5-6 sided gem with inner facets; `splits: 3`, `splitBurst: 1.6` = children leave evenly spaced at 1.6x speed.
- **Volatile** (from 3:00, `style: pulse`): pulsing magenta with a swelling core. Breaking it queues a blast (`explosion.radius` 40 px scaled by size 1/0.75/0.5, `damage` 4) that chips rocks in range, chains into other Volatiles, and destroys the ship (a Phase Shield charge absorbs it). Drops Plasma.
- **Dense** (from 1:00, `style: double`, colour `#6e6670`, `speedMul` 0.6, `oreBase` 3 = Iron x3): flat `armor` 0.6 per hit with `armorMin` 0.25, so a level-1 blaster bolt deals 0.4 and heavy hitters are rewarded.
- **Comet** (from 0:40, `comet: true`, `style: comet`, `fixedSize: medium`, `splits: 0`, `bundle`): only the spawn director sends one (never the round-start seed or a swarm), at most one at a time. It is placed `warnSeconds` (1 s) of travel outside an edge, heading through the middle 40% of the field; meanwhile a blinking cyan chevron marks the entry point and an icy rising shimmer plays (`Sfx.CometWarning`). It can't be hit (or hit you) until it is on screen, crosses once in a straight line without wrapping (its tail dust doesn't wrap either) and is removed once it has left. Breaking it pays the fixed mixed `bundle` instead of the size-based drop, plus 12 XP. Its resource is Crystal, so its weight counts as rare: the wormhole `rareWeightMul` (LOW 0.4x, HIGH 1.6x) and Cargo Scanner scale it.

### 5.3 Spawning

- Spawn off-screen edge (just outside the wrapped playfield) heading inward with a random angle offset, never directly at the ship within a 2-second approach window.
- A **spawn director** keeps a target "threat budget" of live asteroids (sum of costs: L=4, M=2, S=1, type multiplier). It spawns whenever budget < target. The target rises with time (section 7).
- Phase 1: simple director, start with 4 Large; when the field is clear, spawn a new wave of (count + 1) Large.

---

## 6. Resources, Drops, XP

### 6.1 Resources (carried per round, banked at home)

| Resource | Source | Typical use |
|---|---|---|
| Iron | Iron rocks, Dense | Basic upgrades, early tree |
| Copper | Copper rocks | Mid-tier: weapons, power |
| Silver | Silver rocks | Shields, mobility |
| Gold | Gold rocks | High-tier upgrades |
| Crystal | Crystal rocks | Weapon unlocks / advanced |
| Plasma | Volatile | Endgame / evolutions |

### 6.2 Drops

- A destroyed asteroid drops **ore chunks** and **XP orbs** at its position with a small random velocity that damps out.
- Splits (Large -> Medium) do **not** drop ore; only the **final break** (Small destroyed, or a Medium/Large killed by a heavy hit that "shatters" it, e.g., an area weapon) drops ore. Alternative considered: drop on every break proportional to size. Chosen rule: **every break drops ore proportional to size** (L: 1 unit, M: 2... see table), because it keeps feedback immediate (open question 6).

| Size | Ore amount (x type base) | XP orbs |
|---|---|---|
| Large | 1 | 1 small orb (1 xp) |
| Medium | 1 | 1 orb (2 xp) |
| Small | 2 | 1 orb (3 xp) |

Ore base amount per type: Iron 1, Copper 1, Silver 1, Gold 1, Crystal 1, Plasma 1, multiplied by size table, then by the "Ore Yield" upgrade multiplier. Rarer ores are worth less in quantity but gate better upgrades. Total expected: a competent 5-minute round yields roughly 150–300 Iron plus tens of the rarer ores (tunable, see section 14.5).

- Chunks and orbs **time out** after 12 s (blink the last 3 s) so the screen doesn't fill. XP orbs despawn later than ore (20 s).
- **Pickup:** touching the ship collects. A **magnet radius** pulls items toward the ship (base 24 px, upgradeable). XP orbs have a stronger magnet than ore.
- Ore collected goes to the round's **cargo hold** (see death rules, section 9). Cargo capacity is unlimited at launch; a capacity cap is a possible upgrade-tree axis.

### 6.3 XP and level curve

XP is in-round only; level resets to 1 each round.

`XPToNext(level) = round(5 + 4 * level + 0.6 * level^2)` (tunable in JSON)

| Level | XP to next | Cumulative |
|---|---|---|
| 1 -> 2 | 10 | 10 |
| 2 -> 3 | 15 | 25 |
| 3 -> 4 | 22 | 47 |
| 5 -> 6 | 40 | 118 |
| 10 -> 11 | 105 | 501 |
| 15 -> 16 | 200 | 1299 |

(Values computed from the formula above; the formula and its `xp.json` coefficients are authoritative.)

Target pacing: roughly 1 level every 15–25 s in the first 2 minutes slowing to every 30–40 s, giving ~12–16 levels in a full round. XP magnitudes above are placeholders; rely on the telemetry in section 14.5 to tune. An "XP gain" ship passive and the permanent "Prospector" upgrade scale XP.

---

## 7. Round Structure and Difficulty Scaling

### 7.1 Round structure

- Duration: **5:00** fixed (`RoundSeconds` in config).
- Start: 3-second countdown, ship at centre, asteroid field seeded.
- During: timer HUD counts down. At **0:00**, spawning stops, remaining asteroids are cleared with a fade, and the ship auto-returns (warp-out animation) = **Round Complete**.
- **Return early (flee):** holding **Interact for 5.0 s** (`fleeHoldSeconds`) warps the ship home, banking all cargo (forfeits the remaining time and the completion bonus). A countdown ring fills around the ship with the seconds left shown above it; the ship moves and shoots normally while charging. Releasing cancels; dying cancels (Interact must then be released and held again); a level-up hand freezes the charge. The press that launched the round doesn't count, so Interact must be released after the countdown first. It uses the normal warp-out, sound and summary. This is the **only** voluntary way out of a round: the pause menu has just Resume. Quitting the app mid-round banks nothing (treated like a crash; in-round state isn't saved, 13.5).
- **Completion bonus:** surviving the full time grants +10% cargo (rounded) and a one-time "Survivor" chest of the richest ore type unlocked by the end of the round (small).

### 7.2 Interpretation of "rarer but more dangerous as each round goes on" (decided)

> **Decision:** escalation happens **within a round only**. Every round on the same wormhole starts identically; over the 5 minutes asteroids become more numerous, faster and tougher, and richer ore types appear and gain weight. There are no cross-round difficulty tiers: the player instead **chooses** a sector difficulty each round by picking one of the hub's three wormholes (7.5). Meta progression is purely the permanent upgrades (section 10).



Rarer = richer: as the weight of Iron falls relative to Copper/Silver/Gold/Crystal, ore is more valuable but each asteroid is tougher and faster. "More dangerous" comes from **count** (spawn budget), speed, HP, and special behaviours.

### 7.3 Scaling formulas (all tunable in `difficulty.json`)

Let `t` = minutes elapsed in the round (0..5).

- **Spawn budget target:** `Budget(t) = 8 + 3*t` plus 0.5*level for the player's in-round level (mild rubber-banding, optional).
- **Speed multiplier (decided after playtest feedback):** the speeds in `asteroids.json` are the **end-of-round** speeds. Asteroids start at **50%** of them and ramp linearly to **100%** at 5:00: `speedStartMul + (speedEndMul - speedStartMul) * t/5` with `speedStartMul = 0.5`, `speedEndMul = 1.0`. Ship handling is unchanged.
- **HP multiplier:** `1 + 0.08*t`.
- **Rarity weight of type X:** `base_weight(X) * (1 + shift(X) * t/5)`, where `shift` is 0 for Iron (it effectively falls in share), positive for richer types (Copper 0.6, Silver 1.0, Gold 1.6, Crystal 2.2, Volatile 2.0). Then normalise.
- **Time gates:** Dense from 1:00, Crystal from 2:00, Volatile from 3:00.
- **Event waves:** at t = 1:30, 3:00, 4:30 a **swarm** event spawns a ring of 8–12 small/medium asteroids converging from the edges (telegraphed by a 1.5 s warning marker). The 4:30 swarm contains a guaranteed Gold/Crystal rock. **Implemented:** times, counts, medium chance and the rare-type list are in `difficulty.json` (`swarms`, `swarmWarning`); rocks spawn evenly round the edges aimed at the ship and use the normal speed ramp; the rare rock is the first listed type that exists (Crystal, else Gold).

### 7.4 No cross-round tiers

- There is no cross-round difficulty progression. Every round on a given wormhole starts at the same baseline (round 1 and round 50 are identical for the same profile); meta progression comes only from permanent upgrades (section 10).

### 7.5 Wormhole difficulty profiles (implemented)

The hub has three wormholes (10.1), each a difficulty profile in `difficulty.json` `wormholes` (`id`, `label`, `color`, `size` = swirl radius px, and four multipliers). A profile **scales** the 7.3 formulas for the whole round; the within-round ramp, time gates, HP, cargo and death rules are unchanged:

| Wormhole | Swirl | `speedMul` | `budgetMul` | `rareWeightMul` (every type richer than Iron) | `swarmMul` (rounded, min 1) |
|---|---|---|---|---|---|
| **LOW RISK** (id `calm`; blue, small) | 11 px | 0.8 | 0.7 | 0.4 | 0.6 |
| **MID RISK** (id `standard`; yellow, medium) | 15 px | 1.0 | 1.0 | 1.0 | 1.0 |
| **HIGH RISK** (id `hard`; red, large) | 19 px | 1.333 (the pre-cut speed) | 1.3 | 1.6 | 1.3 |

Low Risk is a chill farming option (mostly Iron, slower, sparser); High Risk pays more rare ore for faster, denser fields. Mid Risk is the tuning in 7.3 (balance targets in 14 are measured on it). The profile only applies in the countdown / round / warp-out (the hub and title attract field are unscaled). The round summary shows "SECTOR: HIGH RISK" etc., `RoundResult` records it, and lifetime stats count rounds per sector (`stats.roundsBySector` in the save; Stats panel "BY SECTOR"). A profile with `"boss": true` (only HIGH RISK) also sends the Motherlode (7.6).

### 7.6 The Motherlode boss (implemented, HIGH RISK only)

A huge boss asteroid in sectors whose wormhole has `"boss": true` (`difficulty.json`; only `hard`). All tuning is in `data/boss.json` (`name`, `spawnTime` 240, `warningSeconds` 10, sizes, HP, segment counts and types, budget, rewards, juice). It is named Motherlode in game so it never gets confused with the hub's mothership.

- **Telegraph (3:50):** a blinking "MOTHERLODE INBOUND" banner with an "ENTERING IN n" countdown, a slow deep two-tone siren (`Sfx.BossSiren`) and an edge marker where it will enter (a pulsing red arc and three chevrons pointing along its path). Normal spawns, comets and swarms carry on.
- **Arrival (4:00):** it starts just outside the marked edge and slides in on a low brass-and-taiko sting (`Sfx.BossArrive`); while entering it doesn't wrap and its off-screen parts can't hit or be hit (like a comet). Once fully on screen it wraps like any rock. Movement is predictable: a slow straight drift (`speed` 9 px/s, aimed through the middle 24% of the field) and a slow spin (`spin` 0.12 rad/s). A low detuned drone loops while it's alive (a second mixer loop, `IGameAudio.SetDrone`).
- **Shape and size:** outer radius `radiusMul` (3) x a large asteroid's, capped at `maxRadiusFraction` (0.22) of the canvas' shorter side so it fits 270-360 px canvases. An armoured core (`coreFraction` 0.42 of the radius, double outline with bolted seams) ringed by `segments` (8) jagged ring-sector chunks, each a chunk of a rock type from `segmentTypes` (Iron, Copper, Dense, Silver, in their colours).
- **Implementation:** the core and segments are ordinary entries in the asteroid list flagged with a `BossPart`, placed rigidly by the boss each step (not moved by the normal update), so every weapon, mod, blast and contact check applies unchanged. Contact kills like any rock, but ramming never breaks a part.
- **Segments** (`segmentHp` 16) shoot off one at a time: each pays a large rock's ore and XP of its type and breaks into `segmentChildren` (2) normal `segmentChildSize` (medium) rocks of that type flying outward, which split and drop as usual.
- **The core** (`coreHp` 70) shrugs off all damage (a dull spark per hit) until `coreExposedAfter` (5) segments are gone; then it cracks open (a ring and a clang, `Sfx.BossExposed`) and glows: a pulsing red heart that beats faster as it weakens, with glowing cracks. The HUD hint switches from "CORE ARMOURED: BREAK n MORE" to a blinking "CORE EXPOSED".
- **Defeat:** layered shockwave and rings, a shower of sparks, `shake` 1.0 and the capped hit-stop, a long boom under a rising major chord (`Sfx.BossDefeated`); it pays the `reward` bundle (Silver 8, Gold 8, Crystal 6, Plasma 4) and `rewardXp` 60 in `xpOrbs` 6 orbs; segments still attached break off as normal large rocks, topped up to `largeRocks` (3) of `largeRockTypes`.
- **Budget:** while alive it counts as `budgetCost` (10) of the threat budget, so the director sends fewer normal rocks.
- **HUD:** a slim bar top-centre under the timer (below the lives on narrow portrait canvases): the name, one block per segment filled by its HP in its rock colour, the core bar (dim while armoured, red when exposed) and the hint line.
- **Round end:** if 5:00 arrives with it alive the round simply ends as normal; the warp home works throughout. Bosses cracked are counted at the round end (like ore) in `RoundResult.MotherlodesCracked` and the lifetime `stats.motherlodesCracked` (Stats panel "MOTHERLODES CRACKED").
- **Testing:** `--boss-test` starts every round 4 s before the warning; with `--demo` the autopilot always takes HIGH RISK and goes for the segments (never the armoured core) unless a normal rock is close.



---

## 8. Level-Up Cards (Phase 3)

**Design review, 18 December 2026.** The [support synergy proposal](docs/support-synergies.md) and [measured baseline](docs/balance-baseline.md) cover the current ship pools, aiming costs, support interactions and candidate changes. The rules below describe the shipped mechanics. Proposed changes await playtesting.

On level up the game **pauses** (full pause, decided) and shows 3 cards. The player picks one with the single stick + fire input: stick / A-D / arrows / D-pad / touch stick left-right move the highlight (hold to repeat), Fire / Space / A / RT / tap on the right half confirms. Fire must be released after the cards appear (plus a 0.35 s guard), so fire held during play never picks by accident. Several level-ups at once are **queued**: each opens its own hand after the previous pick. Rules and weights are in `levelup.json`.

Card pool rules:
- Each card is one of: **New weapon**, **Weapon upgrade** (owned weapons below max level), **Branch choice** (a weapon reaching level 4, 8.1), **Passive** (ship upgrade, stackable up to its max level), **Weapon mod** (new or a level, 8.3).
- Slot limits: 4 weapons, 4 passives (including the starting blaster as weapon slot 1), 4 mods (`maxMods`). When full, only upgrades of owned items are offered.
- **Branch choice:** the card that would take a weapon to level 4 is dealt as **two adjacent cards**, one per path ("LV 4 PATH A" / "PATH B", the branch name and its delta), joined by a bracket labelled with the weapon and an "OR" in the gap. Picking one keeps that path for the run; levels 5+ improve it. The pair counts as one upgrade for the guaranteed-upgrade rule (it can be that upgrade, taking two of the three slots); a random pair that doesn't fit the last slot is skipped.
- Weighted random; no duplicate cards in a hand; if the pool has fewer than 3 valid options, fill with a **fallback card** ("Extra Life +1" (capped) / "Salvage: +ore bundle").
- **Guaranteed upgrade (implemented):** when anything owned can still improve (a weapon, passive or mod below max level, a branch choice, or an eligible evolution), **exactly one** card of each hand is drawn (by weight) from those upgrades and dealt at a random position; the other two are drawn from the rest of the pool by the normal weights (so they may be upgrades too). With nothing upgradable the hand is fully random / fallbacks as before. Rerolls follow the same rule; the Starting Cache L3 choice is exempt (still two new level-2 weapons).
- **Reroll** (permanent upgrade): 1 reroll per round, a button-free selection (a 4th "Reroll" tile only appears if the player has charges).
- Maxed items stop being offered. At max for everything, offer fallback cards.
- Cards show: icon (16x16 pixel), name, level, 1-line effect, and the delta ("Damage 2 -> 3").

Order preference: first 2 levels bias towards weapons so the player builds a loadout quickly (weights x2 for new weapons until 2 owned).

Implementation notes: the HUD's icon row shows owned weapons then slotted passives with level pips. Spare Part has `usesSlot: false` (no passive slot, not in the icon row). The Extra Life fallback is capped by `maxLives`; Salvage adds a fixed ore bundle. Evolutions appear as an "EVOLUTION" card (weight `evolutionWeight`) once a weapon is at max level and its required passive is owned; the card replaces the weapon in its slot.

### 8.1 Weapons (starting blaster plus 7)

Each weapon has levels 1–5. Stats are in `weapons.json` (authoritative; each level lists only what changes). Damage is relative to the basic bullet (1). All weapons obey the firing rule in section 3: they fire only while Fire is held, each as soon as it is off cooldown. The blaster keeps the Phase 1 feel (0.16 s, 5-bullet cap at L1) rather than the 0.28 s in the table below. Eight evolutions are implemented (table below and "Evolutions" after it); Orbit Drones has none yet.

| # | Weapon | Behaviour | L1 | Progression (per level) | Evolution idea (L5 + paired passive) |
|---|---|---|---|---|---|
| 1 | **Pulse Blaster** (start) | Fires forward on Fire button (auto-fire optional) | 1 dmg, 0.28 s | +cadence (-10%/lvl), L3 +1 dmg, L5 +1 projectile (twin shot) | with Turn Servos -> **Gatling Pulse** |
| 2 | **Spread Cannon** | Shotgun cone of short-range pellets, auto | 3 pellets, 1 dmg, 1.1 s | +pellets, +range, L4 pellets pierce 1 | with Damper Field -> **Flak Cannon** |
| 3 | **Orbiting Drones** | 1+ drones circle the ship, contact damage | 1 drone, 1 dmg tick | +drones (to 4), +radius, +speed | with Phase Shield -> **Shield Halo** (blocks bullets/blasts) |
| 4 | **Seeker Missiles** | Auto-targets nearest asteroid, homing, small AoE | 1 missile, 2 dmg, 2.0 s | +missiles, +AoE radius, +turn rate | Swarm with Overcharge -> **Swarm Rack** or Torpedo with Heavy Rounds -> **Siege Torpedo** |
| 5 | **Beam Laser** | Short continuous beam forward in a fixed arc; pierces everything in line | 0.5 s on / 1.2 s off; swept hit test, full hit on contact then every 0.12 s | +duration, +width, +damage tick | with Cargo Hooks -> **Mining Beam**: killed rocks auto-collect ore |
| 6 | **Mine Layer** | Drops a mine behind the ship; arms after 1 s, explodes on contact (AoE) | 1 mine / 3 s, 3 dmg AoE | +cooldown, +AoE, +count | with Magnet -> **Cluster Mines** |
| 7 | **Chain Arc** | Lightning jumps between nearby asteroids from the target | 1 jump x 2 dmg, 1.5 s | +jumps, +range, +dmg | with Engine Tuning -> **Storm Coil** |
| 8 | **Nova Pulse** | Periodic radial shockwave; pushes asteroids and damages | 0 push, 2 dmg, 4 s | +radius, +dmg, -cooldown | with Phase Shield -> **Supernova** |

**Evolutions (implemented).** `weapons.json` `"evolution": {"requiresPassive", "result", "branches"?}`; the result is an `evolutionOnly` weapon of the same kind with one level, its own colour and icon. Seeker uses an additional `alternateEvolution` with a separate path and passive. Each other recipe accepts both paths. Passive names map to `passives.json`: Magnet = Magnet Coil (`magnet`), Cargo Hooks = `hooks`, Engine Tuning = `engine`, Phase Shield = `shield`, Damper Field = `damper`.

| Weapon + passive | Evolution | Stats (vs level 5) |
|---|---|---|
| Pulse Blaster + Turn Servos | **Gatling Pulse** | twin bolts in bursts of 3, 2 damage, 0.2 s |
| Swarm + Overcharge | **Swarm Rack** | 6 missiles, 2 damage, 18 px blast, 1.2 s, turn 7 |
| Torpedo + Heavy Rounds | **Siege Torpedo** | 14 damage, 68 px blast, 0.95 s. Overkill powers one 42 px aftershock after 0.25 s, capped at 4 damage per rock. Boss parts are immune to the aftershock. |
| Beam Laser + Cargo Hooks | **Mining Beam** | forward beam 200 px x 7, 4 damage per 0.12 s, on 1.2 s / off 0.9 s; ore from rocks the beam breaks flies to the ship from anywhere (`collect` 420 px/s^2, like Magnetised) |
| Mine Layer + Magnet Coil | **Cluster Mines** | 5 mines a drop (max 15), 5 damage, 22 px, 1.8 s; armed mines drift at 60 px/s onto the nearest rock within 70 px (`hunt` / `length`) |
| Chain Arc + Engine Tuning | **Storm Coil** | 4 jumps, each forking to 2 rocks, 4 damage +25% per jump, 150 px reach, 0.9 s |
| Nova Pulse + Phase Shield | **Supernova** | 100 px, 5 damage, push 110 (double ring), 2.8 s; rocks hit burst 0.4 s later (30 px, 3 damage, 2 deep) |
| Spread Cannon + Damper Field | **Flak Cannon** | 4 heavy shells (size 2) in a 20 degree cone, 6 damage, 0.6 s, 161 px reach (Choke: 3 slugs, 10 degrees, 134 px). Each shell airbursts where it stops, at the end of its range or on the rock it hits, into an even ring of 12 shrapnel shards (`shards`, the Fragmenting mod's shards) of 3 damage (`shardDamage`) that fly 44 px (`radius`), so it rewards holding rocks at range rather than Spread's point-blank play. The shell's own hit applies mods and Damper bursts; shards never trigger mods. Piercing and Ricochet carry a shell on before it bursts. Each burst flashes (only part way to white with Reduce Flashes), raises a small shockwave and cracks (`Sfx.Airburst`, a haptic tick). |

**Level-4 branches (implemented).** Every weapon has base levels 1-3 and two `branches` in `weapons.json`; the level-4 card is the choice (above) and level 5 improves the chosen path (branch levels inherit from level 3). Evolutions take `"branches": [...]` to accept only some paths (default either; Gatling Pulse accepts both).

| Weapon | Path A | Path B |
|---|---|---|
| Pulse Blaster | **Twin**: two parallel bolts, faster fire | **Charged**: big slow bolts (size 2), 4-5 damage, pierce 1-2 |
| Spread Cannon | **Wide Fan**: 7-9 pellets over 75-90 degrees, pierce 1 | **Choke**: 3 heavy slugs in a 10 degree cone, 3-4 damage, pierce |
| Seeker Missiles | **Swarm**: 6-8 weak mini missiles | **Torpedo**: one warhead, 8–11 damage, 48–58 px blast, 1.65–1.45 s. Locks onto a target and favours large, armoured and exposed boss targets ahead |
| Beam Laser | **Sweep**: the beam swings around the ship (`sweep` 7.5 rad/s) | **Lance**: 320 px, 1 px wide, 3-4 damage, pierces everything |
| Orbit Drones | **Ring**: 5-6 drones in a tight, fast ring | **Hunters**: 3-4 drones leave the orbit to chase rocks within 100-130 px (`hunt` px/s) |
| Mine Layer | **Field**: 3-4 small mines per drop, up to 9-12 | **Charge**: one big mine (55-66 px) whose shockwave shoves rocks (`push`) |
| Chain Arc | **Fork**: each jump splits to 2-3 rocks (`fork`) | **Overload**: fewer jumps, +60-100% damage per jump (`ramp`), whiter arcs |
| Nova Pulse | **Repulsor**: 85-100 px, big push (150-190), 1 damage, a second wider ring | **Chain Nova** (id echo): 4-5 damage, light push (20); every rock hit is primed and detonates `delay` 0.45 s later in a 26-32 px burst (`echoDamage` 2-3) that primes the rocks it hits, chaining `echoDepth` 2-3 deep (chains from level 4). Never pulls rocks toward the ship (replaced Implosion, which dragged rocks into the player) |

### 8.2 Passive ship upgrades (in-round, stack to max level 5)

| Passive | Effect per level | Notes |
|---|---|---|
| Engine Tuning | +8% thrust and max speed | Mobility |
| Turn Servos | +8% rotation speed | Direct hits mark a target for missiles and Hunters for 1.25 s. Breaking a large rock on contact marks its largest child. |
| Overcharge | +8% fire rate | Unlocks Swarm Rack with Swarm |
| Heavy Rounds | +10% damage | Torpedo passes up to two intervening small rocks for 2 chip damage each. |
| Magnet Coil | +20% pickup radius | With Torpedo or Siege, six spark ore pickups arm a gravity burst. |
| Prospector | +10% XP gain | Progress |
| Ore Yield | +10% ore drop (random extra unit) | Economy |
| Spare Part | +1 life (L1 only; one-time pickup card, repeatable up to 2x per round) | Defence |
| Damper Field | +10% braking drag off thrust | A direct hit primes a 32 px burst after 0.25 s for 3 damage. One trigger per 0.6 s. |
| Phase Shield | Absorbs 1 hit, recharges every 30 s -10% per level | Defence |
| Cargo Hooks | Ore magnet range doubled | Economy |

These effects last for the current round. The first compatible pair activates immediately in either pick order. Direct hits include unreflected bolts, pellets and forward beam ticks from any mount. Automatic fire works. Sweep and other autonomous hits cannot activate the aiming bonuses.

The six pips under the ship show Magnet Coil charge. One regular ore drop per rock carries a spark. Bonus ore, XP, bundles and kills from Damper, piercing chip or the Siege aftershock give no charge. On impact at least 50 px from the ship, pull ordinary rocks up to `40 + 4 × rank` px towards the warhead before it explodes. Skip comets, volatiles, boss parts and movement closer to the player inside 50 px. The meter locks for 3 s after use.

Fire rate bonuses from Overcharge, loaders, Targeting CPU and Fire Control add together. Divide the weapon cooldown by `1 + total bonus`. Beam duration, beam tick spacing, burst spacing and projectile caps stay fixed. See the [prototype trials](docs/support-playtest.md).

Passives are data in `passives.json`: `effects` apply once per level, `firstLevel` once when owned. Ops: `add`, `pct` (additive percentage) and `mul`; stat = `(base + sum(add)) * (1 + sum(pct)) * product(mul)`, so "+8%/level" is linear (+40% at L5). `lives` is instant (granted on pick). Phase Shield: the first level grants one charge (`shield`), each level cuts `shieldRecharge` by 10%; a charge absorbs a hit (the rock breaks, 0.75 s invulnerability).

---

### 8.3 Weapon mods (implemented)

A card category in `weapons.json` `"mods"`: each mod has 3 levels, applies to **every** weapon's hits and takes one of 4 mod slots (`levelup.json` `maxMods`). Mods show as "NEW MOD" / "MOD LV n" cards, in the HUD icon row after the passives (icons with corner dots) and as a "MODS" row (icon, name, level) on the round pause screen. Every weapon hit goes through one path (`WeaponHit`); shrapnel and Volatile blasts never trigger mods.

| Mod | Effect (L1 / L2 / L3) | Visual tell |
|---|---|---|
| Piercing | Bolts and pellets pass through 1 / 2 / 3 small rocks | White streak behind the shot |
| Ricochet | A bolt / pellet that would stop bounces to the nearest other rock within 70 / 100 / 110 px (twice at L3) | Bounced shots turn yellow, a spark ring at the bounce |
| Fragmenting | 35 / 50 / 65% of hits throw 3 / 3 / 4 shrapnel shards (0.5 damage each) | Orange shards |
| Cryo | Hit rocks move at 0.6 / 0.5 / 0.4x speed for 1.5 / 1.8 / 2.2 s (heading unchanged) | Outline frosts blue, white frost glints |
| Incendiary | Hit rocks burn for 1 / 1.5 / 2 damage/s (x damage stat) over 2 / 2 / 2.5 s, ticking every 0.5 s | Outline flickers red, rising embers |
| Magnetised | Ore from broken rocks flies to the ship from anywhere (260 / 420 / 640 px/s^2) | Magenta streaks on the ore |
| Critical | 10 / 15 / 20% chance of x2 damage | White four-point star flash and a metallic ping (`Sfx.Crit`) |

There is no edge-wrap mod: shots already wrap.

## 9. Lives, Death, and Failing

- **Lives:** classic Asteroids lives, **3 baseline** (permanent upgrades add more). Any asteroid contact destroys the ship regardless of size (one hit = one life). Volatile explosions also destroy it. No HP bar, no regen. After a 1.5 s beat the ship respawns at screen centre with **2.0 s invulnerability** (blink), momentum zeroed (respawn waits for a clear 40 px radius, max 3 s). Weapons, level, passives and cargo persist across lives.
- **Death** = losing the last life. The ship breaks into line fragments, a 2-second beat, then the **Round Summary** screen. Running out of lives ends the round and counts as death.

### 9.1 What is kept (resolved, Q1)

| Outcome | Resources | Notes |
|---|---|---|
| Survive 5:00 (auto-return) | 100% + 10% completion bonus | - |
| Return early (hold Interact 5 s) | 100% | No completion bonus |
| Death (out of lives) | **50% of each ore (rounded down)**, "Emergency Beacon" permanent upgrade raises this (up to 80%) | Rare ores (Crystal, Plasma) kept at the same percentage |

Rationale: voluntary early return is a real decision (bank vs push your luck) and dying does not feel like a total loss. A **"hardcore" option** (lose all) is out of scope.

**Implemented (Phase 4):** `CargoRules.Bank` applies the table per ore: survive = `cargo + round(cargo * surviveBonus)` (half rounds up), return early = `cargo`, death = `floor(cargo * deathCargoKeep)`. The Survivor chest (7.1) adds `survivorChest` (3) units of the richest resource any type can drop by the round end (resources.json is ordered by value, so Plasma with the shipped data). Cargo is banked the moment the round ends, before the warp-out, so quitting or backgrounding during the animation can't lose it.


---

## 10. Home Base and Permanent Upgrades (Phase 4-5)

### 10.1 Home base hub (in-world, decided)

The home base is **a place you fly**, not a menu. After the title and after every Round Summary the player flies the ship around a single-screen, wrapping hub area (the canvas size, 14.4) with the calm music layer:

- **Mothership** (implemented; replaced the base station): a long capital ship in pixel line art, sized from the canvas (hull length 0.42 x min(width, 1.9 x height), clamped to 110-210 px; 0.1 x length tall), with a dark filled hull (so stars don't show through), panel seams, window rows, a bridge tower with a red beacon, two small turrets, three engines with a flickering cyan glow, blinking running lights (white bow strobe, red / green) and a lit hangar bay with chasing guide lights. It faces left or right by seed, and its hangar bay is on the side facing the middle of the screen. Static apart from the lights, the engine flicker and a slow 1 px bob; the hull stays around the bloom threshold, only the small lights glow. The **hangar bay is the Interact zone** (8 px + `interactRange`): "[R] UPGRADES" (drawn over the hull) opens the **Workshop** (10.2). Entering the hub from the title, the ship launches out of the hangar toward the middle (0.8 s coast; any input takes over at once).
- **Three wormholes**, one per difficulty profile (7.5): **LOW RISK** (small blue swirl), **MID RISK** (medium yellow), **HIGH RISK** (large red). Each is an animated swirl in its colour (3/4/5 arms by size, pulsing rim, infalling sparks) with its label underneath. Press **Interact** in range to travel to that sector: a short warp (`hub.departSeconds`, 1.2 s, "WARPING TO HIGH RISK SECTOR" in the wormhole's colour) pulls the ship into that wormhole while streaks rush toward it and the screen whites out (Phase 6b), then the normal 3-2-1 countdown and a **fully fresh round** with that profile.
- **Layout (implemented, `HubLayout`):** the mothership and the three wormholes sit at random positions from a seed that is re-rolled on the first hub entry and after every round, and kept while in the hub (pausing, the Workshop, resizing re-lays out from the same seed). Every structure and its label stays fully on screen below the inventory bar and above the stats line at every canvas size (360x360, 480x270, 600x270, 270x480, ...), keeps a minimum gap to the others (wormholes and their labels keep `Gap` to the hull's drawn rectangle), stays clear of the touch Interact button, and is out of Interact range of the ship's spawn point (the centre), which is never over the hull. The hull takes under a quarter of the canvas, leaving flying room at 360x360, 480x270, 600x270 and portrait.
- In range (`hub.interactRange`, 30 px from the structure's edge) a prompt shows the active device's glyph: "[R] UPGRADES" / "[R] LAUNCH LOW RISK" (label in the wormhole's colour; or the gamepad Y button / touch button icon). When several are in range the nearest edge wins.
- **Practice rocks:** 4-6 slow Iron asteroids (`hub.rockType`, `speedMul` 0.3) drift around. They are harmless (no ship collision, no death, no lives). Shooting splits them as normal; each break drops `hub.orePerBreak` (1) Iron that is **banked straight into the inventory** on pickup. No XP orbs, no level-ups. They respawn one at a time every `hub.respawnSeconds` (5 s) to keep ~4-6 present.
- The ship flies with the base loadout (starting weapon only); round loadouts never carry over.
- **HUD:** the banked inventory across the top (all six resources), "+N ORE BANKED" after a round, lifetime stats (rounds, survived, best level) at the bottom. No lives or XP display.
- **Pause** (Esc/P, Start, touch pause button): Resume / Stats / Settings / Quit to Title. Stats and Settings are panels over the pause menu (Phase 5); closing one returns to it.

After a round: **Round Summary** (time survived, asteroids broken, ore gained with count-up animation, XP level reached, whether it was a full survive) then the hub.

### 10.2 Permanent upgrade tree

Crafted using resources. Each node has levels; costs scale by `base * 1.5^(level-1) * costScale` rounded (half away from zero). The tree has 4 branches with prerequisites (a node unlocks when its prerequisite reaches the listed level, default 1). Tuned so that the first 3-4 upgrades are affordable after a single early round (~100 Iron).

**Implemented (Phase 5):** `data/upgrades.json` holds the tree; costs below are the shipped values after balance pass #1 (the cheap Iron nodes were lowered 5 Iron each, Optics/Fast Loader 5 Iron and 2 Copper). Warp Drive has been **removed** from the design (decided, see the note and Q10); Engines has three nodes.

| Branch | Node | Max Lvl | Effect per level | Example cost (L1) | Prereq |
|---|---|---|---|---|---|
| **Survival** | Spare Parts | 3 | +1 starting life (3 -> 6 max) | 35 Iron | - |
| | Respawn Shielding | 3 | +0.5 s respawn invulnerability (base 2.0 s) | 60 Iron, 20 Copper | Spare Parts 1 |
| | Phase Shield Core | 3 | Start each round with a 1-hit shield (absorbs one collision, recharges per level) | 40 Silver, 30 Copper | Respawn Shielding 1 |
| | Emergency Beacon | 3 | Death keeps +10% cargo (base 50%) | 30 Gold, 50 Copper | Spare Parts 2 |
| **Engines** | Ion Thrusters | 5 | +5% base thrust/max speed | 25 Iron | - |
| | Gyro Stabilisers | 5 | +5% rotation speed | 25 Iron | - |
| | Inertial Dampers | 3 | +15% braking drag off thrust (control) | 40 Copper | Ion Thrusters 2 |
| | ~~Warp Drive~~ | - | **Removed** (decided; see note) | - | - |
| **Weapons** | Calibrated Optics | 5 | +5% base damage | 30 Iron, 8 Copper | - |
| | Fast Loader | 5 | +5% fire rate | 30 Iron, 8 Copper | - |
| | Armoury Slot | 1 | Slots 4 -> 5 weapons | 40 Gold, 20 Crystal | Calibrated Optics 3 |
| | Starting Cache | 3 | Begin each round with a random weapon: level 1 at node level 1, weapon level 2 at node level 2, a choice of two level-2 weapons at node level 3 | 30 Silver, 30 Crystal | Fast Loader 2 |
| **Mining** | Magnet Coil Mk2 | 5 | +10% base pickup radius | 20 Iron | - |
| | Ore Refinery | 5 | +5% chance of an extra ore per drop | 50 Iron, 15 Copper | Magnet 1 |
| | Prospector's Lens | 5 | +5% base XP gain | 35 Iron | - |
| | Level-Up Reroll | 3 | +1 reroll per round (Interact on the cards, or the touch Interact button) | 30 Silver, 10 Gold | Prospector 2 |
| | Cargo Scanner | 3 | Slightly raises rare asteroid weights (+8%) | 50 Gold, 30 Crystal | Ore Refinery 2 |

Note on Warp Drive: **removed permanently (decided).** It would have needed an active-ability gesture (double-tap thrust or "hold fire + thrust") under the "one button" rule; it is left out of the game for good, and every upgrade stays passive. Q10 is closed.

Phase Shield Core: level 1 adds one shield charge at round start; every level also cuts the shield recharge 15% (it stacks with the in-round Phase Shield passive). Emergency Beacon: death keeps `deathCargoKeep + 10%/level`, capped at `maxDeathKeep` (0.8). Cargo Scanner: +8%/level weight for every asteroid type richer than Iron, in rounds only. Armoury Slot raises `maxWeapons` by one. Respawn Shielding also lengthens the invulnerability when the round goes live.

**Workshop UI:** a full-screen panel under the banked-ore strip: one column per branch, one cell per node (name, level pips, a green + when affordable now, a padlock when locked), then a details box (name, level, description, what the next level changes e.g. "LIVES 3>4", the cost in resource colours with shortfalls in red, the prerequisite when locked) and a hold-to-buy button that fills over `holdSeconds` (0.6 s). Stick / D-pad / arrows move (left-right between branches, up-down within one, hold to repeat); hold fire (A / Space) to buy; fire must be released between purchases; a refused purchase plays a buzz and flashes the box red; Interact, Esc or gamepad B / Backspace closes. Touch: tap a node, then press and hold the Buy button (a finger anywhere else never buys); the X top-right closes. Sounds: move tick, a purchase chime, a denied buzz. Laid out against the canvas (`WorkshopLayout`): fits 360x360, 480x270, 600x270 (and 270x480 with short names).

---

### 10.3 Ships (implemented)

Beating HIGH RISK unlocks new ships, one at a time, each with its own feel and build space. A **win** is a HIGH RISK round (`"boss": true` wormhole) that ends **Survived** (5:00 reached) with the Motherlode cracked. A win with the **newest unlocked ship** unlocks the next one in `ships.json`; a win with an older ship counts in the stats but unlocks nothing. The summary then reads HIGH RISK BEATEN and NEW SHIP UNLOCKED: name.

| Ship | Feel | Starts with | Weapons | Themed evolutions | Workshop |
|------|------|-------------|---------|-------------------|----------|
| POCKET | the original, unchanged | Blaster | all 8 | the eight in 8.1 | `upgrades.json` |
| HAULER (gold) | big boxy freighter, slow, heavy turning, 1 armour plate, big magnet | Breaker (slow hard slugs; RIVET / WRECKER) | Breaker, Spread, Beam, Mines, Nova | Breaker + Ore Yield = Ore Crusher (ore flies to you); Nova + Armour Plating = Quake; Beam + Hooks = Mining Beam; Spread + Damper = Flak Cannon | HULL / CARGO / DRIVE / TOOLS, `hl*` nodes |
| INTERCEPTOR (pink) | tiny dart, very fast, twitchy, long drift, 2 lives | Needler (rapid short-range needles; STREAM / RAIL) | Needler, Spread, Chain, Seeker | Needler + Servos = Rail Driver; Spread + Targeting CPU = Flak Storm; Chain + Engine = Storm Coil | AFTERBURN / GUNS / PILOT / SALVAGE, `ib*` nodes |
| CARRIER (blue) | slow hexagonal mothership, built-in Phase Shield charge, fights with drones | Escort Wing (drones that fly out to ram rocks; PICKET / STRIKE WING) | Escort Wing, Seeker, Mines, Nova | Escort Wing + Drone Bay = Carrier Wing (ore flies to you); Nova + Shield = Supernova | HANGAR / SHIELDS / LOGISTICS / ENGINES, `cv*` nodes |
| DESTROYER (teal) | long gunship, very hard to fly: turn inertia (`turnAccel`), long drift, a long narrow hull (4 collision circles), 1 armour plate | Twin Battery (blasters fire from the bow AND the stern; SALVO / HEAVY SHELL) | Twin Battery, Spread (also fires both ways), Seeker, Mines, Chain | Twin Battery + Heavy Rounds = Dreadnought Guns; Spread + Fire Control = Broadside | HELM / GUNNERY / HULL / SALVAGE, `dd*` nodes |
| SWORDFISH (orange) | long and sharp: never stops in rounds (`minSpeed` 110), rams rocks met within 45 degrees of its nose (`ramArc`, `ramDamage` 16), 1 armour plate | Harpoon (fast piercing spears; VOLLEY / BARBED) | Harpoon, Spread, Chain, Seeker, Nova | Harpoon + Engine Tuning = Trident; Chain + Engine = Storm Coil; Spread + Damper = Flak Cannon | SPEED / BILL / SPEARS / SURVIVAL, `sf*` nodes (Honed and Tempered Bill raise ram damage) |
| TURRET (lilac) | anchored in the middle in rounds (`anchored`): it can only turn, so the player keeps swinging it round; big magnet, 1 armour plate; it still flies (slowly) in the hub | Autocannon (long-range rapid fire; QUAD / RAILGUN) | Autocannon, Orbit Drones, Beam, Chain, Nova, Seeker | Autocannon + Overcharge = Citadel Guns; Beam + Turn Servos = Lighthouse | GUNS / MOUNT / RADAR / SUPPLY, `tu*` nodes |

Each ship leaves some passives out (the Hauler has no Engine Tuning, Servos or Overcharge; the Interceptor no Magnet, Hooks or Shield; the Carrier no Engine or Servos), so its level-up cards differ. New passives: Armour Plating (`armor` +1, Hauler), Targeting CPU (Interceptor), Drone Bay (`drones` +1 in every drone weapon, Carrier), Fire Control (Destroyer), Serrated Bill (`ram` +30%, Swordfish), Bunker Plates (`armor` +1, Turret).

**Handling keys** (ship overrides): `turnAccel` (rad/s^2; 0 = instant): the turn rate builds up and dies away at this rate, so Classic keeps swinging after the stick is let go; Directional brakes in time to stop on the asked heading. Turn upgrades scale it too. `hull`: collision circles `[x, y, r]` along a long hull (rocks and blasts test each). `guns`: mounts `[x, y, angle]`; blasters and spreads fire from every mount at once (the blaster's live-bullet cap is per mount). `minSpeed` (rounds only): the speed never drops below it, topped up along the heading. `ramArc` / `ramDamage`: a rock touching the hull within `ramArc` degrees of the nose takes `ramDamage` x damage x the new `ram` stat; if that breaks it the ship is unharmed (0.12 s of grace past the pieces), otherwise it's an ordinary hit. `anchored` (rounds only): no thrust and no movement, only turning; the ship stays where it spawns, the middle. The demo pilot meets rocks head on with a ram ship, and steers its velocity (not just its heading) with a heavy-turning ship so it can still reach the wormholes.

**Data.** `ships.json` lists the ships in unlock order; the first (the Pocket) uses the main data files unchanged. Every other entry names a `ship-<id>.json` with `name`, `desc`, `ship` (overrides on `ship.json`: handling, `lives`, `shield`, `armor`, `color`, `shape` line segments and engine `flames`), `startingWeapon`, `shared` (ids of main weapons and passives it may be offered), its own `weapons` and `passives` (ids unique across all ships), `evolutions` (override or add an evolution on a weapon it has, keyed by weapon id) and its own `upgrades` tree (node ids unique across all trees; the save keeps one flat levels list, so each ship keeps its own purchases). A shared weapon keeps its normal evolution only if the ship has the required passive. Load errors name the ship's file. Each ship gets a `GameConfig` view with its pools, tree and starting weapon; the game swaps `Config` to it, so the sim needs no per-ship branches.

**New stats.** `armor`: plates per life; a hit takes a plate (shield first, then armour) with a ring and shield-hit sound and the respawn invulnerability, and a new life is whole again. HUD pips sit after the lives. `drones`: extra drones in every drone weapon.

**Picking a ship.** The Workshop title row holds `< icon NAME >`. Up from the tree's top row (or a tap) selects it; Left / Right or Fire / Buy (and the arrows on touch) changes ship, and Down returns to the tree. The details box shows the ship's description, specs and what unlocks the next ship. Ships can only be changed outside a round. The hub prompt reads SHIPS + UPGRADES once two are unlocked.

**Each ship has its own bank.** Ore a ship banks (rounds, hub pickups) goes into its own hold, and its Workshop only spends that hold, so grinding the Pocket can't buy a new ship's tree: a newly unlocked ship starts with an empty hold. The inventory strip shows the hold of the ship flown. Old saves' ore belongs to the Pocket.

**Workshop pages.** A tab line under the title holds four pages; Up from the tree reaches the tabs (Left / Right or Fire change page, or tap one), Up again the ship picker.
- **UPGRADES:** the ship's own tree, paid from its hold.
- **MASTERY:** one node per branch of the ship's tree (`masteries` in each tree, `masteryGrowth` 1.3), 15 levels of a small bonus in the branch's theme (+1% damage, +1% thrust and speed, +2% pickup radius, +0.05 s respawn invulnerability, ...). They open only once every node of that ship's tree is maxed, and each level costs 1.3 times the last (80 Iron, 10 Gold and 2 Plasma times the tree's `costScale` at level 1; level 15 is about 40 times that), so a maxed ship keeps a use for its ore.
- **FLEET:** the Mothership tree (`data/fleet.json`, REFINERY / LABS / DOCKS): small bonuses for every ship (extra ore chance, rarer rocks, death keep, XP, damage, a reroll, respawn invulnerability, pickup radius, a spare life), paid from the hold of the ship flown, `costScale` 3 and `costGrowth` 1.6.
- **PAINT:** cosmetics (`data/paint.json`, slots HULL / FLAMES / TRAILS), bought per ship from its hold (each ship's copy has ids `<ship>.<paint>`). Bought paint goes on at once; a press on owned paint takes it off or puts it back on (no hold, nothing spent). Hull paint colours the outline, life icons, armour pips and hit rings; flame paint the engine flames; a trail leaves sparks behind each engine while thrusting (particles only, no randomness, so the sim and snapshots don't change). Paint changes nothing in play.

**Save.** Worn paint is `ships.paint: { shipId: { slot: nodeId } }`. `resources` is the first ship's hold and `banks: { shipId: { resource: n } }` the others'; `ships: { unlocked, selected }` and `stats.winsByShip`; a locked or unknown selected ship falls back to the Pocket, and old saves start with only the Pocket. The run snapshot (v2) stores the ship flown and its armour plates.

## 11. UI / HUD / Screens

All rendered into the low-res target using a bitmap pixel font (3x5), so UI scales with the world. Screens lay out against the actual canvas size (centred, with vertical offsets from the 270 px reference layout), and level-up cards shrink to fit narrow canvases (checked at 360x360 and 600x270).

| Screen | Contents | Input |
|---|---|---|
| **Splash** | The official Brutal logo (BRUTAL License 2.2), see 13.7 | Any button / tap after 1 s skips |
| **Title** | Logo, "Press fire", version | Fire |
| **Home Base (hub)** | Flyable hub: base station, three wormholes, practice rocks, banked-ore readout, Interact prompts | Fly + fire; Interact at the base / a wormhole |
| **Workshop** | Branch columns, node icons, level pips, cost list, buy | Stick to move, fire to buy; hold fire to buy (guard against accidents) |
| **Launch** | Interact at a wormhole: Low / Mid / High Risk sector (7.5); every round on the same wormhole starts identically | Interact |
| **HUD (round)** | Top-left: lives icons (ship pips); top-centre: timer (mm:ss); top-right: ore icons with counts (compact, only collected types); bottom: XP bar with level number; bottom-left: weapon/passive icon row (small) | none |
| **Level-up** | Dimmed field, 3 cards | Stick left/right to highlight, fire to pick |
| **Pause** | Round: Resume only (leave by holding Interact 5 s). Hub: Resume, Quit to Title. Settings later | Stick/fire; Esc/Start/pause icon |
| **Round summary** | Count-up stats, ore gained | Fire to continue |
| **Game over (death)** | Ship fragments, kept % notice, summary | Fire to continue |
| **Touch overlay** | Circle stick + pause icon (top-right) + Interact button (bottom-right, hub and rounds) | n/a |

Phase 1 HUD: score and lives only (placeholder, minimal), plus an FPS/debug toggle.

Accessibility: option to reduce screen shake/flash, larger stick, colour-blind-safe asteroid tint alternative (shapes already differ per type), hold-to-confirm toggles.

---

## 12. Art and Audio Direction

### 12.1 Visual style

- **Vector-style line art on black**, rendered at a low internal resolution (default 480x270) to an offscreen render target, then **nearest-neighbour upscaled** with integer scaling and letterbox/pillarbox bars when needed. No filtering, no sub-pixel smoothing: lines are snapped to pixels.
- Lines 1 px wide; important elements (ship, player bullets) 1 px with a 1 px brighter core. Glow is faked by drawing a dim 2nd pass or palette tint, not blur.
- Explosions: short-lived radiating line fragments and pixel particles (a dozen per break), screen shake of 1–2 px on big kills (optional off).
- A subtle CRT-lite option (scanline mask in the upscale pass) is a stretch goal.
- **CRT post-process (implemented, `crt.json`, F2 toggles):** after playtest feedback the barrel curvature was reduced from 0.03 to **0.02** (about -33%); vignette (0.35) and corner radius (0.06) are unchanged, as both are measured on the curved image and stay consistent.
- **Space-warp shockwaves (implemented, CRT only; `crt.json` `shockwave`):** impacts and explosions send a lens-like radial ripple across the screen, smooth at full output resolution (not snapped to canvas pixels), sized by the event: a tiny ripple on bullet / beam / drone / chain-arc hits, small and medium on small and medium rock breaks, medium for missile, mine and Nova blasts (at least as wide as the blast), large on large breaks, Volatile explosions and ship death. Inside the ring only, the scanlines and aperture grille bend with the warp over a faint local black lift, and a soft rim glows at the wavefront, tinted by the source (the rock type's colour, red-white for Volatile blasts and ship death, a neutral blue-white for weapon hits) at about the bloom threshold so it glows gently without reading as a gameplay object. A faint red/blue split marks the ring. Everything outside the rings stays true black (0,0,0) for OLED screens. Rings stay round on any canvas aspect, follow the curvature, and wrap: a ring crossing an edge also ripples on the opposite edge. The plain (F2) output has no warp.

### 12.2 Palette (16 colours, fixed; all art restricted to it)

| Role | Hex |
|---|---|
| Background space | `#0b0c14` |
| Star dim / far | `#2a2f45` |
| Star bright | `#8a93b8` |
| UI text / ship | `#e8ecf4` |
| Iron / rock | `#9a8f86` |
| Copper | `#e07a3a` |
| Silver | `#b9d4ee` |
| Gold | `#f2c94c` |
| Crystal | `#4fe3e0` |
| Plasma / Volatile | `#d94fc8` |
| Danger / damage | `#e8463e` |
| Player bullets | `#fff6a8` |
| XP orb | `#6cf06a` |
| Shield | `#5aa0ff` |
| UI panel | `#1a1d2e` |
| UI highlight | `#ffd24a` |

Colour identifies resources everywhere (asteroid outline, ore chunk, HUD count, upgrade cost line), so the tint is the player's quick read.

### 12.3 Audio direction

- Chunky, sparse retro synth/noise SFX in the spirit of 8-bit arcade; generated or sampled at low bit depth.
- SFX list: shoot (varies per weapon), asteroid break (pitch by size), ore pickup (rising pitch combo), XP orb chime, level-up fanfare, thrust (loop, volume by throttle), hit, death, round-end warp, UI blip/confirm.
- Music: minimal looping ambient synth at home base; a driving 120–140 BPM loop in rounds that adds layers as the timer progresses (stems fade in at 2:00 and 4:00).
- Audio library is TBD (not covered by the brief's SDL + Vulkan packages): see Open Questions Q7. Abstract behind `IAudio` so it can be stubbed.

---

## 13. Technical Architecture

### 13.1 Layering

```
+--------------------------------------------------------------+
|  Platform host (per OS): window, SDL events, Vulkan device,   |
|  swapchain, file paths, lifecycle (Android)                   |
+---------------------+----------------------------------------+
                      | InputState, dt, Frame callbacks
+---------------------v----------------------------------------+
|  Game.Core (pure C#, no SDL/Vulkan refs)                      |
|   Simulation: ECS-lite world, systems, spawn director, rules  |
|   Data: JSON-loaded definitions, Save data models             |
|   Screens/State machine: Title, Home, Round, LevelUp, ...     |
|   Output: RenderList (draw commands in logical pixels)        |
+---------------------+----------------------------------------+
                      | RenderList / AudioEvents
+---------------------v----------------------------------------+
|  Game.Rendering (Vulkan via Brutal): low-res render target,   |
|  line/point batcher, font, nearest-neighbour upscale blit     |
|  Game.Audio (IAudio impl)                                     |
+--------------------------------------------------------------+
```

Suggested solution layout (adapt to the code already being built):

```
PocketSpace.sln
  src/PocketSpace.Core/        simulation, data, state machine (net library, no platform refs)
  src/PocketSpace.Render/      Vulkan renderer, line batcher, font, upscale
  src/PocketSpace.Platform/    SDL window/input/gamepad/touch -> InputState
  src/PocketSpace.Desktop/     entry point (Win/macOS/Linux)
  src/PocketSpace.Android/     entry point + lifecycle
  tests/PocketSpace.Core.Tests/
  data/                      JSON tuning (copied to output / packaged as assets)
```

Core has **no** reference to SDL/Vulkan. It takes an `InputState` and produces a `RenderList` and `AudioEvent`s. This makes the simulation unit-testable and deterministic (seeded RNG), and lets Android reuse the same Core.

### 13.2 Game loop and timestep

- **Fixed timestep simulation at 60 Hz** (dt = 1/60), accumulator pattern, max 5 steps per frame (spiral-of-death clamp). Rendering at display rate; interpolate positions/angles with `alpha` for smoothness (or snap, since pixel art; interpolation recommended for high-refresh monitors).
- Input sampled once per frame; per-step snapshot is held constant over the substeps (edge events like "fire pressed" latched until consumed).
- Pause stops the accumulator, but UI still ticks on frame time.
- Each round seeds two `System.Random` streams. The field, drops and combat share one. Starting Cache and the card roller use the other. A separate generator supplies fresh round seeds independently of time in the hub.

### 13.3 Entity storage

- Dense struct-of-arrays or an archetype-lite ECS; asteroids (hundreds), bullets, ore chunks, XP orbs and particles are high-count pooled entities. Use **fixed-capacity pools** with free lists, generation counters for handles, no allocation in the sim hot path (avoid GC hitches on Android).
- Entity kinds: Ship, Asteroid, Bullet(+Missile), Pickup (Ore/XP), Mine, Drone, Effect (particle/line fragment).
- Components (conceptually): Transform (pos, vel, angle, spin), Collider (circle radius), Health, Lifetime, TypeId (def index), Owner.
- Collision: circle-circle with a uniform grid broadphase (cell 32 px) with wrap-aware neighbour lookup (toroidal distance). A shape crossing the edge is tested against wrapped copies (or use toroidal delta in distance tests). Vector rendering draws a wrapped duplicate when near an edge.
- Systems (ordered): Input -> Ship control -> Weapons -> Movement -> Wrap -> Collision -> Damage/Break -> Drops -> Pickup/Magnet -> XP/Level -> Spawn director -> Lifetime cleanup -> Effects.

### 13.4 Data-driven tuning (JSON)

All numbers live in JSON loaded at startup (with a debug hot-reload on desktop). No gameplay constants in code beyond defaults for missing keys.

```
data/
  ship.json          handling + base stats
  asteroids.json     size classes, types, hp, weights, behaviours, drop tables
  difficulty.json    budget/speed/hp/rarity formulas, time gates, event waves
  resources.json     ids, colours, icons
  xp.json            curve coefficients
  weapons.json       per-level stats, evolutions
  passives.json      per-level stat modifiers (in-round)
  levelup.json       hand size, slot limits, card weights, fallback cards
  upgrades.json      permanent tree: nodes, prereqs, costs, effects
  ships.json         ship roster in unlock order (10.3)
  ship-<id>.json     one per unlockable ship: handling, pools, evolutions, tree
  fleet.json         the Mothership tree: upgrades for every ship (10.3)
  paint.json         cosmetics, bought per ship (10.3)
  palette.json       colours
```

Example (`asteroids.json` fragment):

```json
{
  "types": [
    { "id": "copper", "resource": "copper", "color": "copper",
      "hp": [4, 3, 2], "weight": 28, "minTimeSec": 0,
      "behaviour": { "kind": "sine", "amp": 6, "freq": 0.8 },
      "xp": [1, 2, 3] }
  ]
}
```

Modifiers use a **stat pipeline**: base (JSON) -> permanent upgrades -> in-round passives -> weapon level, computed into a per-round `ShipStats` struct on change (not per frame). Effects are described as `{stat, op: add|mul, value}` so new upgrades need no code.

### 13.5 Save data (permanent progression)

**Implemented (Phase 5):** `SaveSystem` + `ISaveStorage` in the platform-free game project (`FileSaveStorage` takes a directory, so an Android head can pass its app-data folder). Desktop uses `SDL_GetPrefPath("", "PocketSpace")` (e.g. `~/Library/Application Support/PocketSpace/`), `--save-dir <path>` overrides it and `--reset-save` deletes the save and backup first. Layout v1: `resources` and `upgrades` keyed by id, `stats` (rounds played / survived / returned / died, best level, best seconds, total ore, `oreByType`, `motherlodesCracked`), `settings` (master, music, sfx, musicMuted, crt, and from Phase 6a `controls` ("classic" / "directional") and `showFps`). Settings are **overrides only**: a key exists once the player changes it in game, otherwise `data/audio.json` / `crt.json` apply, so the tuned data defaults are never written back. Autosaves: entering the hub, the round end (with the bank, before the warp-out), each purchase, closing Settings, M / F2, pausing in the hub, launching from the wormhole, quitting to the title and closing the app outside a round. In-round cargo only reaches the bank at the round end, so quitting mid-round banks nothing. A save that won't parse is copied to `save.json.corrupt` and the `.bak` is loaded; the next save doesn't back up the corrupt file over the good `.bak`. v0 (an index-ordered `inventory` array with flat stats, the Phase 4 in-memory layout) migrates to v1 (fixture `tests/.../Fixtures/save_v0.json`).

- `save.json` (versioned: `"version": 1`) in the platform's per-user data directory (`SDL_GetPrefPath` equivalent). Content: resources banked, permanent upgrade levels, stats, settings.
- Write **atomically** (write temp -> flush -> rename) and keep one `.bak`. Save at: round end/return, any purchase, settings change, and on Android `OnPause`.
- Migration function per version bump; unknown keys preserved; corrupt file falls back to `.bak`, then new game with a warning.
- In-round state is **not** saved in save.json (an interrupted round on Android = treated as "return early" on next launch, or simply resume; see 13.6). **Implemented (resume run):** backgrounding mid-round (countdown or playing) writes a separate `run.snapshot` (`RunSnapshot`: a versioned, checksummed binary payload in base64) with everything the sim reads: field, ship, loadout, level-up hand and queue, timers, cargo, XP, swarms and the Motherlode. Particles, shockwaves, shake and the controls hint are dropped. Version 4 saves both random seeds and draw counts without changing either stream. The reader also accepts version 3 snapshots, which lack the original round seed. The next launch offers it once on the title (RESUME RUN / ABANDON RUN); resuming lands on the pause menu, abandoning is quitting mid-round (nothing banked). It is deleted when used, when the app returns to the foreground, when the round ends and by `--reset-save`; a damaged or unsupported snapshot is deleted with a warning.

### 13.6 Android considerations

- **Touch input:** pointer-id tracking; stick anchored on first touch in the stick zone; all other pointers = fire. Touch coords converted from physical pixels to logical pixels through the same letterbox mapping used for rendering.
- **Aspect ratios:** resolved by the resolution policy in 14.4: the canvas fills the screen at any aspect, the world wraps at the canvas size, and spawn budgets scale with the area.
- Safe areas / notches: HUD margins respect display cutouts; the stick zone avoids gesture-navigation edges (inset 24 dp).
- **Lifecycle:** on pause/background: pause the sim, save, release audio focus, stop the vsync-driven loop; on resume: recreate the Vulkan surface/swapchain if lost (`VK_ERROR_SURFACE_LOST` / `OUT_OF_DATE`), resume to the pause screen (never auto-resume into action). Handle `onTrimMemory` by dropping caches. Rotation locked to landscape.
- **Performance:** no per-frame allocations; batch lines into one dynamic vertex buffer; render target is tiny so the fill cost is negligible; target 60 fps on mid-range devices. Provide a 30 fps fallback toggle (battery).
- Back button = pause. Haptics optional (short pulse on hit/level-up). Install size: the whole game should be well under 50 MB.
- Gamepad on Android uses the same SDL path as desktop.

### 13.7 Rendering approach

- One offscreen colour target at logical resolution (e.g. 480x270, R8G8B8A8) with nearest sampling; draw: clear -> lines/points (a dynamic vertex buffer, `LINE_LIST` with `lineWidth` 1, or thin quads for portability, since wide lines are not universally supported) -> text (bitmap font quads) -> then a final pass blits to the swapchain with an integer scale and centred viewport, nearest filter.
- Because Vulkan line rasterisation rules vary subtly by GPU, prefer **quad-based 1px lines** snapped to pixel centres for consistent results, or a CPU-side Bresenham into a small RGBA buffer uploaded each frame (480x270 = 129,600 px, trivially cheap; the most deterministic, identical on every GPU). **Decision for Phase 1: whichever the in-progress code already uses; keep the `RenderList` abstraction so the backend can be swapped.**
- Window resize/DPI change: recreate swapchain; the target stays fixed.
- **Shockwaves (implemented):** the sim raises shockwave events (centre in canvas px, strength, max radius, duration, rim colour) into `ShockwaveBuffer`, a fixed 16-slot store in the platform-free game project (no per-frame allocation; when full the oldest wave is replaced; purely visual, deterministic and tested headless in `ShockwaveTests`). Each frame `CrtRenderer` evaluates the active waves (radius eases out, ring widens, displacement / lift / rim fade with age) and writes them into a small uniform buffer (binding 2, dynamic offset, one 1 KiB slice per frame in flight; 16 waves exceed the 128-byte push-constant minimum). `Shaders/shockwave.glsl` is included by `bright.frag` and `crt.frag`, so the same displacement moves the bright-pass sampling (the bloom bends with the lines) and the composite's canvas, scanline and mask sampling, in canvas UV after the curvature mapping. Distances are measured to the nearest wrapped copy of the centre, in canvas-height units so circles stay round. Every term has compact support inside its ring, so pixels outside stay exactly zero. `--capture` also saves the presented CRT frame (`*_out.png`) and takes extra `_warp` shots while a big wave expands.
- **Brutal logo splash (implemented, BRUTAL License 2.2):** on launch, before the title, the official Brutal logo (the white variant from ahwoo.com/brutal-branding for black backgrounds, `src/PocketSpace.Game/Assets/LOGO_BRUTAL_WHT.png`, embedded byte for byte) is shown alone, centred on black, for about 2 s: 0.4 s fade in, hold, 0.4 s fade out; any key, button, click or tap after 1 s skips it with a 0.25 s fade (`SplashSequence`). It is never drawn through the pixel canvas or the CRT / bloom / shockwave pass, which would alter it: `SplashLogo` decodes the PNG (a small BCL-only decoder, `PngDecoder`), area-averages it in premultiplied alpha to exactly half the output's shorter side (keeping its aspect, never upscaled, re-fitted on resize / rotation) and composites it on black, and `VulkanPresenter.PresentSplash` copies that into its own image and blits it 1:1 into the cleared swapchain image (no filtering). The fade only scales it toward black. The GPU pre-warm frames (black) run before it, the sim pre-warm while the logo holds. `--capture` writes `splash_out.png` (the presented frame) beside `splash_logo_expected.png`; they match exactly.

### 13.8 Testing and tooling

- Unit tests for Core: splitting rules, wrap distance, collision, XP curve, card selection, upgrade stat pipeline, save round-trip/migration.
- Debug overlay (toggle key): FPS, entity counts, current time/budget, spawn weights, give-resources, force level-up, set time, godmode.
- Headless **simulation soak test**: scripted bot plays N rounds with fixed seeds to check for crashes and balance outliers (ore/round, levels/round).
- Code follows the RocketWerkz coding standard (see the enterprise skills) and builds on CI for all four targets where feasible.

---

## 14. Balance and Tuning Notes

### 14.1 Targets per round (average player)

| Metric | Target |
|---|---|
| Asteroids broken (all sizes) | 250–400 |
| Levels reached | 10–14 |
| Iron collected | 120–250 |
| Rare ore (Copper+) | 20–60 total |
| Death rate before 5:00 | ~15% |

(The per-tier death-rate row was removed: there are no cross-round tiers, 7.4. Difficulty within a round is the same every round; permanent upgrades are the only thing that changes between rounds.)

### 14.2 Early upgrade affordability

First Workshop purchase after round 1 (about 100 Iron): 2-3 early nodes. Mid-game (rounds 5–8): the first silver/gold purchases. Full tree requires roughly 30+ rounds (tunable by `costScale`).

**Balance pass #1 (Phase 5), measured** with `BalanceTests` (headless, 480x270, demo pilot flying hub -> wormhole -> round x3, seeds 11/22/33/44/55; bank after three rounds, cheapest first-level nodes first, prerequisites respected):

| Pilot | Per round | First-level upgrades affordable after 3 rounds |
|---|---|---|
| Dodging demo pilot (stand-in for a weaker player: dies every round at 0:40-3:50, banks 50%) | 21-387 broken, level 3-13, 9-179 Iron held | 3 3 5 6 6 (median 5) |
| Invulnerable demo pilot (`--god`; survives every round) | 314-1134 broken, level 12-19, 233-627 Iron held, 60-300 Copper+ | 10 (every Iron/Copper/Silver node it can reach) |

A 14.1 "average" player (about 185 Iron and 40 rarer ore a round, 85% survival) lands between the two at roughly 7-9 first-level nodes after three rounds and 3-4 after the first, so the acceptance target (at least 5 after ~3 rounds) holds with margin; the weak bot sets the floor. Finding for pass #2: the invulnerable bot breaks 1.5-3x the 14.1 asteroid and ore targets (it never stops shooting and can't die), so the per-round targets should be re-checked with real-player telemetry before touching drop rates; costs, not drops, were tuned here.

### 14.3 Pitfalls to watch

- **Screen clutter:** pool caps (e.g. max 150 asteroids, 200 pickups, 400 particles) with graceful culling of oldest particles/pickups.
- **Pickups behind the camera of attention:** orbs should be bright and the magnet strong enough to make hoovering feel good.
- **Wrap fairness:** no spawn within 40 px of the ship; a "bullet wrap" lifetime keeps shots from circling forever.
- **Touch fire discoverability:** show a brief tutorial hint ("tap anywhere to shoot") on first launch.

### 14.4 Resolution

**Resolution policy (decided, implemented):** the internal canvas size is chosen at startup and on every window resize. Take the **largest integer scale** such that the window's shorter side lands in **270-360 canvas pixels**, then canvas = window / scale (floored), so it fills the screen exactly with no letterbox; only a sub-scale remainder (odd sizes) is letterboxed. Examples: 720x720 -> x2 = 360x360; 1920x1080 -> x4 = 480x270; 2400x1080 -> x4 = 600x270; 2560x1440 -> x5 = 512x288; 1280x720 -> x2 = 640x360. If no scale lands in range (e.g. a 500 px short side), the scale whose short side is closest to the range wins. Windows with a short side under 270 keep a 270 px short side and are downsampled. The long side is capped at 3x the short side. (`Resolution.Choose`.)

- The **playfield / wrap bounds equal the canvas size**.
- The threat budget and the asteroid / pickup / particle pool caps scale by playfield area relative to 480x270 (`AreaScale`), so density is the same at every aspect. Swarm sizes don't scale (they converge on the ship).
- HUD and menus lay out against the actual canvas size; nothing assumes 480 wide.
- The Vulkan presenter recreates the canvas image, staging buffers and the CRT bloom targets / framebuffers when the canvas size changes (CRT and plain paths).
- Desktop `--window WxH` opens the window at that pixel size to test aspects; `--resize-at <s>:WxH` resizes it mid-run.

### 14.5 Balance measurements and local playtest logs

The [balance runner](tools/Balance/README.md) records simulated rounds and produces CSV tables and an offline interactive report. The [December baseline](docs/balance-baseline.md) covers 126,592 runs across seven ships. Section 14.1 gives human pacing targets. Bot results vary considerably with steering, permanent progress and draft choices.

Desktop players can opt in for one launch with `--balance-log <file.jsonl>`. An iOS development build made with `tools/build-ios.sh --playtest` records new rounds automatically in Files under Pocket Space → Playtests. Standard iOS builds leave recording off. Both platforms write locally at round end. Player, demo, test and simulated sources are analysed separately. In recording builds, tapping Interact at a wormhole launches on release. Holding it for 0.5 seconds opens the seed keypad for that sector. Launch starts the warp and Back returns to flight. Home Base → Pause → Round Seed remains available to queue a seed for one round. Records include the build version, round seed, whether it was selected, starting settings, hull, sector, upgrades, card offers and decisions, damage and overkill by source, ship hits, minute totals, boss time, outcome and cargo. There is no network collection. See the runner guide for interpretation and exclusions.

---

## 15. Phased Implementation Plan

Each phase is shippable/playable on desktop, with the acceptance criteria demonstrable via a short checklist. Android build arrives in Phase 6, but code in earlier phases must keep Core platform-free and the input abstraction touch-ready (touch mapping may be implemented earlier if cheap).

### Phase 1 — Flight, shooting, splitting (IN PROGRESS)

**Goal:** the classic Asteroids core, rendered in pixel/vector style on all desktop platforms.

Tasks:
1. Solution skeleton, Core / Render / Platform split, `dotnet build` on Win/macOS/Linux.
2. SDL window, Vulkan device, swapchain; low-res render target; nearest-neighbour integer-scale blit with letterboxing; resize handling.
3. Line/point batcher; pixel-snapped 1px lines; bitmap font (score text).
4. `InputState` abstraction; keyboard WASD+Space; gamepad left stick + trigger; touch virtual stick + tap-to-shoot (may be implemented now or stubbed until Phase 6, but the interface must exist).
5. Fixed-timestep loop (60 Hz) with interpolation.
6. Ship: rotation, thrust, inertia, drag, screen wrap, thrust flame visual.
7. Bullets: pooled, lifetime, wrap, cooldown.
8. Asteroids: procedural shapes, Large -> Medium -> Small splitting with inherited velocity; circle collision with toroidal distance; bullet-asteroid and ship-asteroid collision.
9. Basic wave spawner (clear field -> next wave +1 Large), score, simple lives (3) and respawn/invuln, game-over -> restart.
10. Particle/line-fragment explosion on break and ship death.
11. Handling and asteroid parameters loaded from `ship.json` and `asteroids.json` (so later phases do not refactor).

Acceptance criteria:
- Runs at 60 fps on Win/macOS/Linux; window resizing keeps crisp, integer-scaled, undistorted pixels with letterboxing.
- Ship feels like the original: rotate, thrust, drifts with inertia, wraps at all four edges; bullets wrap and expire.
- Shooting a Large splits into 2 Medium, each into 2 Small; Small is destroyed; verified by a unit test of the break rules.
- Keyboard and gamepad both fully control the game; touch input produces the same `InputState` in a simulated test.
- No managed allocations per frame in steady state (verify with a GC counter in the debug overlay).
- Core assembly has no references to SDL or Vulkan.

### Phase 2 — Mining, resources, XP

**Goal:** breaking rocks yields collectible resources and XP; the first sense of progression.

Tasks:
1. Asteroid type system from JSON: Iron, Copper, Gold (+ HP per size, tint, behaviour kinds: straight, sine, erratic).
2. HP and damage model (bullet damage stat); hit flash.
3. Drop system: ore chunks + XP orbs, drop tables by type/size, lifetime and blink, velocity damping.
4. Pickup + magnet system; pickup SFX hook (event only).
5. Resource inventory (per-round cargo), HUD: ore counts, XP bar, level number.
6. XP curve from `xp.json`; level counter increments (a placeholder "LEVEL UP" flash; no cards yet).
7. Spawn director with threat budget and per-minute scaling, type weights.
8. Pool caps and culling.

Acceptance criteria:
- Each asteroid type is visually distinct, has the specified HP/behaviour, and drops the right resource colour.
- Ore and XP are collected by touching and via the magnet; uncollected items expire.
- The XP bar fills and the level increments at the values in the curve (unit-tested).
- Changing a JSON value (e.g. copper weight) changes behaviour without recompiling.
- A scripted 5-minute soak at default settings remains >= 60 fps with up to 150 asteroids and 400 particles on a mid-range desktop.

### Phase 3 — Level-up cards and weapons (IMPLEMENTED)

Status: all 8 weapons, all 11 passives, Gatling Pulse evolution, Phase Shield, queued full-pause card UI (keyboard, gamepad, touch), HUD icon row. Unit tests cover 10k seeded draws, weapon level data, the stat pipeline, queued level-ups and a card-picking bot.

**Goal:** the Vampire Survivors-style in-round build.

Tasks:
1. Level-up flow: pause sim, card UI (3 cards, stick select, fire confirm), queue multiple level-ups.
2. Card generation: weighted pool, slot limits, no duplicates, fallback cards, RNG stream.
3. Stat pipeline (base -> passives -> weapon level) and `ShipStats` rebuild on change.
4. Weapon framework (`IWeapon`/data-driven weapon definitions, per-level stats, auto-fire timers) and implement: Pulse Blaster (refactor), Spread Cannon, Orbiting Drones, Seeker Missiles (the first four required).
5. Remaining weapons: Beam Laser, Mine Layer, Chain Arc, Nova Pulse (can slip to Phase 6 polish if schedule requires; at least 6 total weapons by end of phase).
6. Passives (all in 8.2 that are not meta-dependent), shown in the HUD icon row.
7. Icons (16x16) for weapons/passives; card art/layout.
8. Optional evolutions (data format first; 1–2 implemented).
9. Lives/damage model finalised (hit, respawn invulnerability, shield).

Acceptance criteria:
- A level-up always offers exactly 3 distinct valid cards (or fewer + fallback), never offers maxed items, respects slot limits (unit-tested over 10k seeded draws).
- Each weapon's levels 1-5 visibly change behaviour per `weapons.json` and its numbers match the data.
- Passives change stats as described (verified by stat-pipeline unit tests).
- A full test run with a bot picking random cards never crashes or deadlocks the level-up flow, including simultaneous level-ups.
- Fully playable with only the single stick + fire input (card selection included) on keyboard and gamepad.

### Phase 4 — Rounds, timer, home base (IMPLEMENTED)

Status: Title -> Home -> Countdown (3 s, field frozen, ship can turn) -> Round -> RoundEnd (1.5 s warp-out with the field fading, or a 2 s death beat) -> Summary (count-up) -> Home. The HUD timer counts down (yellow under 0:30, flashing red under 0:10). Pause menu (Resume / Return to Base) on Esc/P, gamepad Start or the touch pause button; `PocketSpaceGame.Pause()` is the entry point for Android backgrounding. Banked inventory (`Inventory`) is in memory. Home base shows the six-resource readout, a docked ship, lifetime stats, Launch and a Workshop placeholder panel (Phase 5). All menus use the shared `Menu` (stick/D-pad/arrows/WASD move, fire/A/trigger/Enter select, tap an item). F3 toggles a debug overlay (threat budget, speed/HP multipliers, live type mix). Silver, Crystal, Volatile and Dense are in (5.2). Tests: cargo outcome table, exact 5:00 auto-return with bonus and chest, return early at 0 s / 1 s / 40 s, pause and tap input, the full screen flow, round 1 vs round 50 identical (full state snapshot, then 100 s of identical play), no leftovers after a round, t=0:10-0:50 vs t=4:00-4:45 sim distributions over 5 seeds, and each new type's behaviour. Smoke: `--demo --god --time-scale 10` plays a whole round to the summary and home (`--round-seconds` also overrides the round length).

Superseded since: the home menu screen became the in-world hub (10.1), and Return to Base moved from the pause menu to the 5 s Interact hold (7.1). See "Hub, Interact and resolution" below.

Decisions: escalation is within a round only and `StartRound` resets every in-round field (asserted by the round 1 vs 50 test). Silver has no time gate (the GDD gates only Dense, Crystal and Volatile). Settings/Quit are not in the pause menu yet (settings arrive in Phase 5). On desktop Esc pauses or resumes in a round, goes back to the title from home, and quits from the title.

**Goal:** the round loop and the base screen.

Tasks:
1. Game state machine: Title -> Home -> Launch -> Round -> Summary -> Home.
2. Round timer (5:00), countdown start, end-of-round warp-out, early Return (pause menu), death flow with kept-cargo rules from section 9.1.
3. Within-round difficulty escalation: formulas from `difficulty.json`, time-gated asteroid types, swarm events and telegraphs, remaining asteroid types (Silver, Crystal, Volatile, Dense).
4. Bank cargo to a persistent inventory object (in memory; disk comes in Phase 5).
5. Home base screen + Round Summary screen, HUD timer, pause menu.
6. Fresh run state at each round start (everything in-round reset; test enforced).

Acceptance criteria:
- A round ends at exactly 5:00 with auto-return; Return Early works at any time; death follows the chosen death rule (default 50%).
- Cargo banked equals the outcome table in 9.1 (unit tests for each outcome).
- Starting a new round shows no leftover weapons/levels/pickups/asteroids from the previous round.
- Spawn counts, speed, and type mix change over the 5 minutes per the formulas (verified in the debug overlay and by a sim test comparing t=0:30 vs t=4:30 distributions).
- No cross-round difficulty state exists: round 1 and round 50 start identically (test enforced).

### Hub, Interact and resolution (IMPLEMENTED, between Phases 4 and 5)

Status: the canvas size follows the window (14.4); `InputState.Interact` (R / gamepad Y / touch button, gamepad fire moved to A with RT as an alternate); hold Interact 5 s to warp home (7.1); the pause menu in a round is Resume only; the home menu is replaced by the flyable hub (10.1). Tuning: `fleeHoldSeconds` and `hub` in `difficulty.json`. Tests: canvas size table (the examples in 14.4 plus odd and tiny sizes), area-scaled budgets, layouts at 360x360 / 600x270 / 270x480, the 5 s hold warping home with 100% cargo while flying and shooting, release and death cancelling, the launch press not charging a flee, hub rocks harmless and banking Iron directly with no XP, hub respawn, Interact at the wormhole starting a fresh round, hub pause to title. Smoke: `--demo` flies hub -> wormhole -> round; `--demo-flee` also holds Interact to test the warp; `--capture <dir>` saves canvas PNGs; `--touch-ui` shows the touch buttons.

### Phase 5 — Permanent upgrades and save (IMPLEMENTED)

Status: `data/upgrades.json` (16 nodes in 4 branches, Warp Drive left out) loads into `UpgradesConfig`; `UpgradeRules` does cost (`base * costGrowth^(level-1) * costScale`), prerequisites, max level and the purchase transaction. Owned levels feed the stat pipeline through `Loadout.Permanent` (`ShipStats.Build` takes passives and upgrades as `IEffectSource`s); new permanent stats `extraLives`, `invulnerability`, `deathKeep`, `rerolls`, `weaponSlots`, `rareWeight`, `startingCache`. They apply at round start (and in the hub for handling): lives, respawn invulnerability, shield, death keep, rerolls (Interact on the level-up cards), Starting Cache (a weapon, or the "STARTING CACHE" two-card hand), Armoury Slot, Cargo Scanner. Workshop UI and save as described in 10.2 and 13.5. Hub pause menu: Resume / Stats / Settings / Quit to Title; Stats shows rounds played / survived / returned / lost, best level, longest round and lifetime ore by type; Settings has master / music / effects volume, music on/off and CRT on/off (M and F2 also persist). `InputState` gained `Back` (gamepad B, Backspace) and `Pointer` (a held finger, for the touch Buy button). Tests (`MetaTests`, `BalanceTests`): exact cost deduction and 1.5x level scaling, prerequisites / max level / funds, every upgrade's effect in the next round (lives, stats, respawn invulnerability at go, shield, beacon death banking and its cap, rerolls, cache L1/L2/L3, armoury slot, scanner weights), save round-trip, unknown keys kept, atomic write + `.bak`, corrupt -> `.bak` recovery (and both corrupt -> new game), v0 fixture migration, quit mid-round banks nothing, autosaves at the round end and in the hub, settings defaulting to the data and not writing `audio.json`, the Stats / Settings panels, Workshop keyboard hold-to-buy / denied / back, touch tap + hold Buy, layout fits at 480x270 / 360x360 / 600x270 / 270x480, and the 3-round balance sim (numbers in 14.2). Smoke: `--demo` now flies to the base after each round and buys the cheapest affordable node (`[Workshop] bought ...`), with `POCKETSPACE_VK_VALIDATION=1` reporting 0 messages at 360x360 and 600x270.

Decisions: Classic lives, so Spare Parts adds starting lives. Cargo rules unchanged (death 50% + Beacon, warp 100%, survive 100% + 10%). No abandon option; quitting mid-round banks nothing. Settings in the save are overrides of the data defaults. Warp Drive is out of the tree (later removed for good, Q10). Rerolls use Interact (no new button). Stats and Settings live in the hub pause menu rather than separate stations. Upgrades also apply to the hub ship (same base loadout otherwise). Phase Shield Core stacks with the in-round Phase Shield passive. Rarity boost applies to every type richer than Iron. A save from a newer version loads its known fields.

**Goal:** meaningful meta progression that persists.

Tasks:
1. `upgrades.json` tree loader, prerequisite and cost logic, purchase transaction.
2. Workshop UI (branches, nodes, costs, level pips, hold-to-buy).
3. Apply permanent upgrades through the same stat pipeline at round start (extra lives, engines, damage, cooldown, magnet, XP, ore yield, rerolls, starting cache, starting shield, respawn invulnerability, Emergency Beacon).
4. Versioned `save.json`, atomic write, backup and migration; autosave points.
5. Stats screen and settings persistence.
6. Balance pass #1 (cost curves, ore/round targets from 14.1).

Acceptance criteria:
- Buying an upgrade deducts the exact cost, enforces prerequisites and max levels, and its effect is observable in the next round.
- Quit and relaunch preserves resources, upgrades, and settings; a deliberately corrupted `save.json` recovers from `.bak` without a crash.
- Save round-trip and migration are unit-tested; a v0 fixture upgrades cleanly.
- After ~3 rounds, a typical player can afford at least 5 first-level upgrades (balance sanity).

### Phase 6 — Android, polish, audio

**Goal:** ship-quality on all four platforms.

Tasks:
1. Android head project: SDL activity, Vulkan surface, touch input finalised (floating stick circle, tap-to-fire, multi-touch), lifecycle (pause/resume/surface loss), safe areas, landscape lock, back button, haptics.
2. Aspect-ratio handling per 13.6 on the real device matrix (16:9, 19.5:9, 21:9, 4:3 tablets).
3. Audio integration (`IAudio` backend), all SFX in 12.3 and music layers; volume settings.
4. Juice (6b, done; tuning in `data/juice.json`): screen shake (trauma per event: large break, Volatile blast, ship death, swarm arrival, level-up; offsets the presented image sub-pixel inside the fixed CRT tube, capped at `shake.maxOffset`; Settings > Screen Shake, saved, default on; never touches the sim), hit-stop (45 ms on large breaks, 80 ms on ship death, capped at 90 ms total; small/medium hits never stop), pickup combo pitch (rapid pickups climb a major-pentatonic run; a same-instant burst shares one step), level-up transition (the sim eases to 0 over 0.35 s while an XP-green pulse + shockwave leaves the ship and a new major brass fanfare plays, the cards slide/pop in over 0.3 s with input ignored until they're in, the sim eases back up over 0.2 s after the pick; queued level-ups slide the next hand in over 0.18 s with the short arpeggio, no second intro), warp transitions (streaks rush into the wormhole and the screen whites out; home at the round end a radial zoom out of the ship and white-out; arrivals in the sector, summary and hub clear the white with outward streaks and a shockwave; Settings > Reduce Flashes, saved, default off, fades to dark instead of white and tones down hit flashes, the Nova Echo strobe, the level-up flash ring and shockwave glow, never touching the sim). Startup pre-warm (a throwaway game runs every screen, plus black frames through each GPU pipeline variant) removes the first-hub / first-level-up hitches.
5. Tutorial hints (first launch), accessibility options, final font/icon passes.
6. Performance pass (allocations, GC, battery 30 fps option), packaging (Windows zip/installer, macOS app bundle, Linux AppImage/tarball, Android APK/AAB).
7. Balance pass #2 using telemetry; remaining evolutions if time.

Acceptance criteria:
- Android build plays start-to-finish with touch alone; stick + tap-to-shoot work simultaneously; backgrounding and returning never crashes or loses banked resources.
- Stable 60 fps on a mid-range Android (reference device TBD) at 4:30+ late-round load; no per-frame GC allocations.
- Audio plays on all platforms; muting works; no clipping.
- All platforms pass the manual regression checklist (launch, round, level-up, die, return, buy, relaunch).
- Packages produced for all four platforms from CI.

---

## 16. Risks

| Risk | Mitigation |
|---|---|
| Vulkan line rendering inconsistencies across GPUs/Android | CPU raster to a small buffer or quad-based lines behind `RenderList` abstraction |
| Touch controls feel bad (stick + tap) | Early playtest in Phase 4 on a device; adjustable stick size/position |
| Screen clutter makes the game unreadable at 480x270 | Pool caps, palette-by-resource, try 400x225, pickup timeouts |
| Balance spiral (too easy or too hard late) | JSON tuning, bot soak tests, telemetry |
| GC hitches on Android | Pooled entities, struct data, allocation tests in CI |
| Scope creep in weapons | Ship first 6; evolutions optional |
| Audio library unspecified | `IAudio` abstraction; pick backend in Phase 6 (or earlier spike) |

---

## 17. Open Questions

1. ~~Death penalty~~ **RESOLVED:** running out of lives keeps 50% of cargo (Emergency Beacon upgrade can raise it). See 9.1.
2. ~~Fire button semantics after Phase 3~~ **RESOLVED:** holding Fire shoots the primary blaster; while Fire is held each secondary weapon fires as soon as it is off cooldown, then goes back on cooldown. Nothing fires while Fire is not held. See section 3.
3. ~~**Auto-fire default**~~ **RESOLVED** by Q2: hold-to-repeat on all platforms.
4. ~~**Aspect ratio policy**~~ **Resolved:** canvas sized from the window (largest integer scale with a 270-360 px short side), playfield = canvas, budgets scaled by area (14.4).
5. **Brake / reverse input:** should "down" (S / stick down) do anything (brake, flip, nothing)? Proposal: nothing in v1; possible Damper-style brake as a permanent upgrade.
6. **Drop rule:** ore on every break (proposed) vs only on final break; which feels better against the XP orb economy?
7. **Audio stack:** Brutal packages listed (SDL, Vulkan) do not cover audio; is there a Brutal audio package, or should we use SDL audio / a third-party library?
8. ~~**Level-up pause**~~ **RESOLVED:** full pause; multi-level-up bursts queue one hand per level (section 8).
9. ~~**Tier model**~~ **Resolved:** no cross-round tiers. Every round starts the same; escalation is within the round only.
10. ~~**Active abilities**~~ **RESOLVED (removed):** Warp Drive is removed from the game permanently; all upgrades stay passive, keeping the "one button" rule. See 10.2.
11. **Score:** keep an arcade score/high-score alongside mining, or drop it after Phase 1?
12. **Currency sinks:** should Plasma/Crystal be used only in the tree, or also for a one-off "launch loadout" consumable?
13. **Target hardware:** minimum Android API level, reference devices, and minimum desktop GPU/Vulkan version (MoltenVK on macOS assumed).
14. **Round length and pacing:** fixed 5:00 (resolved by design: every round is identical, escalation is within the round only).
15. **Name and branding:** working title only; legal check on the "Pocket Space" name (and avoiding the classic "Asteroids" trademark) before any public release.
