# What League of Settlers needed and the mod surface does not give

One entry per place where the mod has to do without a seam: what was needed, why, what it does instead. The mod itself refers to marked
members alone (`ModReferenceTests`) and patches nothing; what the surface gained by it is in `README.md`, "The surface it stands on".

| What was needed | Why | What is done instead | Where |
|---|---|---|---|
| A ground that looks as one of the base game's with other flags, in a map's own content | The lane is ice and hard snow, and the base game's `s_ice_*` and `z_snow_*` block walking; the map editor's `OwnTexture` always carries a picture of its own, it cannot name one of the installation's. A mod can (a pattern in `defs/` and its picture by name in `terrain_static_data.xml`), but this ground is the map's, whose content mod the editor writes | Paints its own ice and snow by formula and carries them with the map's other grounds (`OwnContent`) | `tests/Sadk.Tests/Mods/League/LeagueMapGround.cs` |
