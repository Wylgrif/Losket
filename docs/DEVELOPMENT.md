# Losket

KSP 1.12.5 mod adding persistent marks on parts: atmospheric reentry burns and
dust kicked up by engines.

## Environment

To point to a KSP install, create a `LocalSettings.props` at the
root (git-ignored):

```xml
<Project>
  <PropertyGroup>
    <KSPRoot>D:\My\Other\KSP</KSPRoot>
  </PropertyGroup>
</Project>
```

## Directory layout

```
Losket/
├─ Source/Losket/        plugin C# code
├─ Unity/LosketShaders/  Unity project, only used to compile the shaders
├─ GameData/Losket/      what gets copied into KSP (build output included)
├─ Tools/                build and log-reading scripts
├─ Exemples/             visual references and specifications
└─ shabby/               reference copy of the Shabby repo
```

## Development cycle

### C# code

```bash
powershell -File Tools/build.ps1 -Run
```

Compiles, copies `GameData/Losket` into the dev install, and launches KSP.
Without `-Run`, the game isn't started. The DLL is produced directly at
`GameData/Losket/Plugins/Losket.dll`.

### Shaders

1. Open `Unity/LosketShaders` in Unity 2019.4.18f1.
2. Menu **Losket > Configure Project** (only once, after first opening the
   project).
3. Menu **Losket > Compile Shader Bundle** (`Ctrl+Shift+B`).

The bundle is written to `GameData/Losket/Shaders/Losket.shaderbundle`. You
then need to rerun `Tools/build.ps1` to deploy it.

The same build runs from the command line, with the Unity editor closed:

```bash
"C:/Program Files/Unity/Editor/Unity.exe" -batchmode -quit -projectPath Unity/LosketShaders -executeMethod Losket.EditorTools.LosketBundleBuilder.BuildBundle -logFile unity-build.log
```

The exit code is 0 even when a shader fails to compile: look for the
`[Losket] bundle ecrit` line in the log.

### Choosing part presets

```bash
python Tools/part_presets.py
```

A small window (Python 3, numpy, Pillow) to set the `LOSKET` node of a part
mod part by part. It lists the mods of a KSP install that add parts, and shows
each part twice: the thumbnail KSP stored in a `@thumbs` folder, when there is
one, and a render of its `.mu` model that can be turned with the mouse. The
render shows the default B9PartSwitch or stock variant, and only knows the
switches written in the PART itself. Parts created by a `+PART` patch are not
listed.

Settings already written, in Losket or in the mod, are read back. Two exports:

- **Enregistrer dans Losket** writes `GameData/Losket/Patches/losket-<mod>.cfg`,
  or the file that already covers the mod. The whole file is rewritten, one
  `@PART` block per part: hand-written comments and wildcards are lost. Run
  `Tools/build.ps1` to deploy it.
- **Exporter pour le mod** writes a file for the mod's own folder. It wins over
  the one shipped with Losket.

The KSP install is only read. `Tools/ksp_parts.py` holds the parsing, the
export and the renderer.

### Previewing the pattern without the game

```bash
python Tools/render_pattern.py out
```

Renders the blotch pattern and the exhaust spot to PNG files, from a Python
port of the shader's noise and colour maths (needs numpy and Pillow). It is a
way to judge a pattern setting in seconds; it has no lighting and no
directional mask, so the game remains the final judge. Any change to the
shader's noise has to be mirrored in the script.

### Checking tile seam detection without the game

```bash
python Tools/seam_map.py path/to/texture.dds --out out --crop 2000,2000,192
```

Runs a numpy mirror of the `Losket/SeamMap` bake shader on a part texture
(DXT1/DXT5 `.dds`, or anything Pillow opens) and prints the mean density of
the seam map: about 0.045 on the Starship SEP tile textures, under 0.005 on
its bare steel. It also prints the share of dark seams (the map's second
channel): 0 where the seams are painted lighter than the tiles, close to 1
where they are painted darker; the close-up tile outline is read from the
texture itself for light seams and from the map for dark ones. With `--out` it writes the map as a PNG, or with `--crop` a
zoomed source/map pair. Use it when the Tiles pattern leaves a mod's heat
shield unmarked: it shows what the detector reads in that texture, and lets
you try other thresholds (`--low`, `--high`). It matches the GPU output to the
pixel, so any change to the shader has to be mirrored in the script (needs
numpy, scipy and Pillow).

### Reading logs

```bash
powershell -File Tools/logtail.ps1
```

Filters `KSP.log` for `[Losket]` and exceptions. `-Follow` tails the file
live while the game is running.

## Technical notes

**Bundle loading.** The bundle uses the `.shaderbundle` extension instead of
`.shab`, and is loaded by `LosketBootstrap` with `AssetBundle.LoadFromFile`.
Going through Shabby is possible but creates a conflict: Shabby registers a
loader for `.shab`, and Unity refuses to have the same file loaded twice as
an AssetBundle. Loading it ourselves also removes any mandatory dependency on
Shabby.

**Do not trim `Packages/manifest.json`.** The Unity project must keep
Unity 2019.4's default manifest and its 38 modules. A trimmed manifest
produces an AssetBundle that looks perfectly valid — correct UnityFS header,
serialization version 21, `StandaloneWindows64` target, same external
dependencies as a working bundle — which KSP then rejects with a misleading
message:

> The AssetBundle … could not be loaded because it is not compatible with this
> newer version of the Unity runtime.

The critical module is `com.unity.modules.assetbundle`. `BuildBundle` now
checks for its presence before compiling and refuses to produce a bundle
without it. No symptom shows up on the Unity side: the project opens, the
shader compiles, the build succeeds.

**Color space.** The Unity project's `PlayerSettings.colorSpace` must match
KSP's. KSP 1.12.5 runs in **Gamma** (verified in the startup log), and the
project is set accordingly. The actual value is logged on every launch by
`LosketBootstrap`.

**Where to read the logs.** KSP writes to `KSP.log` at the game's root *and*
to `%USERPROFILE%\AppData\LocalLow\Squad\Kerbal Space Program\Player.log`.
The former can stay stuck on an old session; `Tools/logtail.ps1`
automatically picks whichever of the two is most recent and shows which one
it picked. As long as the game holds a log file open, neither its size nor
its directory entry date get refreshed — you need to read the stream, not
the metadata.

**Graphics APIs.** The bundle is compiled for Direct3D11 and OpenGLCore.
Without OpenGLCore, shaders appear magenta for players launching KSP with
`-force-glcore`.

**Two overlay shaders.** The deposit maths live in `LosketBurnOverlay.cginc`,
shared by `Hidden/Losket/FX/BurnOverlay` (a `ForwardBase` pass only: alpha
blend over the lit image) and `Hidden/Losket/FX/BurnOverlayDeferred` (a
`Deferred` G-buffer pass plus the same forward pass as fallback). The
`Hidden/` prefix and the `FX` segment are deliberate, see *Real Windows* and
*Procedural Tiled Heatshield* below. `LosketOverlayRig.PickShader`
chooses per overlay from the *base* material: the deferred variant only when
that material has a pass named `DEFERRED`, which is what surface shaders and
the Standard shader generate, hence what Deferred's replacement shaders and
TexturesUnlimited 1.6 carry. Unity 2019.4 exposes pass names at runtime
(`Material.FindPass`) but not pass tags. The rule matters because, on a
deferred camera, Unity draws objects whose shader has no deferred pass in
forward, *after* the deferred lighting: a G-buffer decal on such a part
(TexturesUnlimited 1.5, Shaddy) is simply painted over, which is how the
TURD Mk3 lost all its marks. The rig re-checks the base shader every frame
and swaps the overlay's shader if it changed. Without the Deferred mod the
camera is forward and both variants render the same pass.

**G-buffer pass.** Unity picks it on cameras in deferred shading (the Deferred
mod switches the flight, editor and IVA cameras to it) when the overlay's
render queue is opaque (2500 or below), and the forward pass otherwise: a
transparent base part pushes the overlay queue past 2500. The pass writes
only RT0 (albedo, alpha blend, occlusion kept) and RT1 (specular multiplied
by `1 - coverage`, smoothness likewise), and masks RT2 (normals) and RT3
(emission), so the deposit is lit by Deferred with the part's own normal map
and shadows. Per-target blend states need Direct3D11 or OpenGL 4.0+.
Deferred's replacement shaders zero the SH ambient in their deferred pass and
compute ambient later from the G-buffer, which is why the pass does not touch
RT3. The in-flight diagnostic (`DumpRenderState`, developer sliders option)
logs the camera's actual rendering path and each overlay's shader.

**Real Windows.** Real Windows (1.2.2) lists every `MeshRenderer` under a
crewed part and draws it into a hull id/mask target, depth-tested `LEqual`,
to know where the windows are. An overlay is the same mesh as the hull, drawn
after it, and has no colour map to build a window mask from: it was drawn as
*solid hull* over the window mask, and the part lost its interior as soon as
it carried a mark. Real Windows skips shaders whose name starts with
`Hidden/` (its own are named that way), which is why the two overlay shaders
are. Being skipped has a cost: for see-through windows Real Windows gives the
hull renderers a `sortingOrder` of 1000+ each frame (after a cut-out quad that
writes the window depth), and sorting order beats render queue, so an overlay
left at 0 would be drawn *before* the hull and painted over. The rig therefore
copies each source renderer's `sortingOrder` to its overlay in
`Camera.onPreCull`, for crewed parts in flight, and moves its handler to the
end of the list when it sees an order change after it ran
(`LosketOverlayRig.SyncSortOrders`). Result: marks on the hull, clean glass.

**Editor preview.** One shared state for the whole vessel (`LosketPreview`),
not a flag per part: the part-menu button and the *Whole vessel* window both
toggle it, and it lives with its settings window (`LosketPreviewWindow`).
Each part is drawn as the flight would draw it for the chosen reentry: wind
direction from two angles in the root part's frame (angle of attack between
the root's +Y and the trajectory, roll around +Y with 0 = the root's +Z, the
belly in KSP's convention), pattern frame relative to the root as
`EnsurePatternFrame` captures it, one spread window for the vessel, and the
flight's own formulas for peak temperature, wrap and directional power. The
spread window uses the parts' renderer bounds where the flight uses part
origins plus a margin: same result on a multi-part vessel, but a single large
part would otherwise preview with a three-metre gradient. Nothing is saved.
Parts whose "Affected by" excludes scorching show nothing.

**Preset of new parts.** `LosketSettings.defaultPreset` holds a preset key.
KSP's difficulty menu shows a choice among `ValidValues` by its raw value, so
the menu is given a string *property* (`DefaultPresetChoice`, not persisted)
that reads and writes the key through its translated label. The default is
applied by `LosketEditorDefaults` on `ConstructionEventType.PartCreated`,
which KSP fires for a part taken from the list, for the first pod, and for
the root of a dropped subassembly: `ModuleLosketBurn.ApplyDefaultPreset`
leaves alone any part whose module went through `OnLoad` with saved fields.
Copies and symmetry counterparts inherit from their source. Parts that never
pass through the editor keep Soot.

**Toolbar Controller.** Optional, called by reflection from
`LosketAppButton` (no assembly reference, Losket must load without it):
`RegisterMod` at the main menu, then one `ToolbarControl` component per game
session. The component is destroyed when the stock launcher is, because
Toolbar Controller stops listening to the launcher at that point and would not
put the button back.

**Procedural Tiled Heatshield** (`GameData/AblatorDecals`, 1.12.1 and 2.0.0). Its tiles
are real geometry: each tile is its own little mesh (top and bevel sharing
vertices, side walls apart), mapped to a random cell of a 4x4 atlas, with the
joints and the back in the two submeshes after them (2.0.0 adds more, see
below). The Tiles pattern needs the
opposite, joints painted in a texture and UVs continuous from one tile to the
next. `LosketTileChart` builds both from the geometry, on the CPU:

- tiles are the vertex-connected components whose UVs span an area, outside
  the joint, back, carbon and glow submeshes (walls, plain partial tiles and filler skin have
  degenerate UVs: 310 components for the 311 tiles of the Mk1 cockpit cover);
- the graph of neighbouring tiles is unfolded from the most exposed tile,
  shortest path first, carrying the tangent frame from tile to tile by the
  smallest rotation. Exact on developable hulls. Where a tile would land on
  one already placed (a domed nose) it is left for another path, or starts a
  new sheet packed beside the others: the chart cuts, it never overlaps;
- each tile was placed from one neighbour only, so small errors add up along
  the paths and two neighbours reached by different paths ended 10 to 20 % of
  a tile apart: ghost outlines in staircase along those lines, seen in the
  first in-game test. Sixty Gauss-Seidel passes then move every tile to the
  mean of the places its neighbours give it, which spreads the misfit over a
  dozen tiles. Snapping tiles to a fixed integer lattice was tried instead and
  dropped: on a cone the tile lattice turns with the surface and the tiles
  ended rotated in their cells;
- tiles that still sit on each other (non-developable surface, branches of
  the unfolding that meet badly) are shrunk in the chart around their own
  centre, just enough to stop overlapping: each keeps its own outline at its
  own edges, so no outline of one tile is drawn inside another any more.
  Between linked neighbours the yardstick is the expected offset, taken along
  its direction; between other tiles, the sum of their radii. Measured on six
  of the mod's covers by counting the chart texels two tiles both claim: 11
  to 24 times fewer on five of them (2.6 % -> 0.11 % on the Mk1 cockpit), 3
  times fewer on the domed Mk3 nose with square tiles, where transition rows
  of half tiles still sit on their neighbours. Tried with no measurable
  gain: placing each tile at the mean of what all its placed neighbours say,
  refusing a place too close to a neighbour, a wider guard between branches,
  accounting for the twist between neighbours;
- every vertex gets its tile's position plus its offset in that tile's frame;
  non-tile geometry follows the nearest tile;
- tile outlines (edges owned by a single triangle) are drawn into a base
  texture with light joints at 51 texels per tile, like the SEP Starship, and
  into a half-size seam map whose intensity is set to the SEP map's mean
  density (0.045), so the validated gains carry over unchanged.

The shader is untouched: the overlay of a tile mesh just renders the chart
mesh with those two textures. Tiles belong to the decal part that laid them,
not to the part they cover (where the mod hangs them in flight): the decal
part's own `ModuleLosketBurn` burns them - its "Affected by", its dose, its
preset (Tiles by default), its cleaning - through a rig built on its tile
meshes only (`LosketOverlayRig.CreateForTiles`, list from
`LosketTiledShield.CollectTiles`), while the burn rig of every other part
skips tile meshes (`skipTiles`). Dust and exhaust rigs cover them like the
rest of the part. The first time Losket takes a decal part over, it gets the
Tiles preset and the game's current "Affected by" default: until then that
setting did nothing on a decal part, so its saved value is only the default
of the day it was placed. No rust streak is drawn on these tiles, the mod
sheds real ones. `LosketTiledShield` is the bridge: reflection on one private
member (the decal's list of tile meshes), failing soft with a log line, and
the mod's own reentry look switched off after its `Update` (streak renderers
by `forceRenderingOff`, tile tint reset to the fresh value, learnt
from the mod whenever it shows a fresh tile). The `FX` in the overlay shader
names makes the mod skip our overlays when it scans the hull to tile.
Version 2.0.0 of the mod changed its meshes in three ways, each of which
broke the chart (`LosketTiledShield.TileLayout`, `LosketTileChart.Weld`):

- submeshes are now tile bins, joints, back, carbon bins and, in flight only,
  a glow sheet that repeats every tile and joint triangle. With the sheet
  counted, no edge belongs to a single triangle any more (charts logged with
  "0 aretes") and every overlay is drawn twice. The bin counts are read from
  the mod's `TileHost`; without them the 1.12.1 layout is assumed. The
  overlay gets one material slot less than the mesh has submeshes, so the
  sheet, always last, is not drawn;
- the carbon edge band is a soup of loose triangles, not tiles: it follows the
  nearest tile, like the joints;
- tiles cut by an edge are loose triangles too. Vertices at the same place with
  the same UVs are welded, and crumbs under 5 % of the typical tile are not
  tiles. On the mod's 2.0.0 covers the chart now finds 247 tiles for 248
  announced (Mk1 cockpit), 665 for 665 (Mk1-3 pod), 2491 for 2512 (Mk3
  cockpit), in 1 to 5 sheets, the same in the editor and in flight.

It also moved the mod's streak meshes from render queue 3001/3002 to
2499/2500. The census only skips queue 3000 and above, so it took these
hidden meshes for hull: the covered part's soot was laid on them, cut out by the
streak texture's alpha, and showed as hard-edged black bars across the tiles
(2026-12-25 flight). They are now skipped for what they are, whatever the
setting (`LosketTiledShield.IsStreakRenderer`: a child of a tile mesh, or its
name).

Two things the rig sets differently on relief tiles under the Tiles pattern
(`LosketOverlayRig.Apply`), both from the 2026-11-28 flight test:

- no temper. The shader cuts the temper tint on tiles by `1 - tileDensity`,
  which is only 0.32 on a tiled surface (0.045 x `LOSKET_SEAM_CAL` x 40), so
  two thirds of it came through: a decal part whose peak skin temperature fell
  in the straw band of the LUT (470-530 K) came out gold from edge to edge,
  hotter neighbours veiled in grey, colder ones black. Probably worse on
  these tiles than on painted ones: the mod renders them with `TU/Metallic`,
  which leaves little diffuse under the tint (not measured). The veil also
  ate the streaks: a faint deposit takes the temper
  colour, not the deposit colour (measured white added by the streaks on a
  gold part: 0.13 against 2.5 without the veil). `_PeakTemp` and
  `_TemperGain` are both zeroed. Painted tiles (SEP Starship) still go
  through the same two-thirds cut: left alone, their look was validated in
  game with it;
- leak cells in metres, longer streaks (`LosketTileChart.TileSizeFor`,
  `StreakScale`). Counted in map texels the cells follow the tile size, and
  the mod's tiles are 10 cm (some 3 cm) where the SEP hexagons are 30: leaks
  3 to 10 times narrower for streaks still 50 cm long, read by the shader's
  16-step march at a step as wide as the leak itself, which showed as fern
  patterns. Now 28 cm cells at the default slider whatever the tile, streaks
  1.5 times longer. Against the previous setting, mean of eight seeds with
  the real shader: 1.4 to 1.5 times more white overall on the Mk2 and Mk3
  covers (1.7 to 2 seen close up), 1.15 on the small Mk1 cover, 1.35 to 1.4
  with the flight 13 shield. The share of
  leaking joints is too blunt a knob for this (1.25 times more leaks: 1.7
  times more white again).

A shield of 13 000 tiles no longer fits the 4096 chart at 51 texels per tile
(26 in the first in-game test): `TileSizeFor` converts through the chart's
own texel density. The log line of each chart gives
its tile count, sheets, misfit before and after the passes, how many tiles
were shrunk by more than 5 % (and the most), size and build time. The misfit
figures only count pairs still linked, so they do not compare across
versions of the unfolding: count overlapping texels instead. KSP's `GameEvents` reject static handlers (`EvtDelegate` reads
`evt.Target`): the scene-change hook is an instance.
Checked off-game by running `LosketTileChart` in Unity batch mode on the
mod's own cover meshes, with the real overlay shader:
`docs/images/tuiles-en-relief.png` (hexagons, squares).

**Automatic part configs.** `LosketPartConfig` reads a `LOSKET` node from
`part.partInfo.partConfig`, the PART node as ModuleManager left it, so a part
mod can ship its settings the way it ships a `VABORGANIZER` node and no module
field has to be patched. Entries are cached by part name together with the
node they were read from: a database reload replaces the node, and the entry
is read again. The config is applied once per part, tracked by the persistent
`autoConfigured` flag of `ModuleLosketBurn`: on `PartCreated` in the editor
(`ApplyDefaultPreset`, where it wins over the preset of new parts), or in
`OnStart` for a part that carries no Losket data (craft saved without the
mod, vessel spawned by the game). A part loaded with its own Losket fields is
never touched: `loadedFromFile`. Copies (alt-click, symmetry) inherit the flag
with the style. `affectedBy` only restricts (`LosketPartConfig.Restrict`).
`Patches/losket-sep.cfg` and `losket-kaiospace.cfg` are the shipped examples; `partConfigs = false` in
`LOSKET_SETTINGS` turns the whole mechanism off.

**Heat tint and oxygen.** The setting gates the accumulation, not the
rendering: `ModuleLosketBurn.FixedUpdate` only raises `peakSkinTemp` while
`TemperCanForm()` holds (body with `atmosphereContainsOxygen`, static pressure
above zero). What was recorded under oxygen stays, in keeping with the rule
that a deposit never depends on where the vessel is now. A part that recorded
nothing renders with `BurnParams.NoTemper`: no tint, and soot that keeps its
own colour to its edge instead of fading towards the tint of the LUT.

**Ground colour.** `LosketGround` reads the vertex colours of the terrain
quad under the vessel (`PQ.mesh`, found by the downward raycast that
`LosketDustSource` already casts to tell terrain from buildings) and averages
them. KSP colours its terrain per vertex (`PQSMod_VertexColorMap`,
`PQSLandControl`, ...), so this is the body's colour map at that spot without
lighting, shadows or atmosphere. Nothing is asked of the terrain generator:
its build methods are private, and switching a live PQS to map-building mode
would be intrusive. An all-white or all-black quad counts as "no data".
`ToDust` desaturates, lightens and clamps the result into the range of the
hand-written table. The table always wins; the sample is only used for bodies
without a `LOSKET_BODY_DUST` node, and the last sample of each body is kept
for storms met too high for the raycast. KSP runs in gamma space, so the
numbers read from the mesh, the ones written in a cfg and the hex value shown
by the picker are the same thing.

**Developer tools.** Everything hangs on `LosketSettings.DevUI()`; the state
lives in `LosketDev` and is not saved. The boxes of deployable parts are drawn
with `GL` lines from `Camera.onPostRender` (no object is added to the scene),
in part space, with no depth test. The tile limits view is a per-material
float, `_TileDebug`, set by the rig on overlays of the Tiles pattern (1) and
on meshes sorted as bare metal (2); the shader then replaces the deposit by
the seam map and its coarse density, with the thresholds the heat tint cut
uses. A clean part keeps its rig while the view is on. `BakePreview` writes
the editor preview into the very fields the flight fills (`dose`, `dirAccum`,
`peakSkinTemp`, pattern window) and sets the persistent `bakedBurn` flag,
which is the one thing that lets a part skip the pre-launch `Clean()`; the
pattern frame and the hull are left for the flight to capture, and the tile
seed is untouched so the marks match what the editor showed.
