# Frame pacing on iPhone and Android

The simulation advances in fixed 1/60 s steps. Rendering, input polling and gameplay share the SDL main thread. `FrameSchedule` sleeps until the next input tick or presentation deadline, whichever is sooner. The deadlines share a time origin to avoid an extra wakeup on each 30 FPS frame. Input events stay latched until a simulation step consumes them. A slow present can still delay this thread.

- At 30 FPS, one present spans two independent input and simulation ticks. At 60 FPS, each tick gets a present. Both draw the latest state immediately.
- At 80 and 120 FPS, the renderer samples the previous and current poses using the fraction left in the accumulator. That adds up to one tick of visual delay. Motion uses the shortest route across angle and playfield boundaries. New objects start at their own position. Pausing, docking, resizing and changing phases can invalidate history.
- At 120 FPS a ship moving four pixels per tick can show a two-pixel halfway step. Slow movement can still round to the same canvas pixel. The HUD and discrete game events keep their current tick values.
- The iPhone menu follows [Apple’s ProMotion timing table](https://developer.apple.com/documentation/quartzcore/optimizing-iphone-and-ipad-apps-to-support-promotion-displays). MAX leaves pacing to the display. Low Power Mode or serious thermal pressure caps rendering at 30 FPS, preserving lower settings and the saved preference. The default is 60 FPS.

## Physical iPhone Duo results

Pocket Space 0.71 build `2612192210`, 19 December 2026. The internal canvas was 286 × 407. The CRT surface was 1146 × 1629. The test ran the demo pilot on the same initial Belt seed (4242) for each cap, at normal speed with invulnerability. Each window used two seconds of warmup and about ten seconds of samples.

| Target FPS | Seconds | Presents | FPS | Frame ms p50 / p95 / p99 | Ticks/s | Input polls/s | Poll gap p95 ms | CPU work ms/s |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 30 | 10.033 | 301 | 30.00 | 33.32 / 33.97 / 34.25 | 60.00 | 60.00 | 17.13 | 22.7 |
| 60 | 10.016 | 601 | 60.00 | 16.67 / 17.18 / 17.60 | 60.00 | 60.00 | 17.11 | 28.2 |
| 80 | 10.013 | 801 | 80.00 | 12.49 / 13.29 / 13.49 | 59.92 | 119.95 | 13.22 | 42.7 |
| 120 | 10.009 | 1201 | 119.99 | 8.33 / 8.47 / 8.56 | 60.04 | 119.99 | 8.56 | 58.4 |

The p95 column gives the time at or below which 95% of intervals fell. The app timed completed calls to the Vulkan presenter and samples of the input loop. Tick counts can vary by a tick at measurement boundaries. CPU work estimates exclude reported GPU waits. The 30 FPS run used about 61% less host work time per second than the 120 FPS run. The earlier build `2612192205` woke the host 90 times per second at 30 FPS. Aligning deadlines reduced that to 60.

These short runs cover the opening of a round. Battery drain, panel scanout, physical touch-to-photon latency and sustained thermal performance require separate measurements. iOS controls the final refresh rate.

## Physical Retroid Pocket Duo results

On 19 December 2026 we tested the game at `e4fa037` with the Android trial enabled in a separate ARM64 Release package. The handheld ran Android 16 on an Adreno 722. The main display ran at 120 Hz with CRT enabled, rendering a 480 × 270 canvas at 1920 × 1080. In dual-screen mode the 1280 × 960 display showed the 426 × 320 HUD and menus. The game presents that surface only when its content changes.

We ran the same four stages twice with one screen and twice with both screens. Each stage restarted the demo pilot on seed 4242, warmed up for two seconds and measured about ten seconds of flight. Android offers 30, 60 and MAX in Settings. The trial also tests a fixed 120 FPS cap to compare it with MAX on the same panel.

| Target FPS | Main display FPS | Intervals on cadence | Simulation ticks/s | Input polls/s | Host work ms/s |
|---:|---:|---:|---:|---:|---:|
| 30 | 29.99–30.02 | 800 / 837 (95.6%) | 59.97–60.00 | 59.97–60.00 | 72–88 |
| 60 | 59.97–59.98 | 1,632 / 1,676 (97.4%) | 59.96–60.01 | 59.96–60.01 | 127–155 |
| 120 | 120.06–120.09 | 3,360 / 3,360 | 59.95–60.05 | 120.00–120.01 | 253–285 |
| MAX | 120.07–120.08 | 3,360 / 3,360 | 59.94–60.04 | 120.05–120.08 | 276–309 |

The [per-run measurements](retroid-frame-pacing.csv) separate host timing from Android presentation. We sampled `dumpsys SurfaceFlinger --latency` for the game's main SurfaceView at intervals under one second, checked that consecutive samples overlapped and deduplicated actual presentation timestamps. For each stage we used the last seven seconds available before the next stage. On cadence means exactly four, two or one refreshes between frames respectively, rounding each gap to the nearest refresh.

- The 30 FPS misses were 17 three-refresh gaps and 20 five-refresh gaps. At 60 FPS, 20 gaps took one refresh and 24 took three. Averages hide this uneven movement. The longest gaps were 41.64 ms and 24.99 ms respectively.
- Both high-rate modes presented a frame every refresh in the sampled windows. With a fixed 120 cap, the median time from a frame being ready to presentation was 17.1–19.4 ms across runs. MAX took 30.3–30.4 ms. These are the [Android FrameTracker](https://android.googlesource.com/platform/frameworks/native/+/master/services/surfaceflinger/FrameTracker.cpp) actual-present and frame-ready timestamps. Measuring physical input latency would require a separate test.
- Opening the lower display took 107 ms and 101 ms, causing 114.0 ms and 108.6 ms frames during warmup. This one-time hitch falls outside the table. Host work excludes reported graphics waits and cannot establish battery life.

We also ran a separate two-minute dual-screen flight at the default MAX setting. The pilot reached level four in the low-risk Belt. All 14,408 main display intervals spanned one refresh, averaging 120.07 FPS with a worst interval of 8.335 ms. Android reported thermal status 0 at both ends. This test covers the first two minutes of play. Longer sessions and late-game load remain untested.

On the lower touchscreen, holding the docking prompt opened The Hold. The first tap on Ships highlighted it and the second opened the full page. Map returned to the overview. With an empty bank, repeated taps on Modules and Exchange kept the map open and showed both ore costs inside Repair. A tap on Undock left the map open and holding it returned to flight.

## Repeat the checks

Run the game tests from the repository root. The 25 frame pacing cases exercise all iPhone caps, deadline alignment, stalls, cap changes, touch latching, pixel positions, wraparound, rotation, pause, entity removal and spawn. Each 30, 60, 80 and 120 FPS run also compares a serialized flight against the same input sequence with no rendering, then checks the Trader clock.

```sh
dotnet test tests/PocketSpace.Game.Tests --filter 'FullyQualifiedName~FramePacingTests|FullyQualifiedName~DuoTouchStepsThroughAndSavesIPhoneRefreshRates'
dotnet test tests/PocketSpace.Game.Tests
```

For device measurements, launch a signed development build on an unlocked iPhone with the game closed. Set `DEVICE` to its device identifier. The opt-in trial uses a separate temporary save directory and exits after four windows. Review the four `[Pacing]` lines and check the effective cap when comparing results.

```sh
xcrun devicectl device process launch --device "$DEVICE" --timeout 95 --console \
  --environment-variables '{"POCKETSPACE_PACING_TEST":"1"}' nz.drake.pocketspace
```

For Android, set `DEVICE` to the serial reported by `adb devices`. Build the separate test package with the .NET 10 Android workload. Start with the app closed, omit `--ez second true` for one screen and wait for the activity to exit after four stages before pulling the log. The trial requires both `scratch` and `pacing`. Reset clears only the trial save in this invocation.

```sh
QA=com.pocketspace.game.retroidqa
OUT=$(mktemp -d)
dotnet publish src/PocketSpace.Android -c Release -r android-arm64 \
  -p:ApplicationId="$QA" -p:AndroidPackageFormats=apk -o "$OUT"
adb -s "$DEVICE" install -r "$OUT/$QA-Signed.apk"
adb -s "$DEVICE" shell am start -W -n "$QA/com.pocketspace.game.MainActivity" \
  --ez scratch true --ez reset true --ez pacing true --ez gputime true --ez second true
# After the activity exits
adb -s "$DEVICE" pull "/sdcard/Android/data/$QA/files/pacing.log" "$OUT/pacing.log"
```

The four `[Pacing]` lines report the host metrics. Target zero means MAX. To collect presentation times as well, find the main `SurfaceView` layer for the test package with `adb -s "$DEVICE" shell dumpsys SurfaceFlinger --list` during the run. Sample that exact layer with `adb -s "$DEVICE" shell "dumpsys SurfaceFlinger --latency '$LAYER'"`. Skip pending and zero timestamps. The first line gives the refresh period in nanoseconds. Subsequent rows contain desired presentation, actual presentation and frame-ready times in nanoseconds.

To repeat the longer flight, replace `--ez pacing true` with `--ez demo true --ez god true` and collect the main layer timestamps for two minutes starting at the countdown. This mode continues to play until stopped. It uses the scratch save and leaves the trial log untouched.
