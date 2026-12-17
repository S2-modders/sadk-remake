#!/bin/bash
# One probe run (issue #3): records the OS output from a PulseAudio null sink's monitor while Godot plays a constant tone
# and the load is simulated, then lists every gap with its time and phase.
# usage: GODOT=/path/to/Godot_mono tools/MusicProbe/run.sh NAME [godot args]    (taskset -c 0,1 ... for two cores,
#        LOADERS=8 for more overlapping loops)
# needs: pulseaudio with a null sink as the default (pactl load-module module-null-sink sink_name=rec; pactl
#        set-default-sink rec), parec, sox, python3; build first: dotnet build tools/MusicProbe
set -e
here=$(cd "$(dirname "$0")" && pwd)
name=$1; shift
out=${PROBE_OUT:-/tmp}
[ -f "$out/probe-tone.ogg" ] || sox -n -r 44100 -c 2 "$out/probe-tone.ogg" synth 10 sine 441 vol 0.5
python3 -I "$here/record.py" "$out/$name.raw" "$out/$name.meta" & rec=$!
sleep 1
PROBE_TONE="$out/probe-tone.ogg" PROBE_LOG="$out/$name.events" "$GODOT" --path "$here" --display-driver headless \
  --rendering-driver dummy --audio-driver PulseAudio "$@" > "$out/$name.godot" 2>&1
sleep 1
kill -TERM $rec; wait $rec
python3 -I "$here/analyse.py" "$out/$name.raw" "$out/$name.meta" "$out/$name.events"
python3 -I "$here/frames.py" "$out/$name.events"
