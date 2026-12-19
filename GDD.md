# Pocket Space — Game Design Document and Implementation Plan

**Flight progression playtest · 19 December 2026**

**The Hold** is home. **The Asteroid Belt**, or **The Belt** for short, is where a pilot risks a Ship to bring back Ore and Modules.

[Launch and encounters](#7-round-structure-and-difficulty-scaling) · [Damage and loss](#9-ship-damage-and-loss) · [Traders](#104-visiting-traders-and-barter) · [Modules](#105-modules) · [Balance evidence](#141-distress-beacon-trials)

Sections 1–14 describe the current branch. Section 15 records implementation milestones. Proposed [active skills for evolutions](docs/evolution-actives.md) remain a separate experiment.

---

## 1. Overview

Pilot a Ship through a wrapping asteroid field. Break rocks for Ore and XP, pick cards to build a loadout, and hunt Bosses for exclusive Modules. A damaged Ship can warp back to The Hold early. Staying for the next Boss risks the Ship, its equipment and everything in Stow.

**Tech:** C#, RocketWerkz Brutal packages (SDL for window/input/gamepad/touch; Vulkan for rendering).
**Platforms** include Windows, macOS, Linux, Android and iOS.

### 1.1 Pillars

1. **Classic feel first.** Rotate/thrust/inertia/wrap must feel like the 1979 original. Everything else layers on top of that without changing the core handling.
2. **Steer and shoot.** A single stick handles flight and aim. Brake lets a pilot turn while coasting. Interact handles nearby actions and escape.
3. **Breaking rocks is the reward.** Splitting, sparks, ore drops, and XP vacuum must be juicy and readable.
4. **Risk what you fly.** Choose a run lasting 5, 10 or 15 minutes. Fleet research and Mastery outlast a lost hull. Equipment fitted to that Ship is at risk.
5. **Readable chaos.** Low-res vector line art, strict palette, clear silhouettes per asteroid type even when the screen is crowded.

### 1.2 Non-goals (initially)

Multiplayer, story, procedural levels beyond the single arena, microtransactions, online leaderboards.

---

## 2. Core Loop

1. **Prepare at The Hold.** Dock and open Ships on the map. Buy Upgrades, fit Modules or barter with a visiting Trader. All Ships share the Ore stored at The Hold.
2. **Launch.** Approach an unlocked wormhole, optionally set a Seed and hold Launch. Risk determines the number of five-minute stages and the completion bonus.
3. **Build in The Belt.** Break rocks, fill Stow and earn XP. Pick one card per level. Defeating an Elite grants an extra choice. Each stage ends with a chance at a Boss-exclusive Module.
4. **Decide when to leave.** Warp early to secure Cargo and salvage, or stay for the completion bonus. A destroyed Ship loses its equipment and Cargo.
5. **Return.** The summary shows what reached The Hold, what was lost and progress toward the next Ship. Time flown in The Belt advances the next Trader draw.

Weapons, Supports, weapon Mods, level and XP reset after each run. A fitted Module remains installed across safe returns. Section 9.1 lists what survives destruction.

---

## 3. Controls

All gameplay input maps to an abstract `InputState { Turn; Thrust; Brake; Fire; Interact; Pause; ... }` produced by the platform layer. The simulation never reads devices directly.

Movement semantic (all platforms) depends on the **Controls** setting (pause at The Hold -> Settings, saved; default **Classic**):

- **Classic:** **Move.X** = rotate (left/right), **Move.Y positive** = thrust. Down = nothing. No reverse thrust, matching the original.
- **Directional:** the input direction (stick, D-pad, WASD / arrows as 8 directions, or the touch stick) is a target heading.
  The ship turns toward it the short way round at the classic turn rate and thrusts along its facing, scaled by the
  tilt (digital = 1) and by max(0, cos(angle to the target)), so it starts moving as it comes round and never thrusts
  backwards. Inertia, drag and max speed are the same as Classic; releasing coasts. A 0.15 dead zone applies; with no
  input there is no turn and no thrust. `ShipSteering` in `PocketSpace.Game` does both, for every input device.

**Input mode.** The last deliberate input controls the game and its prompts. A fresh key or gamepad press,
left-stick tilt or trigger pull hides the touch controls and acts immediately. A finger on either touchscreen
brings them back. The first touch can steer, shoot, tap a visible item or drag a list. Landing on a hidden
flight button reveals it without activating it. A mouse, pen or trackpad never counts as touch.

Changing modes releases the previous controls and cancels unfinished holds and drags. Short presses count
for one simulation step. Held buttons, key repeats and stick drift cannot take control back. A gamepad
connected at startup gets gamepad prompts. Losing the active pad pauses flight and, if no pad remains,
restores touch on mobile or keyboard on desktop.

| Platform | Rotate | Thrust | Shoot | Interact / flee | Menus / cards |
|---|---|---|---|---|---|
| Keyboard | A / D (arrows) | W (up) | Space | R | A/D move selection, W/S for lists, Space/Enter confirm |
| Gamepad (Nintendo labels) | Left stick X, D-pad | Left stick up, D-pad up | B (south) or unassigned ZR | X (north) | Stick to select, B to confirm, A to go back, + or - to pause |
| Touch | Virtual stick X | Virtual stick up | Tap/hold the right half | Diamond above Brake in The Belt | Tap a card / button |

(Rotate / Thrust columns are the Classic scheme; in Directional the same inputs give the heading.) On Android the
system Back button / gesture opens and closes the pause menu and quits from the title.

**Controller labels.** In The Hold, open Settings > Controller Type to choose Nintendo (default), PSX or Xbox.
This changes prompts on both screens and keeps every action on the same physical button. Settings > Controller Buttons
lets you reassign Thrust, Shoot and Leave. The game saves bindings and controller type separately.

**Brake.** Hold B on the keyboard, the left trigger when unassigned on a gamepad, or the large square at bottom right on touch. Brake cuts thrust while the stick continues to turn the Ship. Existing velocity, drag and Ship-specific movement limits still apply. Release to restore thrust from the current stick position.

**Touch.** The floating stick follows the first steering finger. With manual fire, steer on the left and hold the right side to shoot. With Auto Fire enabled the stick can start on either side. In The Belt, Auto Fire sits left of Brake and the smaller Escape diamond sits above it. Buttons consume their own touches. The Hold keeps Interact in the bottom-right corner.

**Interact.** Hold Warp or the prompt above the bay for 0.55 s to dock. A visiting Trader's prompt opens Barter. Each visible Warp prompt accepts the same input as the Warp button. At a wormhole, **Tap to set Seed** opens the keypad. Back removes one digit at a time and closes an empty keypad. The number replaces the prompt for the next departure. Hold Launch for 0.5 s to depart. Releasing early, leaving range or changing input device cancels the hold.

**Fire.** Holding Fire drives the primary and all ready secondary weapons. Cooldowns continue on release, beams stop and drones orbit without dealing contact damage. Auto Fire defaults off and substitutes for holding Fire during flight. On return to The Hold, automatic shooting stops. The next launch restores the pilot’s Auto Fire preference. Menus and cards require deliberate input.

**Escape.** In The Belt, hold Interact to charge the warp back to The Hold (7.1). Esc, P, Start or the pause icon pauses play.

---

## 4. Ship Handling (reference tuning, all data-driven)

Logical render resolution: **480x270** at 16:9; other aspect ratios get a canvas sized to fill the window (section 14.4). World = the render target; edges wrap.

Pocket uses the following reference values from `data/ship.json` and `data/weapons.json`. Section 10.3 covers the other Ships.

| Parameter | Starting value |
|---|---|
| Turn speed | 5.28 rad/s |
| Thrust acceleration | 230 px/s² |
| Max speed | 260 px/s |
| Drag | 0.55/s |
| Pulse Blaster | 330 px/s, 0.85 s lifetime, 0.16 s cooldown |
| Hull | 100 HP, 2 s of launch protection |
| Collision radius | 5 px |

Rendering the ship: a triangle/chevron line sprite, with a flickering thrust flame while thrusting. Rotation at pixel resolution is done by rotating the vector line endpoints (not sprite rotation), then rasterised with nearest-neighbour friendly lines (Bresenham-style or 1px thin quads pixel-snapped).

---

## 5. Asteroids

### 5.1 Size classes and splitting (Phase 1)

Large -> 2 Medium -> each 2 Small -> destroyed. Splitting inherits the parent's velocity plus a random divergence impulse. Smaller = faster.

| Size | Radius (px) | Base speed (px/s) | Usual split | Budget cost |
|---|---:|---:|---|---:|
| Large | 21 | 16.5–33.75 | 2 Medium | 4 |
| Medium | 12 | 33.75–61.5 | 2 Small | 2 |
| Small | 6 | 61.5–101.25 | None | 1 |

The director applies type and Risk multipliers. Crystal and Comet have their own split rules.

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
| Comet (rare event) | Bundle: Gold 2, Silver 2, Crystal 2, Plasma 1 | 10 (always Medium) | 1.2 (from 0:40) | White head with a cyan core ring, glowing cyan/white tail (streak + particles) | Fast (`speedMul` 3.4); one straight pass across the screen, never wraps, then leaves. No children. 12 XP. Uses Medium impact damage. |

These are the base spawn weights. The director applies the time and Risk adjustments in section 7.

**Movement (decided, Phase 6a):** every type moves in a straight line (`"behaviour": { "kind": "straight" }` for all of
them in `asteroids.json`), so paths are predictable. Types differ in speed, HP, drops and on-death effects. The `sine`,
`erratic` and `homing` behaviour kinds still exist in code (and are tested) but the shipped data doesn't use them.

**Implemented (Phase 4):** all eight types are in `asteroids.json`, each with a distinct colour and outline style:
- **Silver** (`speedMul` 1.25, glints): faster than Iron.
- **Crystal** (from 2:00, `style: facets`): near-regular 5-6 sided gem with inner facets; `splits: 3`, `splitBurst: 1.6` = children leave evenly spaced at 1.6x speed.
- **Volatile** (from 3:00, `style: pulse`): pulsing magenta with a swelling core. Breaking it queues a blast (`explosion.radius` 40 px scaled by size 1/0.75/0.5, `damage` 4) that chips rocks in range, chains into other Volatiles, and hits the Ship like a Medium impact. Drops Plasma.
- **Dense** (from 1:00, `style: double`, colour `#6e6670`, `speedMul` 0.6, `oreBase` 3 = Iron x3): flat `armor` 0.6 per hit with `armorMin` 0.25, so a level-1 blaster bolt deals 0.4 and heavy hitters are rewarded.
- **Comet.** From 0:40 the director can send one Comet at a time. It crosses the middle of the field on a single pass. A red chevron marks entry. Comets never wrap or split.

### 5.3 Spawning

The director checks the threat budget every 0.35 s. New approaches allow 24 px of clearance beyond the Ship and rock radii and check for an unsafe approach over the next two seconds. The budget rises throughout the run (7.3).

**Edge warnings.** Draw a stemless red chevron at the point where the rock will cross the edge. Width conveys size and brightness increases as arrival approaches. Show wrapping rocks at the opposite edge, including diagonal and corner crossings. Keep the tip on the trajectory even where it overlaps controls or HUD elements. Comets warn on entry only.

---

## 6. Resources, Drops, XP

### 6.1 Resources (carried per round, banked at The Hold)

| Resource | Source | Typical use |
|---|---|---|
| Iron | Iron rocks, Dense | Basic upgrades, early tree |
| Copper | Copper rocks | Mid-tier: weapons, power |
| Silver | Silver rocks | Shields, mobility |
| Gold | Gold rocks | High-tier upgrades |
| Crystal | Crystal rocks | Weapon unlocks / advanced |
| Plasma | Volatile | Advanced research and Barter |

### 6.2 Drops

Player breaks pay Ore and XP at each split. Enemy gunfire can destroy a rock without generating any rewards or fragments. The ordinary Iron drop table follows.

| Size | Ore amount (x type base) | XP orbs |
|---|---|---|
| Large | 1 | 1 small orb (1 xp) |
| Medium | 1 | 1 orb (2 xp) |
| Small | 2 | 1 orb (3 xp) |

Dense yields triple Iron. Comets drop a mixed bundle. Ore Yield and related effects give extra Ore a chance to drop. The XP amount comes from the rock type and size.

- Ore expires after 24 s and XP after 40 s. Both blink for their final 3 s.
- Pocket pulls Ore within 36 px and XP within 54 px before bonuses.
- **Stow** is the Ship’s onboard capacity for each Ore. Add Cargo Bays and Freight Rigs to the base 99 before applying the Ship multiplier. Round halves up. **The Hold** stores the fleet’s shared Ore for purchases and Barter (10.3–10.4).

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

Early pacing aims for a level every 15–25 s during the first two minutes, then every 30–40 s. Count Elite hands separately from XP levels when reviewing the timing.

---

## 7. Round Structure and Difficulty Scaling

### 7.1 Round structure

| Risk | Unlock on the selected Ship | Stages | Boss arrival times | Return | Bonus |
|---|---|---:|---|---:|---:|
| Low | Available from the start | 1 | Motherlode 4:00 | 5:00 | 10% |
| Mid | Beat Low Risk | 2 | Motherlode 4:00, Splitjaw 9:00 | 10:00 | 25% |
| High | Beat Mid Risk | 3 | Motherlode 4:00, Splitjaw 9:00, The Crown 14:00 | 15:00 | 50% |

A three-second countdown precedes flight. The HUD counts down the whole run. Times in encounter tables are elapsed time. Every five minutes the encounter clock restarts. Damage, equipment, drafted cards, XP, Stow and unbanked Modules carry into the next stage.

**Completion** means surviving the full timer. It pays the Risk bonus and a Survivor Chest even if a Boss escaped. **Beating a Risk** also requires cracking at least one Boss in that run. This unlocks the next Risk for that Ship. A locked prompt names the immediate prerequisite and the selected Ship, for example `Locked: Beat Mid Risk with Pocket`.

**Early return.** Hold Interact for 5 s while flying and shooting. The charge ring shows time remaining. Warp Relay and Split Relay shorten the charge to a minimum of 1 s. Release to cancel. Card choices pause the charge. Release the Launch press before starting a new hold. A safe warp can advance a Feat and recover Modules. It grants no Risk clear, completion bonus or chest.

### 7.2 Stage pressure

A longer trip spreads the speed and budget ramps across its entire duration. Rock types unlock during the first stage and stay available. Swarms, Elites and Bosses use the repeating stage clock. The next stage keeps the pilot’s current position and damage.

### 7.3 Scaling formulas

Let `p` be elapsed time divided by total duration, clamped to 0–1. Let `t` be elapsed minutes capped at 5. The following values use `data/difficulty.json`.

- **Threat budget** is `(8 + 15 × p + 0.5 × (min(level, 20) − 1)) × AreaScale × budgetMul` in flight.
- **Speed** scales by `(0.5 + 0.5 × p) × speedMul`.
- **Rock HP** rounds `base HP × (1 + 0.08 × t)` up.
- **Rarity** scales base spawn weight by `1 + shift × t / 5`. Richer types also use the Ship’s rare weight and Risk multiplier. Copper, Silver, Gold, Crystal and Volatile have shifts of 0.6, 1.0, 1.6, 2.2 and 2.0.
- **Time gates** open for Comet at 0:40, Dense at 1:00, Crystal at 2:00 and Volatile at 3:00.
- **Swarms** arrive at 1:30, 3:00 and 4:30 of each stage with 1.5 s of warning. Start from 8–12 Small or Medium rocks, then apply the Risk multiplier. The final swarm includes a Crystal rock, with Gold as fallback.

### 7.4 Seeds and repeat runs

The launch Seed drives separate field and card streams. Hold Ship, loadout, Risk and playfield size constant when comparing runs. Different decisions can change later offers. Visit and salvage rolls also use the number of trips already played. Reusing a Seed on a later trip does not guarantee the same Trader or loot. The director applies no difficulty increase for previous wins.

### 7.5 Wormhole difficulty profiles

The three profiles in `difficulty.json` scale the director throughout the trip. The Hold and title screen use their own settings.

| Wormhole | Swirl | `speedMul` | `budgetMul` | `rareWeightMul` (every type richer than Iron) | `swarmMul` (rounded, min 1) |
|---|---|---|---|---|---|
| **LOW RISK** (id `calm`; blue, small) | 11 px | 0.8 | 0.7 | 0.4 | 0.6 |
| **MID RISK** (id `standard`; yellow, medium) | 15 px | 1.0 | 1.0 | 1.0 | 1.0 |
| **HIGH RISK** (id `hard`; red, large) | 19 px | 1.333 (the pre-cut speed) | 1.3 | 1.6 | 1.3 |

Low favours Iron and a sparser field. High offers richer rocks and denser swarms. Each profile records its own round count. All three send a Boss each stage.

### 7.6 Bosses

Each stage has one Boss. A siren, countdown and entry marker give ten seconds of warning. The Boss has one minute before it withdraws or the run ends. Cracking the core awards the normal drops and a roll on that Boss’s exclusive Module table (10.6).

| Stage | Boss | Plates to break | Core HP | Attack |
|---|---|---:|---:|---|
| 1 | Motherlode | 5 of 8 | 70 | Slow drift and a single aimed shot |
| 2 | Splitjaw | 4 of 6 | 87.5 | Oscillating path and two shots with a central gap |
| 3 | The Crown | 6 of 10 | 105 | Spins faster as it takes damage and fires three lanes |

The Motherlode supplies the reference geometry in `data/boss.json`. Later stages change the shape, motion, defences and volley.

- **Telegraph.** At 3:50 of each stage the banner names the incoming Boss. The edge marker points along the entry path. Ordinary rocks and swarms continue.
- **Motherlode arrival (4:00).** The Boss starts just outside the marked edge and slides in on a low brass-and-taiko sting (`Sfx.BossArrive`); while entering it doesn't wrap and its off-screen parts can't hit or be hit (like a comet). Once fully on screen it wraps like any rock. Movement is predictable: a slow straight drift (`speed` 9 px/s, aimed through the middle 24% of the field) and a slow spin (`spin` 0.12 rad/s). A low detuned drone loops while it's alive (a second mixer loop, `IGameAudio.SetDrone`).
- **Shape and size:** outer radius `radiusMul` (3) x a large asteroid's, capped at `maxRadiusFraction` (0.22) of the canvas' shorter side so it fits 270-360 px canvases. An armoured core (`coreFraction` 0.42 of the radius, double outline with bolted seams) ringed by `segments` (8) jagged ring-sector chunks, each a chunk of a rock type from `segmentTypes` (Iron, Copper, Dense, Silver, in their colours).
- **Implementation:** the core and segments are ordinary entries in the asteroid list flagged with a `BossPart`, placed rigidly by the boss each step (not moved by the normal update), so every weapon, mod, blast and contact check applies unchanged. Contact with any Boss part destroys the Ship, even with a Shield or Armour.
- **Segments** (`segmentHp` 16) shoot off one at a time: each pays a large rock's ore and XP of its type and breaks into `segmentChildren` (2) normal `segmentChildSize` (medium) rocks of that type flying outward, which split and drop as usual.
- **Motherlode’s core** (`coreHp` 70) shrugs off all damage (a dull spark per hit) until `coreExposedAfter` (5) segments are gone; then it cracks open (a ring and a clang, `Sfx.BossExposed`) and glows: a pulsing red heart that beats faster as it weakens, with glowing cracks. The HUD hint switches from "CORE ARMOURED: BREAK n MORE" to a blinking "CORE EXPOSED".
- **Defeat:** layered shockwave and rings, a shower of sparks, `shake` 1.0 and the capped hit-stop, a long boom under a rising major chord (`Sfx.BossDefeated`); it pays the `reward` bundle (Silver 8, Gold 8, Crystal 6, Plasma 4) and `rewardXp` 60 in `xpOrbs` 6 orbs; segments still attached break off as normal large rocks, topped up to `largeRocks` (3) of `largeRockTypes`.
- **Budget:** while alive it counts as `budgetCost` (10) of the threat budget, so the director sends fewer normal rocks.
- **HUD.** The bar below the timer shows the name, surviving plates, remaining core HP and how many plates still protect it. A broken plate or core layer shatters.
- **Withdrawal.** An unbroken Boss disappears at the stage boundary without granting a crack or a Module. A pilot may warp out during the fight.
- **Testing.** `--boss-test` starts four seconds before the first warning.

### 7.7 Elites and hostile fire

Elites pursue the pilot. Each defeat grants an extra upgrade hand. Two hunters can be active at once. An ordinary arrival is skipped if both places are occupied. The Distress Beacon hunter waits for room within the stage.

| Time in stage | First stage | Second stage | Third stage |
|---|---|---|---|
| 1:00 | Armour, unarmed | Armour, armed | Armour and Shield, armed |
| 2:00 | Shield, armed | Armour and Shield, armed | Armour and Shield, armed |
| 3:00 | Armour, armed | Armour and Shield, armed | Armour and Shield, armed |
| 3:30 with Distress Beacon | Shield, armed | Armour and Shield, armed | Armour and Shield, armed |

- **Hull** rises from 85 to 165 to 245 HP. The bar above each Elite shows the layers still in play.
- **Shield** has 40 HP. While active it blocks status effects and reduces elemental hits to 40% damage. Three seconds without a hit starts recovery at 6 HP/s, including from empty.
- **Armour** has 40 HP and reduces each hit by 1.5 until it breaks. The breaking hit still pays the reduction. Weak hits wear it down slowly. Pierce strips four times the incoming damage from Armour. A Shield absorbs damage first.
- **Guns** lock their aim before firing. The warning lasts 0.85 s, plus 0.15 s per later stage for Bosses. Keep the aim lines and bolts thin. At most four hostile bolts can be live. They travel at 105 px/s, leave the field without wrapping and can be intercepted by bullets or pellets.
- **Cover.** A hostile bolt deals 12 damage to an ordinary rock and stops. A kill yields no Ore, XP, fragments or Volatile blast. Section 9 covers hits on the Ship.

---

## 8. Level-Up Cards (Phase 3)

Build choices should reward deliberate aim as well as automated targeting. Compare both on matched Seeds and note which competing cards the pilot passed. The [support trials](docs/support-playtest.md) record the reasoning behind these pairings.

A level-up pauses the simulation and offers three cards. Tap a card or move the highlight and press Fire. Release Fire first. A 0.35 s guard prevents accidental picks. Multiple levels and Elite rewards queue separate hands. The game resumes when all choices are complete.

Card pool rules:
- Each card is one of: **New weapon**, **Weapon upgrade** (owned weapons below max level), **Branch choice** (a weapon reaching level 4, 8.1), **Passive** (ship upgrade, stackable up to its max level), **Weapon mod** (new or a level, 8.3).
- Start with four Weapon slots including the starting Weapon, four Support slots and four weapon Mod slots. Filling a category still permits upgrades in that category. Interceptor and Carrier already have room for every Weapon they can draw. Their Ship upgrades expand Mod and Support capacity respectively. Fitted Modules have a separate budget in section 10.5.
- **Branch choice:** the card that would take a weapon to level 4 is dealt as **two adjacent cards**, one per path ("LV 4 PATH A" / "PATH B", the branch name and its delta), joined by a bracket labelled with the weapon and an "OR" in the gap. Picking one keeps that path for the run; levels 5+ improve it. The pair counts as one upgrade for the guaranteed-upgrade rule (it can be that upgrade, taking two of the three slots); a random pair that doesn't fit the last slot is skipped.
- Draw by weight without duplicates. Fallbacks include Repair for up to 35 missing Hull HP and Salvage for 6 Iron, 3 Copper and 1 Gold, subject to Stow.
- **Guaranteed upgrade (implemented):** when anything owned can still improve (a weapon, passive or mod below max level, a branch choice, or an eligible evolution), **exactly one** card of each hand is drawn (by weight) from those upgrades and dealt at a random position; the other two are drawn from the rest of the pool by the normal weights (so they may be upgrades too). With nothing upgradable the hand is fully random / fallbacks as before. Rerolls follow the same rule; the Starting Cache L3 choice is exempt (still two new level-2 weapons).
- **Reroll.** Ship, Fleet and Royal Charter charges add together. Interact redraws a hand while charges remain. The Starting Cache cannot be rerolled.
- Maxed items stop being offered. At max for everything, offer fallback cards.
- Cards show: icon (16x16 pixel), name, level, 1-line effect, and the delta ("Damage 2 -> 3").

Order preference: first 2 levels bias towards weapons so the player builds a loadout quickly (weights x2 for new weapons until 2 owned).

**Evolution gate.** Repair the Weapons Lab in The Hold. Its panel lists the active Ship's recipes, including required paths. The run must reach 1:00, the Weapon must reach level 5 and its matching Support must reach its own maximum rank. Respect the chosen Weapon path. The Evolution then enters the weighted card pool and replaces that Weapon in its current slot when selected. Ordinary Support cards describe their mechanics without advertising recipes.

**Terminology.** Use short, mixed-case effects. Capitalise stable names such as Pierce, Chain, Fork, Mark, Armour and Shield. Keep weapon Mods from the draft distinct from Modules fitted at The Hold.

### 8.1 Weapons (starting blaster plus 7)

Pocket starts with Pulse Blaster and can draft seven more Weapon families. Hold Fire or enable Auto Fire to use them. Pulse Blaster, Spread Cannon and forward beams reward facing a target. Seekers, Hunters, Chain Arc and radial attacks can keep working while the pilot concentrates on dodging. Brake preserves aim during a drift.

| Weapon | Level 1 | Aiming |
|---|---|---|
| Pulse Blaster | One bolt, 1 damage every 0.16 s, five active bolts | Forward |
| Spread Cannon | Three pellets, 1 damage each every 1.1 s | Forward cone |
| Orbit Drones | One Drone, 1 damage per 0.3 s contact tick | Steer the orbit into a target |
| Seeker Missiles | One missile, 2 damage in a 14 px radius every 2 s | Homing |
| Beam Laser | 1 damage on contact and every 0.12 s, 0.5 s on and 1.2 s off | Forward line |
| Mine Layer | One mine every 3 s, arms in 1 s, 3 damage in a 20 px radius | Place by flying past |
| Chain Arc | 2 damage and one jump every 1.5 s | Nearest target in range |
| Nova Pulse | 2 damage in a 50 px radius every 4 s | Radial |

Pocket has eight Evolution recipes. Orbit Drones retain their level-five paths on Pocket. Other Ships have their own pools and recipes (10.3). See `data/weapons.json` for cooldowns, caps and level-by-level values.

**Evolutions (implemented).** `weapons.json` `"evolution": {"requiresPassive", "result", "branches"?}`; the result is an `evolutionOnly` weapon of the same kind with one level, its own colour and icon. Seeker uses an additional `alternateEvolution` with a separate path and passive. Each other recipe accepts both paths. Passive names map to `passives.json`: Magnet = Magnet Coil (`magnet`), Cargo Hooks = `hooks`, Engine Tuning = `engine`, Phase Shield = `shield`, Damper Field = `damper`.

| Weapon + passive | Evolution | Stats (vs level 5) |
|---|---|---|
| Pulse Blaster + Turn Servos | **Gatling Pulse** | twin bolts in bursts of 3, 2 damage, 0.2 s |
| Swarm + Overcharge | **Swarm Rack** | 6 missiles, 2 damage, 18 px blast, 1.2 s, turn 7 |
| Torpedo + Heavy Rounds | **Siege Torpedo** | 14 damage, 68 px blast, 0.95 s. Overkill powers one 42 px aftershock after 0.25 s, capped at 4 damage per rock. Boss parts are immune to the aftershock. |
| Beam Laser + Cargo Hooks | **Mining Beam** | Forward beam 200 px × 7, 4 damage per 0.12 s, 1.2 s on / 0.9 s off. Pulls its own Ore from anywhere at 420 px/s². |
| Mine Layer + Magnet Coil | **Cluster Mines** | 5 mines a drop (max 15), 5 damage, 22 px, 1.8 s; armed mines drift at 60 px/s onto the nearest rock within 70 px (`hunt` / `length`) |
| Chain Arc + Engine Tuning | **Storm Coil** | 4 jumps, each forking to 2 rocks, 4 damage +25% per jump, 150 px reach, 0.9 s |
| Nova Pulse + Phase Shield | **Supernova** | 100 px, 5 damage, push 110 (double ring), 2.8 s; rocks hit burst 0.4 s later (30 px, 3 damage, 2 deep) |
| Spread Cannon + Damper Field | **Flak Cannon** | 4 heavy shells (size 2) in a 20 degree cone, 6 damage, 0.6 s, 161 px reach (Choke: 3 slugs, 10 degrees, 134 px). Each shell airbursts where it stops, at the end of its range or on the rock it hits, into an even ring of 12 shrapnel shards (`shards`, the Fragmenting mod's shards) of 3 damage (`shardDamage`) that fly 44 px (`radius`), so it rewards holding rocks at range rather than Spread's point-blank play. The shell's own hit applies mods and Damper bursts; shards never trigger mods. Piercing and Ricochet carry a shell on before it bursts. Each burst flashes (only part way to white with Reduce Flashes), raises a small shockwave and cracks (`Sfx.Airburst`, a haptic tick). |

**Level-4 branches (implemented).** Every weapon has base levels 1-3 and two `branches` in `weapons.json`; the level-4 card is the choice (above) and level 5 improves the chosen path (branch levels inherit from level 3). Evolutions take `"branches": [...]` to accept only some paths (default either; Gatling Pulse accepts both).

| Weapon | Path A | Path B |
|---|---|---|
| Pulse Blaster | **Twin**: two parallel bolts, faster fire | **Charged**: big slow bolts (size 2), 4-5 damage, pierce 1-2 |
| Spread Cannon | **Wide Fan**: 7-9 pellets over 75-90 degrees, pierce 1 | **Choke**: 3 heavy slugs in a 10 degree cone, 3-4 damage, pierce |
| Seeker Missiles | **Swarm** launches 6–8 small missiles | **Torpedo** deals 8–11 damage in a 48–58 px blast. It reacquires the highest current HP on every steering step. Larger radius breaks ties, then nearer distance. An armoured Boss core is ineligible. |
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
| Overcharge | +8% Fire Rate | Adds to other rate bonuses |
| Heavy Rounds | +10% damage | Torpedo passes up to two intervening small rocks for 2 chip damage each. |
| Magnet Coil | +20% base Magnet range for Ore and XP | With Torpedo or Siege, six spark ore pickups arm a gravity burst. |
| Prospector | +10% XP gain | Progress |
| Ore Yield | +10% ore drop (random extra unit) | Economy |
| Spare Plate | +1 Armour Plate | Two ranks, uses no Support slot |
| Damper Field | +10% braking drag off thrust | A direct hit primes a 32 px burst after 0.25 s for 3 damage. One trigger per 0.6 s. Turret gets only the burst in a single rank. |
| Phase Shield | −10% Shield recharge time | First rank adds one empty Shield Charge |
| Life Steal | Heal 5% of eligible damage per rank | Three ranks. All Weapons share a cap of 0.5 HP/s per rank. |
| Cargo Hooks | Instantly collect Ore inside Magnet range | One rank. XP still travels to the Ship. |

Pocket starts pulling Ore at 36 px and XP at 54 px. Normally each drop must reach 9 px to count. With Cargo Hooks, a flyby at 30 px gathers Ore immediately. A rank of Magnet Coil widens that sweep to 43.2 px and starts pulling XP at 64.8 px.

Mining Beam, Ore Crusher and Carrier Wing retrieve only the Ore from rocks they break. After 0.3 s of scatter, their pull adds to the local Magnet pull, up to 240 px/s. Other Ore stays in the field until approached or expired.

These effects last for the current round. The first compatible pair activates immediately in either pick order. Direct hits include unreflected bolts, pellets and forward beam ticks from any mount. Automatic fire works. Sweep and other autonomous hits cannot activate the aiming bonuses.

Six pips beneath the defence dots show Magnet Coil charge. One regular ore drop per rock carries a spark. Bonus ore, XP, bundles and kills from Damper, piercing chip or the Siege aftershock give no charge. On impact at least 50 px from the ship, pull ordinary rocks up to `40 + 4 × rank` px towards the warhead before it explodes. Skip comets, volatiles, boss parts and movement closer to the player inside 50 px. The meter locks for 3 s after use.

Fire rate bonuses from Overcharge, loaders, Targeting CPU, Fire Control and Twin Feed add together. Divide the weapon cooldown by `1 + total bonus`. Beam duration, beam tick spacing, burst spacing and projectile caps stay fixed. See the [prototype trials](docs/support-playtest.md).

Support ranks come from `passives.json`. Apply `firstLevel` once and `effects` per rank using the stat calculation in section 13.4. See section 9 for recovery and collision rules.

---

### 8.3 Weapon mods (implemented)

Each Mod has three ranks and uses one Mod slot. Piercing and Ricochet enter the draw only while the pilot has a Weapon that fires bolts or pellets. Carrier never draws either. Shrapnel and Volatile blasts never trigger Mods.

The HUD marks Mods with corner dots. The pause screen lists each Mod and rank, using icons and ranks when names would overflow.

| Mod | Effect (L1 / L2 / L3) | Visual tell |
|---|---|---|
| Piercing | Bolts and pellets pass through 1 / 2 / 3 Small rocks. Remaining Pierce strips Elite Armour at four times incoming damage. | White streak behind the shot |
| Ricochet | A bolt / pellet that would stop bounces to the nearest other rock within 70 / 100 / 110 px (twice at L3) | Bounced shots turn yellow, a spark ring at the bounce |
| Fragmenting | 35 / 50 / 65% of hits throw 3 / 3 / 4 shrapnel shards (0.5 damage each) | Orange shards |
| Cryo | Hit rocks move at 0.6 / 0.5 / 0.4x speed for 1.5 / 1.8 / 2.2 s (heading unchanged) | Outline frosts blue, white frost glints |
| Incendiary | Hit rocks burn for 1 / 1.5 / 2 damage/s (x damage stat) over 2 / 2 / 2.5 s, ticking every 0.5 s | Outline flickers red, rising embers |
| Core Drill | Weapon hits deal 15 / 30 / 50% extra damage to Large rocks and Boss parts | Magenta drill icon |
| Critical | 10 / 15 / 20% chance of x2 damage | White four-point star flash and a metallic ping (`Sfx.Crit`) |

There is no edge-wrap mod: shots already wrap.

## 9. Ship damage and loss

One Ship flies the entire run. When Hull reaches zero, the Ship shatters and the run ends. There are no spare lives or mid-run respawns. Bare Ships start with Hull alone. Upgrades, Supports and fitted Modules can add protection.

| Hazard | Resolution |
|---|---|
| Elite shot or contact | 24 damage. Contact also knocks the Elite away. |
| Boss shot | 32 damage. |
| Glancing rock hit | Drains Shield HP, then Armour HP, then Hull. Damage ranges from 5 to 45 for Small rocks, 5 to 65 for Medium and 5 to 85 for Large. |
| Direct Small rock hit | Spend one full Shield Charge, otherwise one Armour Plate, otherwise take 110 Hull damage. Pocket starts at 100 HP. Hauler survives at 25 of 135 HP. |
| Direct Medium rock hit or Volatile blast | Same protection order, otherwise 220 Hull damage. |
| Direct Large rock hit | Lethal unless dodged or mitigated by Impact Plating. |
| Boss part contact | Destroys any vulnerable Ship, even with Evasion or Impact Plating. |

Evasion rolls once per incoming rock or hostile shot after invulnerability and successful rams. A dodged rock deflects and grants impact grace. A dodged shot disappears. Impact Plating reduces grazes, direct rock hits and Elite contact. A plated direct hit uses 110 / 220 / 440 damage by rock size, capped at one charged Shield or one Armour Plate when available, then reduced by the rolled percentage. It does not mitigate blasts or gunfire.

**Glancing blows.** At contact, measure how close the rock's path passes to the centre of each touching hull circle, accounting for relative motion and screen wrap. A pass within half the combined radii is a direct hit. Outside that, damage falls quadratically toward the edge. A full Shield Charge or one Armour Plate can stop the graze. Large rocks deflect and stay in play. Small and Medium rocks still break.

Shots and Elite contact drain Shield HP, then Armour HP, then Hull. A base 0.45 s grace period protects against repeated hits of this kind only. Surviving a rock impact grants a base 0.75 s of protection. Swordfish can destroy a Small or Medium rock with a head-on ram before the impact resolves.

### 9.1 Returns and losses

| Outcome | Ore | Modules | Ship |
|---|---|---|---|
| Finish the timer | Stow plus the Risk bonus and Survivor Chest, limited by storage | Salvage enters inventory | Keep the hull and fittings |
| Warp early | Stow up to available storage | Salvage enters inventory | Keep the hull and fittings |
| Ship destroyed | Lose all Ore aboard | Lose unbanked salvage. Black Box saves fittings first, then the rest go to the latest wreck | Lose hull, Ship Upgrades and all Paint bought for that hull |

Banked Ore, unlocked designs, cleared Risks, Feat progress, Mastery, Fleet research, spare Modules, fittings in The Hold and other Ships survive. Pocket is always free to replace. Section 10.3 lists the other hull prices.

**Settlement.** Round each Ore’s completion bonus to the nearest unit, halves up. Add the three-unit Survivor Chest to the richest eligible Ore, currently Plasma. Apply the remaining storage limit separately per Ore and show excess as overflow. Save the result before the warp or destruction animation.

**Stow, Bonus, Banked.** With room at The Hold, 99 Iron on Low Risk earns 10 extra Iron for 109 Banked. Only 99 count toward Hauler. If only 95 fit, the summary credits 95 Banked, zero accepted Bonus and 95 delivered toward Hauler.

### 9.2 Protection and recovery

- **Launch Shield** grants temporary invulnerability as flight begins. It starts at 2 s on Pocket. It adds no rechargeable Shield HP.
- **Shield** starts empty. Each Charge holds 24 HP and takes 30 s to prime before modifiers, or 24 s on Carrier. Fully spent impact Charges prime again. Gun damage and grazes pause recovery for a base 6 s, then depleted HP in primed Charges refills at 4 HP/s. Partial HP can absorb gunfire and grazes. A direct Small or Medium rock hit requires a full Charge.
- **Armour** starts full when equipped. A Plate has 20 HP, or 45 on Hauler. Salvage Armour can replace lost Plates using Iron from the current run.
- **Repair Bots** restore 0.25 Hull HP/s per Fleet rank after 6 s without a hit, up to rank three.
- **Life Steal** heals from damage actually dealt by Weapon hits. All projectiles, targets and Weapons draw on the same allowance. At most one second of unused healing accumulates.

### 9.3 Layer feedback

Full layers appear as small dots beneath the Ship. Base Hull is one layer, with another per 20 bonus HP. Each Shield Charge and Armour Plate gets its own dot. Show an incomplete layer as a curved meter until it fills. Hull sits on the left, Shield on the right and Armour outside the Hull arc. A missing system has no dot.

Each broken layer shatters into six fragments over 0.32 s. Stagger simultaneous breaks by 0.04 s. Elite Hull, Shield and Armour bars and Boss cores use one, two or three segments according to stage. These boundaries preserve the existing HP pool and carry excess damage through. Boss plates shatter individually.

---

## 10. The Hold, progression and trade

### 10.1 Flying around The Hold

Fly around **The Hold** after the title and after each summary. The screen wraps and the calm music layer plays. The Hold starts at half its mature length. The Exchange, Hangar, Weapons Lab, Academy and Livery Bay each add 10% of the mature length, a visible structure and a Module slot. The mature footprint is reserved from the start. The other repairs restore machinery on the existing hull.

- **The mothership** starts with torn plating, exposed ribs, drifting smoke and bursts of sparks. Reduce Flashes suppresses sparks. Each repair closes one breach and restores a distinct silhouette, from the Exchange’s cargo stacks to the Weapons Lab’s twin rails. Flight, the map and the Hold Module rack share the same progress. The hull faces left or right by seed. The lit bay faces the middle of the screen. Hold Warp within 8 px + `interactRange` of the bay to turn and fly into it. Releasing early cancels the approach. Undocking or entering from the title launches the Ship toward the middle of the screen. Steering, thrust, braking or firing interrupts the 0.8 s coast.
- **Three wormholes** lead to The Asteroid Belt. Low Risk is blue, Mid Risk yellow and High Risk red. A locked wormhole names the previous Risk and the selected Ship. Hold Launch for the warp. The banner shows The Asteroid Belt and the chosen Risk before the countdown.
- **Layout.** `HubLayout` places the mothership and three wormholes using a new random seed on first arrival at The Hold and after each round. Pausing, docking and resizing preserve the seed. Every structure and its label stays fully on screen below the inventory bar and above the stats line at every canvas size (360x360, 480x270, 600x270, 270x480, ...), keeps a minimum gap to the others (wormholes and their labels keep `Gap` to the hull's drawn rectangle), stays clear of the touch Interact button, and is out of Interact range of the ship's spawn point (the centre), which is never over the hull. The hull takes under a quarter of the canvas, leaving flying room at 360x360, 480x270, 600x270 and portrait.
- The nearest hangar, wormhole or visiting Trader in range shows its own prompt. The Trader docks in open space away from the other structures. Approach the ship marked **TRADER** and choose **Barter**.
- **Practice rocks** drift around The Hold in groups of 4–6. They normally carry Iron. A fitted Prospector Array gives each new rock a chance to carry richer Ore. Each break drops one unit, banked immediately on pickup. These rocks are harmless and give no XP. One new rock arrives every 5 seconds while the field is below its target.
- The ship flies with the base loadout (starting weapon only); round loadouts never carry over.
- **HUD:** the banked inventory across the top (all six resources), "+N ORE BANKED" after a round, lifetime stats (rounds, survived, best level) at the bottom. No lives or XP display.
- **Pause** (Esc/P, Start, touch pause button): Resume / Stats / Settings / Quit to Title. Stats and Settings are panels over the pause menu (Phase 5); closing one returns to it.

The Round Summary shows time, rocks broken, level, Ore settlement, salvage and unlock progress before the pilot returns to The Hold.

### 10.2 The Hold map and Ship upgrades

Docking opens a map of the mothership. Tap or click a section to highlight it, then select it again or choose **Open**. On a controller or keyboard, navigate and confirm. Only Ships opens at the start. Each repaired facility has its own full screen. Back returns to the map and clears the tap selection. Release, then hold **Undock**, Back or Warp for 0.55 s to leave.

Repair facilities in any order. All damaged sections use the same locked style regardless of Ore reserves. Select one to see its purpose and the exact cost inside **Repair**, with shortages in red. Hold the label, Repair or Confirm for 0.8 s to purchase. Release before selecting the new section. As the hull expands, the camera pulls back gradually while the labels stay in place.

**Next** marks the first outstanding repair in a suggested order of Exchange, Modules, Livery Bay, Salvage Yard, Hangar, Bounty Office, Museum, Weapons Lab, Recovery Dock, Experimental Reactor and Academy.

Spend banked Ore from The Hold on the selected Ship. A node requires its prerequisite at the indicated rank, defaulting to one. Each resource cost is `round(base × costGrowth^(rank − 1) × costScale)`, halves up. Pocket uses 1.5 growth and a scale of 1. The table gives its starting prices from `data/upgrades.json`. Ship Upgrades last until that hull is lost.

| Branch | Node | Max Lvl | Effect per level | Example cost (L1) | Prereq |
|---|---|---|---|---|---|
| **Survival** | Bulkheads | 3 | +20 Hull HP | 35 Iron | — |
| | Launch Shield | 3 | +0.5 s launch protection | 60 Iron, 20 Copper | Bulkheads 1 |
| | Phase Shield Core | 3 | Add a Charge at rank one and cut recharge time by 15% per rank | 40 Silver, 30 Copper | Launch Shield 1 |
| | Warp Relay | 3 | −0.5 s Warp Time | 30 Gold, 50 Copper | Bulkheads 2 |
| **Engines** | Ion Thrusters | 5 | +5% base thrust/max speed | 25 Iron | - |
| | Gyro Stabilisers | 5 | +5% rotation speed | 25 Iron | - |
| | Inertial Dampers | 3 | +15% braking drag off thrust (control) | 40 Copper | Ion Thrusters 2 |
| **Weapons** | Calibrated Optics | 5 | +5% base damage | 30 Iron, 8 Copper | - |
| | Fast Loader | 5 | +5% fire rate | 30 Iron, 8 Copper | - |
| | Armoury Slot | 1 | Slots 4 -> 5 weapons | 40 Gold, 20 Crystal | Calibrated Optics 3 |
| | Starting Cache | 3 | Begin each round with a random weapon: level 1 at node level 1, weapon level 2 at node level 2, a choice of two level-2 weapons at node level 3 | 30 Silver, 30 Crystal | Fast Loader 2 |
| **Mining** | Tractor Array | 5 | +10% base Magnet range for Ore and XP | 20 Iron | - |
| | Ore Refinery | 5 | +5% chance of an extra ore per drop | 50 Iron, 15 Copper | Tractor Array 1 |
| | Prospector's Lens | 5 | +5% base XP gain | 35 Iron | - |
| | Level-Up Reroll | 3 | +1 reroll per round (Interact on the cards, or the touch Interact button) | 30 Silver, 10 Gold | Prospector 2 |
| | Cargo Scanner | 3 | Slightly raises rare asteroid weights (+8%) | 50 Gold, 30 Crystal | Ore Refinery 2 |

**Buying.** A green plus marks an affordable node. A lock marks a missing prerequisite. The details panel shows the next change, costs and shortfalls. Tap an Upgrade to inspect it. Hold the tile itself for 0.6 s to buy one rank on Pocket. Sliding off cancels. Touch has no separate Upgrade purchase button. With a controller or keyboard, highlight the node and hold Fire. Release between purchases.

---

### 10.3 Ships (implemented)

**Feats unlock designs.** Deliver 200 Ore to The Hold for Hauler. Multiple safe trips count, including early warps. Count only Ore carried from The Belt and accepted into storage. Exclude bonuses, chest rewards, practice rocks, trades and overflow. Spending Ore leaves progress intact.

Each later Feat requires two different methods on separate safe returns. Interceptor rewards aimed kills, Carrier autonomous kills, Destroyer multi-target hits, Swordfish close-range kills and Turret fighting near the centre. The [Ship Feats table](docs/ship-feats.md#other-hulls) lists eligible Weapons and thresholds. Alternatively, beat High Risk with the newest Ship to unlock the next design. Award at most one design per run.

**Replacement and capacity.** Preview a missing hull in Ships and hold to replace it. Pay the replacement cost in Iron from The Hold. Salvage Crew discounts replacement by 10 percentage points per rank, up to 30%.

| Ship | Base Stow per Ore | Module Slots | Replacement Iron | With Salvage Crew III |
|---|---:|---:|---:|---:|
| Pocket | 99 | 2 | Free | Free |
| Hauler | 198 | 4 | 80 | 56 |
| Interceptor | 99 | 2 | 60 | 42 |
| Carrier | 149 | 4 | 140 | 98 |
| Destroyer | 124 | 3 | 120 | 84 |
| Swordfish | 99 | 3 | 90 | 63 |
| Turret | 99 | 3 | 100 | 70 |

**Ship identities.** Each Ship starts at Low Risk and has its own Weapon pool, Support pool, handling and upgrade tree.

| Ship | Feel | Starts with | Weapons | Themed evolutions | Upgrade tree |
|------|------|-------------|---------|-------------------|----------|
| POCKET | the original, unchanged | Blaster | all 8 | the eight in 8.1 | `upgrades.json` |
| HAULER (gold) | big boxy freighter, slow, heavy turning, big magnet | Breaker (slow hard slugs; RIVET / WRECKER) | Breaker, Spread, Beam, Mines, Nova | Breaker + Ore Yield = Ore Crusher (ore flies to you); Nova + Hull Plating = Quake; Beam + Hooks = Mining Beam. Spread + Damper Field gives Flak Cannon. | HULL / CARGO / DRIVE / TOOLS, `hl*` nodes |
| INTERCEPTOR (pink) | tiny dart, very fast, twitchy, long drift | Needler (rapid short-range needles; STREAM / RAIL) | Needler, Spread, Chain, Seeker | Needler + Servos = Rail Driver; Spread + Targeting CPU = Flak Storm; Chain + Engine = Storm Coil | AFTERBURN / GUNS / PILOT / SALVAGE, `ib*` nodes |
| CARRIER (blue) | slow hexagonal mothership, fights with drones | Escort Wing (drones that fly out to ram rocks; PICKET / STRIKE WING) | Escort Wing, Seeker, Mines, Nova | Escort Wing + Drone Bay = Carrier Wing (ore flies to you); Nova + Shield = Supernova | HANGAR / SHIELDS / LOGISTICS / ENGINES, `cv*` nodes |
| DESTROYER (teal) | long gunship, very hard to fly: turn inertia (`turnAccel`), long drift, a long narrow hull (4 collision circles) | Twin Battery (blasters fire from the bow AND the stern; SALVO / HEAVY SHELL) | Twin Battery, Spread (also fires both ways), Seeker, Mines, Chain | Twin Battery + Heavy Rounds = Dreadnought Guns; Spread + Fire Control = Broadside | HELM / GUNNERY / HULL / SALVAGE, `dd*` nodes |
| SWORDFISH (orange) | Always moving in The Belt at 110 px/s or faster. Rams Small and Medium rocks head-on. | Harpoon with Volley or Barbed | Harpoon, Spread, Chain, Seeker, Nova | Harpoon + Engine Tuning gives Trident. Chain + Engine Tuning gives Storm Coil. Spread + Damper Field gives Flak Cannon. | SPEED / BILL / SPEARS / SURVIVAL |
| TURRET (lilac) | anchored in the middle in rounds (`anchored`): it can only turn, so the player keeps swinging it round; big magnet; it still flies (slowly) at The Hold | Autocannon (long-range rapid fire; QUAD / RAILGUN) | Autocannon, Orbit Drones, Beam, Chain, Nova, Seeker | Autocannon + Overcharge = Citadel Guns; Beam + Turn Servos = Lighthouse | GUNS / MOUNT / RADAR / SUPPLY, `tu*` nodes |

The Support pool depends on the Ship. Targeting CPU and Fire Control belong to Interceptor and Destroyer respectively. Swordfish specialises in ramming and Turret in surviving without thrust.

**Ship tuning in playtest**

- Hauler’s Hull Plating adds one Armour Plate and 20 Stow per Ore each rank. It still unlocks Quake with Nova.
- Interceptor’s Mod Rack adds a weapon Mod slot. Carrier’s Command Deck adds a Support slot.
- Carrier’s Flight Control extends Drone targeting range by 15% per rank. Drone Bay adds one Drone per rank. Picket level five improves pursuit speed and attack rate. Its six Drones leave room for both Drone Bay ranks under the limit of eight.
- Carrier needs Shield Capacitor before buying Fast Emitters. Fast Emitters and Phase Shield shorten charge time to 2.4 s at full ranks. Shields Mastery cuts the separate delay after gunfire by 0.1 s per rank.
- Swordfish’s Honed Bill widens the ram arc by 3° per side per rank and adds 12% Ram Damage at rank one. Bill Mastery adds another 1° per side per rank. Tempered Bill grants 0.06 s more protection per rank after a Ram kill. Serrated Bill releases two Shards per rank on a Ram kill.
- Turret’s Bunker Plates add one Plate and 0.15 s of protection after impacts per rank. Each rank of Shock Mounts reduces incoming shot damage by 2 before it reaches Shield, Armour or Hull.
- Pocket, Hauler, Destroyer, Swordfish and Turret can earn 0.02 s of extra protection per Mastery rank after surviving a rock impact or blast. The base protection lasts 0.75 s.
- Ship tractor upgrades extend local Magnet range. Fleet Tractor Tugs increase pull strength by 10% per rank. Mining, Cargo and Salvage Mastery add 0.5 px per rank to the distance at which a Ship instantly collects Ore and XP.
- Core Drill replaces Magnetised. Resumed runs retain the Mod rank. Even a fully equipped Hauler with five Magnet Coil ranks and Cargo Hooks has to fly within 130 px to scoop ordinary Ore.
- Ore Yield above 100% carries through. At 120%, a normal unit earns one guaranteed extra unit and a 20% chance of another.

**Upgrade checks.** The [balance runner](tools/Balance/README.md) ran 207 draft scenarios across seeds 6210–6229 before the Flak Cannon integration, comparing `b4903f3` with the revised upgrades (`ade2484`). The baseline dealt Carrier 717 incompatible Piercing or Ricochet cards and Turret 567 braking-only ranks. Both totals fell to zero. Of 60 fully upgraded runs per Ship, 30 Carriers finished with a fifth Support and 52 Interceptors with a fifth Mod.

The automated pilots survived 408 of 4,140 runs before the changes and 398 after. The same scenarios averaged 84.3 Ore per minute immediately before the Magnet and Core Drill changes and 79.1 after. Check collection income with human pilots, particularly on Hauler and Destroyer. Swordfish survived zero of 580 runs in either build. The pilot skips evasive steering on ram Ships. Check Swordfish with a human pilot before drawing conclusions about its difficulty.

**Handling keys** (ship overrides): `turnAccel` (rad/s^2; 0 = instant): the turn rate builds up and dies away at this rate, so Classic keeps swinging after the stick is let go; Directional brakes in time to stop on the asked heading. Turn upgrades scale it too. `hull`: collision circles `[x, y, r]` along a long hull (rocks and blasts test each). `guns`: mounts `[x, y, angle]`; blasters and spreads fire from every mount at once (the blaster's live-bullet cap is per mount). `minSpeed` (rounds only): the speed never drops below it, topped up along the heading. `ramArc` / `ramDamage`: a Small or Medium rock touching the hull within `ramArc` degrees of the nose takes `ramDamage` x damage x the new `ram` stat; if that breaks it the ship is unharmed (a base 0.12 s of grace past the pieces), otherwise it's an ordinary hit. `anchored` (rounds only): no thrust and no movement, only turning; the ship stays where it spawns, the middle. The demo pilot meets rocks head on with a ram ship, and steers its velocity (not just its heading) with a heavy-turning ship so it can still reach the wormholes.

**Data.** `ships.json` lists the ships in unlock order; the first (the Pocket) uses the main data files unchanged. Every other entry names a `ship-<id>.json` with `name`, `desc`, `ship` (overrides on `ship.json`: handling, Hull HP, Stow multiplier, replacement cost, `color`, `shape` line segments and engine `flames`), `startingWeapon`, `shared` (ids of main weapons and passives it may be offered), its own `weapons` and `passives` (ids unique across all ships), `evolutions` (override or add an evolution on a weapon it has, keyed by weapon id) and its own `upgrades` tree (node ids unique across all trees; the save keeps one flat levels list, so each ship keeps its own purchases). A shared weapon keeps its normal evolution only if the ship has the required passive. Load errors name the ship's file. Each ship gets a `GameConfig` view with its pools, tree and starting weapon; the game swaps `Config` to it, so the sim needs no per-ship branches.


**Picking a ship.** Open Ships on the map. Up from the top row or a tap selects the Ship picker. Left, Right, Fire or the touch arrows change Ship. Down returns to the tree. The details box shows the Ship’s description, specs and the next unlock. Ships can only be changed outside a round.

**Reserves.** All Ships share one balance and one storage limit per Ore at The Hold. The limit starts at 999 and stays the same when a Ship unlocks, changes or is lost. Each of three Ore Storage ranks adds 999 per Ore. Each fitted Ore Locker adds 150 per Ore. If a save migration or Locker removal leaves a balance above the limit, the excess remains spendable. New deposits only fill available space.

**Hold facilities** are permanent purchases on the map. The Hold starts with one Module slot and expands to six. Repair Modules to use the slots. The Exchange shows arrival odds, Offer costs, Ore reserves, time remaining and Barter when a visitor is docked. The Weapons Lab lists the active Ship’s Evolution recipes and paths.

| Facility | Ore cost | Unlock |
|---|---|---|
| Exchange | 80 Iron, 10 Copper | Trader visits and Ore offers |
| Modules | 40 Iron, 5 Copper | Fit and activate Ship and Hold Modules |
| Hangar | 160 Iron, 25 Copper, 5 Silver | Fleet upgrades |
| Weapons Lab | 180 Iron, 20 Silver, 5 Gold | Evolution cards for every Ship |
| Academy | 300 Iron, 30 Gold, 10 Crystal | Mastery after maxing a Ship tree |
| Livery Bay | 60 Iron, 8 Copper | Paint for hull, flames and trail |
| Bounty Office | 110 Iron, 24 Copper, 6 Silver | Choose one contract for the next run |
| Recovery Dock | 160 Iron, 30 Copper, 4 Gold | Track and retrieve fittings from the latest wreck |
| Experimental Reactor | 220 Iron, 25 Silver, 5 Crystal | Choose a harder run for a larger payout |
| Salvage Yard | 90 Iron, 15 Copper | Dismantle or fuse spare Modules |
| Museum | 80 Iron, 5 Silver | Browse discoveries, defeated Bosses and ships lost |

**Contracts.** Copper Rush requires breaking 100 Copper rocks. Big Game requires cracking one Boss. Either permits an early warp. Untouched requires a full run without Hull damage. Shield and Armour hits are safe. Death fails all contracts. On success, roll once for the next locked design (4%), Nomad at the Exchange (8%), a Rare copy of an ordinary Module (13%) or 120 Iron subject to storage (75%). If the design is unavailable or already awarded this run, try Nomad. If the Exchange is missing, substitute a Rare Module. Nomad brings 28 Iron, 20 Copper, 32 Silver, 28 Gold, 18 Crystal and 16 Plasma before stock bonuses, plus an equal chance of Vector Vanes or Distress Beacon.

**Experiments.** Overrun raises the asteroid threat budget by 80%. Velocity increases asteroid speed by 60%. Either adds a second copy of the Ore in Stow on a safe return, before storage limits. The Risk bonus and Survivor Chest still apply once. One contract and one experiment may run together. Both clear at settlement.

**Ship and equipment sections**

- **Ships** lets you switch or replace hulls. Upgrades apply to the current hull. Losing it clears those ranks.
- **Academy** offers Mastery ranks after maxing the Ship tree. Each branch has 15 ranks. Costs grow by 32% per rank. Earned bonuses remain active on replacement hulls. Max the tree again to buy further ranks.
- **Hangar** offers Fleet research that benefits all Ships. Two Cargo Bays ranks add 50 Stow each before the Ship multiplier. Ore Storage, Salvage Crew and Repair Bots are also Fleet purchases.
- **Livery Bay** changes Hull, Flames and Trails. Buying Paint equips it. Tap an owned choice to remove or reapply it. Ship loss destroys its Paint collection.
- **Modules** manages spares, the selected Ship and the current Slots in The Hold. Fitting and removal are free.

### 10.4 Visiting Traders and Barter

Once the Exchange is repaired, accumulate five minutes of gameplay in The Belt across runs. An early return clears the previous visitor. Each qualifying return rolls once and resets the timer, even after a long run. No time passes in The Hold or while paused. A pending Nomad bounty takes the next visit and preserves offers for the following regular draw.

Choose a Trader and one Ore, then hold Offer for 0.65 s. Each of up to five lots reserves 10% of the next regular draw for that Trader. A lot costs 24 Iron, 12 Copper, 8 Silver, 6 Gold, 4 Crystal or 3 Plasma. The remaining share uses the base odds below with Trade Beacon applied. Without a Beacon, one offer raises a Trader from 20% to 28% and five raise it to 60%. Offers and elapsed Belt time persist across saves.

Each Trader brings the listed Ore and **one** Module. The last column gives odds conditional on arrival. Trade Beacon can move a base result up one step from empty to Rivet to Kite to Vesper. Supply Contracts multiplies the resulting stock and rounds up per Ore.

| Visitor | Chance | Iron | Copper | Silver | Gold | Crystal | Plasma | Module stock |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| Rivet | 20% | 96 | 25 | 12 | 6 | 3 | 1 | Hull Brace 65%, Ore Locker 35% |
| Kite | 20% | 64 | 42 | 24 | 10 | 5 | 2 | Vector Vanes 50%, Freight Rig 50% |
| Vesper | 20% | 36 | 22 | 14 | 12 | 10 | 8 | Distress Beacon 99.8%, Star Forge 0.2% |
| No Trader | 40% | — | — | — | — | — | — | — |

The visit is shared across Ships. Closing Barter, changing Ships and reloading a save preserve the remaining stock. Ore given to a Trader does not replenish stock. A sold Module stays sold until the next visit.

| Ore | Iron | Copper | Silver | Gold | Crystal | Plasma |
|---|---:|---:|---:|---:|---:|---:|
| Barter value | 1 | 2 | 3 | 4 | 6 | 8 |

Mix any quantities of the six Ores from the shared reserves at The Hold. Request any combination of available Ore and the offered Module. Each Ore can appear on only one side. **Price** is the requested Ore value times 1.25, rounded up once, plus the listed Module price if selected. The listed price already includes the Trader’s margin.

For example, 2 Copper and 2 Silver have a combined value of 10. They buy 8 Iron. A pilot short on Iron can put surplus Ore straight toward the next Upgrade.

**Confirmation.** Show Give / Owned, Take / Stock, Offer and Price. Tap plus or minus for individual units, or hold to accelerate. On a stick, move vertically to select a row, left to give and right to take. On the Module row, right includes it and left removes it. Hold Trade or Fire for 0.5 s. Show the excess on the button before accepting an overpayment. Traders give no change or carried credit. Reject insufficient payment, unavailable stock and purchases beyond storage without moving anything.

### 10.5 Modules

**The Hold → Modules** opens after repair. Existing fittings remain in place but provide no bonuses until repair. Switch between the current Ship and The Hold. Each page shows compatible spares with individual rolls. Tap or drag to a free Slot, or use Fit for automatic placement. Drag a fitted copy to Inventory or select Remove to return the same copy. Linked Slots belong to one copy.

**Stacks** means each fitted copy takes its full Slot cost and adds its effect. **Unique** allows one fitted copy per target. A spare copy can stay in inventory. Ship Modules benefit only the Ship carrying them. Modules in The Hold benefit every Ship and survive Ship loss.

Each hull has one additional gold specialty Slot. Automatic fitting prefers it for compatible Modules. A two-slot Module can occupy it together with a universal Slot. See [hull compatibility and recovery](docs/traders-and-modules.md#specialty-slots) for the full list. Iron Drones can occupy either the Carrier specialty Slot or a Hold Slot. Only one set can be installed.

**Fusion** uses three spare copies of one type, tier and corruption state. The next tier inherits their average position within the old range. Ordinary types can reach Legendary through fusion. This fifth range follows the same step as earlier tiers, with Glass Reactor capped at +250% and Black Box and Trade Beacon capped at 100%. Star Forge and Diadem always start at Legendary.

**Corruption** affects one in six eligible Boss drops. Wide Bore gains 100 extra percentage points of projectile size and cuts shot speed by 40%. Twin Feed, Focused Fire and Kinetic Battery double their rolled bonus and cut maximum Hull by 30%. Removing a corrupted Module removes both effects.

Each offer or drop rolls rarity and then a value within that tier. For each type below, the four ranges run from Common through Uncommon and Rare to Epic. The two Legendary types have one range each. Within a type, every higher tier beats every lower tier. Trader prices stay fixed per type. See [Trader and Module playtest](docs/traders-and-modules.md) for the odds.

| Module | Usual tier | Target | Slots | Copies | Effect and ranges | Source and price in Barter value |
|---|---|---|---:|---|---|---|
| Hull Brace | Common | Ship | 1 | Stacks | Hull HP +16–22 / 23–29 / 30–36 / 37–43 | Rivet · 45 |
| Ore Locker | Common | The Hold | 1 | Stacks | Storage per Ore +120–180 / 181–241 / 242–302 / 303–363 | Rivet · 45 |
| Vector Vanes | Uncommon | Ship | 1 | Stacks | Turn Speed +5–8 / 9–12 / 13–16 / 17–20% | Kite · 100 |
| Freight Rig | Uncommon | The Hold | 1 | Stacks | Stow per Ore +8–12 / 13–17 / 18–22 / 23–27 before Ship multiplier | Kite · 100 |
| Distress Beacon | Rare | Ship | 2 | Unique | Extra armed Elite, conditional Boss loot reroll and Rare Rock weight +15–24 / 25–34 / 35–44 / 45–54% | Vesper · 225 |
| Mantle | Rare | Ship | 1 | Stacks | +1 Armour Plate and Hull HP +1–3 / 4–6 / 7–9 / 10–12 | Motherlode |
| Vein Scanner | Rare | The Hold | 1 | Stacks | Extra Ore chance +1–2 / 3–4 / 5–6 / 7–8 percentage points | Motherlode |
| Twin Feed | Epic | Ship | 2 | Unique | Fire Rate +6–9 / 10–13 / 14–17 / 18–21% | Splitjaw |
| Split Relay | Epic | The Hold | 2 | Unique | Warp Time reduced by 0.15–0.24 / 0.25–0.34 / 0.35–0.44 / 0.45–0.54 s | Splitjaw |
| Royal Charter | Epic | The Hold | 2 | Unique | +1 Reroll per run and XP +2–4 / 5–7 / 8–10 / 11–13% | The Crown |
| Star Forge | Legendary | The Hold | 3 | Unique | Extra Ore chance +16–24 percentage points | Vesper · 10,000 |
| Diadem | Legendary | Ship | 2 | Unique | Damage +8–15% and +1 Weapon slot, or +1 Support slot if all eligible Weapons fit | The Crown |
| Focused Fire | Rare | Ship | 2 | Unique | Damage +60–89 / 90–119 / 120–149 / 150–179% with one weapon. Subtract 60 / 55 / 50 / 45 points per extra weapon, minimum zero | Motherlode |
| Rapid Cycle | Epic | Ship | 2 | Unique | Double fire rate and half range. Hull +10–19 / 20–29 / 30–39 / 40–49 | Splitjaw |
| Wide Bore | Rare | Ship | 1 | Unique | Projectile size +50–99 / 100–149 / 150–199 / 200–249%. Blast radii unchanged | Splitjaw |
| Evasion | Epic | Ship | 1 | Unique | Dodge rocks or hostile shots 8–15 / 16–23 / 24–31 / 32–39% | The Crown |
| Impact Plating | Rare | Ship | 1 | Unique | Collision damage reduced by 20–34 / 35–49 / 50–64 / 65–79% | Motherlode |
| Emergency Warp | Rare | Ship | 1 | Unique | At 25% Hull, start automatic extraction with 20–34 / 35–49 / 50–64 / 65–79% less charge time. Lethal hits still kill | Splitjaw |
| Black Box | Rare | Ship | 1 | Unique | Save one other fitting on death, with a 20–39 / 40–59 / 60–79 / 80–99% chance to save two. Highest rarity first. The box burns up | Motherlode |
| Glass Reactor | Epic | Ship | 2 | Unique | Damage +100–136 / 137–173 / 174–210 / 211–247%. Halve maximum Hull | The Crown |
| Broadside | Rare | Ship | 1 | Unique | Copy forward bullets, spread, seekers and beams to both sides at 40–54 / 55–69 / 70–84 / 85–99% damage per side. Reduce fire rate by 30% | Splitjaw |
| Kinetic Battery | Rare | Ship | 1 | Unique | Weapon damage scales from −35% at rest to +60–94 / 95–129 / 130–164 / 165–199% at full speed | Motherlode |
| Graviton Core | Epic | Ship | 1 | Unique | Orbit up to three Small rocks. On contact each strikes another rock for 5 base damage with +60–119 / 120–179 / 180–239 / 240–299% impact damage | The Crown |
| Last Stand | Rare | Ship | 1 | Unique | Below 25% Hull, gain +40–64 / 65–89 / 90–114 / 115–139% weapon damage, fire rate, thrust and top speed | Splitjaw |
| Salvage Armour | Rare | Ship | 1 | Unique | +1 Plate. After 6 s without damage, rebuild a lost Plate every 2 s for 20 carried Iron discounted by 10–25 / 26–41 / 42–57 / 58–73%, rounded to whole Iron | Motherlode |
| Event Horizon | Rare | Ship | 1 | Unique | +75–114 / 115–154 / 155–194 / 195–234% initial projectile damage. Each second in flight multiplies speed by 0.223 and damage by 0.050. Mines are exempt | Splitjaw |
| Iron Drones | Rare | The Hold | 1 | Unique | 2 / 3 / 4 / 5 drones fetch loose Iron within 72–101 / 102–131 / 132–161 / 162–191 px in flight and at home | Motherlode |
| Trade Beacon | Epic | The Hold | 1 | Unique | Chance of a better visit 20–39 / 40–59 / 60–79 / 80–99% | The Crown |
| Supply Contracts | Rare | The Hold | 1 | Unique | Trader Ore stock +40–79 / 80–119 / 120–159 / 160–199% | Splitjaw |
| Prospector Array | Rare | The Hold | 1 | Unique | Chance each new practice rock carries richer Ore 10–24 / 25–39 / 40–54 / 55–69%. No comets, blasts or XP | The Crown |

### 10.6 Boss salvage and Distress Beacon

Each cracked core makes one roll from that Boss's exclusive pool. A Module goes straight into unbanked Cargo without consuming Ore capacity. The summary names each Module recovered or lost.

| Boss | Ship Module | The Hold Module | Empty |
|---|---|---|---:|
| Motherlode | Mantle 25%, Focused Fire 10%, Impact Plating 10%, Black Box 7%, Kinetic Battery 7%, Salvage Armour 7% | Vein Scanner 15%, Iron Drones 10% | 9% |
| Splitjaw | Twin Feed 18%, Rapid Cycle 10%, Wide Bore 10%, Emergency Warp 10%, Broadside 6%, Last Stand 6%, Event Horizon 6% | Split Relay 15%, Supply Contracts 10% | 9% |
| The Crown | Diadem 0.5%, Evasion 15%, Glass Reactor 10%, Graviton Core 10% | Royal Charter 30%, Trade Beacon 15%, Prospector Array 10% | 9.5% |

**Distress Beacon** raises non-Iron rock weight by its rolled percentage of the base weight. At 3:30 of each stage an extra armed Elite with a violet outline hunts the pilot. Defeating it gives the ordinary Elite upgrade. Kill it before cracking that stage’s Boss to reroll an empty drop once. The reroll cannot grant a Legendary, replace a successful drop or carry into a later stage.

**Legendary routes.** Star Forge appears on roughly one trip in 2,500. Diadem is exclusive to The Crown and keeps a 0.5% chance even with the Beacon. A pilot carrying earlier salvage can leave safely or risk it for a later Boss. See the [Trader and Module playtest](docs/traders-and-modules.md).

## 11. UI / HUD / Screens

All rendered into the low-res target using a bitmap pixel font (3x5), so UI scales with the world. Screens lay out against the actual canvas size (centred, with vertical offsets from the 270 px reference layout), and level-up cards shrink to fit narrow canvases (checked at 360x360 and 600x270).

| Screen | Contents | Input |
|---|---|---|
| **Splash** | The official Brutal logo (BRUTAL License 2.2), see 13.7 | Any button / tap after 1 s skips |
| **Title** | Logo, version and any saved run with elapsed time | Start, Resume Run or Abandon Run |
| **The Hold** | Hangar, three wormholes, practice rocks, stored Ore and any visiting Trader | Fly, fire and interact |
| **The Hold map** | Mothership, labels, suggested repair and Ore costs | Tap twice to open or hold to repair. Hold to undock. |
| **Ships** | Ship picker, rank pips, costs, prerequisites and replacement preview | Hold Fire or hold an Upgrade tile to buy. Back returns to the map. |
| **Exchange** | Trader odds, next draw, Ore reserves and current visit | Choose a Trader and Ore, hold to offer, or open Barter |
| **Barter** | Owned quantities, finite stock, Module offer, price and overpayment | Adjust quantities, select Module, hold to trade |
| **Modules** | Separate Ship and Hold racks with compatible spares | Drag a spare to fit it or drag a fitting back to Inventory |
| **Launch** | Enter The Asteroid Belt on Low, Mid or High Risk | Tap to set Seed, hold to launch |
| **HUD in The Belt** | Level and XP at top left, timer and Boss bar at top centre, Stow at top right, loadout at bottom left, layered defences on the Ship | Red chevrons mark incoming and wrapping rocks |
| **Level-up** | Dimmed view of The Belt, three cards and any Reroll charges | Tap a card or highlight and confirm. Interact rerolls. |
| **Pause** | The Belt shows time left and Cargo. The Hold offers Stats, Settings and Quit to Title. | Esc, Start or pause icon |
| **Round summary** | Stow, Bonus, Banked, overflow, recovered Modules and next unlock | Tap or press Fire to continue |
| **Ship loss** | Ship and Cargo lost, next unlock and summary | Fire to continue |
| **Touch overlay** | Floating stick and pause icon. Brake, Auto Fire and Escape in The Belt | Hold Brake to turn without thrust |

**Hold typography.** Use a 5 px body and 10 px headings on the internal canvas. Keep prices, quantities and descriptions at body size.

**Copy.** Use the mixed-case pixel font for descriptive text. Keep named mechanics and proper nouns recognisable. Use The Hold for home, The Asteroid Belt or The Belt for flight, Stow for capacity aboard a Ship and Banked for the amount actually credited. Show the cause of a lock and the next useful action.

**Accessibility.** Support larger text and stick sizes, reduced flashes and reduced screen shake. Keep distinct silhouettes and position cues for hazards.

---

## 12. Art and Audio Direction

### 12.1 Visual style

- **Vector-style line art on black**, rendered at a low internal resolution (default 480x270) to an offscreen render target, then **nearest-neighbour upscaled** with integer scaling and letterbox/pillarbox bars when needed. No filtering, no sub-pixel smoothing: lines are snapped to pixels.
- Lines 1 px wide; important elements (ship, player bullets) 1 px with a 1 px brighter core. Glow is faked by drawing a dim 2nd pass or palette tint, not blur.
- Explosions: short-lived radiating line fragments and pixel particles (a dozen per break), screen shake of 1–2 px on big kills (optional off).
- A subtle CRT-lite option (scanline mask in the upscale pass) is a stretch goal.
- **CRT post-process (implemented, `crt.json`, F2 toggles):** after playtest feedback the barrel curvature was reduced from 0.03 to **0.02** (about -33%); vignette (0.35) and corner radius (0.06) are unchanged, as both are measured on the curved image and stay consistent.
- **Space-warp shockwaves (implemented, CRT only; `crt.json` `shockwave`):** impacts and explosions send a lens-like radial ripple across the screen, smooth at full output resolution (not snapped to canvas pixels), sized by the event: a tiny ripple on bullet / beam / drone / chain-arc hits, small and medium on small and medium rock breaks, medium for missile, mine and Nova blasts (at least as wide as the blast), large on large breaks, Volatile explosions and ship death. Inside the ring only, the scanlines and aperture grille bend with the warp over a faint local black lift, and a soft rim glows at the wavefront, tinted by the source (the rock type's colour, red-white for Volatile blasts and ship death, a neutral blue-white for weapon hits) at about the bloom threshold so it glows gently without reading as a gameplay object. A faint red/blue split marks the ring. Everything outside the rings stays true black (0,0,0) for OLED screens. Rings stay round on any canvas aspect, follow the curvature, and wrap: a ring crossing an edge also ripples on the opposite edge. The plain (F2) output has no warp.

### 12.2 Reference palette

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
- Music: minimal looping ambient synth at The Hold; a driving 120–140 BPM loop in rounds that adds layers as the timer progresses (stems fade in at 2:00 and 4:00).
- Audio library is TBD (not covered by the brief's SDL + Vulkan packages): see Open Questions Q7. Abstract behind `IAudio` so it can be stubbed.

---

## 13. Technical Architecture

### 13.1 Layering

`PocketSpace.Game` owns the simulation, data, screens, pixel rendering and save formats. It consumes `InputState` without depending on a specific device. `PocketSpace.Platform.Sdl` handles host input, audio and presentation. The deterministic game layer also powers the test suite and offline balance runner.

```
PocketSpace.slnx
  src/PocketSpace.Game/
  src/PocketSpace.Platform.Sdl/
  src/PocketSpace.Desktop/
  src/PocketSpace.Android/
  src/PocketSpace.iOS/
  tests/PocketSpace.Game.Tests/
  tools/Balance/
  data/
```

### 13.2 Game loop and timestep

- **Fixed timestep simulation at 60 Hz** with a five-step catch-up limit. Wake for the next input tick or render deadline, whichever comes first. Divisors of 60 render the latest tick immediately. Other rates interpolate motion across the shortest wrapped path. Menus, prompts, collision checks and timers follow gameplay ticks.
- **Frame Rate** defaults to 60 on iOS. The iPhone choices are 10, 12, 15, 16, 20, 24, 30, 40, 48, 60, 80, 120 FPS and MAX. Other platforms keep 30, 60 and MAX. Low Power Mode or serious thermal pressure limits the cap to 30 without changing the saved choice. See [frame pacing tests](docs/frame-pacing.md).
- Input sampled once per frame; per-step snapshot is held constant over the substeps (edge events like "fire pressed" latched until consumed).
- Pause stops the accumulator, but UI still ticks on frame time.
- The field and combat share one random stream. Starting Cache and the card draft use a second. Trader and Boss salvage rolls consume neither stream. A separate generator supplies fresh Seeds independently of time spent at The Hold.

### 13.3 Entity storage

- Dense struct-of-arrays or an archetype-lite ECS; asteroids (hundreds), bullets, ore chunks, XP orbs and particles are high-count pooled entities. Use **fixed-capacity pools** with free lists, generation counters for handles, no allocation in the sim hot path (avoid GC hitches on Android).
- The field tracks the Ship, rocks, Elites, Boss parts, player projectiles, hostile shots, pickups, mines, drones and visual effects. Inventory, Trader stock and fitted Modules live outside the field.
- Components (conceptually): Transform (pos, vel, angle, spin), Collider (circle radius), Health, Lifetime, TypeId (def index), Owner.
- Collision: circle-circle with a uniform grid broadphase (cell 32 px) with wrap-aware neighbour lookup (toroidal distance). A shape crossing the edge is tested against wrapped copies (or use toroidal delta in distance tests). Vector rendering draws a wrapped duplicate when near an edge.
- Systems (ordered): Input -> Ship control -> Weapons -> Movement -> Wrap -> Collision -> Damage/Break -> Drops -> Pickup/Magnet -> XP/Level -> Spawn director -> Lifetime cleanup -> Effects.

### 13.4 Data-driven tuning (JSON)

Most tuning loads from JSON at startup. [Modules.cs](src/PocketSpace.Game/Modules.cs) defines Module IDs, effects, Slot limits, Trader offers, exchange values and Boss loot. [Dock controls](src/PocketSpace.Game/PocketSpaceGame.Dock.cs) handle Barter and fitting. [Encounters](src/PocketSpace.Game/PocketSpaceGame.Encounters.cs) schedule the extra Beacon Elite.

```
data/
  ship.json          handling + base stats
  asteroids.json     size classes, types, hp, weights, behaviours, drop tables
  difficulty.json    stages, Risk profiles, spawn director, Elites, guns and swarms
  boss.json          base Boss shape, timing, plate and core values, rewards
  resources.json     ids, colours, icons
  xp.json            curve coefficients
  weapons.json       per-level stats, evolutions
  passives.json      per-level stat modifiers (in-round)
  levelup.json       hand size, slot limits, card weights, fallback cards
  upgrades.json      Pocket Upgrades and Mastery
  ships.json         ship roster in unlock order (10.3)
  ship-<id>.json     one per unlockable ship: handling, pools, evolutions, tree
  fleet.json         research, storage, recovery and replacement discounts
  hold.json          facility costs and unlocks
  paint.json         cosmetics, bought per ship (10.3)
```

**Stat calculation.** Apply the Ship’s Upgrades, Mastery, Fleet research, fitted Ship and Hold Modules, then in-round Supports. Combine effects as `(base + sum(add)) × (1 + sum(pct)) × product(mul)`. Rebuild stats when equipment changes. The simulation records counts under `module/<id>` and individual rolls in `FittedModules` so the balance runner can reconstruct the launch loadout.

### 13.5 Save data (permanent progression)

**Persistent state.** `save.json` v1 stores shared Ore in `resources` alongside progression, upgrades, Paint, settings and statistics. Older saves keep Pocket’s Ore in `resources` and the other Ships’ Ore in `banks`. Load adds those balances once, including Ore from lost hulls. The next save writes the combined amounts to `resources`. Migration grants no lifetime or delivery credit.

The `modules` object records ID, rarity, amount and corruption for each spare and each fitted copy. Racks store occupied Slots as a bit mask. Older counts and bare IDs retain their original bonuses. The `visitor` object preserves the seed that determines the offer and its roll, remaining stock, Ore paid, whether the panel opened and whether the Module sold. The `holdProgress` object stores the next run's choices, contracts won, wreck fittings and Museum history.

Write atomically and keep a backup. Save at settlement before the transition, after purchases, trades and fitting changes, and on the normal menu and lifecycle save points. Preserve balances above a reduced cap. Preserve unknown keys and migrate v0 saves. A corrupt main save falls back to its backup.

**Save migration.** A prior visit or existing Fleet, Mastery or Paint purchases unlock the corresponding facilities. Extra facilities open as needed to retain the position of each previously fitted Hold Module. Trader bonuses are saved per visit.

**Interrupted runs.** Backgrounding mid-run writes a separate `run.snapshot`. Version 13 adds contract progress, experiment choice, wreck recovery, orbiting rocks, plate repairs and corrupted rolls. It preserves the field and card random streams, current Ship, damage and recovery, stage, active enemies, hand, queue, XP and Cargo. The reader accepts versions 3–13, including both version 7 layouts. Transient particles and camera effects need no replay.

At launch, offer **Resume Run** with elapsed time or **Abandon Run**. Resume restores the saved simulation paused. Abandon discards the run without depositing anything. Consume the offer once. A damaged or unsupported snapshot is discarded with a warning. Playtest checkpoints described in 14.5 are separate from the playable snapshot.

**Reset Progress.** At The Hold choose Pause → Settings → Reset Progress. The confirmation defaults to Cancel. Confirming clears progression, Ore, Ships, upgrades, Paint, Modules, the current visit, statistics and the queued Seed. Restart with Pocket and retain preferences and local playtest files.

### 13.6 Android considerations

- **Touch input.** Track finger IDs. Reserve touches on controls before assigning steering and shooting. When menus take over, ignore held flight fingers until released.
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

### 14.1 Distress Beacon trials

Compare Pocket with and without Distress Beacon on Seeds 3621–3632. Each condition covers 12 Seeds and five draft strategies, for 60 automated flights. Low uses a fresh Pocket. Mid and High use a fully upgraded Pocket with one rank in each Mastery. No Fleet upgrades are fitted. Each attempt starts independently. The measurements use gameplay commit `6688aef`, before the Ship tuning described in 10.3.

| Risk | Survived without Beacon | Survived with Beacon | Modules recovered without Beacon | Modules recovered with Beacon |
|---|---:|---:|---:|---:|
| Low | 16/60 | 11/60 | 4 | 6 |
| Mid | 23/60 | 28/60 | 8 | 27 |
| High | 19/60 | 11/60 | 9 | 17 |

**Loot reroll.** Every successful High Risk flight filled Stow, so richer rocks alone paid nothing extra on completion. Replaying the Beacon flights with the conditional reroll raised total recovered Modules from 10 to 17 for the same 11 survivors. Mid Risk survival rose with the Beacon. Check whether the extra upgrade makes the encounter too favourable for experienced pilots. These are paired bot observations. Five policies on one Seed share starting conditions.

### 14.2 Early affordability

Pocket’s immediately available starting ranks cost 200 Iron and 16 Copper in aggregate. A fresh Ship can carry only 99 Iron. Barter gives pilots another way to turn excess Ore into a first purchase. Track the cost of the next desired rank, Iron left at The Hold, rejected overflow and the time until a useful Trader arrives.

A safe early return can fund two or three starter purchases. Ship loss banks nothing. Compare starting warp at 1:30 or 3:00 with finishing Low Risk. Keep earlier runs with partial death payouts separate. See [Ship loss trials](docs/ship-loss-playtest.md) and [flight trials](docs/flight-playtest.md).

### 14.3 Playtest questions

- Do pilots take the Beacon voluntarily, and do they extract with salvage or stay for a later Boss?
- How often does a pilot see the right Trader but lack the Ore or free Slots? Count a visit separately from a viewed offer.
- Can pilots read the entry chevrons, hostile shots and layer breaks while braking on a phone?
- Compare aimed and autonomous builds on the same Seeds. Record the competing pick, time to break Armour, first Evolution, Boss contact, early warps and Ship losses.

### 14.4 Resolution

**Resolution policy (decided, implemented):** the internal canvas size is chosen at startup and on every window resize. Take the **largest integer scale** such that the window's shorter side lands in **270-360 canvas pixels**, then canvas = window / scale (floored), so it fills the screen exactly with no letterbox; only a sub-scale remainder (odd sizes) is letterboxed. Examples: 720x720 -> x2 = 360x360; 1920x1080 -> x4 = 480x270; 2400x1080 -> x4 = 600x270; 2560x1440 -> x5 = 512x288; 1280x720 -> x2 = 640x360. If no scale lands in range (e.g. a 500 px short side), the scale whose short side is closest to the range wins. Windows with a short side under 270 keep a 270 px short side and are downsampled. The long side is capped at 3x the short side. (`Resolution.Choose`.)

- The **playfield / wrap bounds equal the canvas size**.
- The threat budget and the asteroid / pickup / particle pool caps scale by playfield area relative to 480x270 (`AreaScale`), so density is the same at every aspect. Swarm sizes don't scale (they converge on the ship).
- HUD and menus lay out against the actual canvas size; nothing assumes 480 wide.
- The Vulkan presenter recreates the canvas image, staging buffers and the CRT bloom targets / framebuffers when the canvas size changes (CRT and plain paths).
- Desktop `--window WxH` opens the window at that pixel size to test aspects; `--resize-at <s>:WxH` resizes it mid-run.

### 14.5 Balance measurements and local playtest logs

The [balance runner](tools/Balance/README.md) records simulated flights and generates reports. The [baseline](docs/balance-baseline.md) covers 126,592 earlier runs across seven Ships. Separate player, demo, automated and partial records. Compare Risk, Ship, permanent bonuses, fitted Modules, steering, firing mode and guidance before attributing a result to one item.

**Player logs.** Desktop can opt in with `--balance-log <file.jsonl>`. iOS development builds made with `tools/build-ios.sh --playtest` record locally under Files → Pocket Space → Playtests. Standard iOS builds leave recording off. Nothing uploads automatically.

The iPhone playtest writes a partial at launch, every five seconds of round time, after choices and rerolls, on backgrounding and on orderly exit. A crash can lose events since the last successful checkpoint. Resume restores prior choices from a matching `run.playtest` history. Missing history leaves the attempt marked partial. Match by Run ID and prefer a completed record over its checkpoint.

**Balance workbook.** Record tuning in [changes.json](tools/Balance/changes.json) under the GitHub issue, including affected Weapons, Supports, Modules, before and after values and commit. Rebuild with `tools/Balance/tracker.sh`. The workbook separates item coverage, player records and bot trials.

- **Choices and Exploration** distinguish picked, passed, rerolled and uncontested cards. Record the chosen alternative and whether the opening was guided.
- **Rounds and Ore** show the Seed, Ship, build, Risk, outcome, Feat progress, Stow, accepted bonus and Banked totals. The launch log also records fitted Modules and combat outcomes.
- **Traders** links the preceding visit to the next launch. Track unseen, passed and purchased offers, Ore exchanged in each direction, fitted copies, Beacon Elites and salvage lost or recovered. Mark older builds as unrecorded.
- **Modules and Simulation** list equipment sources, prices, Slot costs and effects alongside matched survival, drops and recoveries.

---

## 15. Phased Implementation Plan

These milestones record how the game was built. Use the preceding sections for current rules and the checks below when changing them.

### Phase 1 — Flight, shooting, splitting (IMPLEMENTED)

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
9. Basic wave spawning, score and collision handling. Section 9 now governs damage and Ship loss.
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

The current draft includes Ship-specific pools, queued choices, paired paths and gated Evolutions. Sections 7–9 define the encounter rewards, inputs and recovery rules.

**Goal:** the Vampire Survivors-style in-round build.

Tasks:
1. Level-up flow: pause sim, card UI (3 cards, stick select, fire confirm), queue multiple level-ups.
2. Card generation: weighted pool, slot limits, no duplicates, fallback cards, RNG stream.
3. Stat pipeline (base -> passives -> weapon level) and `ShipStats` rebuild on change.
4. Weapon framework (`IWeapon`/data-driven weapon definitions, per-level stats, auto-fire timers) and implement: Pulse Blaster (refactor), Spread Cannon, Orbiting Drones, Seeker Missiles (the first four required).
5. Remaining weapons: Beam Laser, Mine Layer, Chain Arc, Nova Pulse (can slip to Phase 6 polish if schedule requires; at least 6 total weapons by end of phase).
6. Passives (all in 8.2 that are not meta-dependent), shown in the HUD icon row.
7. Icons (16x16) for weapons/passives; card art/layout.
8. Test Evolution path requirements, maxed partners and the one-minute gate.
9. Verify Shield recharge, Armour consumption, Hull damage and Ship loss.

Acceptance criteria:
- A level-up always offers exactly 3 distinct valid cards (or fewer + fallback), never offers maxed items, respects slot limits (unit-tested over 10k seeded draws).
- Each weapon's levels 1-5 visibly change behaviour per `weapons.json` and its numbers match the data.
- Passives change stats as described (verified by stat-pipeline unit tests).
- A full test run with a bot picking random cards never crashes or deadlocks the level-up flow, including simultaneous level-ups.
- Test flight, Brake, Interact and card selection on both keyboard and gamepad.

### Phase 4 — Rounds, timer, The Hold (IMPLEMENTED)

**Flow.** Title → The Hold → Launch → Countdown → The Belt → Round Summary → The Hold. The field fades over 1.5 s on warp. Destruction has a 2 s beat.

Acceptance checks

- Complete Low, Mid and High at 5:00, 10:00 and 15:00. Confirm stage changes keep the Ship and its build.
- Verify early warp, completion and destruction against the settlement rules in 9.1.
- Check that a clear requires at least one Boss crack and unlocks only the next Risk on the selected Ship.
- Verify that each departure starts a fresh field and draft. Test Seed entry and hold-to-launch with touch, keyboard and controller.

### Phase 5 — Progression, trade and saves (IMPLEMENTED)

Acceptance checks

- Buy from the tile on touch. Check costs, prerequisites, maximum ranks and cancellation.
- Verify replacement prices, persistent Mastery, shared Fleet effects and Feat progress after Ship loss.
- Trade mixed Ore, exhaust a stock line and reload. Verify stock, balances and Feat progress. Try an underpayment and an over-cap request.
- Fit stacked and Unique Modules. Verify Slot limits and isolate Ship loss from spares, other Ships and The Hold.
- Resume before and after a Beacon kill and with Boss salvage aboard. Verify the same pending rewards and previous choices.
- Load a legacy save and recover a corrupt main file from backup. Check both Cancel and confirmation on Reset Progress.

### Phase 6 — Android, polish, audio

**Goal.** Verify the full loop on desktop, Android and iOS.

Tasks:
1. Android head project: SDL activity, Vulkan surface, touch input finalised (floating stick circle, tap-to-fire, multi-touch), lifecycle (pause/resume/surface loss), safe areas, landscape lock, back button, haptics.
2. Aspect-ratio handling per 13.6 on the real device matrix (16:9, 19.5:9, 21:9, 4:3 tablets).
3. Audio integration (`IAudio` backend), all SFX in 12.3 and music layers; volume settings.
4. Juice (6b, done; tuning in `data/juice.json`): screen shake (trauma per event: large break, Volatile blast, ship death, swarm arrival, level-up; offsets the presented image sub-pixel inside the fixed CRT tube, capped at `shake.maxOffset`; Settings > Screen Shake, saved, default on; never touches the sim), hit-stop (45 ms on large breaks, 80 ms on ship death, capped at 90 ms total; small/medium hits never stop), pickup combo pitch (rapid pickups climb a major-pentatonic run; a same-instant burst shares one step), level-up transition (the sim eases to 0 over 0.35 s while an XP-green pulse + shockwave leaves the ship and a new major brass fanfare plays, the cards slide/pop in over 0.3 s with input ignored until they're in, the sim eases back up over 0.2 s after the pick; queued level-ups slide the next hand in over 0.18 s with the short arpeggio, no second intro), warp transitions (streaks rush into the wormhole and the screen whites out; home at the round end a radial zoom out of the ship and white-out; arrivals in the sector, summary and hub clear the white with outward streaks and a shockwave; Settings > Reduce Flashes, saved, default off, fades to dark instead of white and tones down hit flashes, the Nova Echo strobe, the level-up flash ring and shockwave glow, never touching the sim). Startup pre-warm (a throwaway game runs every screen, plus black frames through each GPU pipeline variant) removes the first-hub / first-level-up hitches.
5. Tutorial hints (first launch), accessibility options, final font/icon passes.
6. Performance pass (allocations, GC, battery 30 fps option), packaging (Windows zip/installer, macOS app bundle, Linux AppImage/tarball, Android APK/AAB).
7. Evaluate the matched flight trials against unguided player choices. Keep Evolution actives in design until separately implemented.

Acceptance criteria:
- Android build plays start-to-finish with touch alone; stick + tap-to-shoot work simultaneously; backgrounding and returning never crashes or loses banked resources.
- Stable 60 fps on a mid-range Android (reference device TBD) at 4:30+ late-round load; no per-frame GC allocations.
- Audio plays on all platforms; muting works; no clipping.
- All platforms pass the manual regression checklist (launch, round, level-up, die, return, buy, relaunch).
- Verify packages for each supported release target.

---

## 16. Risks

| Risk | Mitigation |
|---|---|
| Vulkan line rendering inconsistencies across GPUs/Android | CPU raster to a small buffer or quad-based lines behind `RenderList` abstraction |
| Touch controls compete for thumb space | Check Brake, Escape, Auto Fire and hold-to-buy on a phone. Allow stick size adjustment. |
| Screen clutter makes the game unreadable at 480x270 | Pool caps, palette-by-resource, try 400x225, pickup timeouts |
| Balance spiral (too easy or too hard late) | JSON tuning, bot soak tests, telemetry |
| GC hitches on Android | Pooled entities, struct data, allocation tests in CI |
| Evolution complexity | Keep the proposed active skills separate from the current card and Module rules. |
| Audio library unspecified | `IAudio` abstraction; pick backend in Phase 6 (or earlier spike) |

---

## 17. Open questions

1. **Distress Beacon.** Does the extra upgrade make Mid Risk too easy once players learn the Violet Elite?
2. **Iron demand.** How long does a pilot wait for a useful Trader, and how often does limited stock leave the next Upgrade out of reach?
3. **Extraction.** Does exclusive Boss salvage make staying for another stage worth risking a fitted Ship?
4. **Support discovery.** Do pilots return to an aimed or collection build after completing the Feat that introduced it?
5. **Active skills.** The [Evolution active proposal](docs/evolution-actives.md) begins with Gatling Pulse, Swarm Rack and Siege Torpedo. Test intentional use, thumb reach and cooldowns before adding another control.
6. **Platform targets.** Confirm minimum Android API level, reference devices and minimum desktop GPU requirements.
7. **Presentation.** Decide whether to retain an arcade high score and confirm branding before public release.
