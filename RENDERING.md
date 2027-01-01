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

This comparison is older than the GPU scenes below. Its "later version" still drew Yukimi in C#, so the Yukimi values are higher than today's.

A test harness ran the window code of 0.2.0 and of the first version after it against the same fake 1920 × 1080 window, placed outside every display. Each version ran three times, two seconds per state. Values are CPU cycles of the process as a share of one core, shown as the median of three runs. The harness itself uses about 0.7%.

**These values include start-up work.** Each state was sampled only seconds after the process started, while .NET was still compiling the drawing code. The active values are therefore too high for normal use, and they compare how the versions start, not how they run for longer. The last column shows the later version after it had settled, measured separately with the packaged app.

| State | 0.2.0 | Later version | Frames per second, both | Later version, settled |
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

## Scenes on the GPU

The C# scenes are the reference pictures. When the native library and the graphics device allow it, the GPU draws the same scenes:

- **Yamada** (`Yamada.hlsl`): the portrait, the background, the edge mask and the movement data are uploaded once. After that a frame needs only 1.6 KB of numbers.
- **Yukimi** (`Yukimi.hlsl`): the still picture and the characters are uploaded once. After that a frame needs a list of about 300 characters with their place, color and brightness.
- **Noël** (`Noel.hlsl`): the still room, the edge mask and four sizes of soft light are uploaded once. After that a frame needs 3.5 KB of numbers: place, size and color of up to 200 lights, the rays of the star and the brightness of the television. The graphics card adds the light up in whole numbers, as C# does.
- **Autumn** (`Autumn.hlsl`): the still courtyard and four leaves are uploaded once. After that a frame needs 5.7 KB of numbers for the sun, the birds and 64 leaves. Both renderers find the color of a leaf with the same whole numbers, because one pixel further in the leaf can be another color.

For Noël and Autumn, C# and the GPU draw from one list, which `Arrange` fills. While the GPU draws both the overlay and the preview, C# keeps neither the still picture nor a finished frame. If C# has to draw again, for example after a lost device, it reads the picture from its file. If that file is gone by then, the lights go on over black until Hearth starts again.

C# draws instead in these cases:

- The library cannot load the GPU version, or the device is only a software one, as in some virtual machines. The native surface then shows finished pictures from C#.
- The library is older than the GPU version of a scene. It also shows finished pictures then.
- The picture of Noël or Autumn is clear in some places. Light changes the alpha there, which the GPU version does not do.
- The library is older than Noël and Autumn themselves. It would show these two with wrong edges and opacity, so WPF shows them.
- The device fails while running. The scene continues in WPF, and the native surface is tried again after 30 seconds. After three failures in a row without a good frame in between, Hearth waits until the overlay is turned on again. After three failures while the GPU draws a scene, each less than ten minutes after the one before, C# draws that scene until the overlay is turned on again. Each scene is counted separately, and a device lost between two frames counts as well.

While nothing moves, Hearth asks twice a second whether the device still works, so a still picture also comes back after a driver restart.

While the native surface draws, the preview in the controller window gets at most 30 pictures per second on average. The overlay keeps its own rate and stays on the GPU. The preview of Yamada, Noël and Autumn is a copy of the overlay picture. Above 10 frames per second it is read back without waiting for the GPU. The copy costs the same for each of them and much less than a second drawing in C#, as the tables below show for Yamada with the controller open and for Noël and Autumn drawn by C#. The preview of Yukimi, which is cheap, is drawn by C#. While WPF draws, the overlay and the preview share one picture, so the preview has the rate of the overlay. Without a visible overlay, the scene is only drawn for the preview, at most 30 times per second.

The start value of 120 FPS becomes 60 while C# draws Yamada, Noël or Autumn, because these take most of a processor core at 120. That also applies when the native surface is open and shows finished pictures from C#. Hearth, Alpine Dusk and Yukimi are cheap enough to keep 120. A frame rate that someone chose always counts. One clock works with the rate that is in force: a new rate, an overlay that appears or disappears and a change between GPU and C# take effect with the next frame and start a new measurement.

WPF shows Hearth and Alpine Dusk. With a graphics card, it also fades and stretches them there. Without one, or with `--software`, the processor does that for every pixel of the Codex window, and this takes more time than the scene itself. The overlay picture of these two scenes therefore brings its opacity and its clear middle along in its own alpha. With an opacity and a mask of WPF, one picture of 1280 × 720 took 17 to 25 ms on the PC described above, so 120 FPS was out of reach. Now it takes 4 to 7 ms, and no color channel differs by more than 3 of 255 from before. Making the alpha takes 0.2 ms of processor time per frame, also with a graphics card. A larger window takes longer. Yukimi and the more expensive scenes still use the opacity and the mask of WPF when WPF shows them, so without a graphics card they can draw fewer frames than the chosen rate.

`Hearth.Tests.exe pixels <folder>` compares both versions and needs a graphics device. On a PC without one, run `build-native.cmd warp` and then `Hearth.Tests.exe pixels <folder> obj\warp\HearthSurface.dll`. `Hearth.Tests.exe library <library> --stop <file>` shows an overlay outside of every display with a real library, for example one of an earlier version.

- Yamada: a synthetic portrait at 20 moments, in three window shapes, with a small and a large figure. At least 99.9% of all color channels must be within 2 of 255, none may differ by more than 16, and the mean difference must stay below 0.05.
- Yukimi: 60 moments. Every pixel must be the same.
- Noël: 72 moments over the whole loop of 8 seconds, with two made-up pictures. Every pixel must be the same.
- Autumn: 72 moments over the whole loop of 12 seconds, with two made-up pictures. The limits are those of Yamada, because a graphics card can round in its own way when it blends.
- Every scene must look the same after each of the others was drawn on the same device.
- Finished pictures from C#: opacity, edges and position in the window must match the formulas of the WPF fallback, for every scene from Yukimi on.
- The edges of the WPF fallback must stay within 3 of 255 of the native ones, at every pixel. The largest difference is 2.

### Before and after

Measured on December 30, 2026, on the PC described above: 16 logical cores, high performance power plan, other programs running. Each run used a new process, a synthetic portrait or background, a fake 1280 × 720 window outside every display, 5 seconds of warm-up and a 6 second sample. "Before" is the version that drew only Yamada on the GPU, and only while the controller was hidden. "Submitted" counts the frames that Hearth handed to Windows. It does not show how many of them the display showed. Three pairs in alternating order, median and range. CPU is the share of one logical core.

| Case | CPU before | CPU now | Submitted per second before | Now | Longest gap now |
| --- | ---: | ---: | ---: | ---: | ---: |
| Yamada, 60 FPS | 5.9% (5.5 to 6.6) | 6.0% (5.8 to 6.3) | 60 | 60 | 17.7 ms |
| Yamada, 120 FPS | 9.0% (8.8 to 9.5) | 9.3% (9.1 to 12.5) | 120 | 120 | 10.1 ms |
| Yukimi, 60 FPS | 10.7% (9.9 to 11.1) | 6.4% (5.9 to 6.5) | 60 | 60 | 17.6 ms |
| Yukimi, 120 FPS | 18.0% (17.8 to 22.3) | 9.7% (9.6 to 10.4) | 120 | 120 | 9.9 ms |

These four cases ran with the controller hidden. They were measured shortly before the last fixes of the frame log and the preview, which do not change how the two scenes are drawn. The next table, Yamada only, was measured with those fixes, except for a last small one that changes which frames the preview gets, not how many:

| Controller | CPU before | CPU now | Submitted per second before | Now | Longest gap now |
| --- | ---: | ---: | ---: | ---: | ---: |
| Open, 60 FPS | 62.3% (61.0 to 63.6) | 8.4% (8.4 to 9.3) | 60 | 60 | 18.1 ms |
| Open, 120 FPS | 100.2% (100.0 to 100.3) | 12.7% (12.6 to 12.8) | 93 to 95 | 120 | 9.9 ms |
| Behind another window, 60 FPS | 63.0% (60.0 to 63.2) | 8.9% (8.1 to 9.5) | 60 | 60 | 17.8 ms |
| Behind another window, 120 FPS | 100.0% (100.0 to 100.6) | 13.8% (11.9 to 13.8) | 95 to 96 | 120 | 9.5 ms |
| Minimized, 60 FPS | 5.6% (5.5 to 7.2) | 5.7% (5.6 to 5.8) | 60 | 60 | 21.2 ms |
| Minimized, 120 FPS | 10.0% (9.6 to 10.4) | 10.4% (9.0 to 10.7) | 120 | 120 | 9.3 ms |

A controller behind another window still draws its preview. A minimized one does not.

The 3D engine share of the process stayed the same for Yamada with the controller hidden (0.2% at 60 FPS, 0.4% at 120). It fell for Yukimi (2.2% to 0.2% at 120) and with the controller open (1.8% to 0.9% at 120). With the controller hidden, dedicated GPU memory is 38 MB for Yamada, as before, and 31 MB for Yukimi, 1 MB more. With the controller open, it is 42 MB for Yamada (46 MB before).

Drawn by C#, Yamada took 50.5% (50.2 to 61.3) at 60 FPS in an earlier comparison of six pairs on the same day, and 4.7% (4.4 to 5.2) on the GPU.

### All scenes

One run of 6 seconds for each of the 18 cases, same conditions, controller hidden. This table is from before Noël and Autumn were drawn by the GPU. Every scene submitted 30, 60 and 120 frames per second. The longest gap between two frames was 35.3 ms at 30 FPS, 18.0 ms at 60 and 10.2 ms at 120. The frames of Hearth and Alpine Dusk go to WPF, which shows them on its own schedule. These two were measured before their overlay picture had its own alpha.

| CPU, share of one core | 30 FPS | 60 FPS | 120 FPS | Drawn by |
| --- | ---: | ---: | ---: | --- |
| Hearth | 4.0% | 6.3% | 10.3% | WPF |
| Alpine Dusk | 3.1% | 3.9% | 5.5% | WPF |
| Yukimi | 3.9% | 5.8% | 9.3% | GPU |
| Yamada | 4.0% | 6.5% | 9.9% | GPU |
| Noël | 17.8% | 32.0% | 64.6% | C# |
| Autumn | 12.9% | 26.3% | 52.7% | C# |

### Five minutes at 120 FPS

This was also measured while C# still drew Noël and Autumn. Eight apps ran side by side for five minutes, so CPU values are not comparable with the tables above. Private working set, median of the last 30 seconds:

| Scene | Before | Now | Longest gap now |
| --- | ---: | ---: | ---: |
| Yamada | 99.5 MB | 71.1 MB | 11.5 ms |
| Yukimi | 84.5 MB | 70.0 MB | 11.8 ms |
| Noël | not available | 74.0 MB | 14.3 ms |
| Autumn | not available | 74.0 MB | 15.4 ms |
| Hearth | not measured | 53.1 MB | 13.9 ms |
| Alpine Dusk | not measured | 54.5 MB | 18.5 ms |

Every scene handed 120 frames per second to Windows over the whole time, and at least 119.6 in every interval of three seconds. The working set grows for some minutes after the start. Yukimi, Noël and Autumn gained 2 to 3 MB in the fourth minute, and no scene gained more after that. Five minutes do not prove that it stays level for hours.

Ten status requests per second changed neither the frame rate nor the longest gap. They cost about 8% of one core more for the first seconds and less than 1% after that.

### On a real desktop

A test window with the overlay was moved over three displays, one of them left of the primary and one with a different scale. All six scenes ran, Hearth and Alpine Dusk at 30 FPS, the others at 120. The overlay kept its place and its order above the window, and every free point below it belonged to the window. No test window took the focus. On two displays, all 144 test points were free. On the primary display, the active window of another program hid 121 of them.

For Yukimi, Yamada, Noël and Autumn, Windows reported 118 to 122 presented frames per second at a target of 120. This number comes from a frame counter of Windows. It can include frames that a newer one replaced before anybody saw them: the counter also reached 120 on the display with 100 Hz, which cannot show that many. So it does not prove what a person sees. On the primary display with 180 Hz, a frame stays for one or two refreshes in turn, sometimes for three. Windows does not report any of this for the WPF scenes.

Windows itself also works for the overlay. With the test window fully visible, `dwm.exe` used about 7 to 10 points of one core more with Yamada at 60 FPS and about 11 to 13 points more with Yukimi at 120 FPS. That is as much as Hearth itself or more, and the tables above do not contain it.

Whether this version costs more there than the one before is **not settled**. The limit was one point of one core. In ten pairs, new minus old was 0.1 points on average for Yamada (95% interval -2.0 to 2.1) and -0.4 points for Yukimi (-2.2 to 1.5). Both averages are below the limit, but both intervals reach above it.

### Slow runs

One of nine earlier 10 second samples of Yamada at 60 FPS, drawn by the GPU, stays on record: two readings in a row, each over three seconds, showed 45.8 and 44.9 frames per second. The other eight samples, three repeats and a run of 60 seconds stayed at 60.

This was not one pause of about 1.5 seconds, as first assumed. When replayed, such a pause gives a single low reading, not two. About 2.2 seconds with one frame every 50 ms would fit, and so would several short stalls. The cause is unknown. Other programs did less 3D work in the same second, which proves nothing by itself. Hearth did not record the time of each frame then. It can now, see below.

A later sample of Yamada at 120 FPS, 6 seconds long and with frame times, **missed both limits**: 118.3 frames per second instead of at least 119 (118.6 when counted from the frame times), and 117.0 in the lowest three seconds instead of at least 117.6. Within one second, six frames came up to 31 ms after the one before, because the present call waited for Windows. The timer and the drawing were on time. In another run, six Hearth processes side by side waited about 30 ms at the same two refreshes of the display, so that wait did not come from a single process. The slow sample had only one process, so the same cause is likely there, but not proven. After it, two processes of this version ran beside two of the version before for eight minutes. This version submitted 120 frames per second, and no gap was longer than 11.6 ms. All later samples met both limits. That does not undo the miss. The present call runs on the window thread, so such a wait also holds up the controller for that time.

In steady runs of this version with frame times, no gap was longer than 36 ms. When a test took the graphics device away, the change to WPF took 23 to 35 ms in six runs. After that, Yamada submitted 60 frames per second at a target of 60, but only 101 to 103 at a target of 120, because C# then draws every frame. Yukimi stayed at 120. When the native surface opened again 30 seconds later, the picture stood still for 50 to 65 ms in three runs. At the start of the overlay, opening it takes about 160 to 220 ms. That happens in the first frame, which has no gap, so the longest gaps above do not contain it.

### Limits of these numbers

They come from one PC with one NVIDIA graphics card, short samples and synthetic pictures. Frames per second are frames handed to Windows, except where the text says shown. No driver restart, lock, sleep or display change happened during a measurement.

## Frame times

`Hearth.exe --measure` writes `frames.csv` and `fps.log` into the data folder. Without the option, nothing is written. Each start of Hearth begins both files anew. Each line of `frames.csv` is one frame that Hearth handed to Windows. All times are milliseconds, except `at`, which is seconds since the start on a clock that never jumps.

| Column | Meaning |
| --- | --- |
| `late` | The timer woke up after its due time |
| `queue` | From there until the window thread was free |
| `track` | Following the Codex window since the last frame |
| `draw` | The whole frame, including `present`. For a frame that opened the native surface, also opening the graphics device |
| `present` | Time inside the DirectComposition present call |
| `gap` | Time since the frame before, or 0 if nothing moved before this frame |
| `scene`, `native` | Number of the scene, and 1 if the native surface was open |
| `shown`, `refresh` | The newest frame that reached the display, and the refresh that showed it. Zero when Windows does not report them |
| `forced` | 1 for a frame that a change asked for, such as a new scene. It does not wait for the timer, so `late` and `queue` are 0 |

`surface.log` tells what happened to the native surface, on the same clock: when it opened and closed, with which scene, and where the overlay was. Its first line says whether `--software` is really in force. When something failed, the line names the step, the error code of Windows if there was one, and the state of the graphics device. That includes failures that nobody sees, because C# or WPF takes over: a scene that the library or the graphics card does not take, a size that did not fit, a preview without a copy. A failure that repeats with every frame is written once. Each try to open the surface has its own line. An older library cannot tell why, and the line then says so. A device of `887A0005`, `887A0006`, `887A0007` or `887A0020` was removed, hung, was reset, or had an error inside of its driver.

The status and the title of the controller keep these numbers apart:

| Status | Title | Meaning |
| --- | --- | --- |
| `fps` | Requested | The slider. `fpsSource` says whether someone chose it |
| `activeFps` | Active | The rate that the clock aims for now. 0 while nothing moves |
| `renderedFps` | Drawn | Measured over three seconds, or since the last change. Missing in the first half second |
| `submittedFps` | Submitted | The part of these frames that the native surface took. 0 while WPF shows the scene |
| `drawnBy` | GPU or CPU | Who draws the scene. The native surface can also show finished pictures from C#, and that counts as CPU |
| `fallback` | | Why C# draws a scene that the graphics card could draw. Empty again as soon as the graphics card draws |
| `displayHz` | Display | The refresh rate of the Windows display mode. Missing in a remote session, for an overlay on two displays, and when Windows gives no number |

The status is about the overlay. The title also counts frames for the preview. None of these numbers says what a display showed. Only `shown` and `refresh` say something about that. The library does not draw a scene on a device that is only software, so such a device counts as CPU. The test library from `build-native.cmd warp` leaves this check out and would report GPU, so its numbers say nothing about a graphics card. Status requests from chat only read. They do not search for the Codex window or draw.

## Faults on a display

Hearth changes no display mode, color setting or driver setting. When `Hearth.exe` has ended, it draws nothing any more, so it does not keep drawing lines or flicker that stay. That says nothing about the cause. Correct code can also bring out a fault in the driver, in the part of Windows that puts all windows together, in graphics memory or in a cable, and such a fault can outlast the program.

To narrow it down, end Hearth and start it with `Hearth.exe --software --measure`. It then draws with the processor only. The native surface stays closed, and in a measurement with the overlay outside of every display, Hearth used no engine and no memory of the graphics card. It still loaded libraries of the driver. Windows itself still uses the card to put all windows together. This mode takes much more CPU time, so it is not meant for every day.

What you see is a clue, not a proof:

- The fault also comes with `--software`: the native surface is not needed for it. The transparent window is still there, and so is the graphics card that Windows uses. Only a time without Hearth shows whether the fault needs Hearth at all.
- It has only come without it: that points to the native surface, to what WPF draws with the graphics card, or to the load on the card. `surface.log` shows whether something reported an error. A fault that does not come every time can also have stayed away by chance.
- A screenshot contains the fault: it is already in the picture that Windows puts together. An app, Windows, the driver or graphics memory can cause that.
- Only a photo of the display shows it: the graphics card's output, the cable or the display are likely. A clean screenshot does not prove that, because it does not take the same way as the picture on the display.

## Manual checks before a release

The automated tests use an off-screen window. Check these on a real desktop:

- The overlay follows Codex on each monitor, including one left of the primary and one with a different scale.
- Clicks and keys reach Codex. Other apps cover the scene normally.
- Partial overlap, full coverage, minimize and restore. The preview animates independently.
- Lock and unlock, display off and on, battery saver, and Windows animation effects off.
- `Hearth.exe --verify` with a Codex window open. It moves its own test windows on the desktop, writes `check.txt` and returns 1 if a check fails.
