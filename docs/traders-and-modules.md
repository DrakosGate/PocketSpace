# Traders and Modules

After a run, The Hold has one visiting Trader or none. Fly to the Trader and choose **Barter**. Stock belongs to that visit. Changing Ships, closing the panel or reloading preserves the quantities left.

| Visitor | Chance | Iron | Copper | Silver | Gold | Crystal | Plasma | One Module |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Rivet | 20% | 96 | 25 | 12 | 6 | 3 | 1 | Hull Brace 65%, Ore Locker 35% |
| Kite | 20% | 64 | 42 | 24 | 10 | 5 | 2 | Vector Vanes 50%, Freight Rig 50% |
| Vesper | 20% | 36 | 22 | 14 | 12 | 10 | 8 | Distress Beacon 99.8%, Star Forge 0.2% |
| None | 40% | | | | | | | |

## Barter

Iron, Copper, Silver, Gold, Crystal and Plasma have respective values of **1, 2, 3, 4, 6 and 8**. Mix any quantities on either side of the trade. A given Ore can only appear on one side. The price includes a 25% markup, rounded up once on the basket. There is no change or stored credit. Excess payment appears on the confirmation button.

For example, 2 Copper and 2 Silver pay for 8 Iron. All Ships barter from the same Ore reserves at The Hold. Traded Ore earns no delivery credit.

Use the minus and plus controls or hold to repeat. On a controller, select a row vertically and press left to give or right to take. Select the Module row and press right to include it or left to remove it. Hold Fire to trade.

## Fitting

Open **Workshop → Modules**. The current Ship and The Hold sit above a shared inventory. Each spare has a tile with its own rolled value. The grid shows only what you have, ordered by rarity, type and value. Select a tile to see its effect, range and source. Green plus signs mark compatible free Slots.

Tap a free Slot or drag a tile onto it. **Fit** chooses a free Slot automatically. Select a fitted tile or one of its linked Slots and press **Remove** to return the same copy to inventory. Stackable copies consume Slots individually. Unique Modules allow one fitted copy per target.

On a controller, move through the grid with the stick. Move up from the first row to browse fitted copies, then left or right to switch between them. Move down to return to inventory. Press Fire to fit or remove the selection.

| Slots | Target |
| ---: | --- |
| 2 | Pocket, Interceptor |
| 3 | Destroyer, Swordfish, Turret |
| 4 | Hauler, Carrier, The Hold |

A destroyed Ship loses every fitted Module and all salvage in transit. Safe extraction, including an early return, puts salvage into spares. Spares, The Hold and the other Ships keep their Modules.

## Rolls

The source selects a type first. That type determines the odds of each rarity. Prices stay the same across rolls of the same type.

| Types | Common | Uncommon | Rare | Epic |
| --- | ---: | ---: | ---: | ---: |
| Hull Brace, Ore Locker | 70% | 22% | 7% | 1% |
| Vector Vanes, Freight Rig | 15% | 60% | 20% | 5% |
| Distress Beacon, Mantle, Vein Scanner | 5% | 15% | 60% | 20% |
| Twin Feed, Split Relay, Royal Charter | 1% | 4% | 25% | 70% |

Every value in the selected range has the same chance. A Common Hull Brace rolls 16–22 Hull, an Uncommon one 23–29, a Rare one 30–36 and an Epic one 37–43. See the [full ranges](../GDD.md#105-modules). Star Forge and Diadem always roll Legendary. Reloading a visit or interrupted flight keeps the same roll. Existing saves keep their original bonuses.

## Boss salvage

Each defeated Boss awards at most one Module. Its two Modules are exclusive to that Boss.

| Boss | Ship | The Hold | Empty |
| --- | --- | --- | ---: |
| Motherlode | Mantle 25% | Vein Scanner 15% | 60% |
| Splitjaw | Twin Feed 18% | Split Relay 15% | 67% |
| The Crown | Diadem 0.5% | Royal Charter 30% | 69.5% |

**Distress Beacon** occupies two Ship Slots. It increases the spawn weight of non-Iron rocks by 15–54% of the base weight. At 3:30 in each stage, a violet armed Elite arrives when a hunter slot is free. Defeat it before cracking that stage's Boss to reroll an empty drop once. The reroll excludes Diadem. A missed Boss gives no roll.

Diadem grants 8–15% Damage and one extra Weapon slot. If the Ship already has enough slots for every Weapon in its pool, Diadem grants a Support slot instead. Star Forge adds 16–24 percentage points to the extra Ore chance for the fleet. At 120%, each normal drop pays one guaranteed extra unit and has a 20% chance to pay a second. Star Forge costs 10,000 in barter value and appears on roughly one trip in 2,500.

## Playtest baseline

Pocket flew five draft strategies on Seeds 3621–3632. Low Risk used a fresh Ship. Mid and High used the same upgraded Ship. Counts are totals across 60 attempts per condition. Each Seed appears five times, so these are initial comparisons.

| Risk | Wins without Beacon | Wins with Beacon | Modules without Beacon | Modules with Beacon |
| --- | ---: | ---: | ---: | ---: |
| Low | 16 | 11 | 4 | 6 |
| Mid | 23 | 28 | 8 | 27 |
| High | 19 | 11 | 9 | 17 |

All successful High Risk flights filled Stow. The loot reroll raised recovered Modules from 10 to 17 across the same 11 Beacon wins. Check Mid Risk survival and whether pilots extract early with salvage in the next player logs.
