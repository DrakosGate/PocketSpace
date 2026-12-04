# Pocket Space

Classic Asteroids-style gameplay in C# on RocketWerkz Brutal: **Brutal.Sdl** (window, keyboard, gamepad, touch) and
**Brutal.Vulkan** (presentation). The game renders into a CPU pixel buffer (Bresenham lines, built-in 3x5 font)
whose size follows the window: the largest integer scale that puts the shorter side at 270-360 pixels, so
1920x1080 -> 480x270 (x4), 720x720 -> 360x360 (x2), 2400x1080 -> 600x270 (x4), 2560x1440 -> 512x288 (x5). The canvas
fills the window exactly (only an odd-size remainder is letterboxed) and the playfield wraps at the canvas size;
asteroid budgets and pool caps scale with its area. Each frame the buffer is copied into a Vulkan image and either
blitted nearest-neighbour or run through the CRT shader.

## Layout

```
data/                    Tuning JSON (ship, asteroids, difficulty, resources, xp, weapons, passives, levelup, upgrades, crt, audio, music), copied next to the exe
src/PocketSpace.Game       Platform-free game logic: simulation, config loading, Canvas, font, renderer, Letterbox, Audio/ (synth, mixer, music)
src/PocketSpace.Desktop    SDL window + input (keyboard / gamepad / touch), SDL audio device, Vulkan presenter, fixed-timestep loop
tests/PocketSpace.Game.Tests  xunit tests (XP curve, spawns, cargo outcomes, rounds, card rolling, weapons, stat pipeline,
                         Workshop / save / settings, and a 3-round demo-pilot balance sim in BalanceTests)
```

## Gameplay

Asteroids come in seven types: Iron (grey, drifts straight), Copper (orange, round, sine wobble),
Gold (yellow, spiky, glints, erratic), Silver (pale blue, sparkles, steers toward you), Crystal (cyan faceted gem
from 2:00; splits 3 ways in a burst), Volatile (pulsing magenta from 3:00; explodes, hurting you and nearby rocks)
and Dense (dark double outline from 1:00; slow, armoured, drops 3x Iron). Rocks take several hits and flash white when hit.
Every break drops ore chunks (in the resource's colour) and green XP orbs. Fly over them to collect;
a magnet pulls them in when you're close. Uncollected drops blink, then expire.
XP fills the bar and raises your level. A spawn director keeps a threat budget that grows over the
5-minute round, and rarer types gain weight as it goes on. Rocks start at half speed and reach full speed
at 5:00. At 1:30, 3:00 and 4:30 a swarm (8-12 rocks, the last with a guaranteed Gold) converges
from the edges after a 1.5 s warning (`swarms` in `difficulty.json`).

## Rounds and the home base hub

Title -> hub -> wormhole -> 3-2-1 countdown -> 5:00 round -> Round Summary -> hub. Every round starts identically
(escalation is within a round only). The timer counts down; at 0:00 the ship warps out and banks its cargo +10% plus
a small Survivor chest of the richest ore. **Hold Interact (R / gamepad Y / touch button) for 5 s** to warp home
early with 100% of your cargo: a ring fills around the ship with the seconds left; you can keep flying and shooting,
and releasing or dying cancels it. Losing your last life keeps 50% of each ore. The pause menu in a round only
resumes.

The **home base hub** is a single wrapping screen you fly around: a base station (press Interact nearby to open the
Workshop) and a wormhole (press Interact nearby to warp to a sector and start a
round). A few slow Iron rocks drift about; they can't hurt you, and the Iron they drop goes straight into your banked
inventory (shown across the top). No lives, XP or level-ups in the hub. Pause there offers Resume, Stats (rounds, survived, best level, lifetime ore by
type), Settings (volumes, music and CRT on/off) and Quit to Title. Hub tuning: `hub` and `fleeHoldSeconds` in `difficulty.json`.

## Workshop and save (Phase 5)

The **Workshop** spends banked ore on permanent upgrades (`data/upgrades.json`): four branches (Survival, Engines,
Weapons, Mining), 16 nodes with levels, costs that grow 1.5x per level and prerequisites. Move with the stick,
D-pad or arrows, **hold fire** (A / Space) to buy, and close with Interact, Esc or B / Backspace. On touch, tap a node
and press and hold the Buy button. Upgrades apply from the next round: extra lives, thrust, turning, braking, damage,
cooldowns, magnet, XP, extra ore, a starting shield, longer respawn invulnerability, more cargo kept on death,
level-up rerolls (press Interact on the cards), a Starting Cache weapon, a fifth weapon slot and richer rock odds.

Progress is saved to `save.json` in the per-user app-data folder (`SDL_GetPrefPath`, e.g.
`~/Library/Application Support/PocketSpace/` on macOS): banked ore, upgrade levels, lifetime stats and settings. It is
written atomically (temp file + rename) with a `save.json.bak`; a corrupt save is kept as `save.json.corrupt` and the
backup is loaded. The game autosaves at the hub, at the round end, on every purchase and on settings changes; cargo only
banks when a round ends, so quitting mid-round banks nothing. Saved settings are overrides: until you change a setting
in game, `data/audio.json` and `data/crt.json` decide it, and those files are never written.

## Level-ups and weapons (Phase 3)

Each level-up pauses the game and offers 3 cards: a new weapon, a weapon level, or a passive ship upgrade
(4 weapon and 4 passive slots; fallback cards when everything is maxed). Move the highlight left/right with
the stick, arrows/A-D, D-pad or the touch stick, release fire, then press fire (or tap the right half) to pick.
Several level-ups queue. Weapons: Pulse Blaster (start), Spread Cannon, Orbit Drones, Seeker Missiles,
Beam Laser, Mine Layer, Chain Arc, Nova Pulse, plus the Gatling Pulse evolution (max Blaster + Overcharge).
**Hold fire** to shoot: every weapon fires as soon as it's off cooldown while fire is held; nothing fires
when it's released. Definitions are data: `weapons.json`, `passives.json`, `levelup.json`.

## Audio

Everything is synthesised at startup; there are no audio files. `PocketSpace.Game/Audio` holds sfxr-style SFX
(`SfxBank`), a 16-voice `Mixer` (master/music/sfx volume, per-sound instance caps, peak limiter) and a step-sequencer
`MusicPlayer`. The game calls `game.Audio.Play(Sfx.X, pan, pitchJitter)`; it defaults to a silent `NullGameAudio`, so
tests and the simulation never depend on audio. Desktop's `SdlAudioOutput` opens an SDL3 audio stream (float32,
48 kHz stereo) and pulls from `AudioEngine.Render`; if there's no device the game runs silently.

Music is an original, slow E-Phrygian piece with an SNES-style sound: sample-like instruments (choir "aah" pads,
a vocal lead, low drone, taiko, bells), 32 kHz / 12-bit crunch and echo with feedback. It's written as note
patterns in `data/music.json` (edit and press F5). Title/home play the calm layer; a round adds the lead and taiko,
and from 2:30 a percussion/arp layer. Default volumes are in `data/audio.json`; **M** mutes the music and the hub Settings panel changes volumes (both saved as overrides).

`--dump-audio <dir>` writes every SFX and 60 s / 90 s music takes to WAV (with peak/RMS) and exits.

`PocketSpace.Game` has no package dependencies, so it can be reused by a later Android head.

## Requirements

- .NET 10 SDK
- Access to the RocketWerkz GitHub Packages feed. `nuget.config` names the source
  `github-rocketwerkz-nuget`. Put credentials for that key in your user-level NuGet.Config, never in this repo.
- **macOS:** the [Vulkan SDK](https://vulkan.lunarg.com/) (provides `libvulkan` + MoltenVK). The game
  points SDL at `$VULKAN_SDK/lib`, `/usr/local/lib` or `/opt/homebrew/lib`. To use a different
  loader, set `SDL_VULKAN_LIBRARY=/path/to/libvulkan.1.dylib`.
- Windows/Linux: a Vulkan-capable GPU driver.

## Build & run

```sh
dotnet build
dotnet run --project src/PocketSpace.Desktop
```

Tests: `dotnet test`.

### Display / shaders

The default output is a CRT post-process: bloom (bright-pass, half-res separable blur, additive),
scanlines, aperture grille, barrel curvature, vignette, rounded corners and mild chromatic
aberration. Its parameters are in `data/crt.json` (F5 reloads them). **F2** switches between CRT
and the plain integer-scaled nearest-neighbour output; `--plain` starts in plain mode.
Impacts and explosions add space-warp shockwaves (CRT only): a lens-like ripple sized by the event, with
bent scanlines, a faint black lift and a rim tinted by the source inside the ring; everything outside stays true
black. Tuning is the `shockwave` object in `crt.json`; the sim side is `ShockwaveBuffer` (16 fixed slots).

The GLSL sources are in `src/PocketSpace.Desktop/Shaders/` and the compiled SPIR-V is checked in under
`Shaders/spv/` and embedded in the exe, so nothing compiles shaders at runtime (Android included).
When `glslc` is found (`VULKAN_SDK`, `/usr/local/bin`, `/opt/homebrew/bin`, `/usr/bin`, or
`-p:GlslcPath=...`), the build recompiles changed shaders into `Shaders/spv/`. Commit those files.

Options:
- `POCKETSPACE_VK_VALIDATION=1`: enables the Khronos validation layer. Messages print to the console.
- `POCKETSPACE_DATA=<dir>`: loads tuning from another folder, e.g. `POCKETSPACE_DATA=$PWD/data` to
  edit the repo copy live. Press **F5** in game to reload the JSON without recompiling.
- `--quit-after <seconds>`: exits automatically (smoke testing), printing the average GPU frame time.
- `--demo`: an autopilot plays (smoke tests / soak): it flies from the hub to the wormhole, then plays the round; after a
  round it flies to the base and buys the cheapest affordable upgrade if it can.
- `--save-dir <path>`: keeps `save.json` in that folder instead of the app-data folder; `--reset-save` deletes the save
  and its backup at startup (both for testing).
  `--demo-flee` also holds Interact in rounds to exercise the 5 s warp home.
- `--window WxH`: opens the window at that size in pixels (e.g. `--window 720x720` for a 360x360 canvas);
  `--resize-at <s>:WxH` resizes it mid-run.
- `--capture <dir>`: saves PNGs of the canvas (before the CRT pass) on each screen change and every second, plus
  extra `_warp` shots while a big shockwave expands; in CRT mode each shot also saves the presented frame (`*_out.png`).
- `--touch-ui`: shows the touch buttons (pause, Interact) without a touch screen.
- `--god`: the ship can't be hit (blinks), so smoke runs reach the 1:30 / 3:00 / 4:30 swarms.
- `--time-scale <x>`: runs the simulation x times faster (max 20), e.g. `--demo --god --time-scale 10` plays a full
  round to the summary in about 35 s.
- `--round-seconds <s>`: overrides the round length from `difficulty.json`.
- `--dump-audio <dir>`: renders all sound effects and the music to WAV files, then exits.

## Controls

| Action | Keyboard | Gamepad | Touch |
|---|---|---|---|
| Rotate | Left/Right, A/D | Left stick X, D-pad | Virtual stick (left half), X |
| Thrust | Up, W | Left stick up, D-pad up | Virtual stick, push up |
| Fire / pick card | Space | A (South); right trigger also fires | Tap/hold right half |
| Interact (hub: base / wormhole) / hold 5 s to warp home / reroll cards | R | Y (North) | Interact button (bottom right) |
| Workshop: move / buy / close | Arrows-WASD; hold Space; R, Esc or Backspace | Stick, D-pad; hold A; Y or B | Tap a node; hold Buy; X |
| Back (Workshop, hub panels, hub pause) | Backspace | B (East) | |
| Choose card | Left/Right, A/D | Left stick X, D-pad | Virtual stick X |
| Menus: move / select | Up/Down, W/S (or Left/Right); Space or Enter | Left stick, D-pad; A or trigger | Tap an item |
| Pause / resume | Esc, P | Start | Pause button (top right) |
| Quit (title) | Esc | | |
| Debug overlay | F3 | | |
| CRT on/off (saved) | F2 | | |
| Reload tuning | F5 | | |
| Music on/off (saved) | M | | |

Gamepads are hot-pluggable; the first connected pad is used.
