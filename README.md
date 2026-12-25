# Losket

Losket marks your craft with the flights it has been through. Re-entry scorches
the surfaces that took the heat, engine exhaust blackens whatever stands in its
way, and engines and rotors coat the hull in dust the colour of whatever you
landed on. All of it accumulates over a vessel's lifetime and is saved with it.

![ModShowcase](./docs/images/Losket.png)


## Requirements

- KSP 1.12.0 to 1.12.5
- ModuleManager

## Installation

Copy the `GameData/Losket` folder from the release archive into your KSP
`GameData` folder. To uninstall, delete that folder. Craft that were scorched
will simply load clean.

## Usage

Losket adds a toolbar button in the space centre, the editor and in flight. It
opens a small window with the global defaults. The same options also live in
Settings > Difficulty > Losket.

Among them, **Preset of new parts** picks the preset every part gets when you
take it from the parts list, instead of Soot: any built-in preset or one you
saved. It only concerns parts placed from then on. For a craft you have
already built, use the **Whole vessel** window described below.

**Heat tint needs oxygen** (off by default) ties the heat tint to the air a
part heats up in. The straw-to-blue tint of scorched metal is an oxide film,
so with the box ticked a part only takes it when it heats up in an atmosphere
that contains oxygen (Kerbin, Laythe). Re-entry on other worlds still blackens
the part, without the tint, and heat taken in vacuum leaves no tint either.
Tint a part already has stays, wherever the vessel goes next. Engine exhaust
marks keep theirs.

Everything else is per part, in the editor. Right-click a part and look for the
Losket group:

- Affected by — Nothing, Scorching, Dust, or Scorching and dust. Parts you will
  never see, or that sit inside a fairing, can be set to Nothing to save the
  work of rendering them.
- Preset — the look of the deposit. Soot is matte black with soft edges. Grey
  soot is a lighter, more diffuse soot with a wide pattern and no heat tint.
  Natural is pure black, softer still and without heat tint, the look of a
  well-used spaceplane.
  Metal is lighter still, sharper, and shows the full blue heat tint. Streaks
  is bleached and elongated, closer to how Starship comes back. Tiles goes
  further for a tiled heat shield: white powder leaking from a few tile
  seams and carried downstream, see [Tiles](#tiles). Presets you have
  saved yourself (below) are listed after these. Switching a part to a bare
  metal variant (Restock's Metallic tanks, or any variant whose name or theme
  is listed in the module's `metalVariants` field) selects the Metal preset
  for you; switching back while Metal is still selected returns to the preset
  of new parts (Soot unless you changed it). A Custom or saved preset is left
  alone.
- Advanced settings — opens a window with the individual sliders: deposit
  colour, heat tint, bleaching, sharpness, pattern scale, streak length, a
  blend between blotches and streaks, and a Reflections switch (see
  [Reflective surfaces](#reflective-surfaces)). Touching any slider switches
  the preset to Custom.
- Saved presets, at the bottom of the same window. Type a name and click
  **Save** to keep the current sliders as a preset of your own; it then
  appears in the Preset list of every part. Click a saved preset to apply it,
  **Copy** to put it in the clipboard as text, or **X** to delete it.
  **Paste** imports a preset someone else copied (from a forum post, a chat
  message...) and applies it. Each preset is one small `.cfg` file in
  `GameData/Losket/PluginData/Presets/`; **Folder** opens it, so a file
  dropped there is picked up with **Reload**. Keep that folder when you
  update the mod.
- Preview scorching — shows the effect in the editor without flying, on the
  whole vessel at once. It opens a small window where you set the reentry it
  simulates: the attitude on a round pad (centre = nose first, move away from
  it to raise the angle of attack, downwards for belly first, upwards for
  back first), the accumulated scorching, the peak skin temperature and how
  well the attitude was held. Parts that are not affected by scorching show
  nothing, as in flight. Closing the window hides the preview.
- Whole vessel — in the VAB and SPH, the toolbar window has a **Whole vessel
  scorching...** button. It opens a window listing the presets (yours
  included): click one and every part of the vessel takes it. The same window
  switches the Tiles heat shield type and its **Bare metal** setting, sets
  **Affected by** on every part and opens the preview. To spread a Custom look instead, tune one part in its Advanced
  settings window and click **Apply to the whole vessel** there. Each part
  still keeps its own setting afterwards, and parts added later start with
  the default preset. **Automatic (part configs)** puts every part back to
  the settings it had when it left the parts list, see
  [Automatic part configs](#automatic-part-configs).
- Exhaust: scorching / no heat — on engine parts only. Propellers, turboprops
  and lift fans are guessed from their part name and start as "no heat", so
  their wash leaves no soot or heat tint on the fuselage; jets and rockets
  start as "scorching". Click to override either way. Modders can also set
  `exhaustHeat = hot` or `cold` in the part's `LOSKET` node (see
  [Automatic part configs](#automatic-part-configs)) or on the
  ModuleLosketExhaust module.

In flight the same group reports how much scorching and dust the part has
accumulated, as a percentage.

Defaults apply to newly placed parts only. Changing them does not touch parts
that are already on the craft.

## Automatic part configs

A part can come with its own Losket settings, so that it is already set up
when it leaves the parts list. They live in a `LOSKET` node inside the `PART`,
written by the part's own mod or added by a ModuleManager patch, the same way
a VAB Organizer category is:

```
@PART[myPart]:NEEDS[Losket]
{
    %LOSKET
    {
        %preset = Tiles
        %tileShield = Flight15
        %metalParts = true
    }
}
```

Every key is optional, one key per line:

- `preset`: a built-in preset, `Soot`, `SootGrey`, `Natural`, `Metal`,
  `Tiles` or `Streaks`.
- `tileShield`: heat shield type of the Tiles preset, `Flight15` or
  `Flight13`.
- `metalParts`: with the Tiles pattern, `true` if the meshes without tiles
  burn as bare metal, `false` if they follow the shield (see [Tiles](#tiles)).
- `affectedBy`: `None`, `Burn`, `Dust` or `Both`. It can only narrow the
  player's own default: a part never gets an effect the player turned off.
- `exhaustHeat`: `hot` or `cold`, for engines whose part name does not give
  them away (see [Engine exhaust](#engine-exhaust)).
- any value of a saved preset file (`sootR`, `sootG`, `sootB`,
  `temperIntensity`, `sharpness`, `streak`, `noiseScale`, `pattern`, `bleach`,
  `matte`, `tileSize`, `tileLeak`, `tileBroken`, `tileLength`, `tileFan`,
  `tileEdgeWear`, `tileStyle`): it replaces the preset's value, and the part
  shows as Custom.

The config is applied once, when Losket first meets the part: taken from the
parts list, or loaded from a craft saved without Losket. It wins over **Preset
of new parts**. After that the settings are the player's. The **Automatic
(part configs)** button of the Whole vessel window puts every part back to its
config, or to the preset of new parts when it has none; the Advanced settings
window of a part that has a config has the same button for that part alone.
A value Losket does not know is ignored and reported in `KSP.log`, which also
says at startup how many parts carry a config.

Losket ships two such files, for Starship Expansion Project and KaioSpace:
`losket-sep.cfg` and `losket-kaiospace.cfg` in `GameData/Losket/Patches`.
Their values are written with `&`, so a value that a part's own `LOSKET` node already sets is left alone. To ignore every part config, set
`partConfigs = false` in `GameData/Losket/Configs/losket-settings.cfg`.

## Dust colour

Dust takes the colour of the ground below the vessel, from a table in
`GameData/Losket/Configs/dust-colors.cfg`. All stock bodies are covered.

For a body with no entry (a planet pack without a Losket patch), Losket reads
the colour of the terrain under the vessel and turns it into a dust tint,
duller and lighter than the ground itself. This is an approximation. It reads
the body's own terrain colours, so it does not follow a mod that repaints the
ground with its own textures, and a body whose terrain carries no colours
falls back to a neutral grey-brown. Set `groundSampling = false` in
`GameData/Losket/Configs/losket-settings.cfg` to use that grey-brown for every
unlisted body, as before version 1.2.3.

Untick **Dust colour per body** in the Losket settings to use the grey-brown
everywhere: it matches the dust cloud raised by Volumetric Ground FX.

Planet packs can add their own bodies with a ModuleManager patch:

```
LOSKET_BODY_DUST
{
    body = MyBody
    color = 0.5, 0.4, 0.3
}
```

The colour is written `r, g, b` (0 to 1) or `#RRGGBB`. The ground colour
picker of the [developer tools](#developer-tools) shows the value for the
ground under your vessel and copies the node for you.

One key per line: KSP only splits a line at its first `=`, so a node written
on a single line is not read. Losket still recognises the old one-line form,
so patches written before this was fixed keep working, but new ones should use
the layout above.

How the dust lands depends on the atmosphere. In thick atmosphere it swirls
and settles from every direction; in thin air it is thrown further and hits the
sides of the craft. Engines fired over water, launchpads, runways and other
built surfaces raise nothing.

Dust is off in vacuum by default: the effect works but did not look convincing
in play. Tick **Dust in vacuum** in the Losket settings to raise dust on the Mun
and Minmus too. With the box unticked, the pressure threshold in
`GameData/Losket/Configs/losket-settings.cfg` (`dustMinPressureAtm`) applies.

### Dust storms (Volumetric Clouds)

With Blackrack's Volumetric Clouds installed, a vessel caught in one of Duna's
dust storms slowly gets covered in Duna dust, from above: landed, flying or
under time warp. A full storm covers a part in about two game hours. Losket
only reads the storm coverage the clouds mod already computes; without it,
nothing changes. A cloud layer counts as a storm when its name contains
"dust", so planet packs that follow the same naming work too. Duna's thin
scattered dust hazes deposit five times less than its big storms; each layer's
weight is a `LOSKET_STORM_LAYER` node that planet packs can add with a
ModuleManager patch:

```
LOSKET_STORM_LAYER
{
    name = MyBody-duststorm
    weight = 0.5
}
```

The settings (`stormDust`, `stormLayerKeyword`,
`stormCoverageMin`, `stormCoverageMax`, `stormDustTime`) live in
`GameData/Losket/Configs/losket-settings.cfg`.

### Dusty solar panels

Dust shades solar panels. A panel's output drops in proportion to its dust
cover. The **Solar power lost under full dust** slider in the Losket settings
sets the loss at full cover and follows the difficulty preset: Easy 0% (no
effect), Normal 50%, Moderate 70%, Hard 100%. On Normal, a panel under a full
layer of dust produces half its clean output, a half-covered one 75%. The part
menu's energy flow shows the reduced figure. Water,
fast flight and an engineer's cleaning restore the output along with the
finish. A panel that collected its dust while folded keeps its full output:
the dust is on the housing, the cells stayed clean, and that is also how it is
drawn.

With Kopernicus installed, panels are powered by Kopernicus itself and dust
does not affect them.

## Engine exhaust

Anything that sits in an engine's exhaust gets marked: the stage below during a
hot staging, a tank licked by a separation motor, another vessel parked behind
a running engine. The mark is a patch of soot ringed with heat tint, centred
where the jet hit and drawn out downstream. Parts of the engine's own vessel
are marked like any other.

The exhaust is a cone behind each nozzle. Thrust sets its size, not its
strength: a Sepatron burns as hard as a Mainsail at the nozzle, it just does
not reach as far. In vacuum the cone flares wide and thins out quickly; in
thick atmosphere it stays narrow and carries further. Parts, terrain and
buildings standing in the way shield what is behind them.

Nozzles also mark themselves, slowly. Engines are built for heat and mark ten
times slower than other parts: the heat tint fades in over a minute or so of
running, with only a little soot.

Jet engines (anything that breathes `IntakeAir`) mark other parts ten times
slower than rockets: their exhaust is far cooler and burns clean, so a fuselage
behind a jet only darkens after long flights. The jet's own nozzle still tints
as usual. Modders can change the factor with `airBreathingRate` on
ModuleLosketExhaust (default 0.1).

Ion engines leave nothing. Exhaust marks follow the **Scorching** choice of
each part, and the Losket settings have a switch to turn them off altogether
and a rate slider from x0.1 to x10.

## Deployable parts

What was folded away when the marks landed comes out clean. A solar panel
stowed in its housing during re-entry unfolds unmarked, and so do antennas and
radiators. The housing itself keeps its marks.

This covers parts whose deployment KSP tracks itself: solar panels, antennas,
radiators and parachutes. If such a part picks up any marks while deployed, it
is marked as a whole from then on, until it is cleaned.

Parachute canopies and their lines are never marked, whenever they open. Losket
reads which part of the model is the canopy from the parachute module itself:
stock parachutes and the mods built on them, RealChute (with Custom Parachute
Message) and the RealChute Lite that ships with FAR. The housing and the cap are
marked like any other part.

## Cleaning a part

An engineer on EVA gets a **Clean part** button in the part menu of any part
that carries scorching, exhaust marks or dust, as long as the kerbal is within a few metres of
the part's surface. Recovering a vessel also cleans it.

Water washes dust off (scorching stays). A part sitting still in the water
loses its dust slowly; the faster it moves through the water, the faster it
comes clean, so a boat under way or a propeller spinning underwater is clean
within seconds. Parts inside a fairing or a closed cargo bay stay dry. The
rates are `soakTime` and `washLength` on `ModuleLosketDust`, for
ModuleManager patches.

Fast flight through thick air blows dust off too. Below about 10 kPa of dynamic
pressure (130 m/s at Kerbin sea level) dust stays put, so rovers and powered
landings keep theirs; above it, the dust thins out over time, faster the harder
the air hits: about a minute per step at 20 kPa, twenty seconds through a
rocket's max-Q. A dusty plane comes back clean after a few minutes at speed.
Duna's air is too thin to clean anything. The rates are `airMinQ` and
`airTime` on `ModuleLosketDust`.

## Rates

The Losket settings (toolbar button, or Difficulty > Losket) have three rate
sliders from x0.1 to x10: **Scorching rate** for re-entry heating, **Exhaust
marking rate** for engine plumes, and **Dust rate** for dust. Each scales how
fast its deposit builds up at the moment it lands; marks already on a part are
not changed, and the speed below which nothing scorches at all stays the same.

## Tiles

The **Tiles** preset reproduces what a tiled heat shield such as Starship's
actually comes back with. Hot gas gets into a few of the gaps between tiles
and burns the material underneath; the white powder it makes is carried
downstream by the airflow, fans out, thins out over a metre or two and
crosses the tiles without stopping at the seams. The gaps themselves turn
white, in a thin line drawn exactly over the seams of the texture.

The preset comes in two **heat shield** types, picked on a line that appears
in the part menu when Tiles is selected:

- **Flight 15** (the default): every tile outlined in white, short narrow
  drips starting from the seams and gathered in patches, a very light haze,
  and a missing tile: one hexagon of bare, oxidised steel with a rust stain
  trailing downstream of it.
- **Flight 13**: fewer, wider streaks a metre or two long, tiles outlined in
  patches, broken tiles leaving the biggest white plumes.

Parts and presets saved before the two types existed keep the Flight 13
look.

A part with a tiled shield is rarely tiled all over: a Starship has its
leeward steel, the back of its flaps, its hinges. With the Tiles pattern, a
**Bare metal** line in the part menu (and in the whole-vessel window) says
how that steel is treated:

- **Metal preset** (the default): every mesh of the part that carries no
  tiles takes the soot of the Metal preset (light grey, sharper, reflections
  kept), while the tiled meshes keep the shield's. The steel stays silver,
  without the Metal preset's blue heat tint (see below).
- **Same as shield**: the whole part follows the Tiles pattern, which leaves
  steel clean but for a faint heat tint. This is what every part did before
  the setting existed.

Losket sorts the meshes by itself. A mesh is shield when at least two thirds
of its surface lies on tiles of its texture, or when the mesh, its material
or its texture is named after tiles (the word "tile" in the model's internal
names, for shields whose seams are painted too faint to be read); anything
else is bare metal. The sorting is per mesh: a single mesh that mixes tiles
and steel is one or the other as a whole.

The heat leaves its trace where it does on the real ship: on the leeward side
of the nose, just behind the tiled cap, as two pale iridescent outlines (straw,
pink, cyan) shaped like nested arches. They tint the reflection of the steel
and fade a few metres aft; the flanks, the rear of the hull and the flaps keep
bare steel. A mild re-entry leaves the outer outline only, a short one nothing.
Losket finds the nose by measuring the parts that use the Tiles pattern.

The setting is on for parts already placed, so a ship saved with the Tiles
preset changes look on its steel; untick it to get the previous look back.

Where the seams leak and which tile goes missing is drawn again for each
part on every launch (and after an EVA cleaning), so two flights of the same
ship do not wear the same marks. The marks then stay put for as long as the
part keeps its burn. A part carries at most one missing tile, picked on its
tiled surface; with the default setting a whole Starship gets about one rust
streak per flight, and many parts get none.

The tiles are wherever the part's own texture draws them. Losket reads the
seams out of the base texture once (a line detector on its contrast, baked
into a small map; seams painted lighter or darker than the tiles both
count, however faint), picks which of them leak, and carries the powder along the
airflow in the texture's own space, so nothing is projected or distorted
and nothing needs to be told where the tiles are. A bare steel texture has
no seams, so it gets no tile marks and keeps its heat tint; a tiled one
gets the marks and no tint, since ceramic does not blue. Panel lines on a
texture count as seams too, which is how real panel lines behave.

The advanced settings window shows the preset's own sliders when the Tiles
pattern is selected: tile size (sets how large the patches that leak are),
the share of seams that leak and of tiles that are broken (with the Flight 15
shield, how likely a missing tile and its rust streak are), how far a streak
reaches, its fan angle, the edge wear and the shield type. Pattern scale and
sharpness set the fineness of the filaments the powder leaves. Limits: where
the texture's UV layout has a seam, the white streaks are cut over a streak's
length (the rust streak is measured in space and crosses UV seams); a rust
streak stops at the edge of its part; seams painted darker than the
tiles get a coarser outline up close than seams painted lighter; and a
material whose main texture is not the painted one (some TexturesUnlimited
setups) shows nothing. The physics and the design are written up in
`docs/traces-starship.md`.

## Reflective surfaces

Soot and dust are matte. A layer of either takes away the reflections of the
surface underneath in proportion to how much of it the layer covers: a
half-covered panel keeps half of its shine, a fully covered one keeps none.
A heat tint is different. It is a thin film of oxide on polished metal, so a
blued surface keeps its mirror finish and reflects with a blue cast.

The **Reflections** switch in a part's advanced settings says how its
scorching behaves. *Dimmed* (the Soot and Streaks presets) treats the deposit
as soot. *Kept* (the Metal preset) colours the surface without taking its
shine away, for stainless steel and other bare metal that comes back
discoloured but still bright. Dust is always matte, and the heat tint never
is. Exhaust marks follow the switch of the part they land on.

With Deferred installed, Losket writes its marks into the G-buffer, so the
gloss of the surface is reduced before it is lit: reflections from Deferred's
probes and screen-space reflections, TexturesUnlimited metals and ShineFix
finishes all fade under the dust, and the part keeps its normal map and its
shadows under the soot. This needs the part's own shader to render in
deferred too: parts drawn by a forward-only shader, such as TexturesUnlimited
before 1.6.0.26 (the version Deferred itself requires), keep the blended
overlay described next. Without Deferred the marks are blended over the lit
image, so a reflection can only be hidden by covering it: a full matte layer
is opaque, a partial one lets the reflection through in proportion, and a
*Kept* deposit stays slightly see-through so the shine below shows.

## Developer tools

Ticking **Developer sliders** in the Losket settings also unlocks a few tools
for people who write configs or work on the mod. A **Developer tools...**
button then appears in the toolbar window:

- **Ground colour under the vessel** (in flight): the colour of the terrain
  below the vessel, the dust colour Losket derives from it, and the colour
  configured for the body if it has one, each with its hex value and a
  **Copy** button. **Copy a LOSKET_BODY_DUST node** puts a ready-made node
  for the body in the clipboard.
- **Show the boxes of deployable parts**, in flight and in the editor: the
  box of every solar panel, antenna, radiator and parachute, outside which a
  part marked while stowed stays clean (see
  [Deployable parts](#deployable-parts)). Orange, yellow and pink are the
  boxes recorded for scorching, dust and exhaust marks; white is a part with
  nothing recorded, shown with the box it would get now; grey is a part
  marked while deployed, which is no longer clipped until it is cleaned.
- **Show tile limits**: on parts that use the Tiles pattern, the deposit is
  replaced by what Losket read from the texture. Seams are cyan, tiled areas
  green, areas of the same texture without tiles orange, meshes sorted as
  bare metal purple, and red means no seam map could be made.

With the same box ticked, the preview window of the editor gets an **Apply to
the vessel** button. It writes the scorching shown by the preview onto the
parts: saved with the craft and kept at launch, so the vessel lifts off
already scorched. From then on it is ordinary scorching, which flights add to
and an engineer can clean. **Remove applied scorching** takes it off again.
Parts added or changed afterwards are not updated: apply again.

## Compatibility

Tested against Deferred, Restock, TURD and TexturesUnlimited (version 1.6.0.26 and later for better behavior), ShineFix, KSP Retooled, and
against modded parts.
Works on Linux.

## Languages

English, French, Simplified Chinese and Russian (the Russian text is a machine
translation waiting for a native reader). Adding a language means duplicating a
block in `GameData/Losket/Localization/losket.cfg` and translating it; no code
changes are involved.

## Building from source

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
