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

These short samples measure submission and GPU engine activity on one machine. They exclude the cost of displaying and compositing an actual visible overlay. Before a public release, verify the actual overlay on multiple monitors, including a display left of the primary, partial overlap, full coverage, minimize and restore. Verify the preview still animates independently and clicks reach the intended application.
