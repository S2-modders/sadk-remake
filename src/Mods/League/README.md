# League of Settlers

A map with its own game: one lane, two bases, a tower each. Waves of soldiers leave each base every 30 seconds and walk to
the enemy's. Each player leads one hero (a move order, a basic attack, one ability), buys goods and items at the shop, and
wins when the enemy's headquarters falls. The map (`League of Settlers.sadkmap`) carries this mod: nothing is installed.

The mod is written on the mod surface alone (`src/Sdk/README.md`): it refers to no unmarked member and patches nothing. What it stands on is
below ("The surface it stands on"), what the surface still lacks for it in `MISSING_API.md`.

## The game

- **Teams.** Player 0 is the Scots, on ice and snow in the west; player 1 the Egyptians, in sand in the east; meadow where
  they meet. The map fixes the tribes.
- **No village.** Nobody builds, nothing is produced: the base game's economy stands still. The headquarters and the tower
  are the map's buildings.
- **Lane units** (`LaneUnit`, a settler class of the mod's own with life points and armour) are the wave's soldiers, the
  heroes and the ward. Their fights are the mod's; the base game's fights, garrisons and attacks are not used.
- **Walking and striking.** Soldiers and heroes (`LaneWalker`) walk on the fine grid, four steps a cell, in straight lines from corner
  to corner of their way, and turn within two ticks of a new order. At close quarters they stand half a cell from whom they
  strike, and every one takes a place of its own (`LaneSystem.PlaceToFight`): when none in reach is free, it waits behind. A blow
  lands some ticks after it began, when the weapon hits: a soldier's at his kind's `HitTicks`, the same for both tribes (the screen plays
  the clip at the speed that brings its hit there), a hero's after 30 % of the ticks between two attacks. An order before that breaks a hero's blow off, after it he may walk on at once.
- **Waves.** Every 30 seconds each team's wave appears at its `spawn` point: three soldiers at close quarters and one with
  a bow, drawn as the tribe's soldiers. They walk the lane's way points to the enemy's base and attack what they meet:
  enemy lane units in sight first, then the tower, then the headquarters. Under the tower's shots and in the enemy's base they go for
  the building and turn only on an enemy within two cells.
- **Towers** shoot the nearest enemy lane unit in their range, a wave's soldier before a hero. A tower and a headquarters
  have life; a tower at none falls, a headquarters at none ends the match. A headquarters takes no damage while its tower
  stands. A tower shoots the weaker the less of it stands (`TowerLeastDamage`).
- **A match ends.** Two equal sides hold each other in the middle of the lane for ever, so the rules lean towards an end, most often
  between the 12th and the 25th minute: the waves grow only until the `GrowingWaves`th, while the heroes' levels go on, so a hero counts
  the more the longer a match lasts; each time a hero dies, `HeroSoldiers` more join the enemy's next wave, and who brought the tower down has
  `TowerSoldiers` more in every wave; from `CrumbleAfter` on each wave takes a piece off both towers, and off the headquarters of a team
  whose tower fell, down to `CrumbleLeast` percent: the last stones are always the enemy's work. A match nobody has won after
  `TimeLimit` is decided by the life of the buildings.
- **Heroes.** One per player, chosen at the start (`league.pick`). It walks where it is sent, attacks what it is told to
  (and strikes back when hit while idle), and uses its ability on its cooldown. A dead hero returns at its `spawn` point
  after a wait. A player without a human (a computer player's slot) gets a hero of its own mind ("The heroes' depth").
- **Coin** comes with time, with each kill (more for a hero) and is spent at the team's `shop` point, where the hero has
  to stand.
- **The shop** has two tiers. A **good** (one of the game's goods: plank, iron, coal, leather, water, salt, gemstones,
  gold) gives one small stat and lies in the hero's bag of four. An **item** is two goods from the bag plus coin, worn in
  one of four body slots (head, face, hand, ring), one item per slot, and shows on the hero; its stats are its two goods'
  plus its own. Pretzel, cheese, weissbeer and whisky are consumables: a heal, used up when bought.
- **The ward** is the marmot ("Your buddy will keep a watchful eye!"): put down on a cell, it lifts the fog around itself
  while it stands; what only it showed is hidden again when it goes. One per player; a second sends the first home; an enemy
  hero's hit chases it off.

### The heroes' depth

- **Recall** (`league.recall`): the hero stands still for 6 seconds and is then at its team's `spawn` point. A hit, a root, a
  taunt and every other order of the player's end it where it stands.
- **Healing.** Every hero regains 2 life a second; within 5 cells of its `spawn` point 10 % of its full life on top.
- **Levels.** Every enemy unit that dies within 12 cells of a hero teaches it: 10 for a soldier, 80 for a hero, half as much again
  when the hero struck the last blow. The ten levels (`<LeagueLevel>`) come at 100, 240, 430, 680 … 2700: the fifth after some
  fourteen minutes, the last ones only in a long match. Each raises the champ's own life and damage by a percentage, its armour and its
  ability's strength. A dead hero keeps its level and comes back after 10 seconds at the first level, 14 at the second, 30 at the
  fifth, 55 at the tenth.
- **A computer player's hero** looks through its rules once a second (`HeroSystem.Computer.cs`): with 30 % of its life or less it
  goes home, by a recall when no enemy is near, and stays until it has 85 %; at home it buys the goods and items of its champ's
  build (`<LeagueBuild>`, one for each role), and from the lane it recalls when it has the coin for the whole next item; it goes for a
  tower or headquarters that a few of its blows bring down, whoever stands in the way; it stays out of the enemy tower's range while none of
  its soldiers is there, and steps back when the enemies in reach would soon kill it. Then it attacks: the enemy's hero when it wins the
  duel or nearly has it, the enemy's building in sight, a soldier its next blow kills, the nearest unit; without a target it walks with
  its wave. It draws no dice.
- **When it uses its ability** each ability says for itself (`IHeroAbility.Choose`, asked at every thought): Rally and Arms deal with
  soldiers around and an enemy to fight, the Thunderbolt at a standing hero, a building or the thick of the soldiers, Run for it out of a
  lost fight or at a hero she can end, Mighty battle for his soldiers' sake while he has 60 % of his life, Bandits with an enemy near, the
  Pounce at a hero or to a prey some cells off, the Sunbeam at the hero or at a soldier it kills, Undermine beside the building, Mend when the
  wounds are worth it, Blessing in the tower's range with soldiers of his.
- **Multi-kills.** One against one the next victim is always the same hero, so a kill counts on as a double, triple, quadra or
  penta kill until 30 seconds after the victim of the last one is back (`MultiKillTicks`).

### The champs

Eleven, each a `<LeagueChamp>` with its stats and one ability: Garibald, Olympus and Moppet in `defs/heroes.xml`, the others in
`defs/more-champs.xml`. An ability is a `<LeagueAbility>` with its numbers and the piece that runs it (`Heroes/Abilities.cs`,
`Heroes/Abilities/`). The definition files are read by their names, and the first champ is whom a player gets that chooses none.

| Champ | Figure (`game/npc/`) | Role | Basic attack | Ability |
|---|---|---|---|---|
| Garibald | `Garibald` | tank | close | **Rally**: armour and speed for the wave's soldiers of his team around him |
| Olympus | `olympus` | artillery | far, weak | **Thunderbolt**: one strike on a far cell: one enemy unit there takes it, a hero before a soldier, those beside it a small share (`Singe`); it also damages a tower or headquarters |
| Moppet | `moped` | runner | close, weak | **Run for it**: for a few seconds she runs at double speed, the enemy's soldiers and tower do not target her, and every enemy lane unit she passes is rooted for a moment |
| McHammer | `McHammer` | decoy | close, slow | **Mighty battle**: the enemy's soldiers around turn on him for a while, and his armour is higher as long as it lasts |
| Severin | `severin` | bruiser | close | **Bandits**: three bandits fight as his wave's soldiers do; with nobody to fight they wait for him, and at the end of their time they are gone |
| Sakhmet | `sachmet` | assassin | close, fast | **Pounce**: a leap to an enemy in range, whom she attacks; the first hit after it counts double |
| Hatschepsut | `Hatschipsut` | mage | far, short | **Sunbeam**: a moment later a beam strikes one enemy unit at the aimed cell, a hero before a soldier (never a wave: the Sunstroke before it, which burnt a cell and its neighbours, cleared whole waves and was taken out) |
| Miner | `Miner` | siege | close, heavy | **Undermine**: a charge under the enemy's tower, or his headquarters once it fell, which he has to stand beside; heavy damage when its fuse has burnt down |
| Kostas | `Kostas` | healer | far, weak | **Mend**: heals the lane units of his team around him, himself included |
| Theofanos | `Theofanos` | guardian | close | **Blessing**: near the enemy's tower, for a few seconds its shots take nothing from the units of his team that stood around him |
| McDoyle | `McDoyle` | economy | close | **Arms deal**: his team's soldiers around him strike harder and wear more armour for a while, and he earns more coin per kill as long as it lasts |

An ability without a use where the hero stands is refused with its reason (no soldiers around, nobody hurt, no tower near). Nothing a
hero does kills a whole wave at once (`PlayComputerTests.NoAbilityKillsAWave`).

### The items

| Item | Slot | Built from | Adds |
|---|---|---|---|
| Top hat | head | plank + leather | more life |
| Sorcerer's hat | head | salt + gemstones | a stronger ability |
| Sunglasses | face | coal + gemstones | the tower's shots miss more often |
| Headphones | face | leather + water | faster walking |
| Sword | hand | iron + coal | more attack damage |
| Ice | hand | water + salt | hits slow the target |
| Ring | ring | gold + iron | more armour |
| Turban | head | coal + water | a shorter cooldown |
| Crown | head | gold + gemstones | a little of everything, the expensive one |
| Glasses | face | iron + gemstones | a longer reach of the basic attack |
| Hippie glasses | face | plank + gemstones | life regained every second |
| Skull | hand | iron + salt | a share of a hit's damage heals the wearer |
| Orb | hand | water + gemstones | the ability works on a wider area |
| Lamp | hand | coal + plank | the hero sees farther into the fog |
| Trophy | hand | gold + plank | more coin per kill |
| Flower | hand | water + plank | the wearer's soldiers around regain life every second |
| Red flower | hand | water + iron | the same, and the wearer too |

Every number (life, damage, prices, ranges, times) is data in `defs/`.

### The balance

The numbers are measured: `tests/Sadk.Tests/Mods/League/LeagueBalanceTool.cs` plays whole matches between two computer heroes on the
real map, every champ against every other one from both sides and against itself, and writes who won, how and when. It reads `defs/` at its
start, so a number is tried without a build; its doc comment has the switches. The aim: every champ wins 40 to 60 percent of its matches
against the field, neither side of the map wins more, and four matches in five end by a headquarters' fall in 12 to 25 minutes. It
measures the computer's heroes: what a person makes of a champ the play-test tells.

## The screen

A left click is an attack-move: the hero goes to the cell and fights what comes into its sight on the way, or attacks the enemy
under the pointer. A right click sends the hero to the cell without a fight, or at the enemy under the pointer; while the
right button is held the hero keeps following the pointer, and the right button does not turn the camera in this mode. The
local player's hero comes back from its death with the settlers' cheer. The keys (on the keys tab): Q the ability at the
pointer, F the ward at the pointer, P the shop, B the recall, Space the view back to the hero, Y the view kept on the hero until Y
again or a scroll with the keys, the middle button or the minimap (while it is kept there the screen's borders do not scroll), the
Pause key the pause, which has P in the base game. The view goes to the hero by itself when it first appears, and in a loaded match at
once. The shop opens anywhere, sells at the shop and closes with Escape.

What a player sees of a fight (`Client/Feel/`, `Client/Figures/LaneMotion.cs`): a ring in his team's colour under each hero, seen
through the figures around him, and an arrow over the own one, at the edge of the screen while he is out of the picture; a red ring
around the one the own hero attacks and a red frame on its life bar; a unit that is hit lights up and is pushed a little, a building has a spark; the damage as a number
over what the own hero hits and over himself, the coin of a kill in gold. A click shows its order: green arrows a move, orange ones with
a ring an attack-move, a red ring that closes an attack. While the left button or the ability's key is held, the reach of the attack or
ability is shown around the hero, and for a moment when the ability was refused as too far. A soldier's life bar shows once he is
hurt; the piece a hit took stays pale in it for a moment; a hero's bar is ruled in hundreds.

What is heard (`Client/Fx/`, the table `assets/league/fx.xml`): the settlers' own clips bring the swings, the shots and the cries of the
dying; the rest are the lane's moments, read out of the match's events (`FxMoments`): a blow that lands, a tower's shot, each ability's use and
its strike, a recall as long as it lasts, a building that crumbles, burns and falls, and the local player's own level, purchases and coin.
Each is a sound of the game's or one of the mod's own (`patches/league.xml`;
`sounds/make.py` makes the files by formula), heard where it happens, with one of the game's particle effects. A moment keeps its distance to
the next of its kind and only a few of the others' are heard at once (`FxGate`); the own hero's always are.

The panels are the layout `assets/game/ui/layout/league.xml` (the choice of a champ: a card a champ in rows). What a hero, a bandit or
the ward is drawn as is a settler good each (`defs/figures.xml`: what it holds) with an entry in the game's `visuals/settlers.xml`
(`patches/looks.xml`: the figure or animal, its size, as which weapon it holds a tool); a new champ needs one of both, his `Look`. The cut of
the worn items is `assets/league/figures.xml`; what an ability shows on the
ground is `assets/league/marks.xml`; the bars' look is `assets/shaders/league/life_bar.gdshader`. The heroes are the figures of
`game/npc/` in the settlers' own layer, with the settlers' animations. The announcer has one place, `Client/Announcer.cs`: a
sound record named after a line (`league.announcer.firstBlood`, …) is played at its moment. On a map
without the lane's points the screen stays away. The build tool `tools/build.sh LeagueMod.Client` builds the screen into the
game's `mods/league`; `tools/build.sh game` does not.

What a hero's recall, its levels and the ward's sight show in the world is in `Client/Depth/`, a match part of its own. The shop
groups the items by body slot, lights the goods of a recipe that lie in the bag and names the worn items in gold.

A match saved before 0.7.0 is refused with a message (`SaveCompatible` in `mod.xml`). A loaded match shows what the saved one did, though the events that told of it do not come again: the screen asks for all of it once,
while the match is set up and before its first tick (`LaneStandingQuery` in `Client/LaneQueries.cs`: the units with their legs and
targets, both sides, what lies on the units, the abilities on their way, the buildings), and every part of the screen begins from that
answer (its `Know`).

An unattended run plays by intents: `league.screen.pick {champ}`, `.move {x, y}`, `.buy {ware}`, `.shop`, `.centre`, `.follow`.

## The map

One road through three worlds, from headquarters to headquarters: ice in hard snow, trodden earth in a flowering meadow, sand in the
desert. The two seams are abrupt on purpose, 14 cells on both sides of the middle. The rim of the lane is the same under a half turn;
what lies beyond it is each half's own: glacier walls, snowy firs and a frozen shore; woods, cherry trees and a lake; red mesas, dunes
and a lagoon with green islands.

Nothing stands where one walks, so what helps a player on the lane is ground: a ring of flagstones on the last cells a tower reaches
(`TowerRange` of `defs/lane.xml`; the map is made anew when it changes), a line and a circle at the middle. Beside the lane stand
stones every few cells, a large rock where a ring ends, the gate and two signposts at the middle.

The grounds of the lane are the map's own: `LeagueMapGround.cs` paints them by formula, and the package carries them as the map's
content mod, which the map editor opens like any other (docs/remake/map-editor.md §4.4). The base game's ice and snow block walking.
Two zones of the environment give the halves their light, weather and water. The map is made by the tool of `LeagueMapTool.cs`, which
also checks it.

On the minimap (`Client/LaneMinimap.cs`) a house marks a headquarters, a battlement a tower, a disc a hero, in the player's colour, the
own hero ringed in gold; what the fog of war hides is not marked.

## The surface it stands on

What a game of its own on a map asked of the engine, and where the mod uses it (docs/remake/mod-surface.md §4.5 has the seams' reasons and proofs):

| For | the engine has | here |
|---|---|---|
| a unit's own pace, slowed and hastened while it walks | the walker in the question of `movement.stepSpeed` (`StepSpeedLayer`, `StepSpeedQuery.Walker`) | `Lane/LaneWalker.cs`, `LanePace` |
| a walk that turns at once, follows and stops | `SteeredSettler` (`SteerTo`, `Halt`, `Stop`, `Stopping`, `Leg`, `OnTurned`) | `LaneUnit`, `LaneWalker` |
| where one can stand, a leap, a recall | `MapSystem.IsWalkable`, `NamedSettler.PlaceAt` | `Lane/`, `Heroes/` |
| shots from any unit | `settler.ShootAt` with a projectile end of the mod's | `LaneSystem.Shoot`, `UnitShot` |
| a blow broken off | `NamedSettler.EndAct` | `Hero.DropBlow`, `WaveSoldier.Drop` |
| a champ that differs from match to match | `MatchSetup.StreamSeed` | `HeroSystem.DrawnChamp` |
| figures of the campaign, animals and soldiers' looks for units of its own | a look per good, `visuals/settlers.xml`, `paletteBlocks` | `defs/figures.xml`, `patches/looks.xml` |
| a figure's place, turn, clip and flash | `ICharacterStage`, `ICharacterPlaces.TryHead`, `TryPlace`, `ScaleOf` | `Client/Figures/`, `Client/Feel/` |
| things in the world | `ModelNodes`, `GroundRing`, `IBuildingPlaces.FirePoints` | `WornItems`, the rings, `Client/Fx/LaneFx.cs` |
| the screen without what the mode does not need, its own panels | `IMatchHud` | `LeagueScreen`, `LeagueLayout` |
| the mouse and the keys before the base game's, nothing to build | `IMatchControls`, `IWorldPointer` | `HeroOrders`, `ShopPanel` |
| a camera on the hero | `IMatchCamera.Follow`, `FocusOn` | `HeroFollow` |
| a sight that goes away with its ward | a wrap of `IExplorationSource`, `MapChanged` for the exploration; the fog hides again | `Client/Depth/`, `HeroSystem.Ward.cs` |
| sounds heard where they happen | `minDistance` in `audio/sounds.xml` | `patches/league.xml` |
| the map's own copy of the mod, or one with the same content | `contentHash="carried"` in the map's `RequiredMods` | `LeagueMapTool` |

## The parts and whose they are

| Files | What | Lane |
|---|---|---|
| `Contracts.cs`, `LaneUnit.cs` | the names, the definition types, the events, the command records, the lane unit's life | shared: a change is asked of the coordinator |
| `Lane/`, `defs/lane.xml` | `LaneSystem`: the wave soldier's class, the waves, the towers and headquarters with their life, the match's end | A, the lane war |
| `Heroes/`, `defs/heroes.xml` | `HeroSystem`: the hero's and the ward's classes, the orders, the abilities, coin, the shop | B, the heroes |
| `tests/Sadk.Tests/Mods/League/LeagueMap*.cs`, `map/` | the map's generator, its script, the package with the mod inside | C, the map |
| `sounds/make.py` | makes the mod's own effect sounds | D, the screen |
| `Client/`, `assets/` | the hero's orders from mouse and keys, the panels, the life bars, the figures and their items | D, the screen |

The contracts between them:

- **The map's named points** (`LeagueNames`): `base0`, `base1` (the headquarters), `tower0`, `tower1`, `spawn0`, `spawn1`,
  `shop0`, `shop1`, and the lane's way points `lane0` … `laneN` from team 0's tower to team 1's. The lane war finds a team's
  tower and headquarters as the building at those points, whatever its type.
- **Damage** goes through `LaneUnit.Hurt` (armour applied there) and is announced as `LaneUnitLifeChanged` and
  `LaneUnitDied`; a tower's and a headquarters' through the lane war's own operation, announced as `LaneBuildingHit`.
  The heroes' lane calls the lane war for damage to buildings and for the lists of lane units near a cell.
- **Orders** are the seven commands of `Contracts.cs`; the screen submits them and reads the events. The screen never calls
  the simulation.
