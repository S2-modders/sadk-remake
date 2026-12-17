# MusicProbe: gaps in the music while a load runs (issue #3)

Not part of `Sadk.sln`. A Godot 4.7.2 (.NET) project that plays a constant 441 Hz tone as the game plays music
(`AudioStreamOggVorbis.LoadFromBuffer`, looped, an `AudioStreamPlayer` on a `Music` bus) while it simulates a load by
spinning threads, then a long collection and a long frame. Each phase is logged on CLOCK_MONOTONIC. `record.py`
records the OS output, the monitor of a PulseAudio null sink, on the same clock. A capture of a Godot bus would miss
device underruns. `analyse.py` lists every gap, meaning a 5 ms window under half the tone's level or a step steeper
than the tone can make, with its time and the phase it fell in.

The load phases, 6 s each, with 2 s of quiet between them:

- **unlimited**: `Parallel.For` with no options.
- **perloop**: `MaxDegreeOfParallelism = cores − 2` per loop.
- **shared**: every loop and the world build on one `ConcurrentExclusiveSchedulerPair` of `cores − 2`, as
  `ParallelWork` does.

Each phase runs two `Task.Run` loaders (`LOADERS`) that call loop after loop, a loop on the main thread every frame,
and a 3 s world build. `frames.py` gives each phase's long frames and the loaders' work items per second.

To check the measurement, stop the process for 200 ms with `kill -STOP` during a run. It shows as a gap of about
175 ms at the time of the stop. The audio buffer covers the first 25 ms or so.
