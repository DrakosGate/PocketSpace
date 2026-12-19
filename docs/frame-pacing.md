# Frame pacing on iPhone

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
