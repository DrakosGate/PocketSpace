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
data/                    Tuning JSON (ship, asteroids, difficulty, resources, xp, weapons, passives, levelup, upgrades, crt, audio, music, starfield, juice, boss), copied next to the exe
src/PocketSpace.Game       Platform-free game logic: simulation, config loading, Canvas, font, renderer, Letterbox, Audio/ (synth, mixer, music),
                           touch controls, input-mode switching (InputModes.cs), ship steering (ShipSteering.cs), the Motherlode boss
                           (PocketSpaceGame.Boss.cs, BossRenderer.cs) and the splash timing / logo decoding (Splash.cs, Assets/)
src/PocketSpace.Platform.Sdl  Shared SDL + Vulkan layer for both heads: GameHost (fixed-timestep loop, lifecycle), SDL input,
                           SDL audio device, Vulkan presenter + CRT renderer with the embedded SPIR-V shaders
src/PocketSpace.Desktop    Desktop entry point: command-line options -> GameHost
src/PocketSpace.Android    Android APK head: SDLActivity running GameHost (not in the .slnx; see "Android")
tests/PocketSpace.Game.Tests  xunit tests (XP curve, spawns, cargo outcomes, rounds, card rolling, weapons, stat pipeline,
                         Workshop / save / settings, branches / mods / comet / mothership in ContentTests, the Motherlode boss
                         and the splash in BossTests, and a 3-round demo-pilot balance sim in BalanceTests)
```

## Gameplay

Asteroids come in seven types, all moving in straight lines so paths are predictable: Iron (grey), Copper (orange,
round), Gold (yellow, spiky, glints, fast), Silver (pale blue, sparkles, faster), Crystal (cyan faceted gem
from 2:00; splits 3 ways in a burst), Volatile (pulsing magenta from 3:00; explodes, hurting you and nearby rocks)
and Dense (dark double outline from 1:00; slow, armoured, drops 3x Iron). From 0:40 a rare **Comet** may cross: a blinking cyan
chevron and an icy shimmer warn where it will enter, then it makes one fast straight pass with a glowing cyan/white
tail, never wraps and leaves; it takes a few hits, has no children and pays a mixed rare ore bundle and 12 XP (HIGH RISK
sends more, LOW RISK fewer, via `rareWeightMul`). Rocks take several hits and flash white when hit.
Every break drops ore chunks (in the resource's colour) and green XP orbs. Fly over them to collect;
a magnet pulls them in when you're close. Uncollected drops blink, then expire.
XP fills the bar and raises your level. A spawn director keeps a threat budget that grows over the
5-minute round, and rarer types gain weight as it goes on. Rocks start at half speed and reach full speed
at 5:00. At 1:30, 3:00 and 4:30 a swarm (8-12 rocks, the last with a guaranteed Gold) converges
from the edges after a 1.5 s warning (`swarms` in `difficulty.json`).

**The Motherlode (HIGH RISK only):** at 3:50 a "MOTHERLODE INBOUND" banner, a deep siren and an edge marker warn of a
boss asteroid; at 4:00 it slides in from that edge, then drifts straight and slowly spins, wrapping like any rock (contact
kills). It is about 3x a large rock (capped by the canvas), an armoured core ringed by 8 segments in rock colours. Shoot
the segments off one by one (each breaks into normal medium rocks and drops ore); the core takes no damage until 5 are
gone, then cracks open and glows red. Breaking it fires a big shockwave / shake / hit-stop and pays a rare-ore bundle,
60 XP and a few large rocks. A drone plays while it's alive, a slim bar under the timer shows segments and core, and it
holds part of the threat budget (fewer normal spawns). If 5:00 comes first the round ends as usual. Lifetime
"MOTHERLODES CRACKED" is in Stats (saved). Tuning: `data/boss.json`; the per-wormhole switch is `"boss": true` in
`difficulty.json` (only `hard`).

## Rounds and the home base hub

Brutal logo splash -> title -> hub -> wormhole -> 3-2-1 countdown -> 5:00 round -> Round Summary -> hub. Every round on the same wormhole
starts identically (escalation is within a round only). The timer counts down; at 0:00 the ship warps out and banks its cargo +10% plus
a small Survivor chest of the richest ore. **Hold Interact (R / gamepad Y / touch button) for 5 s** to warp home
early with 100% of your cargo: a ring fills around the ship with the seconds left; you can keep flying and shooting,
and releasing or dying cancels it. Losing your last life keeps 50% of each ore. The pause menu in a round only
resumes.

The **home base hub** is a single wrapping screen you fly around: the **mothership**, a long pixel-art capital ship sized
to the canvas with flickering engines, blinking running lights and a lit hangar bay (press Interact at the hangar,
"[R] UPGRADES", to open the Workshop; from the title the ship launches out of the hangar) and three wormholes (press Interact nearby to warp to a sector and start a round), each a difficulty profile
(`wormholes` in `difficulty.json`): **LOW RISK** (small blue: rocks 0.8x speed, 0.7x budget, rare types 0.4x weight,
0.6x swarms), **MID RISK** (medium yellow: the base tuning) and **HIGH RISK** (large red: 1.333x speed, 1.3x budget, 1.6x
rare weight, 1.3x swarms). The profile scales the normal 5-minute ramp; the summary shows the sector and Stats counts
rounds per sector. The structures sit at seeded random positions (always on screen, apart, wormholes clear of the hull, the ship's spawn clear of everything),
re-rolled after every round and stable while in the hub. A few slow Iron rocks drift about; they can't hurt you, and the Iron they drop goes straight into your banked
inventory (shown across the top). No lives, XP or level-ups in the hub. Pause there offers Resume, Stats (rounds, survived, best level, lifetime ore by
type), Settings (volumes, music, Controls Classic/Directional, CRT on/off, Show FPS, Parallax, Screen Shake) and Quit to Title. Hub tuning: `hub` and `fleeHoldSeconds` in `difficulty.json`.

The hub and the rounds draw a layered starfield first (`data/starfield.json`: per-layer density, colour, twinkle and
parallax factor; each round's sector gets its own layout). The screen never scrolls, so the layers drift against the
ship's velocity (far slowest), in floats and drawn at whole pixels; Settings > Parallax turns it off. Star colours stay
below the bloom threshold so they never glow.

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

Each level-up eases the game to a stop (a pulse leaves the ship, a fanfare plays; the cards slide in and ignore input until they're in), offers 3 cards, and eases back up after the pick: a new weapon, a weapon level, or a passive ship upgrade
(4 weapon and 4 passive slots; fallback cards when everything is maxed). When anything owned can still level or
evolve, exactly one card per hand (at a random position) is such an upgrade; the others are random by weight.
**Level-4 branches:** a weapon's level-4 card is a choice of two paths, dealt as two adjacent cards ("LV 4 PATH A / B",
bracketed with the weapon name and an "OR"); the pick lasts the run and level 5 improves it (e.g. Spread Cannon Wide Fan /
Choke, Seeker Swarm / Torpedo, Beam Sweep / Lance, Drones Ring / Hunters, Mines Field / Charge, Chain Fork / Overload, Nova
Repulsor / Implosion, Blaster Twin / Charged; the pair counts as the guaranteed upgrade). **Weapon mods** (4 slots, 3
levels each, all weapons): Piercing, Ricochet, Fragmenting, Cryo, Incendiary, Magnetised, Critical, each with its own
icon and visual tell; owned mods show in the HUD icon row and on the round pause screen.
Rerolls follow the same rule; the Starting Cache choice (two new weapons) is exempt. Move the highlight left/right with
the stick, arrows/A-D, D-pad or the touch stick, release fire, then press fire (or tap the right half) to pick.
Several level-ups queue. Weapons: Pulse Blaster (start), Spread Cannon, Orbit Drones, Seeker Missiles,
Beam Laser, Mine Layer, Chain Arc, Nova Pulse, plus the Gatling Pulse evolution (max Blaster on either path + Overcharge).
**Hold fire** to shoot: every weapon fires as soon as it's off cooldown while fire is held; nothing fires
when it's released. Definitions are data: `weapons.json` (weapons, branches, mods), `passives.json`, `levelup.json`.

## Brutal logo splash

On launch the official Brutal logo (BRUTAL License 2.2; the white variant from ahwoo.com/brutal-branding, embedded
unmodified from `src/PocketSpace.Game/Assets/LOGO_BRUTAL_WHT.png`) shows alone, centred on black, for about 2 s (fade in,
hold, fade out); any key, button, click or tap skips it after 1 s. It bypasses the pixel canvas and the CRT / bloom /
shockwave pass: the PNG is decoded once (a small built-in decoder), area-averaged to exactly half the output's shorter
side (aspect kept, never upscaled, re-fitted on resize / rotation) and blitted 1:1 by `VulkanPresenter.PresentSplash`.
The GPU pre-warm runs before it and the sim pre-warm while the logo holds.

## Juice

`data/juice.json` (F5 reloads) tunes the game feel: screen shake per event (large breaks, Volatile blasts, ship death,
swarm arrival, level-up; the presenter offsets the whole image, sub-pixel inside the fixed CRT tube; Settings > Screen
Shake turns it off), hit-stop (a 45-80 ms freeze on large breaks and ship death, capped), the level-up transition
(ease-down, reveal, ease-up; queued level-ups chain without the intro), warp streaks / white-outs into a wormhole, home
at the round end and on each arrival, and the pickup combo's pitch steps. Shake is presentation only; hit-stop and the
level-up time-scale change the sim's timing deterministically. At startup a throwaway game runs every screen once (and
one black frame goes through each GPU pipeline variant) so first-use costs don't hitch the first hub entry or level-up.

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

`PocketSpace.Game` has no package dependencies; the desktop and Android heads share it and `PocketSpace.Platform.Sdl`.

## Requirements

- .NET 10 SDK
- Access to the RocketWerkz GitHub Packages feed. `nuget.config` names the source
  `github-rocketwerkz-nuget`. Put credentials for that key in your user-level NuGet.Config, never in this repo.
- **macOS:** the [Vulkan SDK](https://vulkan.lunarg.com/) (provides `libvulkan` + MoltenVK). The game
  points SDL at the loader bundled in `PocketSpace.app` (see "Packaging"), else `$VULKAN_SDK/lib`, `/usr/local/lib` or `/opt/homebrew/lib`. To use a different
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
The bloom blurs in as few passes as reproduce `bloomPasses`' combined spread (one pass for 2 at radius 0.5), and frames
without shockwaves use shader variants with no warp code; colour maths runs in mediump.
Impacts and explosions add space-warp shockwaves (CRT only): a lens-like ripple sized by the event, with
bent scanlines, a faint black lift and a rim tinted by the source inside the ring; everything outside stays true
black. Tuning is the `shockwave` object in `crt.json`; the sim side is `ShockwaveBuffer` (16 fixed slots).

The GLSL sources are in `src/PocketSpace.Platform.Sdl/Shaders/` and the compiled SPIR-V is checked in under
`Shaders/spv/` and embedded in the exe, so nothing compiles shaders at runtime (Android included).
When `glslc` is found (`VULKAN_SDK`, `/usr/local/bin`, `/opt/homebrew/bin`, `/usr/bin`, or
`-p:GlslcPath=...`), the build recompiles changed shaders into `Shaders/spv/`. Commit those files.

Options:
- `POCKETSPACE_VK_VALIDATION=1`: enables the Khronos validation layer. Messages print to the console.
- `POCKETSPACE_DATA=<dir>`: loads tuning from another folder, e.g. `POCKETSPACE_DATA=$PWD/data` to
  edit the repo copy live. Press **F5** in game to reload the JSON without recompiling.
- `--quit-after <seconds>`: exits automatically (smoke testing), printing the average GPU frame time.
- `--demo`: an autopilot plays (smoke tests / soak): it flies from the hub to a wormhole (cycling Low, Mid, High Risk
  round by round), then plays the round (on level-ups it takes a level-4 branch when offered, alternating paths, else a mod
  on even levels and a weapon level on odd ones); after a round it flies to the hangar and buys the cheapest affordable upgrade if it can.
- `--save-dir <path>`: keeps `save.json` in that folder instead of the app-data folder; `--reset-save` deletes the save
  and its backup at startup (both for testing).
  `--demo-flee` also holds Interact in rounds to exercise the 5 s warp home.
- `--window WxH`: opens the window at that size in pixels (e.g. `--window 720x720` for a 360x360 canvas);
  `--resize-at <s>:WxH` resizes it mid-run.
- `--capture <dir>`: saves PNGs of the canvas (before the CRT pass) on each screen change and every second, plus
  extra `_warp` shots while a big shockwave expands; in CRT mode each shot also saves the presented frame (`*_out.png`).
  The splash saves `splash_out.png` (presented frame) and `splash_logo_expected.png` (the exact-size logo); the logo
  region of the first matches the second pixel for pixel.
- `--touch-ui`: shows the touch buttons (pause, Interact) without a touch screen.
- `--second-screen`: offers SECOND SCREEN in Settings even with one display (it is offered anyway with two); when on it
  opens a second 1240x1080 window (see "Second screen"). Clicks in it tap the menus and cards.
- `--god`: the ship can't be hit (blinks), so smoke runs reach the 1:30 / 3:00 / 4:30 swarms.
- `--boss-test`: every round starts 4 s before the Motherlode warning (3:46); with `--demo` the autopilot always takes
  HIGH RISK and fights it, e.g. `--demo --god --boss-test --time-scale 3 --capture <dir>`.
- `--time-scale <x>`: runs the simulation x times faster (max 20), e.g. `--demo --god --time-scale 10` plays a full
  round to the summary in about 35 s.
- `--round-seconds <s>`: overrides the round length from `difficulty.json`.
- `--dump-audio <dir>`: renders all sound effects and the music to WAV files, then exits.
- `--perf <seconds>`: logs `[Perf]` lines (frame rate, frame ms, CPU work ms, GPU ms, gen0/1/2 GCs and allocated KB per
  frame, and the CRT GPU split upload / bloom / composite) every few seconds, plus a `[Spike]` line for any frame over
  25 ms (sim, draw/present CPU, blocked-on-swapchain ms, GC yes/no, phase).
  The GPU ms normally includes the GPU's wait for the acquired swapchain image (on the RG Rotate ~8 ms of the ~12.5);
  `POCKETSPACE_GPU_TIMING=1` (Android extra `gputime`) waits for the image on the CPU first, so it shows pure GPU work.
- `--lockstep <seed>`: seeds the game and runs one simulation step per frame on a virtual clock, so a run and its
  `--capture` frames repeat exactly (compare shader changes with `--demo --god --lockstep 7 --capture <dir>`).

## Android

`src/PocketSpace.Android` builds the game into an APK (mirroring the PhysicsSandbox template). `MainActivity` derives
from Brutal.Sdl's `SDLActivity` (Java side from the package's aar) and runs the shared `GameHost` loop on SDL's thread:
the same SDL window, Vulkan surface (`VK_KHR_android_surface` via SDL), input, audio and CRT renderer as desktop.

- **Data and shaders**: `data/*.json` is embedded in the Android assembly and loaded with `GameConfig.Load`; the SPIR-V
  is embedded in `PocketSpace.Platform.Sdl`. Nothing is read from the file system.
- **Save**: `save.json` lives in SDL's pref path, the app's private files folder
  (`/data/data/com.pocketspace.game/files/...`).
- **Display**: fullscreen immersive, any orientation (full sensor; the canvas adapts to the aspect), the screen is
  kept on during a countdown / round and allowed to sleep elsewhere. A 720x720 screen gives a 360x360 canvas at x2.
- **Lifecycle**: going to the background pauses the game (pause menu on return), autosaves outside a round, pauses
  the audio device and releases the Vulkan surface; on resume a new surface is created on the new window. SDL delivers
  the lifecycle events to an event watch (not the queue), which `GameHost` handles. Back opens / closes the pause menu
  and quits from the title.
- **Built-in controls** (e.g. Anbernic RG Rotate) appear to SDL as a gamepad (`retrogame_joypad`); the log prints its
  mapping and every button press (`adb logcat -s PocketSpace`). The touch screen drives the touch controls.
- **Second screen** (dual-screen handhelds such as the AYN Thor): see "Second screen" below.
- **Logging**: everything goes to logcat with tag `PocketSpace`, including `[Perf]` every 5 s (fps, frame ms, CPU work,
  GPU ms) and `[Lifecycle]` / `[Input]` lines.
- **Runtime**: Mono (the .NET Android default), fully AOT-compiled in Release (no first-use JIT hitches). `-p:UseMonoRuntime=false` builds with CoreCLR like PhysicsSandbox, but
  that is experimental in .NET 10 and warns (XA1040).

It is not in `PocketSpace.slnx`, so `dotnet build` / `dotnet test` don't need the Android workload. Building needs
the .NET Android workload (`dotnet workload install android`), the Android SDK (platform 36, build-tools) and a JDK 21:

```sh
dotnet build src/PocketSpace.Android -c Release \
  -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk>
# e.g. <sdk> = /opt/homebrew/share/android-commandlinetools,
#      <jdk> = /Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home
adb install -r src/PocketSpace.Android/bin/Release/net10.0-android/android-arm64/com.pocketspace.game-Signed.apk
adb shell am start -n com.pocketspace.game/.MainActivity
adb logcat -s PocketSpace
```

`-p:RuntimeIdentifier=android-x64` builds for an x86_64 emulator instead.

Test-only intent extras (`adb shell am start -n com.pocketspace.game/.MainActivity --ez <name> true`):
`scratch` keeps the save in `files/scratch` instead of the real save, `reset` (with `scratch`) deletes it first,
`demo` runs the autopilot, `second` (with `scratch`) turns SECOND SCREEN on, `god` makes the ship invulnerable, `gputime` measures pure GPU work (see `--perf`), `plain` starts without the CRT, `events` logs SDL window / app events, and `validation`
enables the Khronos validation layer if the APK carries it. To pack the layer, download `android-binaries-<ver>.zip`
from the KhronosGroup/Vulkan-ValidationLayers releases and build with
`-p:VulkanValidationLayer=<unzipped>/arm64-v8a/libVkLayer_khronos_validation.so` (messages go to logcat as
`[Vulkan warning]` / `[Vulkan error]`).

## Second screen

Settings -> SECOND SCREEN (saved, off by default, listed only when a second display exists) splits the game across two
screens: the main screen keeps only the playfield (world, ship, effects, stars, in-world prompts and edge warnings), and
the second shows the HUD (level, clock, XP, lives, sector, cargo, weapons / passives / mods, boss bar), the level-up
cards, the controls hint, the pause menu and its panels, the hub's bank and Workshop, the title prompt and the round
summary (`SecondScreenRenderer`, laid out by `SecondScreenLayout`). Its canvas comes from its own size via `Resolution`
(1240x1080 -> 310x270 at x4) and the UI (menus, panels, hint, Workshop) is laid out on it (`UiWidth` / `UiHeight`).
It gets the same CRT / bloom pass, through a second `VulkanPresenter` that shares the main one's device; the UI canvas
is drawn every frame but presented only when its pixels change (about 1-10 presents a second), with a non-blocking
acquire so it never stalls the main screen. `[Perf]` lines add `2nd screen: presented/drawn frames, gpu ms`.

- **Android**: `AndroidSecondScreen` shows a `Presentation` (window not focusable, so the gamepad stays on SDL's window)
  with a `SurfaceView` on the first `DISPLAY_CATEGORY_PRESENTATION` display; its ANativeWindow becomes a
  VK_KHR_android_surface surface. When the surface is destroyed (display removed, background, setting off) the UI
  thread waits until the game thread has dropped the swapchain; going to the background drops it at once, and it is
  rebuilt when the surface comes back. The presentation keeps its screen on during rounds like the main one. Touches
  on it tap menus and cards (tap a card to select it, again to pick); touches on the main screen only steer, fire and
  hit the pause button.
- **Desktop**: a second resizable SDL window (1240x1080 pixels), on the second display if there is one. Closing it
  turns the setting off.
- If the display or surface goes away, or the second presenter fails to start, the game falls back to one screen.

## Packaging

`tools/package.sh [out-dir] [--skip-android]` (macOS) builds every shippable build into one folder, by default
`~/Desktop/PocketSpace/` (version from `ApplicationDisplayVersion` in the Android csproj), with a `README.txt` for players
(source: `tools/package-readme.txt`):

- `Windows/PocketSpace/`: self-contained win-x64 publish (`PocketSpace.exe`, a GUI-subsystem exe, + `SDL3.dll` + `data/`).
  Vulkan comes from the GPU driver's `vulkan-1.dll`.
- `macOS/PocketSpace.app`: self-contained osx-arm64, ad-hoc signed. It bundles the Vulkan loader and MoltenVK from the
  installed Vulkan SDK (`$VULKAN_SDK`, newest `~/VulkanSDK/*/macOS/lib`, `/usr/local/lib`) in `Contents/Frameworks`, with
  `Contents/Resources/vulkan/icd.d/MoltenVK_icd.json`; `VulkanLoaderLocator` prefers those over an installed SDK and sets
  `VK_DRIVER_FILES` to the bundled ICD (unless `VK_DRIVER_FILES` / `VK_ICD_FILENAMES` / `SDL_VULKAN_LIBRARY` are set). The
  icon is drawn from the ship sprite by `tools/make_icon.py` (Pillow). Licences (Apache 2.0 texts of the loader and
  MoltenVK in `tools/licenses/`, Brutal and SDL notices) go in `Contents/Resources/licenses`.
- `Linux/PocketSpace/` + `PocketSpace-<ver>-linux-x64.tar.gz`: self-contained linux-x64 with `pocketspace.sh`; needs the
  system `libvulkan.so.1` and a Vulkan driver.
- `Android/`: Release APK (arm64) and `.aab`, signed with the release key. The keystore lives outside the repo:
  `~/.pocketspace/release.keystore` (alias `pocketspace`) with its password in `~/.pocketspace/keystore.txt` (override the
  folder with `POCKETSPACE_KEYSTORE_DIR`). Back both up: updates to installed copies must be signed with the same key.
  `ANDROID_SDK` / `JAVA_SDK` override the SDK and JDK paths.

The desktop executable is `PocketSpace` (`AssemblyName`). The BRUTAL licence asks shipped products to include `NOTICE.txt`
(the script copies it next to each build and into each desktop build's `licenses/` folder), show the copyright in a
credits screen or equivalent (2.1; there is no in-game credits screen) and show the Brutal logo before gameplay (2.2: the
splash, see "Brutal logo splash").

## Releases (GitHub + Obtainium)

Releases are published to GitHub (`origin`, https://github.com/DrakosGate/PocketSpace) from this Mac with
`tools/release.sh <version> [--notes "text"] [--prerelease] [--dry-run]`. It sets `ApplicationDisplayVersion` (the
versionName) to `<version>` and `ApplicationVersion` (the versionCode) to `major*10000 + minor*100 + patch`, commits
`Release v<version>`, tags `v<version>`, runs `tools/package.sh`, pushes `master` and the tag, and creates the GitHub
release with the signed APK, a Windows zip, a macOS zip and the Linux tarball attached. `--dry-run` only builds and lists
the assets. It needs a clean tree on `master`, `gh` logged in with write access, and the release keystore.

Android devices update through [Obtainium](https://github.com/ImranR98/Obtainium): Add App, then paste the repo URL. It
installs the `.apk` from the latest release and compares the tag with the installed versionName, so the tag must equal
`ApplicationDisplayVersion` (the script keeps them in sync). Every release must be signed with the same key and have a
higher versionCode, or Android refuses the update. Prereleases install only with Obtainium's "include prereleases".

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

Gamepads are hot-pluggable; the first connected pad is used. Back / Select also pauses (handheld built-in controls send
Android's Back key as this button) and quits from the title.

**Controls setting** (hub pause -> Settings, saved): **Classic** (default) is the table above: rotate left/right, thrust
up. **Directional** turns the stick / D-pad / WASD-arrows (8 directions) / touch stick into a target heading: the ship
turns toward it at the classic turn rate and thrusts as it lines up (thrust x tilt x max(0, cos(angle off))), never
backwards; releasing coasts. Fire and Interact are the same in both.

**Controller buttons** (Settings -> CONTROLLER BUTTONS, saved as `settings.padBindings`): Thrust (extra button besides
stick up; none by default), Shoot (A) and Leave early / Interact (Y) can be rebound to a face button, LB/RB or LT/RT
(triggers count past 35%). Gamepad A on a row waits 5 s for the new button (Start cancels); left/right cycles the free
buttons. A button already in use swaps with the other action (refused if that would leave Shoot or Leave unbound);
RESET TO DEFAULTS restores them. Menus always use the stick / D-pad, A confirm, B back and Start, so a binding can't
lock you out. Keyboard and touch are unchanged. The right trigger stays an alternate fire while nothing is bound to it.

**Text size** (Settings, saved as `settings.textSize`): Small / Normal / Large / Extra Large. The 3x5 pixel font scales
in whole steps (Small: headings one step smaller; Large / Extra Large: every size one / two steps bigger, body text
2x / 3x). Text that would leave the screen or its box shrinks to fit; Settings scrolls; level-up cards, Stats and the
Workshop details step down a size when they can't hold the text. The Workshop grid's node names stay 1x.

**Controls hint:** entering a zone from the hub shows the controls (current bindings) and holds the countdown. Confirm
(A / Enter / Space / tap OK) dismisses it for this zone; Interact (the Leave button / R / tap NEVER SHOW AGAIN) hides it
for good (`settings.hideControlsHint`). The dismissing press never fires or starts the leave-early charge.

**Input mode:** the last input type wins. Any key or gamepad input switches to controller mode (touch buttons and the
stick circle hidden, keyboard / gamepad prompts); any touch switches to touch mode (stick circle, pause and Interact
buttons, touch prompts). The touch that switches modes can steer but never fires, taps or presses Interact; a mouse or
trackpad never counts as touch. **Show FPS** (Settings, saved, default off) shows e.g. `60 (2ms)` bottom-right: frames
per second and the frame's work time (CPU work without vsync / fence waits, or the GPU timestamp time if larger),
averaged over 0.5 s.

HUD and touch buttons stay inside SDL's safe area (cutouts, rounded corners, system gesture edges).
