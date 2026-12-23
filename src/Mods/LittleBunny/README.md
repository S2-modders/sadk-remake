# Little Bunny: how a mod replaces a model

This mod has no code. It puts a rabbit made in Blender in place of the game's rabbit and its white mountain hare, and
shows every step of a model replacement.

## How the replacement works

The game reads its files through one file system in layers: the converted installation at the bottom, every mod's
`assets/` folder above it. A file a mod has at the same path wins, whatever its extension: the game asks for
`game/animals/rabbit.kex`, the conversion has `rabbit.glb` there, and this mod's `assets/game/animals/rabbit.glb`
lies above it. Nothing is patched and nothing of the installation changes; switch the mod off and the old rabbit is
back.

Which files an animal is made of stands in the game's `settings/animals.xml`:

```xml
<Rabbit model="[data]\animals\rabbit_model.KEX" mesh="[data]\animals\rabbit.KEX" scale="2.0">
  <Animations>
    <Animation name="Stand1" filename="[data]\animals\rabbit_idle.KEX"/>
    <Animation name="Stand2" filename="[data]\animals\rabbit_idle.KEX"/>
    <Animation name="Walk"   filename="[data]\animals\rabbit_run.KEX"/>
    <Animation name="Dying"  filename="[data]\animals\rabbit_die.KEX"/>
  </Animations>
</Rabbit>
```

So this mod brings, for the rabbit and again for the mountain hare (`mountainHare…`, texture `mohare`):

| File | What |
|---|---|
| `rabbit_model.glb` | the skeleton |
| `rabbit.glb` | the mesh, skinned to that skeleton by bone names |
| `rabbit_idle.glb`, `rabbit_run.glb`, `rabbit_die.glb` | one clip each (the first animation of the file plays) |
| `rabbit.png` | the texture; the mesh names it as a file, and the game takes the one beside the model |

## What a model needs

The game reads ordinary glTF 2.0 (`.glb` or `.gltf`). It refuses scaled bones, scale keys other than 1, morph
targets, more than four bones per vertex and cubic-spline keys, and it ignores embedded pictures: export the texture
as a file. A skinned character is one file per part, as above; a static model (a building, a map object) is one file.

## Levels of detail

A model from a modelling tool that brings one mesh gets its levels of detail made by the game (Godot's simplifier,
each level about half the one before), switched by distance: here 2036, 1018, 508 and 254 triangles. That is the
default, and this mod leaves it. To decide otherwise, patch the animal in `settings/animals.xml`
(`patches/*.xml` in the mod):

```xml
<Patches>
  <Patch file="game/settings/animals.xml">
    <!-- no levels: the one mesh at every distance -->
    <SetAttribute xpath="/*/Rabbit" name="levels" value="off"/>
    <!-- or your own: mesh1 .. mesh3 beside mesh, finest first; they are used as they are -->
    <SetAttribute xpath="/*/Rabbit" name="mesh1" value="[data]\animals\rabbit_lod1.KEX"/>
    <SetAttribute xpath="/*/Rabbit" name="mesh2" value="[data]\animals\rabbit_lod2.KEX"/>
  </Patch>
</Patches>
```

`levels="auto"` asks for made levels where the default would not (a model of the original).

The game's animals face −Z and are scaled by `scale` of `animals.xml`. The game's skeleton is baked once per skeleton
file with every clip that plays on it, so a new skeleton needs all its clips replaced, as here.

## How these files were made

`source/rabbit.blend` holds the model, its rig and five clips (idle, hop, graze, alert, death) and three coats. Export
it as one GLB per coat (glTF 2.0, +Y up, all clips), then:

```
python3 tool/make.py rabbit_wild.glb  assets/game/animals rabbit       rabbit 1.25
python3 tool/make.py rabbit_white.glb assets/game/animals mountainHare mohare 1.25
```

`tool/make.py` (plain Python, no packages) turns the model half a turn, scales it, drops the exporter's rounding
scales, and writes the five files with only the data each part uses. Copy the coat's albedo picture beside them as
`rabbit.png` and `mohare.png`.

To look at the result without a match:

```
--enable=littlebunny "--emit=core.game.charactergallery?view=animals&animal=Rabbit&clip=Walk"
```

The graze and alert clips are not used: the game's rabbit has no slot for them.
