# Support skills that change how you fly

**Original design proposal.** See the [playable first pass and measured results](support-playtest.md) for current rules and the [baseline](balance-baseline.md) for the original game. This page retains the alternatives and targets considered before implementation. The first pass uses delayed direct-hit bursts in place of Brace. Mine and Nova charge spending, attack runs and new defensive pairings remain proposals.

## A hand worth thinking about

Your Pocket has **Torpedo, Charged Blaster and Chain Arc**. A swarm is closing in. You have one passive slot left.

| Card | What the card tells you | What you do differently |
|---|---|---|
| Magnet Coil | **+20% pickup radius** · 6 ore arms a gravity burst | Fly through a trail of drops to prepare a shot that gathers a pack around its impact. |
| Heavy Rounds | **+10% damage** · Torpedoes pass small rocks | Line up a large rock behind the swarm. Shoot a lane through it. |
| Overcharge | **+8% cycle rate** · Faster chains and salvos | Keep moving and let the chain clean up scattered rocks. Charged bolts still have a live-shot cap. |

With Swarm, Incendiary and Fork, the same player might take Overcharge. With an exposed boss core and a gun they can aim, they might take Heavy Rounds. A useful test is whether players can explain these choices *before* taking the card.

## Rules shared by every build

1. Keep the current three-card hand, four passive slots, four mod slots, weapon limits and single-stick controls. Every passive retains a useful base effect. Spare Part remains slot-free.
2. A compatible weapon and support activate their interaction as soon as both are owned, in either order. Level 4 changes an interaction along with the weapon. The player never needs to find a separate recipe card. An evolution should preserve the reason for choosing the path.
3. Prefer a small set of shared behaviours. Show a single short line on a card for the most relevant **active** interaction and a count if more apply. The pause page lists the other partners, next rank, limits and eligible evolutions. Show the same information from either direction. Avoid an extra confirmation step on touch.
4. A base weapon should work alone. A support can solve one weakness or enable a tactic. A player without the preferred support must still have an alternative through a different passive, mod or positioning.
5. Reserve ordinary on-hit effects for the original weapon hits. Bonus bursts, transferred damage and defensive pulses cannot trigger new effects, fill their own meters, mark targets or detonate other bonus bursts. Credit kills and loot once. Existing volatility still follows the normal damage rules.

## First prototype — reward brief aim

Aimed fire should get something valuable from the moment the player lines up a shot, even if they have to turn away immediately. Gun mounts count individually, including the Destroyer's stern. Homing, orbit, ricochet, radial, mine and rotating Sweep hits do not count as aimed hits. Auto-fire remains fully supported.

| Support | Proposed interaction | Counterweight |
|---|---|---|
| Turn Servos | **Designate.** A direct bolt, pellet or forward beam hit marks one surviving target for 1.25 s. Seekers and hunting drones favour it. A precision hit on a large rock that breaks transfers the mark once to its largest child. | One mark per ship. Keep existing turn, range and collision limits. A blocked boss core cannot be marked. |
| Damper Field | **Brace.** Coasting without thrust for 0.6 s stores one charge. The next direct Charged, Rail, Shell, Wrecker or Barb shot spends it to carry unused damage to the next aligned rock. Lance stores up to 0.25 s of missed beam time during a turn and spends it on reacquisition. | One transfer within 65 px, capped at half base damage. Lance gets at most one additional tick per activation. Charge can be held through a dodge. |
| Engine Tuning | **Attack run.** At 70% of top speed, point toward motion to narrow Wide Fan by 35% and extend its reach by 25%. Turning across motion restores its wide clearing pattern. | No extra pellets. Steering decides between coverage and concentration. On Swordfish, a successful ram qualifies for one volley. |
| Heavy Rounds | **Breach.** Torpedo passes up to two small rocks, dealing a fixed chip to each. Heavy direct bolts keep a portion of excess damage for a target behind the first. | No extra blast per pierced target. Brace and Breach use the larger transfer, never multiply. |

The first aimed-weapon tuning candidate is Spread. Raise its useful reach at levels 1–3 and test a tightly timed payoff for landing multiple pellets on one target. Keep Lance's existing damage ceiling during this pass. For Sweep, keep a short forward contact window at the start of each cycle so the level 4 choice preserves the value of pointing at a rock.

## Make both missile paths worth keeping

**Baseline change to test first.** Torpedo prefers a hittable Dense, large rock or exposed boss part inside its turning cone. Otherwise it favours a local cluster, then the nearest rock. Keep one target until it dies or leaves reach. A designated target takes precedence. Ordinary collision can still intercept the warhead. Swarm spreads the first few missiles across different rocks and allows them to converge when targets are scarce.

| Path | First useful partner | Another route | Proposed level 5 evolution card |
|---|---|---|---|
| Swarm | Cryo steers missiles toward unchilled targets first. A marked boss can still draw the volley. | Incendiary already rewards many weak hits. Overcharge favours rapid volleys. | **Swarm Rack** with Overcharge. Preserve distributed targeting. Test six missiles first if the damage spike persists. |
| Torpedo | Heavy Rounds makes a shot reach a high-value target behind fragments. | Magnet Coil groups enemies around the warhead. Turn Servos lets a pilot designate a priority target. | **Siege Torpedo** with Heavy Rounds. One heavy warhead. It spends up to 4 excess damage on a single 30 px aftershock 0.25 s later, letting it catch children of the first blast. No second hit on the same boss part. |

All six hulls that offer Seeker also offer Heavy Rounds and Overcharge. Magnet Coil is optional and absent on Interceptor and Turret. A player on those ships can build for penetration or designation. Restrict Swarm Rack to Swarm, add a separate Torpedo result and keep the single weapon slot. Check every existing evolution for the same loss of identity. Especially preserve Charged's piercing, Lance's focused reach, and Repulsor's defensive push through their respective upgrades. Test those changes independently after the missile pair.

## Make collection a combat decision

**Magnet Coil** retains ore and XP reach. Collect ore from six different rocks in a round to arm one charge. A lit coil indicates readiness. The next eligible weapon event consumes it. Only one charge can be held. Begin with a three-second refill lock after use. Extra ore from Ore Yield, level-up bundles, hub ore and bonus-effect drops do not fill the meter. Give one regular ore drop per rock a visible spark and count only that drop. Before the first compatible weapon is owned, retain the pickup bonus alone. XP never fills it.

* **Torpedo** spends a charge on impact. Show an 80 px field for 0.3 s. Pull nearby ordinary rocks up to 18 px toward the impact, then detonate at the existing radius. Skip a displacement that would move a rock closer to the ship inside a 50 px safety zone. Exclude the boss, comets and volatile rocks. Near the ship, use the normal immediate explosion and keep the charge.
* **Mine Layer** spends a charge when a mine arms. The armed group drifts toward the nearest cluster for one second. Cluster Mines already hunt, so spend the charge on a wider search instead. No extra live mines.
* **Nova** spends a charge when a pulse catches at least one threat. A second, push-only ring follows 0.35 s later. Repulsor gets the wider defensive ring. Never pull rocks toward the player.

**Resolve contention visibly.** A single global charge would let automatic mines steal the shot a Torpedo player prepared. Assign it to the first compatible weapon in loadout order, with a free cycle of the recipient from the pause loadout. Display its icon beside the coil. For the initial prototype, enable only the Torpedo interaction. Test recipient selection before enabling multiple consumers. If the pause choice adds friction, use separate smaller effects with one shared cooldown and a visible priority instead.

**Cargo Hooks** makes the first eligible distant ore pickup after a dry spell count twice toward the six. **Ore Yield** remains an income play, with extra drops excluded from charge. **Prospector** could bank one reroll after collecting enough XP at the edge of the magnet, capped once per round. Test this separately because Magnet Coil already improves XP. Keep collection viable for players who simply want to bank ore.

## Cooldown, defence and competing builds

**Test rate stacking before adding penalties.** Convert every percentage cooldown source together, including permanent loaders, Targeting CPU and Fire Control. Sum the magnitudes as cycle speed. A base cooldown of C becomes `C / (1 + rate)`. Keep active beam time, tick interval and burst spacing unchanged. A 40% bonus then gives 1.40× ideal rate, and the Interceptor's extreme 90% stack gives 1.90×. Today those theoretical rates are 1.67× and 10×. Time each real projectile cap before and after the change. Preserve purchased ranks and show the resulting interval and a cap warning on the card. Test this change separately from the new interactions to avoid masking their impact.

**Give the alternative a different use.** Overcharge should win when another volley matters. Breach changes which target gets hit. Magnet changes how many targets are present. Designate gives the player control of a volley mid-dodge. Brace rewards time spent lining up shots. Compare each with rank one of Overcharge in the same hand. If Overcharge still wins in every context, test a smaller rate bonus for weapons whose output is already autonomous.

**Offer defence without requiring Phase Shield.** Test Ring drones deflecting one small incoming rock per orbit, and Repulsor clearing a path through slowed rocks with Cryo. A mine left behind during a braking turn could arm earlier with Damper Field. Compare against an unchanged shield first. Only if it still dominates, test a longer first recharge while keeping the immediate charge. Avoid stacking a full shield refill on defensive pulses. Keep Spare Part as the emergency alternative.

**Protect ship identity.** Gate Piercing and Ricochet on the presence of at least one compatible bolt or pellet weapon in the attainable loadout. Filter Damper Field on anchored hulls. Avoid offering a capped Drone Bay rank when no present or attainable drone path can benefit. Carrier can use Drone Bay to assign a spare drone to close guard once at cap. Destroyer should designate from either mount. Keep Hull Plating and Bunker Plates as finite protection. Keep Swordfish rams eligible for Serrated Bill and test ram designation separately. No new passive slots.

## How the design reaches the game

1. **Tune one variable at a time.** Compare targeting alone, then the two missile evolutions, then Magnet Coil and Heavy Rounds. Stage the aim interactions, rate formula, defensive alternatives and secondary support ideas independently. Retain unmodified configurations for comparisons. Leave Workshop prices and sector difficulty alone.
2. **Represent a rule once.** Resolve branch, weapon kind, support, required rank and tunable limits from data. Use that same rule for hand eligibility, effect text, pause previews and combat. Validate every ship pool at load time. A mark or charge gained during play belongs in the run snapshot. Older snapshots should start with empty new state. Existing Swarm Rack saves remain playable. Verify owned-weapon checks for both outcomes.
3. **Measure the mechanic.** Record valid opportunities, activations, wasted charges, effective damage, targets hit, pickups required, prevented contacts and time from pick to first use. Separate aimed first hits from follow-up damage. Check the same marks, wraps, timeouts and simultaneous pickup cases after save/resume. Keep all instrumentation opt-in.
4. **Show the player what happened.** Use a visible target bracket, one lit coil pip and a restrained impact ring. For example, a Heavy Rounds card with Torpedo reads “PIERCES 2 SMALL ROCKS”. Its pause entry adds “AT LV 5 → SIEGE TORPEDO”. No new flight input. Check touch text and colour-independent cues at 270 px height.

## Proposed acceptance tests

These are prototype targets, separate from measured results.

| Decision | Evidence to seek on new seeds and in play |
|---|---|
| Aim deserves attention | In the fixed Pocket comparison, deliberate aim retains at least a 15% output advantage. A brief accurate hit before evasion materially improves the next volley. Pure evasion still favours autonomous weapons. Check this on touch and gamepad. |
| Both Seeker paths matter | At L4 neither path loses field throughput versus L3. At L5 Swarm clears scattered small rocks faster. Torpedo wins against armoured clusters and boss segments. At least two non-cooldown partners improve Torpedo's intended result by 15% over its unsupported baseline. |
| A reason to pass Overcharge | At equal pick cost, at least one compatible non-rate support beats it on the intended outcome for each of precision, area and collection builds. Check every rank for zero benefit or a cap. |
| No new universal pick | Compare the change in survival, boss wins and cargo for all seven fixed pairs. Investigate a single support if it leads across most pairs and activities. Reject unbounded generation of bonus damage or charge. |
| A player can discover it | Observe whether a player can predict the effect from a hand and see the first payoff in that round. Check offers, skips, pick time, control scheme and outcomes. Review weak combinations even when rarely selected. |

Repeat the paired simulations with the original seeds and a held-out range beginning at 1001. Review interactions on mobile and desktop with consenting playtesters. Separate preferences, accessibility and mechanical strength. Do not tune against a target of equal pick rates.
