# Active skills for evolved weapons

Design proposal for playtesting. None of the skills below are enabled yet.

Give the first evolution a ready ability. A player who takes Siege can use the next torpedo to pin a dangerous formation, hold the brake and line up a piercing shot. A player who takes Swarm can cover their escape with a missile screen. Both weapons keep firing normally between presses.

## One button, one cooldown

* Each evolution grants its own active. Equip the first automatically. Later evolutions offer a choice in the pause screen. Changing the equipped active preserves the remaining cooldown. No extra card or support slot is required.
* Place a single thumb button just above Brake, clear of Fire, Warp and the stick. Show the equipped weapon icon and a filling rim. Flash the rim once on ready, or use a steady highlight with reduced flashes. On a controller use an unbound shoulder button. On a keyboard use E. Allow rebinding before shipping.
* Press once to activate. Holding never repeats. While Braking, aim still follows the stick. Directional effects use the nose on press unless the description specifies a tracking window. Auto Fire never spends the active. Ignore touches that began before an evolution, during a menu or on a different control.
* Run the clock in simulation seconds. Pause it with the round, preserve the equipped skill, effect and remaining time in a snapshot, and clear them on return or loss. No charge carries across launches. A blocked cast or missing required target leaves the ability ready.
* Weapon cooldown modifiers do not change the active timer. Active hits cannot trigger another active, generate more casts, grant a Feat kill or provide extra Life Steal. Keep ordinary damage, Shield immunity, Armour and Pierce rules. Never cancel a large rock on contact. Destroying hostile shots pays nothing.

## First tuning pass

| Evolution | Active | Cooldown | What the press does |
|---|---|---:|---|
| Gatling Pulse | Stitch | 14 s | For 2 s, holding a line on the same target for 0.35 s adds Pierce to the stream. Turning away starts the lock again. |
| Swarm Rack | Escort | 16 s | The next six missiles orbit for 2 s, intercept one hostile bolt each and then seek normally. A missile spent on defence is gone. |
| Siege Torpedo | Anchor | 20 s | The next impact slows ordinary rocks inside the blast by 65% for 2.5 s. Enemies resist the slow. The gravity burst still needs ore. |
| Mining Beam | Prospect | 16 s | Paint a narrow lane for 2 s. Ore already in the lane flows to the ship and can charge Magnet Coil once per original pickup. |
| Cluster Mines | Crossfire | 16 s | Move up to four armed mines into a short line across the nose, 48 px ahead. Keep their existing damage and lifetime. |
| Storm Coil | Ground | 18 s | For 3 s, the first target of each Chain is the nearest enemy in a 30° forward cone. The last link can intercept a shot. |
| Supernova | Clear Sky | 22 s | A single outward wave clears hostile bolts within 65 px and nudges small rocks away. Give no invulnerability. |
| Quake | Fault Line | 18 s | Send one narrow shock along the nose. Three pulses 0.3 s apart apply Pierce to armour. The lane stays fixed in space. |
| Ore Crusher | Reclaim | 20 s | For 3 s, each separate ore pickup repairs 1 hull HP, up to 8 HP. It cannot repair a lost hull or refill the shield. |
| Flak Storm | Barrage | 15 s | Concentrate the next two volleys into a 15° cone. Their pellets can intercept gunfire before hitting their first rock. |
| Rail Driver | Bore | 18 s | After a visible 0.45 s charge, fire one piercing shot down the current nose. Reward lining up multiple targets with a wider exit hit. |
| Carrier Wing | Recall | 18 s | Return drones to a close ring for 2.5 s. Each can block one bolt, then leaves the ring to hunt. |
| Dreadnought Guns | Salvo | 17 s | Converge both mounts 80 px ahead for the next three volleys. A simultaneous hit from both guns applies Mark for 2 s. |
| Broadside | Port and Starboard | 15 s | Fire two side fans at right angles to the nose, repeat after 0.5 s using the new facing. Brake to sweep a second pair of lanes. |
| Trident | Slipstream | 18 s | For 2 s, each prong slows the first small or medium rock it hits. Preserve Swordfish's minimum speed. |
| Lighthouse | Focus | 16 s | For 2.5 s, stop the automatic sweep and aim the beam with the stick. Pierce one additional layer, then resume sweeping from that angle. |
| Citadel Guns | Bulwark | 20 s | Hold a rotating 70° defensive arc in front of the anchored hull for 2.5 s. Stop at three hostile bolts. Rocks still pass through. |

## First test

Start with Gatling Pulse, Swarm Rack and Siege Torpedo. Together they test precision, automatic defence and control of a priority target. Use the same seeds and ship upgrades for each pair of runs, with and without the active. Treat missed evolution opportunities separately from an equipped active that went unused.

Record each grant, equip, ready time and press with the weapon, seed, stage, input mode, braking state, facing, Auto Fire and result. Attribute interceptions, armour removed, targets hit and hull repaired to that cast. Count damage taken in the following three seconds. Compare usable windows spent ready, early warps, time to break each boss, deaths, and the next unguided weapon choice.

An automatic option that wins even when pressed immediately on cooldown needs a narrower timing window. An aimed option that succeeds in scripted runs but sees many empty casts on a phone needs a clearer preview or more aiming time. If most losses come before any evolution, test a single basic active at the first weapon path before extending the roster.
