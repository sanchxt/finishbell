# Performance

Measured on 26 December 2026 on one PC: Windows 11 Pro, NVIDIA RTX 3060 Ti, a 2560×1440 monitor at 143.9 Hz and a second monitor at 100% scale. Other PCs will differ. The scripts are in `tests/` (`perf.py`, `idle.py`), so anyone can repeat them.

## Motion

| | Release build |
| --- | --- |
| Frames per second while animating | 143.9 (the monitor's own rate) |
| 99th percentile frame time | about 7.0 ms |
| Late frames | 0 to 0.39% across runs |
| Time spent drawing a frame | about 1.15 ms |

Animations are closed-form springs, so a movement can be interrupted at any point and carries its speed into the next one. The island draws nothing when nothing is changing.

**Why the compositor clock.** The usual way to pace a window is the swap chain's waitable object. On this PC that lost every second frame about 45% of the time at 143 Hz. Waiting on the compositor's own tick (`DCompositionWaitForCompositorClock`) loses roughly one frame in four hundred. Windows 10 does not have that call, so there the app falls back to `DwmFlush`. Windows 10 has not been tested.

## At rest

On 29 December 2026 the version with overnight, browser and cloud support was measured beside the one before it, at the same time, on a PC busy with other work: 1.5% and 1.4% of one core on average over three rounds that ranged from 0.7% to 2.3%. The difference is smaller than the noise. The numbers below come from a quiet PC.

On 2 January 2027 the version with machines, recipes and the queue was measured beside 0.4.1 in the same way, over two rounds of 16 seconds, counting processor cycles: 0.59% and 1.07% of one core, against 0.46% and 0.84%. Memory was 28 MB against 27 MB.

| | Processor | Memory |
| --- | --- | --- |
| Nothing to show, 26 December | 0.10% of one core | 16 MB of its own (73 MB working set, which includes Windows libraries shared with other apps) |
| Nothing to show, 28 December, with app watching on | 0.12% of one core | 22 MB of its own (84 MB working set) |
| Nothing to show, 28 December, watching everything it can | about 0.2% of one core (0.16 to 0.28% across short runs) | 23 MB of its own (80 MB working set) |
| Nothing to show, 28 December, later version that also reads the taskbar and model downloads | 0.36 to 0.58% of one core on a desktop in use. The version before it, running beside it at the same time: 0.29 to 0.40% | 24 MB of its own (95 MB working set) |
| The same with all watching off | 0.04 to 0.09% of one core | not measured |
| Music pill | 0.83% of one core | 23 to 25 MB of its own |

The last comparison counts processor cycles. The other figures come from Windows' usual counter, which moves in steps of 16 ms and is too coarse for short measurements this small.

Reading the taskbar takes about 25 ms of this app and as much of Explorer, so it happens every 15 seconds, and every 2 only while something fills or an export is known to run.

Task Manager's "Memory" column shows the app's own figure.

## Search

Measured on 1 January 2027 on the same PC, with 4.2 million names from three of its four drives.

| | |
| --- | --- |
| An answer while typing | 14 to 62 ms, 211 ms for a single letter |
| The list is ready after opening the search | 0.2 s |
| Reading an SSD for the first time | 49 s for the system drive |
| Reading hard disks for the first time | 12 s and 359 s. The fourth drive, busy with other work, was still being read after half an hour |
| Memory while searching | about 350 MB with the whole list, and up to about 680 MB while drives are read for the first time |
| Memory after closing it | about 30 MB more than before the first search |
| The list on the disk | 214 MB |

At rest this version and 0.2.1, side by side, used the same share of the processor.

## Without a graphics card

In a virtual machine or over some remote desktops, Windows draws in software. The island still works, but costs about 95% of one core while it is moving. At rest it is as cheap as above.

## Size

The installed app is 30 MB and the installer is 13.9 MB. Nothing else has to be installed: the .NET runtime is included. The settings window uses WebView2, which is part of Windows 11, and closes completely when you close it.
