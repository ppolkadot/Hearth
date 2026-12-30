# Windows rendering checks

The release build has two checks that run without controlling the desktop.

```powershell
dotnet .\release\Hearth.dll --verify-render-gate
dotnet .\release\Hearth.dll --benchmark --duration-seconds 5 --output .\benchmark.json
```

The first checks visibility decisions and rectangle coverage. The second runs the CPU scene loop with synthetic visibility states. GPU fields stay null in this report. A visible Codex window on a second monitor should continue to animate even when another app takes focus. Complete coverage and minimization should stop rendering when the controller preview is closed.

## Local measurement on December 29, 2026

A separate temporary Windows x64 test harness passed Yukimi frames to the native DirectComposition library through a hidden 1280 × 720 window. It used the same renderer and visibility logic with simulated visibility states. Windows GPU Engine counters were filtered to the test process and the 3D engine. The host reported an NVIDIA GeForce RTX 3060 Ti and a spacedesk adapter.

| Requested FPS | Frames submitted | Sample duration | Mean 3D engine usage | Counter samples |
| ---: | ---: | ---: | ---: | ---: |
| 30 | 450 | 15 s | 0.53% | 9 |
| 60 | 240 | 4 s | 1.06% | 2 |
| 120 | 480 | 4 s | 2.24% | 3 |

At all three target rates, the covered and minimized cases submitted zero frames over four seconds each. Their sampled process 3D utilization was zero. The 30 FPS active case used a longer repeat because the original counter collection started too late.

These short samples measure submission and GPU engine activity on one machine. They exclude the cost of displaying and compositing an actual visible overlay.

## CPU comparison on December 30, 2026

A test harness ran the window code of 0.2.0 and of this version against the same fake 1920 × 1080 window, placed outside every display. Each version ran three times, two seconds per state. Values are CPU cycles of the process as a share of one core, shown as the median of three runs. The harness itself uses about 0.7%.

**These values include start-up work.** Each state was sampled only seconds after the process started, while .NET was still compiling the drawing code. The active values are therefore too high for normal use, and they compare how the versions start, not how they run for longer. The last column shows this version after it had settled, measured separately with the packaged app.

| State | 0.2.0 | This version | Frames per second, both | This version, settled |
| --- | ---: | ---: | ---: | ---: |
| Yukimi, 120 FPS target | 35.7% | 25.8% | 120 | 19 to 20% |
| Yukimi, 60 FPS target | 17.9% | 12.1% | 60 | 10 to 11% |
| Hearth, 30 FPS target | 15.7% | 15.9% | 27 | 3.3 to 3.7% |
| Overlay off, controller hidden | 3.0% | 1.3% | 0 | 0.0% |
| Yukimi, 0 FPS | 1.8% | 1.1% | 0 | 0.7 to 1.2% |
| Covered | 0.9% | 0.6% | 0 | not measured |
| Minimized | 3.8% | 0.8% | 0 | 0.2% |
| No Codex window | 2.4% | 0.2% | 0 | not measured |

Repeated runs of an active state differ by up to a quarter, so treat small differences as noise. The Hearth scene shows no clear change between the versions.

Yukimi uses less CPU because each frame is written directly into driver memory, which saves one copy of the whole frame. The pixels are the same. The idle states use less because a hidden, minimized or missing window is checked less often. These numbers do not include GPU work or the Windows compositor.

## Yamada on the GPU

`Yamada.Frame` in C# is the reference picture. When the native library and the graphics device allow it, `Yamada.hlsl` draws the same scene on the GPU. The portrait, the background, the edge mask and the movement data are uploaded once. After that a frame needs only 1.6 KB of numbers. The scene falls back to C# in these cases:

- The controller is visible. Its preview needs the finished pixels.
- The device or the library cannot load the GPU version, or the device is only a software one, as in some virtual machines. The native surface then shows frames from C#.
- The device fails while running. The scene continues in WPF, and the native surface is tried again after 30 seconds. After three failures of the GPU version within ten minutes of each other, C# draws until the overlay is turned on again.

`Hearth.Tests.exe pixels <folder>` compares both versions. It draws a synthetic portrait at 20 moments, in three window shapes, with a small and a large figure, and needs a graphics device. On a PC without one, run `build-native.cmd warp` and then `Hearth.Tests.exe pixels <folder> obj\warp\HearthSurface.dll`. At least 99.9% of all color channels must be within 2 of 255, none may differ by more than 16, and the mean difference must stay below 0.05.

Measured on December 30, 2026, on the PC described above (16 logical cores, high performance power plan): the published app before and after this change, a synthetic portrait, 60 FPS, controller hidden, and a fake 1280 × 720 window outside every display. Each run used a new process, 10 seconds of warm-up and a 10 second sample, in alternating order. The table shows the median and the range of six runs with the small figure and three runs with the large one.

| Yamada at 60 FPS | C# before | GPU |
| --- | ---: | ---: |
| CPU, share of one core, small figure | 50.5% (50.2 to 61.3) | 4.7% (4.4 to 5.2) |
| CPU, share of one core, large figure | 68.2% (67.8 to 71.7) | 4.6% (4.6 to 4.7) |
| Window thread, CPU time per frame, large figure | 11.0 ms | 0.36 ms |
| 3D engine of the process | 1.06 to 1.12% | 0.28 to 0.37% |
| Dedicated GPU memory of the process | 30.2 MB | 37.6 MB |
| Private memory after five minutes | 101 to 103 MB | 98 to 99 MB |
| Frames per second | 60 | 60, with one exception |

The exception: in one GPU run, the rate was 45 in two intervals of three seconds, because drawing paused for about 1.5 seconds. All other 3D work on the PC dropped at the same moment. Three repeated runs and a run of 60 seconds stayed at 60, but the cause is not proven. These numbers do not include the Windows compositor or a visible desktop, and they come from one graphics card.

## Manual checks before a release

The automated tests use an off-screen window. Check these on a real desktop:

- The overlay follows Codex on each monitor, including one left of the primary and one with a different scale.
- Clicks and keys reach Codex. Other apps cover the scene normally.
- Partial overlap, full coverage, minimize and restore. The preview animates independently.
- Lock and unlock, display off and on, battery saver, and Windows animation effects off.
- `Hearth.exe --verify` with a Codex window open. It moves its own test windows on the desktop, writes `check.txt` and returns 1 if a check fails.
