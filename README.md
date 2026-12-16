# OTT Labs World Tools

Shaders and editor tools for building VRChat worlds, in one package: the surface shaders a world is drawn with, and
the tools that bake and check what those shaders read. Everything is under **OTT Labs** in the editor: the windows in
the menu **OTT Labs > World Tools**, the shaders as `OTT Labs/...` in a material's shader list.

Every step a window runs is an endpoint of the package (`world/*`). With the **OTTLabs MCP Server** installed, agents
call the same endpoints as tools; without it the windows work alone.

## Requirements

| What | Needed for |
|---|---|
| Unity 2022.3 or newer, built-in render pipeline | everything |
| OTT Labs Editor Core 1.2.3 or newer | the windows and the endpoints (without it the shaders still work) |
| VRC Light Volumes (`red.sim.lightvolumes`) | the light of every surface that has no lightmap |
| OTT Vertex Drive | the traffic shaders |
| Bakery at `Assets/Bakery` | `OTT Labs/Wet Facade` (it includes Bakery's shader code), MonoSH lightmaps |

## Shaders

All files are in `Shaders/`, in one folder: an include is found by its bare name.

| Family | Shaders | What they draw |
|---|---|---|
| Surfaces | `Standard LV`, `Standard LV Transparent`, `Standard LV Cutout`, `Standard LV Cloth`, `Standard LV Grime` | Unity's Standard surface, lit by the lightmap where a renderer has one and by the VRC Light Volumes where it has none; cloth that moves in the wind; dirt and oil laid in world space |
| Atlas | `Standard LV Atlas`, `Standard LV Atlas Cutout` | many materials as rows of one: textures in arrays by size class, a table of values, the row in the vertex colour's red |
| Wet | `Wet Facade`, `Wet Metal` | surfaces in the rain: wet film, puddles, runs, moss and wear from masks and world-space noise; dry where a face is sheltered |
| Weather | `Rain Streaks`, `Rooftop Fog` | rain that follows the camera and ends on the first surface it meets (baked stop maps), fog sheets |
| Sky and city | `Rainy City Sky`, `City Tower Atlas`, `City Traffic`, `City Traffic Glow`, `City Hologram`, `Neon Sign`, `Sign Panel` | the sky, towers with rooms behind their windows, traffic, signs |
| Effects | `Fire Flames`, `Bath Steam`, `Shower Water`, `Foliage`, `Room Panel`, `Stencil Mark` | flames and smoke, steam, falling water, plants that sway, a panel's page, a hole marked in the stencil |

A world's own shaders may include the package's files by their path, for example
`#include "Packages/de.ott-labs.world-tools/Shaders/StandardLV.cginc"`.

## Endpoints

| Endpoint | What it does |
|---|---|
| `world/status` | The package's version, what it finds installed beside it, how many of its shaders compile, the tools' settings assets, its endpoints |
| `world/shaders` | Each shader with its compile errors and the number of material assets that use it; materials whose shader is missing |
| `world/settings` | A tool's settings asset: its values, `set` to change some, `create` to write a new one |
| `world/rain_stop_maps` | Bake the rain's stop maps from the open scene |
| `world/rain_tile_mesh` | Build the mesh of the rain that follows the camera |
| `world/rain_use_tile` | Put that mesh on the rain renderers and switch the material to it |
| `world/rain_probe` | The height at which rain stops over a place, for each wind |
| `world/rain_preview` | The stop maps as grey pictures |
| `world/exposure_scan` | What the rain reaches, thing by thing: the share of its rain that arrives on each |
| `world/exposure_apply` | The dry twin of the wet material on every thing no rain reaches |
| `world/wet_mask_bake` | Bake a wet mask from the scene: moss, rain exposure, puddle depth, corners |
| `world/wet_mask_probe` | Why a place of a wet mask is dry or wet: what stops each rain direction over it |
| `world/frame_time` | Milliseconds a frame of one view in the editor, whole, with a group alone or with a group hidden |
| `world/frame_census` | What a view has in its frustum, by group: free renderers, small ones, what LOD groups show |
| `world/frame_lods` | A trial of LOD distances, in play mode |
| `world/vertex_ao_report` | What the vertex AO would take, why others are left out, what is applied |
| `world/vertex_ao_apply` | Bake the vertex AO and apply it |
| `world/vertex_ao_revert` | Take the applied AO off and delete its meshes |
| `world/vertex_ao_drop` | Take the AO off some renderers without a new bake |
| `world/vertex_ao_swap` | Show the AO or the source meshes, for a pair of renders |
| `world/vertex_ao_debug` | Show the AO as grey |
| `world/vertex_ao_strength` | Set `_VertexAO` on the scene's materials |
| `world/vertex_ao_stats` | The AO stored on a renderer or in a box of the world |
| `world/weather_preview` | Set the weather the shaders show in the editor, or clear it |
| `world/weather_state` | The weather globals and what the shaders make of them now |
| `world/weather_driver` | Put the weather driver (an UdonSharp behaviour) into the scene and give it the settings' values |
| `world/atlas_report` | What the atlas manifest holds and what of it is built |
| `world/atlas_build` | Build the atlas: the arrays, the table, the atlas materials and the rows' own materials |
| `world/atlas_mesh` | Make the atlas mesh of a mesh: the rows of its slots in the vertex colour |
| `world/atlas_apply` | Put the rows' own materials and the atlas meshes on the open scene |
| `world/light_volumes_report` | The light volume voxels that hold no light anyone should read: inside solids, in hollows, in plants |
| `world/light_volumes_refill` | Refill those voxels from the air beside them |
| `world/light_volumes_voxel` | One voxel: its light, what its axes hit, where it would refill from |
| `world/light_volumes_atlas` | Pack the light volume atlas again, or only when it is older than the lightmaps; the state of its file |
| `world/light_volumes_setup` | The set-up object and a volume a box, from the settings |
| `world/light_volumes_coverage` | Where the light volumes light alone: at a point, at a renderer's vertices |
| `world/light_volumes_probes` | Light probes only on the renderers the volumes do not light alone |
| `world/light_volumes_shaders` | Every shader in the scene and where its ambient light comes from; the ones that read no volume |
| `world/probes_setup` | The Magic Light Probes groups from a list of places: made, placed, sized, handed their compute shaders, set to the settings' values |
| `world/probes_prepare` | Before a light probe calculation: proxy colliders for the solids the calculation would not see |
| `world/probes_restore` | After it: the proxies removed |
| `world/probes_clean` | Remove the probes inside closed geometry, in closed shells and on light meshes |
| `world/lightmap_groups` | Size the Bakery lightmap groups, choose their packer, write their assets and selectors |
| `world/lightmap_overlaps` | Before a bake: the renderers whose lightmap UVs put two charts on the same texels |
| `world/lightmap_texels` | Lightmap texels near square and dense enough, as the next bake packs them or as the last one did |
| `world/lightmap_replay` | Both of Bakery's atlas packers run on some renderers, beside what the last bake gave them |
| `world/bake_settings` | Give Bakery the values the world bakes with, and its record of the graphics card |
| `world/bake_run` | A full Bakery bake with its checks and its follow-up, as one editor pipeline |
| `world/bake_verify` | Whether a bake wrote every lightmap the scene shows |
| `world/occlusion_prepare` | Occlusion flags by the settings' rule, the Occlusion Area and Umbra's values |
| `world/occlusion_state` | Whether the baked occlusion data fits the scene: missing, stale or current |
| `world/occlusion_bake` | The prepare step, a save, the bake, a save, the proof that the data is new, the record |
| `world/occlusion_scan` | False culls: views with culling off and on from the poses a world gives, every difference confirmed by three renders |
| `world/occlusion_inside` | Whether eyes stand in the open or inside solid architecture |
| `world/occlusion_blockers` | Which occluders stand between an eye and the renderers in a box, and from which side |
| `world/seen_scan` | What nobody sees from where players stand: renderers, LOD groups, or the faces of one mesh sorted by footprints |
| `world/build_report` | What the last build holds: uncompressed bytes by type and by asset, the shaders; report.txt and assets.tsv |
| `world/size_groups` | What each group of a build's assets costs in the download, each built alone as a compressed bundle |
| `world/size_compare` | Two builds' assets side by side, largest change first |
| `world/size_limits` | The VRChat SDK's content size limits |
| `world/renderer_inventory` | Every renderer of the scene as a line of a tab-separated file |
| `world/release_gate` | What stops a test build, what is listed, what stops a public upload: the editor, the SDK, the audits with a world's waivers, a world's own checks |
| `world/combine_plan`, `world/combine_apply`, `world/combine_revert`, `world/combine_state`, `world/combine_inspect` | Static props merged by cells: what would merge, the merge, the way back, whether it is applied, and looks into it |
| `world/diet_meshes`, `world/diet_mips`, `world/shader_variants` | Before a build: generated meshes marked not readable, the scene's textures on Kaiser mipmaps, a shader's variants compiled as a build compiles them |
| `world/test_build_start`, `world/test_build_status`, `world/upload_plan` | A local test build by the VRChat SDK, and what an upload would send. The upload itself is a menu item and has no endpoint |
| `world/light_meshes`, `world/light_mesh_configure`, `world/light_mesh_pane`, `world/light_mesh_mlp`, `world/lights_in_box`, `world/light_probe_at` | Bakery light meshes: the scene's list, a renderer or a lit pane made one, its MLP Light, what lights a room, the probes' light at a point |
| `world/hygiene_editoronly`, `world/hygiene_referrers`, `world/hygiene_inactive`, `world/hygiene_leftovers`, `world/hygiene_channels` | What a build carries for nothing: bake-time subtrees tagged EditorOnly, who references an object, inactive subtrees nothing can switch on, objects tools left behind; and the meshes that lack a channel their shader reads |
| `world/mesh_cut`, `world/mesh_cut_restore`, `world/mesh_split`, `world/mesh_split_proof` | Boxes cut out of a mesh with everything its corners carry kept; the way back; the triangles in a box made an object of their own that keeps the lightmap; the proof that the parts are the whole mesh |
| `world/foliage_build`, `world/foliage_sway`, `world/foliage_report` | The scene's growth from a generator's model: meshes with the four numbers the foliage shader reads, without the plants that nothing holds; the boxes against the wind; what the meshes carry |
| `world/sky_apply`, `world/sky_bake`, `world/sky_state`, `world/reflection_probes_setup`, `world/reflection_anchors` | The sky on the scene with its fog, the reflection baked from the sky alone and whether it is stale; the reflection probes from a list of places, and which probe a renderer mirrors |

An endpoint that writes assets takes `write: false` where it says so: it then writes nothing and answers how its
result would differ from what is there.

## While a step runs

A step that takes longer than a moment blocks the editor, so it shows the editor's progress bar, titled "World Tools:" and what runs: it
appears when the endpoint is called, from a menu or from a script alike, and goes when the call ends, however it ends. The longest steps
say what they are at and how far: the release gate (each check and audit), the occlusion bake (its stages), the false-cull scan (the poses
of the slice, each view it confirms), the never-seen scan (the spots), the static combine (the cells), the diet steps (each mesh, texture
and shader pass), the sky's bake (its stages) and the vertex AO bake. The others show their name, and the editor adds how long it has been busy. A tool that calls
another shows in the same bar.

The release gate and the false-cull scan only read, so their bar has a **Cancel** button: the step stops at its next piece and answers with
an error that says so. A cancelled slice of a scan is not counted. A step that writes has no Cancel, since half of it would be worse than
all or none.

## Settings

A tool keeps what it must know of a world in a settings asset of that world: paths, areas, names of scene objects.
One asset a tool, anywhere under `Assets`. Create it with **Assets > Create > OTT Labs > World Tools**, or with
`world/settings`:

```json
{ "tool": "rain", "create": true, "settings": "Assets/World Tools/Rain.asset",
  "set": { "material": "Assets/Materials/Rain Streaks.mat", "renderers": ["Weather/Rain"],
           "nearArea": { "x": -50, "y": -50, "width": 100, "height": 100 } } }
```

An asset reference is written as the asset's path (a model file's path means the model, not one of its parts), a vector as an array
(`[x, y, z]`), a layer mask as its number.
An endpoint of a tool finds the only settings asset of its kind; with several, `settings` names the one to use.

## Atlas

`OTT Labs/Standard LV Atlas` draws many materials with one, so a renderer needs one material slot and what stands
together draws in few batches.

- **Pieces**: every surface texture is a piece, a whole tiling picture: `<id>_Albedo.png` (sRGB), `<id>_MS.png`
  (metallic in red, smoothness in alpha; occlusion in green and a cut-out's alpha in blue for the rows that say so),
  `<id>_Normal.png` (OpenGL) and `<id>_Emission.png`, square, at the size of the piece's class: A 512, B 1024, C 2048.
- **Arrays**: one texture array a class and channel, a piece a slice with mips of its own, so nothing bleeds and a
  piece tiles as it did. Albedo and emission are DXT1, metal-gloss and normal DXT5. The settings can halve the
  metal-gloss slices and the normals of the large classes.
- **Table**: what differs between materials is a row of 16 float texels: tint, emission, tiling, metallic and
  smoothness, the slices, and the wet layer of `OTT Labs/Wet Metal`.
- **Meshes**: a mesh names the row of each vertex in the vertex colour's red. Green 255 says the vertex stands still,
  blue how much the model itself keeps the rain off it, alpha is the model's own shade.
- **Materials**: six atlas materials on the same table and arrays: wet and dry, each opaque, cut-out, and cut-out seen
  from both sides. A row whose surface is drawn by a shader of one material (`OTT Labs/Wet Facade`, `Standard LV`)
  gets a material of its own that reads the row's slices from the same arrays, so a piece ships once.

The **manifest** is a JSON file a world's own generator writes:

```json
{ "classes": [{ "name": "B", "size": 1024, "pieces": ["Brick"], "metallic": ["Brick"], "normal": ["Brick"], "emission": [] }],
  "pieces":  [{ "id": "Brick", "cls": "B", "slice": 0, "metalSlice": 0, "normalSlice": 0, "emissionSlice": -1,
                "tileX": 2.0, "tileY": 2.0 }],
  "rows":    [{ "id": "wall_brick", "row": 1, "piece": "Brick", "shader": "wet_surface", "wet": "",
                "tint": [0.5, 0.5, 0.5], "metallic": 0, "smoothness": 1,
                "greybox": ["GB_Brick"], "props": ["M_Brick"], "mask": "",
                "floats": [{ "name": "_MossAmount", "value": 0.4 }],
                "occlusion": false, "cutout": false, "two_sided": false, "emission": [], "pull": 0,
                "rect": [0, 0, 1, 1] }] }
```

| Field of a row | Meaning |
|---|---|
| `row` | Its index in the table, 1 to 255. A mesh carries it, so a row keeps its index for good: new rows go at the end |
| `piece` | The piece it draws; empty for a plain colour. `tileX` and `tileY` of the piece are the metres one tile covers |
| `tint` | Linear colour the albedo is multiplied by |
| `shader` | Its kind. A kind the settings give a template gets a material of its own |
| `wet` | The wet layer it takes, by a name of the settings; `floats` replace single values of it |
| `greybox` | Names of the materials the row's own material replaces on the scene (`world/atlas_apply`) |
| `props` | Names of the model slots that become this row on an atlas mesh |
| `mask` | A wet mask of its own, an asset path |
| `floats` | Values set on the row's own material, or over the wet layer's in the table |
| `occlusion` | The metal-gloss slice's green is occlusion |
| `cutout`, `two_sided` | Drawn by the cut-out atlas materials; the alpha is the metal-gloss slice's blue |
| `emission` | Three numbers, as a material stores an HDR colour; times the piece's emission slice where it has one |
| `pull` | The decal pull of a picture that lies on a surface, metres towards the camera |
| `rect` | The part of the slice the row draws: x, y, width, height in uv |

1. Make the atlas settings: the manifest, the folder of the pieces, the folders the arrays, materials and meshes are
   written to, the wet layers the rows name, the values of the atlas materials, and a template material for every
   kind of row that gets a material of its own.
2. **OTT Labs > World Tools > Atlas > Build** (`world/atlas_build`) after the manifest or a piece changed. An array is
   built anew only when its pieces changed; a material or a table that would come out the same is not touched.
   A value of the atlas materials that the settings do not name keeps what the material has.
3. `world/atlas_mesh` for every mesh whose slots are rows: `source`, the `path` to write, and the `rows` of its slots.
   Its form `split` gives a vertex that two rows share to each of them (a row is a colour: across a triangle between
   two rows it would run through every row between); slots with row -1 keep their material. The form `plain` keeps
   the vertices as they are, for meshes whose rows share none.
4. **Put On The Scene** (`world/atlas_apply`) for the roots the settings name: the rows' own materials by the names in
   `greybox`, and atlas meshes for the meshes under the mesh roots.

`world/atlas_build {write: false}` answers how each part would differ from what is there: `identical` when a build
would change nothing. `world/atlas_report` lists the classes, what each array holds and costs, and the pieces no row
uses. An array is deleted and made anew, so its asset id changes: the build binds the arrays to its own materials
again, and nothing else should name them.

## Rain

The rain of `OTT Labs/Rain Streaks` is a tile of drops that wraps around whichever camera draws it. A drop ends on
the first surface on its slanted way down, read from two **stop maps** baked from the scene: a near area in fine
texels and a far one in coarse texels, each with a channel for the calm wind, the storm and the gale of the rain
material.

1. Make the rain settings: the material, the hierarchy paths of the rain renderers, where the mesh and the two maps
   are written, the two areas, and what stops no rain (shaders and whole root objects).
2. **OTT Labs > World Tools > Rain > Build Tile Mesh** (`world/rain_tile_mesh`), once, and again when the drop sets
   change.
3. **Use Tile On The Rain Renderers** (`world/rain_use_tile`), once.
4. **Bake Stop Maps** (`world/rain_stop_maps`) whenever geometry changed where rain falls.

`world/rain_probe {x, z}` answers where the rain stops over a place. `top` in the settings is the height the bake
looks down from: what lies above it stops no rain, which keeps a tall building from drying the ground far downwind.

## Rain exposure

A material with a wet layer makes everything it draws wet. What stands under a roof must not be: a washing machine
in a room, goods on a roofed stand. A mesh can keep the rain off its own faces (the atlas shader reads that from
the vertex colour) and a world can name dry volumes, but a room at street level is neither. So the scene itself is
asked.

- A **thing** is a renderer, or a LOD group with all its levels, that is drawn by one of the settings' wet
  materials or its dry twin. Its near level is sampled evenly over its area (`density` points a square metre,
  between `minSamples` and `maxSamples`).
- From just off each point the rain's ways are followed up: a straight one that counts for `straightWeight`, and
  `slantedWays` at `slant` degrees, each by how squarely its rain would strike the face. What stops a way is what
  stops the falling rain: the rain settings' list, near levels only, the thing itself included. A way is open
  when it meets nothing below the rain settings' `top`. The wetness and the rain agree by construction.
- A thing whose open share is under `dryBelow` is drawn by the **dry twin** of its material: the same material
  without the wet layer. Every other thing keeps the wet one.

**OTT Labs > World Tools > Rain Exposure > Scan** (`world/exposure_scan`) measures and answers per thing `open`
(the share of its rain that arrives), `roofed` (the share of its surface with another thing straight above it),
`others` (the share another thing stops) and `dry`, with the renderers an apply would change. **Apply**
(`world/exposure_apply`) also sets the materials. A renderer of a prefab instance is measured against its prefab's
materials: the twin is recorded as an override, an override left from an earlier form of a model is put right, and
a thing that is wet again loses its override. Both write the settings' report file, when one is named.

Run the apply after anything was placed or built anew, in the state the things stand in one by one: a mesh
combiner's cell is judged as one thing, and its open share is not that of its parts.

## Wet mask

`OTT Labs/Wet Facade` reads one mask a material: **R** moss, **G** how much of the rain reaches the texel, **B** how
early a floor floods, **A** how near a corner between floor and wall is. A black or missing mask is not neutral:
it says no rain arrives anywhere. **OTT Labs > World Tools > Wet Mask > Bake** (`world/wet_mask_bake`) makes the
mask of a set of surfaces from the scene. One settings asset a mask; a world with several names the asset.

- **Layout** (`mapping`): the surfaces' first or second uv set, or world x and z over an `area`, seen from above
  (a ground whose material turns its world position into the mask's uv). Seen from above, a texel belongs to the
  face that looks up, and of two to the higher. `onlyMaterials` keeps the parts of a mesh that read the mask.
- **G, exposure**: eight rain directions (the calm wind and the storm wind of the rain material, and six round the
  calm one) each get a height buffer in "rain space", where a drop's whole way is one cell: the highest point of
  what stops rain on that way. A texel is exposed to a direction when nothing on its way lies above it. What
  stops rain is the rain settings' list, near levels only, below their top. `cell` is the buffers' resolution:
  4 cm for a building, 8 cm for a street grid.
- **A, corners**: a floor texel looks round for a wall within `floorCorner`, a wall texel down for the floor
  within `wallFoot`; the nearer, the higher, squared. What makes corners is every solid near the surfaces, or what
  `cornerPaths` name; the scene's own colliders are not asked.
- **R, moss**: bumps at the sources of a JSON file (a plant's root, a leaf on a wall, a planter's foot; `down`
  stretches one downward, as water runs), out of the corners, and in patches on exposed ledges and walls, broken up
  by noise in world space.
- **B, puddles**: two noise fields in world space (pools every `poolPeriod` metres with a ragged outline), the
  corners, dried stains from a picture in the mask's layout, and the low spots of a JSON file; only on floors, and
  only where the rain arrives.

Bake again after the surfaces, what stands over them, the plants or the rain's wind changed. The answer always
compares the bake with the mask on disk (or the file named in `compare`), texel by texel on the surfaces, and
`{write: false}` writes nothing: that is the check of a mask made another way. `difference` writes a picture of
where the two disagree about the exposure. A mask path outside `Assets` is written as a plain file.

`world/wet_mask_probe {places: [[x, z], ...]}` answers why a place is dry: the point of the surfaces it lies on,
and for each rain direction whether its drop arrives, and if not, which renderer stops it and how far above.

## Weather preview

At runtime a world's weather driver sets the shader globals that the sky, the rain bands, the plants and the wet
surfaces read. In edit mode nobody does, and everything shows its default: heavy rain, a gusty wind, the usual
lightning, fog, normal traffic. **OTT Labs > World Tools > Weather Preview** (`world/weather_preview`) sets them for
a look or a render, as if the state had stood for long: by `level` (`off`, `light`, `heavy`, `storm`, with `storm`,
`fogOn` and `trafficLevel`) or by the channels' own numbers; `clear` returns to the default. Nothing is saved.
`world/weather_state` answers what the shaders see now. A lightning flash that a stopped play session left standing
is taken back whenever the editor returns to edit mode.

## Weather driver

At run time the weather is one UdonSharp behaviour, `OTTLabs.WorldTools.Udon.WorldWeather` (`Runtime/Udon`). It sets
the globals the package's shaders read (rain level, storm, fog, traffic, the lightning's flash), switches the rain's
streaks and the fog's sheets, strikes at random intervals while the storm is on, and plays the thunder. Nothing is
synced: every player has their own weather. It has no `Update`: delayed events only.

- **Set it** from another behaviour: `_SetRain(0..3)` (off, light, heavy, storm rain), `_SetStorm(bool)`,
  `_SetFog(bool)`, `_SetTraffic(0..1)`. Read `Rain`, `Storm`, `Fog`, `TrafficDensity`.
- **Follow it**: a behaviour listed under `listeners` gets the event `_OnWeather` when the rain or the storm changes,
  `_OnTraffic` when the traffic's density changes, and `_OnThunder` when thunder is due (`ThunderNear`,
  `ThunderStrength` say which). With `listenersPlayThunder` the thunder is the listeners' to play; without a listener
  it plays through the driver's own source.
- **The flash is safe**: one peak that only decays, and no flash starts within a second of the one before,
  whatever asked for it. The thunder of a strike whose flash was left out still plays.

**OTT Labs > World Tools > Weather Driver > Set Up** (`world/weather_driver`) puts the behaviour on the object the
weather settings name (made when missing) and fills it: how the world starts, the rain's renderers (the first two
of the rain settings) with the winds and speeds of the rain material, the fog's sheets, the lightning's light, the
thunder's source and takes, the listeners, and the two quality globals (`_UdonDepthOff`, `_UdonQuality`). `{write:
false}` names the values that differ. Run it again after any of those objects was made anew.

## Vertex AO

A lightmapped surface has its contact shade from the bake. What is lit by light volumes or probes sees only their
coarse cells: its insides, its undersides and the corners where it meets a wall stay as bright as its open faces. The
vertex AO traces a hemisphere of rays at every vertex against the scene's solid geometry and writes the result into
the alpha of the vertex colour. The Standard LV family and `Wet Metal` multiply their occlusion by it, scaled by the
material's `_VertexAO`.

- **Targets**: active mesh renderers without a lightmap, on the settings' shaders, that nothing moves (a rigid body,
  an animator, a pickup, object sync, a property block), that the settings do not list as moved, and whose mesh is
  not moved by its vertex shader. `world/vertex_ao_report` lists how many, and why the others are not.
- **What moves**: a leaf a script swings, a thing it shows and hides. The shade baked on it would travel with it and
  the shade it casts would stay where it stood, so it takes no AO and casts none. The tool reads no script to find
  such things: they are listed in the settings' `movedPaths`, each with everything under it, and that list is the
  decision of what gets AO. To decide from, the report names the scene objects that a serialized field of an
  UdonSharp behaviour points at and that take AO without a decision: `movedPaths` for what moves, `stillPaths` for
  what stands. Decide them before an upload.
- **Casters**: the opaque submeshes of everything near a target, lightmapped architecture included. A level of detail
  is shaded by its own level only.
- **Refinement**: props are low in polygons, so the bake adds vertices where the shade bends: an edge is split where
  the shade at its middle differs from the blend of its ends. `growth` and the `budgets` of the settings keep a mesh
  from growing without end; thin steel and far levels of detail need a budget.
- **What is written**: a model placed once gets a copy of its mesh. A model placed more than once shares one mesh
  among its placements, refined for all of them, and each placement carries its own shade in a colour stream of four
  bytes a vertex. Everything goes into the settings' mesh folder; the records file names every renderer and its
  source mesh.

1. Make the vertex AO settings: the mesh folder, the records file, the numbers of the shade, which renderers take it
   (`maxShared`, `alwaysModels`, `areas`), what moves (`movedPaths`) and budgets.
2. **OTT Labs > World Tools > Vertex AO > Bake And Apply** (`world/vertex_ao_apply`) after a lighting bake, and again
   whenever what stands near the targets changed. It runs for minutes in a large scene. A mesh combiner must be
   reverted first: it draws its outputs in place of the sources.
3. **Revert** (`world/vertex_ao_revert`) before anything rebuilds the models the AO was baked on: a copy would outlive
   its model.

`world/vertex_ao_apply {write: false}` bakes without changing anything and answers how the result differs from what
is applied: `identical` when nothing near the targets changed since.

## Light volumes

A lightmapper bakes every voxel of a light volume like a light probe. The voxels inside furniture, walls and slabs
come out black, or lit by a lamp hidden in a slot, and the trilinear lookup pulls them into the surfaces beside
them: a dark blotch on the end of a counter, a wall that darkens what stands against it.
**OTT Labs > World Tools > Light Volumes > Refill** (`world/light_volumes_refill`) gives every such voxel the light
of the air on the sides it is near, and writes the result into the lightmapper's volume textures in place. It works
on VRC Light Volumes baked with Bakery (readable half-float textures).

- **Which voxels**: inside a solid (four of its six axis rays hit a back face first), in a hollow of one piece of
  furniture (`cavity` is the length up to which a hollow counts), or inside a closed shell the settings name. The
  solids are the active opaque mesh renderers, without light meshes and what is tagged EditorOnly.
- **Where the light comes from**: along each axis the first valid voxel past the first surface, nearer surfaces
  weighing more; what is left takes the mean of its refilled neighbours in `passes` more rounds.
- **Rooms**: a voxel that only the outside reads never takes its light from inside a room, so a roof does not glow
  with the room under it. The rooms are boxes of the settings, or of a JSON file the settings name.
- **Plants**: a plant is a shadow caster and darkens the free-air voxels its own leaves read. Where they are darker
  than the free air around the plant they take that air's light; a voxel that is as bright keeps its own.

**Set Up The Volumes** (`world/light_volumes_setup`) makes the volumes themselves from the settings' boxes (`volumes`,
or a JSON file `{volumes: [{name, min, max, voxelsPerUnit, weight}]}`): one set-up object in Bakery mode, under it a
volume a box with adaptive resolution, each with the volume Bakery bakes it through, and the weights that decide
which volume is read where two overlap (a finer volume in a coarse one gets the higher weight). Objects that stand
are kept and get their values back; a volume the settings no longer name is removed. A scene that is as the
settings say is not touched, and `{write: false}` lists what differs. The volumes hold light after a full bake.

Run the refill after every bake of the volumes. Valid voxels never change, so a second run writes nothing.
`world/light_volumes_refill {write: false}` answers how many voxels differ from what the textures hold, and where
the largest differences are. The answer is that of the scene as it stands: what counts as one solid decides the
hollows, so compare in the state the refill was written in (a mesh combiner reverted, if the bake reverts it);
`world/light_volumes_report` counts the voxels by the solid they lie in; `world/light_volumes_voxel {x, y, z}`
explains one voxel. The shaders in the editor follow a repacked atlas only after a domain reload.

### Light probes only where the volumes do not reach

The light volume shader code mixes a renderer's light probe sample in only outside every volume, and in the soft
edge of a volume that no second volume covers (`LightProbesBlending`; with `SharpBounds` a lone volume's edge is the
volume's own). A renderer whose every vertex the volumes light alone needs no probe sample: with its probes off it
batches with its neighbours.

- `world/light_volumes_coverage` answers that question: `{x, y, z}` for a point (the part of the probe sample in its
  light, 0 where the volumes light it alone), `{path}` for a renderer (the same at up to 400 of its vertices, the
  probe setting it needs and the one it has).
- **Light Volumes > Light Probes Only Where Needed** (`world/light_volumes_probes`) sets it on the active scene:
  every mesh renderer without a lightmap that ships. Under the settings' `probePaths` the setting is the tool's
  alone (off or on, whatever it was): name the groups whose renderers a tool places, so one that moved out of a
  volume gets its probes back. Elsewhere it only switches off renderers that read probes; what a builder switched
  off on purpose stays off. On a prefab instance the value is recorded as an override, and an override that says
  what the prefab says is dropped. `{write: false}` changes nothing and lists what would change.
- A builder that makes renderers asks while it builds:
  `renderer.lightProbeUsage = OTTLabs.WorldTools.LightVolumeCoverage.Usage(renderer);` (`Share(point)`,
  `Share(bounds)` and `AtVertices(renderer)` give the numbers). It reads the set-up of the active scene again when
  its last read is older than five seconds; a pass over many renderers calls `Read()` first.

### Shaders that read no volume

**Light Volumes > Shaders That Read No Volume** (`world/light_volumes_shaders`) lists every shader on a renderer of
the loaded scenes that ships, with its uses on lightmapped renderers, on renderers with probes and on renderers
with their probes off, and where its ambient light comes from:

| `light` | Means |
|---|---|
| `volumes` | The shader includes `LightVolumes.cginc`, itself or through an include |
| `own` | The settings' `ownLight` name it: it glows or has a set colour, a volume has nothing to give it |
| `lightmap` | Every renderer it is on has a lightmap, or takes one at the next bake |
| `flat ambient` | The settings' `flatAmbient` name it, and it is on renderers with their probes off only |
| `none` | A finding: it is lit by one light probe a renderer, or by the flat ambient colour |

`clean` is false with a shader of the last kind (`withoutLightVolumes`) or with a material whose `_LightVolumes`
switch is off (`switchedOffOn`). Use it as a gate before a build. A new shader that glows by itself goes into
`ownLight` with its reason; anything else that fails gets the volumes.

## Light probes

A probe calculation (Magic Light Probes) takes a collider for solid only when its object is static for the bake and
on a layer of its mask, and it switches off every renderer that is not static while it runs. Furniture lit by
probes, static pieces on other layers and objects whose collider is off are free space to it: they get probes
inside them, and a lightmapper bakes those black. Its probes near surfaces, in corners and on edges are never
checked against geometry at all.

0. **Set Up The Probe Groups** (`world/probes_setup {volumes, lightMeshes}`): one group a place, made as the tool's manager window
   makes it, standing in the middle of the place's box with its volume the box's size. Its spacing is the place's, corner probes stand
   at `cornerSpacingShare` of it (no nearer than `cornerSpacingLeast`), its collision mask is the settings' `solidLayers`, and every
   other value is one of the settings' `groupValues` (the tool's Simple workflow, probes in the free volume and near geometry). A group
   made by code has never been drawn by the tool's inspector, which is what hands a group its compute shaders and its work folder:
   the step hands them over from `toolFolder`, and clears the marks a calculation that died leaves in the scene, after which the tool
   refuses the next one. A group the list does not name is removed, the tool's own root (`toolsRoot`) is tagged EditorOnly. The places
   are `volumes` (`[{name, min, max, spacing}]`), or the `probeVolumes` of the settings' area file when each carries a name and a
   spacing. `lightMeshes: true` gives every Bakery light mesh its trace points anew, which makes new objects at every call. A group
   that is so already is not touched; `{write: false}` lists what differs. A group that is made anew starts with the tool's own
   record of an uncalculated group.
1. **Light Probes > Make Solid Proxies** (`world/probes_prepare`): a proxy collider for every opaque renderer the
   calculation would not see (the solids are those of the light volume refill: active, opaque, no light mesh,
   nothing tagged EditorOnly), under one root that is never saved with the scene. Nothing on the real objects
   changes.
2. Calculate the probes.
3. **Remove Solid Proxies** (`world/probes_restore`): the proxies go, and the physics switch for back faces returns
   to the project's value (the calculation leaves it on).
4. **Clean** (`world/probes_clean`): the probes of the settings' group that sit inside closed geometry (four or more
   of the six axis rays meet a back face first), inside a closed shell the settings name (a shaft nobody enters:
   from inside, its walls face the probe), or within `lightRadius` of a mesh that emits into the bake are removed.
   `{write: false}` changes nothing and lists what would go, with the solid or the lamp each probe goes for
   (`list` sets how many entries the answer holds).

The settings name the group (a part of its name), the boxes probes are calculated in (`area`, or a JSON file
`{probeVolumes: [{min, max}]}`), the calculation's layer mask, the closed shells and the radius round a light mesh.
Solids count in the box round those boxes and the group's probes, `margin` metres wider on every side.

## Lightmaps

Bakery lightmap groups whose texels come out square and as dense as each group needs, and two checks that run
before a bake instead of being found on a wall after it. Bakery is reached by name; the package compiles without it.

- `world/lightmap_groups {groups: [{name, members}]}`: for every group an asset in the settings' folder and a
  selector on every member (a hierarchy path or a renderer's instance id). One object keeps its own lightmap UVs,
  at the smallest size whose texels reach the group's aim. Several are packed, at the smallest size that reaches
  the aim when `packedShare` of the lightmap holds surface, by Bakery's own packer unless xatlas gives finer texels
  in their coarser direction by `xatlasGain`. Both packers are predicted as Bakery runs them. The packer is always
  set and never left to Auto: xatlas stretches the packed atlas onto the square, one factor an axis, so a group
  whose atlas is not square gets stretched texels. A group may give `size` and `packing` itself. Whether a renderer
  takes a lightmap at all is set before the call; nothing else on it is changed. Without `groups`, **Lightmaps >
  Size The Scene's Groups Again** sizes the groups the scene's selectors give, each on the asset it has. `prune`
  deletes the group assets of the folder that the call does not name; `write: false` changes nothing.
- **Check: Texels Two Places Share** (`world/lightmap_overlaps`): every lightmapped renderer is rasterised at its
  lightmap's own size, a renderer the next bake lightmaps for the first time on its whole UV square, and the texels
  two of its charts both cover are counted; the answer names the pairs of charts by their place in the world. Where
  two charts share texels the bake writes one light for both. Overlaps between renderers are the packer's to avoid.
- **Check: Texels Of The Next Bake / Of The Last Bake** (`world/lightmap_texels`, `baked`): for every member of
  every group, the texels a metre along a texel's longer side and how much taller than wide a texel is, predicted
  and baked. A fault is a texel longer one way than `squareWithin`, or a member below `densityShare` of its group's
  aim. Bakery's own packer stretches too, when an object is longer than the square: give such an object a group of
  its own.
- `world/lightmap_replay {paths, size}`: both packers on the lightmapped renderers under some objects, beside the
  scale and offset of the last bake: how the prediction is checked against a bake.

The settings name the folder of the group assets, the prefix of their names, the texels a metre each group aims at,
and the measures above. While another scene is the active one the editor shows no lightmap of the world, and every
member counts as not baked.

## Bake

A lightmap bake is more than Bakery's render: checks that must hold before it, proof that it wrote its files, and
everything Bakery does not do afterwards. **OTT Labs > World Tools > Bake > Run A Full Bake** (`world/bake_run`)
runs all of it as one editor pipeline of the OTT Labs MCP server, which that package must be installed for. The
pipeline runs in the editor, survives the domain reloads on its way, and `pipeline/status {id}` says where it is.
Do not touch the editor while a bake runs.

1. Not in play mode, no bake running.
2. The world's `before` steps: what must be undone so the bake sees the source objects (a mesh combiner reverted:
   Bakery skips what is tagged EditorOnly).
3. `world/lightmap_overlaps`: no lightmap texel shared by two places.
4. The world's `setUp` steps: its lights, lightmap groups, volumes.
5. `world/lightmap_texels`: the texels of the next bake near square and dense enough.
6. Bakery's lights clamped to `lightSamples`, the scene saved, the bake started and waited for.
7. `world/bake_verify`: every lightmap file the scene shows was written since the run began, and the log holds no
   launch failure. "Rendering finished" alone proves nothing.
8. The light volume atlas: VRC Light Volumes packs it after a bake by itself, some editor ticks later, and a busy
   editor can lose that; it is packed again when the file is older than the lightmaps. Then
   `world/light_volumes_refill`.
9. A domain reload: the editor's light volume globals follow a new atlas only then.
10. The reflection probes, the world's `afterBake` steps, `world/vertex_ao_apply`, the world's `last` steps (what
    `before` undid, applied again).
11. The scene saved, and `world/lightmap_texels {baked: true}`.

The run stops at the first step that fails. Nothing is saved after a bake that did not write its lightmaps: open
the saved scene again then. After the cause is mended, `pipeline/resume {id}` continues at the step that failed;
**Run The Follow-Up Of A Bake** (`followUpOnly`) runs steps 8 to 11 for a bake that is through. **Show The Steps Of
A Bake** (`dryRun`) validates the chain and answers its steps without running one.

A world's own steps are entries of the bake settings, each one step of a pipeline as JSON:
`{"name": "props back", "invoke": "MyWorld.Combiner.Revert", "expectContains": "reverted"}` calls a public static
editor method and stops the run when its answer does not hold the text; `{"call": "endpoint", "body": {...},
"expect": {...}}` calls an endpoint.

**Give Bakery The Settings' Values** (`world/bake_settings`) writes the fields of the scene's Bakery storage that
the settings list (`renderSettingsBounces`, `renderSettingsGISamples` and the like; a field that is not listed
keeps its value), and Bakery's record of what the graphics card runs when the card's name contains the settings'
text: a bake started without Bakery's dialogs does not find that out by itself. A scene that holds the values is
not touched; `{write: false}` lists what differs. A world's `setUp` step calls it.

## Occlusion

Umbra's occlusion culling hides what a wall covers. It also hides what is in plain view when it is fed open meshes,
and a bake goes stale without a sign when the scene changes. The tool sets what a bake reads by one rule, says when
a bake no longer fits the scene, and looks for what a bake hides wrongly.

- **Set Flags, Area And Values** (`world/occlusion_prepare`): every renderer of the active scene takes its
  occlusion flags by the settings. Occluders are what the rules name (`prefix`: what the hierarchy path begins
  with; `only`: the rest of the path is one of these; `notEnding`), and only with solid materials
  (`solidBelowQueue`). Name closed architecture: room shells, walls, floors. A detail on a wall hides nothing the
  wall does not hide, and an open mesh is solid for Umbra from its invisible side too. Occludees are what carried
  the flag before; a renderer `hugeFrom` metres long or longer (a horizon, a far city) loses both flags. The
  Occlusion Area, a root object tagged EditorOnly, spans the volume eyes can be in, and Umbra's three values are
  the settings'. A scene that is so already is not touched; **Compare Flags, Area And Values With The Settings**
  (`{write: false}`) lists what differs.
  A renderer without the occludee flag is not exempt from culling: while the world runs, Unity tests its box
  against the occluders (Dynamic Occlusion, on by default). What `neverCulled` names (what the hierarchy path
  begins with) loses the occludee flag and has that test switched off. Name what is seen through an opening the
  occluders' meshes do not have, such as a hole in a floor that is made in the stencil while the floor's mesh is
  whole, and a merged mesh that lies along the occluders' walls. An occluder named there keeps occluding. A name
  taken off the list does not switch the test back on.
  Where one sees through an occluder whose mesh is whole, the bake holds everything behind it for hidden, from
  both sides. `openings` names such places as boxes of world space, each spanning the opening and the occluder's
  thickness there. An occluder with faces in a box gets a stand-in: a copy of its mesh in world space without what
  lies in the boxes, a mesh asset in `standInFolder` on an object under the root `standInRoot` that is tagged
  EditorOnly, carries Occluder Static alone and is drawn by a material that draws nothing
  (`Hidden/OTT Labs/Occluder Stand-in`). The occluder itself keeps its occludee flag and stops occluding. A face
  that lies in a wall of a box, such as the side of a shaft, stays: a box is cut a millimetre smaller than given.
  The step's answer lists each stand-in with the area it opens, which is the opening's own area when one sheet
  covers it. A stand-in is rebuilt when its occluder's mesh or the boxes change, and removed when no box needs it;
  its mesh is part of the fingerprint.
- **Say Whether The Bake Is Current** (`world/occlusion_state`): `missing` when the saved scene points at no baked
  data, `stale` when the scene is not what the recorded bake read, `current` otherwise. The fingerprint is a hash
  of every drawn renderer with an occlusion flag (path, flags, bounds to the centimetre), the areas and Umbra's
  values, all as the scene holds them; the settings' `recordPath` names the JSON file with the one of the last
  bake. The scene file decides whether data is there: after a save the editor's own count of the data reads 0.
- **Bake** (`world/occlusion_bake`): the prepare step, a save, Umbra's computation, a second save, the proof that
  the saved scene points at data this bake wrote, and the record with the bake's fingerprint.
- `world/occlusion_scan {poses | posesPath, from, count, record}`: the false-cull scan. A world gives the poses,
  since only it knows where its players stand: along a route, at spots in every room. Give each spot looking down
  and up as well as level: a level view never looks into a hole in the floor or up a wall. What opens while the
  world runs (a hatch, a lid) is scanned open too, from the eyes that look in; an eye below an opening has to
  stand somewhere, in the opening's own column or in a room, since beside a shaft there is ground, and an eye there
  sees the world from behind without `world/occlusion_inside` taking it for an eye in a wall. A call takes a slice of at
  most 400 poses and answers `next` and `done`: call again from `next` until done. Small views (`scanWidth` x
  `scanHeight`) are rendered with culling off and on by the OTT Labs MCP server's `audit/false_culls`, which must
  be installed. A view that differs is a hit and proves little: rain, water and flames move between two renders,
  and the number of hits changes from run to run. Every hit is rendered again three times at one shader time
  (`holdTime`), off, on, off, with the settings' `hideWhenConfirming` hidden; a pixel counts where the two renders
  without culling agree and the one with it differs from both, and `minPixels` such pixels confirm a false cull.
  With `record` the outcome joins the bake's record: a call from pose 0 starts the tally anew, `about` (or the
  poses file's `about`) is kept beside it, and nothing is recorded while the scene is not what the bake read.
- `world/occlusion_inside {eyes}`: 26 rays from each eye against the occluders, back faces hit, and the share of
  them that meets a back face first. Above the settings' `insideLimit` the eye stands in a wall, in a pier or
  under a floor. From there the screen shows the rooms around through their back faces, and a bake hides them
  rightly: leave such spots out of a scan. Where two occluders meet in one edge a ray meets a face of each at the
  same distance; a back face is first only when no front face lies as near.
- `world/occlusion_blockers {eye, box}`, for a confirmed false cull: rays from the eye to vertices of every
  renderer in the box that is no occluder itself, against the occluders. An occluder met at a back face first is
  seen from behind there: not drawn on the screen, yet solid for the bake. `openEdges` counts the edges of its
  mesh with one face only.

Views for a scan are rendered with a near plane of 0.05 m, as VRChat's camera has: with a wider one a wall near
the eye is clipped on the screen while the bake keeps it. A grid of spots on whole or half metres can lie on the
corners of Umbra's view cells, where an answer flips between cells: shift it by some centimetres.

## Never seen

What no player ever sees costs download and draw time for nothing. `world/seen_scan` says what that is.

At every spot it is given, six square views are rendered, a cube round the eye. In them every judged thing draws
its own number, every other opaque thing draws black and hides what is behind it, and what is cut out or
see-through hides nothing. For each thing the answer and the `report` file hold: from how many spots it shows, its
most pixels in one view, the spot and the view (north, south, east, west, up, down) where that is, its pixels in
all, and how much draws it (`drawn`: renderers, or faces of a part). A thing that is never seen is a candidate to
remove; one seen by a handful of pixels is worth a look from its best spot.

Three ways to say what is judged, in any mix:

- `things: [{name, paths}]`: every mesh renderer under the paths draws the thing's number.
- `under: [paths]`: every LOD group below is a thing, and every mesh renderer that belongs to no LOD group.
- `parts: [{renderer, submesh, things: [{name, rect: [x0, z0, x1, z1]}]}]`: the faces of one mesh, for a mesh that
  holds many buildings. A thing's footprint is a rectangle on the ground, also as `{centre: [x, z], half: [x, z],
  yaw}` when it is turned. A face belongs to the footprint that the point 5 cm behind its centre lies over (`behind`):
  a wall stands on the edge of its footprint, and on a neighbour's where two buildings touch. Where several
  footprints hold the point the smallest takes the face, where none does the nearest. Every face gets corners of
  its own, so no number blends into a neighbour's.

In doubt a thing counts as seen:

- Of a LOD group the nearest level is drawn.
- What moves must be named, since the views draw it where it rests: `hidesNothing` (paths) and `movingShaders`
  (parts of shader names) take renderers out of the views.
- The spots are the caller's: eye positions along the routes and in the rooms, as dense as the world's players
  move, none of them inside a wall (`world/occlusion_inside`). A spot nobody thought of is a view nobody judged.

A view counts the pixels whose centres a thing covers: a face of 1 m2 at 10 m is 12 x 12 pixels of a 256 pixel
view. `size` sets the view's width; `picture` writes the six views of the first spot side by side, every number in
a colour of its own, black what hides, grey what is empty. **OTT Labs > World Tools > Never Seen > Judge The
Selection From The Scene View** runs it for the selected objects from the Scene view's eye.

The scene is left as it was: the judged renderers are switched off while their numbered copies stand in for them,
and switched on again.

## Size

A world's download is its bundle file, and the SDK refuses a bundle over its limit. The editor's report of a build
says what the bundle holds, uncompressed; what a part costs in the download shows only when the part is compressed
alone.

- **Report The Last Build** (`world/build_report {out}`): every packed asset of the last build with its
  uncompressed bytes, summed by type and by asset, and the shaders by size. With `out` it writes `report.txt` and
  `assets.tsv` (bytes, types, path; largest first) into that folder: keep one folder a build. Ask right after the
  build, since any later build of asset bundles replaces the editor's report.
- `world/size_compare {old, new}`: two builds' `assets.tsv`: what grew, shrank, came and went.
- `world/size_groups {tsv, out}`: the settings' groups sort a build's assets by type and a part of the path, first
  match first; each group is built alone as a bundle with the build's compression, and the file's size is its
  share of the download. Uncompressed sizes say little: a flat map packs to nearly nothing, a noisy one hardly at
  all. The shares add up to more than the world's bundle, which stores once what the groups repeat. Shaders,
  materials and scenes are left out. The editor's report of the last build is kept through the trial.
- **Show The SDK's Size Limits** (`world/size_limits`): the limits as the installed SDK holds them.
- `world/renderer_inventory {out}`: every renderer of the active scene as a line: whether it ships, its static
  flags, lightmap, probes, shadows, LOD level, mesh, vertices, triangles and slots. Two inventories of two states
  of a scene are compared with any diff tool.

## Release gate

**OTT Labs > World Tools > Release Gate > Ask The Gate** (`world/release_gate`) answers four lists: errors, which
stop a test build; warnings; upload blockers, which stop a public upload and no test build; and notes. It changes
nothing. It asks the OTT Labs MCP server, which must be installed, and takes as long as its audits: minutes in a
large world.

1. The editor: not in play mode, not compiling, no compile errors, the settings' scene open.
2. The settings' `checksBefore`.
3. Shaders with errors; the VRChat SDK found, and its validation.
4. Every finding of the settings' `audits`, by its own severity. A finding a waiver names is a note with the
   waiver's reason; the others make a line a rule: how many, and the first of them.
5. The settings' `checksAfter`.
6. The GPU memory of what the scene references.

**Every finding is read.** One answer of an audit lists its 1,000 highest-ranked findings, and a scene of some size
has more of one harmless kind than that: what ranks below is then never seen, and a gate that judges the answer
alone passes whatever hides there. Where an audit holds findings back, the gate asks it again object by object,
from the scene's roots down into each object whose answer is still cut, as far as names tell objects apart, and
judges all of them together. What it still could not read it says: as a note when only warnings are left, as an
error when an error-level finding is among them.

A **waiver** names rules and, to narrow it, a part or the beginning of the finding's path, a part of its message or
a regular expression for it, or the readers a finding may list, and says why the finding is no fault in this world.
Try a waiver's pattern against the message of every rule it names: an audit words its rules differently.

A **check** is a JSON object of the settings: what to ask, and cases.

```json
{ "name": "the merged props", "invoke": "MyWorld.Combiner.State",
  "cases": [ { "when": { "startsWith": "stale" }, "level": "warning", "message": "the merged props are stale ({value})" },
             { "when": {}, "level": "note", "message": "merged props: {value}" } ] }
{ "name": "the occlusion bake", "call": "world/occlusion_state", "field": "state",
  "cases": [ { "when": { "equals": "missing" }, "level": "blocker", "message": "no occlusion culling data" } ] }
```

`invoke` calls a public static editor method and reads its answer as text; `call` asks an endpoint (`body`) and
reads one field of its answer (`field`, a path such as `namedByBehaviours.undecided`). `firstLine` keeps the first
line of the answer. The first case whose conditions all hold (`equals`, `notEquals`, `contains`, `notContains`,
`startsWith`, `notStartsWith`) adds its message to the list of its level (`error`, `warning`, `blocker`, `note`);
`{value}` is the answer and `{a.b}` a field of an endpoint's answer. A check that cannot be asked is an error, unless
a case takes its answer, which then begins with `ERROR`. A check that is no JSON, or names no such level, refuses the
gate.

## Static combine

Many placed props on the same few materials are as many draw calls. **OTT Labs > World Tools > Static Combine** merges them by cells and can put
every one back.

- The settings asset names the groups: an object the renderers lie under (`under`), parts of the path that take a renderer in or keep it out
  (`include`, `exclude`), the grid (`cell` x `layer` x `cell` metres), the least number of placements that make a cell (`minMembers`), and `sizes`
  that keep small things and large ones in cells of their own, so that a cell changes its level of detail where each of its placements would.
- A member is an enabled, probe-lit mesh renderer whose materials are all on the settings' `shaders`, with none of the settings' `movers` on it
  or above, held by no script, no light mesh, without a property block; and a placement merges whole or not at all (every level of its LOD group
  qualifies).
- A cell holds the placements of one grid cell that draw alike: probe and shadow settings, layer, the strongest reflection probe. A merged
  renderer samples its light probes and blends its reflection probes once, for its own bounds, so a placement stays in a cell only where that
  changes nothing one sees: the probes' share in its light (by the light volumes' coverage) times the change of ambient stays within 12 % of its
  own, and the blend of reflection probes within 0.1. The rest keep their renderers.
- **Merge The Props** (`world/combine_apply`): a cell becomes one LOD group under `outRoot` whose level n is one mesh of every placement's level
  n, a submesh a material; it leaves a level only where its last placement would. The sources' renderers and LOD groups go off, and an object that
  holds nothing else is tagged EditorOnly, so that no build carries it. The meshes lie in `meshFolder`, named by a hash of what they hold: an
  existing one is reused and never written over, and the ones no cell uses are deleted. `recordPath` takes what was done.
- **Put The Props Back** (`world/combine_revert`): by the record, each source as it was, prefab overrides too; the merged objects go. Whatever
  reads the placed props runs reverted: a lightmap bake that skips EditorOnly objects, a tool that reads the sources.
- **Say What Would Merge** (`world/combine_plan`) lists what was skipped and why and each group's cells, and changes nothing.
  `world/combine_state` answers `not combined`, `combined`, or `stale: ...` when a recorded source is gone or drawn again or a merged object is
  gone. `world/combine_inspect {what, fragment, tolerance}` gives a text: `probes` (what lights a source and its cell), `coverage` (how the
  renderers without a lightmap take their light), `lod_heights`, `lod_reference` (LOD groups whose reference point lies away from their
  renderers), `cell_lod` (a merged cell's levels against its sources').

## Diet

What a build carries without need, and one check that belongs before a build. **OTT Labs > World Tools > Diet**.

- **Mark Those Meshes Not Readable** (`world/diet_meshes`): the mesh assets (`.asset` files) in the settings' `meshFolders` are marked not
  readable where nothing needs them readable. A build stores such a mesh's normals, tangents and uv0, uv2 and uv3 at half precision and keeps
  no second copy of it in memory. Left readable: a mesh that a MeshCollider of the open scene uses, and a mesh whose uv0, uv2 or uv3 reach
  beyond `halfUvLimit` (8 by default: further out a half float no longer holds a texel). Editor code reads a mesh that is not readable all the
  same, and tools that write meshes write them readable, so the step belongs right before a build; a world can call it from a build callback.
  `{write: false}` counts.
- **Set Them To The Kaiser Filter** (`world/diet_mips`): the textures under Assets that the open scene uses, have mipmaps and make them with the
  Box filter are set to Kaiser and imported again, which the VRChat SDK asks for. `{write: false}` lists them.
- `world/shader_variants {shader, sets}` compiles a shader's variants as a Windows build does (Direct3D 11), every pass, vertex and fragment,
  for each keyword set (`|` between sets, a space between keywords, an empty set for none). An error in a variant the editor never drew shows
  only in a build's log, where that variant then draws the error shader. A set that does not compile fails in both stages.

## Build and upload

**OTT Labs > World Tools > Build**. The settings asset names the world's scene, what VRChat is told about the world (for a new one its name,
description, picture, capacity and tags; at every upload the AI usage disclosure and its details text) and two record files.

- **Start A Local Test Build** (`world/test_build_start`): the VRChat SDK's own build of the open scene. No client is launched and nothing is
  uploaded. It is refused in play mode, while a build runs, with another scene open than the settings', with unsaved changes, and while the SDK
  panel has no builder (it must be logged in; the tools never handle credentials). The call answers at once and the editor is then blocked while
  the SDK builds: wait for the bundle file, then ask `world/test_build_status` (`idle`, `building`, `done` with the bundle's path, `failed` with
  the SDK's message).
- The record of builds (`buildsFile`) is a world's to write, after its release gate: a JSON list whose entries have `stamp`, `commit`, `sha256`,
  `mb`, `errors`, `upload_blockers` and `shader_errors_after_build`. It ties a bundle to the gate that ran before it.
- **Say What An Upload Would Send** (`world/upload_plan`) is read-only: nothing is uploaded and VRChat is not asked. It checks the AI usage
  disclosure, the open scene, the scene's one PipelineManager, and the SDK's last build of this editor session against the record of builds:
  the bundle must stand there by its SHA-256, without gate errors and without shader errors after the build. For a new world it checks the
  name, the picture and the capacity.
- **Upload World...** is a menu item and nothing else: no endpoint starts an upload, so a person does. It runs the same checks, asks VRChat
  for the world, refuses another account's world and a public world while the build has upload blockers, shows what it will send and waits for
  a click. It saves a changed AI usage disclosure to the world first, sends the SDK's last build, saves the scene when a new world got its ID,
  and appends a line to the uploads' record (`uploadsFile`) however it ends.
- What touches the VRChat SDK lies in an assembly of its own (`OttLabs.WorldTools.Sdk.Editor`), compiled where the Worlds SDK is 3.11.0-beta.3
  or newer. Elsewhere the three endpoints answer that it is missing, and every other tool works.

## Light meshes

A strip of light, a neon tube or a lit sign is a Bakery light mesh here: ONE renderer that holds only the emitting faces, a `Bakery/Light`
material, a `BakeryLightMesh`, no lightmap group, and an MLP Light so that Magic Light Probes traces from the mesh itself. An emissive face on
a lit material would enter the bake only through the bounce (noisy for thin strips), need lightmap space and be multiplied by the scene's
emissive boost.

- A world's builders call `OTTLabs.WorldTools.LightMeshes` for the light meshes they make: `Configure(object, colour, intensity,
  materialIntensity)`, `ConfigurePane(object, colour, intensity, cutoff, picture)`, `LightMaterial(material, colour, intensity, force)`,
  `InitMLP(object)`. `world/light_mesh_configure`, `world/light_mesh_pane` and `world/light_mesh_mlp` are the same steps for one object by
  its path.
- **Configure**: the lightmap group selector goes; the static flags are Contribute GI, Occludee, Batching and Reflection Probe; every
  material goes to `Bakery/Light`, and what a lit shader left on it is cleared each time (Bakery exports emission for every material whose
  keywords hold `_EMISSION`, so a stale keyword makes the mesh shine twice). The light's colour and intensity are written when the
  `BakeryLightMesh` is made and kept afterwards, since they are tuned in the inspector; the samples are capped after every call
  (`LightMeshes.MaxSamples`, 256; a new one gets `SamplesFar` 128 and `SamplesNear` 64).
- **A pane** that shines by its own picture becomes the light it gives a bake: a light mesh with the picture as its texture, on the renderer
  as it is. Its material is not touched and it is not made static, so it is no geometry of the bake and its glow counts once.
- **The MLP Light** is built as Magic Light Probes' inspector builds it: the volume that contains the object, that volume's first collision
  layer, Mesh, accurate trace, and trace points at the mesh's unique vertices, thinned. Without them the light is traced as one point at the
  world's origin.
- **List The Scene's Light Meshes** (`world/light_meshes {filter}`), `world/lights_in_box {box}` (point lights, light meshes and emissive
  renderers in a room) and `world/light_probe_at {position, nearest}` are for looking.
- Bakery and Magic Light Probes are reached by name: the package compiles without them, and a call says when one is missing.

## Sky and reflections

**OTT Labs > World Tools > Sky And Reflections**. The settings asset names the sky material, the cubemap its reflection is baked into, the
scene's fog, and who is told the sky's brightness at the horizon.

- **Put The Sky On The Scene** (`world/sky_apply`): the skybox material, the fog (exponential squared, `fogDensity`, the colour of the sky
  material's `hazeProperty` times `fogOfHaze`), the main camera clearing to the skybox, and the sky's cubemap as the scene's custom
  reflection at intensity 1. The reflection is baked first when it is missing or stale. A scene that is so already is not touched.
  **Compare The Scene With The Sky Settings** (`write: false`) changes nothing and lists what differs.
- **Bake The Sky's Reflection** (`world/sky_bake {size, to}`): six faces from `eyeHeight` over the origin with nothing but the skybox drawn,
  into a half-float cubemap with mipmaps. The settings' `bakeGlobals` are shader globals held at a value meanwhile and set to 0 after, for a
  sky without what moves (a flash, a cloud time that stands still). `Camera.RenderToCubemap` leaves display-encoded numbers in such a cubemap
  while a reflection is read as linear light: with `storedEncoded` on, the bake converts them. Measure before turning it off: the top
  face's mean against the sky's colour straight up.
- The cubemap asset is made anew at every bake, never written in place: a cubemap in use as the scene's reflection would leave every metal
  black until the scene is loaded again. The asset keeps its GUID, and `world/sky_apply` puts the new object on the scene.
- **The horizon**: the mean luminance of the four side faces goes to `horizonProperty` of the settings' `horizonMaterials` and to
  `horizonFile`, so that what fades into the sky (towers in haze) fades into what is behind it. A bake `to` another asset path is a trial
  and tells nobody.
- **Stale**: a bake leaves a hash of what it read in the cubemap's meta file: the sky material with every value, and the size, the eye
  height, `storedEncoded` and the globals of the settings. The cubemap is stale when they are no longer what was baked. A cubemap without
  that record goes by the two files' times, which a checkout can turn round. **Say What The Reflection Holds** (`world/sky_state {of}`)
  answers how it was judged, each face's mean colour, the horizon, a hash of every pixel, what the horizon's readers hold and the scene's
  reflection texture.
- `world/reflection_probes_setup {holder, probes, indoor, outdoor, nearClip, write}` makes the scene's reflection probes what a list says:
  one a place, standing at `position` and projecting by the box `min` to `max`, baked, HDR, clearing to the skybox. A probe of a room
  outweighs one outdoors (importance 2 against 1) and blends over less (0.5 m against 1.5 m). A probe under the holder that the list does
  not name is removed. The probes are baked with the scene's lighting.
- `world/reflection_anchors {holder, set, byBox, write}` says which probe a renderer mirrors where Unity's own choice is wrong. Unity gives
  a renderer the probe its bounds meet best, one a renderer: a mesh that runs through several places would mirror one room everywhere.
  `set` names renderers one by one: with a `probe` the renderer mirrors that probe alone, with null it mirrors none (the scene's own
  reflection) or, with `otherwise: "BlendProbes"`, what its bounds meet. `byBox {under, rooms, margin}` takes every mesh renderer under
  some objects: one that lies whole in a room's box, grown by the margin, mirrors that room's probe, and any other mirrors none.
- Both probe endpoints take their list in the call, since a world's places come from its own layout; with `write: false` they change nothing
  and list what differs.

## Foliage

**OTT Labs > World Tools > Foliage**. The settings asset names the model a world's plant generator writes, the material of the leaves, the
scene object the areas lie under and the folder of the meshes.

- A model file holds uv1 as two numbers, and `OTT Labs/Foliage` reads four: sway in metres, phase, probe anchor, solid part. A missing
  fourth reads as 1, which draws every leaf as a solid quad. So the scene does not show the model: **Build The Leaf Meshes**
  (`world/foliage_build`) makes a mesh asset and a renderer an area from it, in world space, with uv0 and uv1 as (sway, phase, 0, solid).
- What the model's meshes carry, one mesh an area: uv0 into the leaf sheet, uv1 the sway and the phase, uv2 the root's x and z, uv3 the
  root's y and the kind; the kind plus `solidFrom` (16) marks a solid part such as bark. Normals and tangents are needed too.
- **What holds a plant**: a plant of the `wallKinds` needs a collider within `wallReach` (0.12 m) of its root, one of the `groundKinds` a
  collider on the ray from `groundAbove` over its root to `groundBelow` under it. A plant that nothing holds is left out with all its
  triangles, and the answer counts them. A plant is judged once, by its root and kind; other kinds are not asked.
- A mesh's box is wider than its vertices by `swayPad` on every side: the wind moves the leaves in the vertex shader, and a leaf outside
  its box is culled while it is in view.
- The renderers cast and receive shadows, blend reflection probes and take light probes only where no light volume lights them. They carry
  no static flag but Occludee Static: an area the call makes gets it, and on an area that is there it is left as it is, since the
  occlusion step takes it from a renderer too long to be culled by its box.
- An area that is so already is not touched, a mesh is filled in place through its own calls, and an object under the root or a mesh in
  the folder that no area names is removed. **Compare The Scene With The Model** (`write: false`) changes nothing and lists what differs.
- **Check The Boxes Against The Wind** (`world/foliage_sway`): for each leaf mesh the largest sway weight times the material's
  `windProperty`, `swayPeak` (what the shader's waves add up to at their peaks) and `strongestGain` (the weather's largest gain), against
  the least margin of its box. The text begins with `ok` or `FAULT`: a check for a release gate.
- **Say What The Meshes Carry** (`world/foliage_report`): triangles, how many numbers uv1 holds, the largest sway, anchor and solid mark,
  the box, and the triangles in each tile of the leaf sheet (`sheetColumns` x `sheetRows`, the top row first), for when a picture and a
  mesh disagree.

## Mesh surgery

**OTT Labs > World Tools > Mesh Surgery**. Changes to a mesh that keep what its corners carry, so that the baked light of what stays is
untouched. The settings asset names the folder the meshes are written to. The mesh a step starts from is never changed.

- **Cut** (`world/mesh_cut {object, box | boxes, to, source, sourceMesh, apply, whole, bare}`): everything of an object's mesh inside boxes
  of the world goes. A triangle that reaches into a box is cut along the box's six faces; the pieces outside keep the triangle's normals,
  tangents, colours and every uv, blended to the new corners and stored in the form the mesh had them (a uv of two numbers stays one of
  two, byte colours stay bytes). The cut mesh is `<object> Cut.asset` in the settings' folder, or `to`; the object's renderer and
  collider take it (`apply`: `both`, `renderer`, `collider`, `none`).
- **What is cut** is the mesh the object has from its model, never the cut mesh itself, so the same call makes the same cut again. An
  object that is no model's instance, or has lost that link, holds only its cut mesh after the first cut: the call is then refused until
  `source` (and `sourceMesh`, where the file holds several) names the mesh.
- `whole: true` removes only the triangles whose corners all lie in one box and cuts none: a collider that must lose faces without new
  edges. `bare: true` writes positions and triangles only, as one submesh: a mesh for a collider alone. Both with `apply: "collider"` give
  a collider its own mesh beside a renderer that keeps its own.
- With `write: false` nothing is changed, and the answer says how the cut differs from the mesh that is there.
- **The way back** (`world/mesh_cut_restore {object, source}`): the mesh the object is made of on its renderer and collider again. The cut
  mesh's asset stays.
- **Split** (`world/mesh_split {object, box, newName, folder, margin}`): the triangles that lie whole in a box become an object of their
  own beside the first, a copy of it with its materials, flags and settings. Both meshes are new assets with only the corners their
  triangles use and every channel, the lightmap's uv among them; a submesh left without a triangle is left out with its material. The new
  renderer takes the first one's lightmap and its scale in it and a row of its own in Bakery's storage, so the baked light of both stays
  as it is when the scene is loaded again. From then on a lightmap group has one member more than its last bake knew: bake everything
  before single groups. Nothing is done when the new name stands beside the first or no triangle lies in the box.
- **The proof of a split** (`world/mesh_split_proof {source, sourceMesh, parts}`): every triangle of the mesh stands once in the objects
  named, at the first one's place, with the same corners, normals, uv and lightmap uv, each submesh on one material, all in one lightmap
  at one scale with a row each in Bakery's storage. Named without one of the parts it fails. The text begins with `PROOF OK` or
  `PROOF FAILED`.
- The menu items work on the selection: the active object is what is cut or split, and every other selected object gives a box, the
  one its renderers and colliders fill.

## Scene hygiene

**OTT Labs > World Tools > Scene Hygiene**. What a scene carries into a build for nothing, and what it lacks. The settings asset names
the component types that work at bake time or in the editor only, and the channels a shader reads from a mesh.

- **Tag What Is Bake Time Only** (`world/hygiene_editoronly`): a build leaves out an object tagged EditorOnly. A subtree gets the tag only
  when it is provably bake or editor time only:
  - every component in it is an editor-time one: a type of the settings' `editorTypes` (Bakery's lights, portals and sectors, Magic Light
    Probes, light probe groups, occlusion areas) or `editorNamespaces`, a Light that is Baked only, a renderer that is switched off and
    its mesh filter;
  - it holds at least one of them: an empty object stays, and so does what is above it, since it may be an anchor found by name;
  - nothing that stays in the build references anything in it: every serialized object reference of every kept component of the scene
    is read;
  - no Animator or Animation stands over it: a clip binds by path, not by reference;
  - the settings' `keep` does not name it.
  Beside them: the trace points of a probe calculation (inactive, empty, by `tracePointMark` under a `tracePointOwner`), and the settings'
  `leftovers` that are inactive and unreferenced. The topmost such objects get the tag. **Say What Could Be Tagged** (`write: false`)
  changes nothing; the answer also counts what carries the tag by the first two names of its path, and lists the objects whose names
  match `flagNames` with what keeps each in the build.
- `ignoredReferrers` names component types whose references keep nothing: a record that lists objects and reads past the ones that are
  gone, such as a baker's storage of what it baked. It is empty until a build has shown that for a type.
- **Who References The Active Object** (`world/hygiene_referrers {object}`): the referrer, its component, the property and what it points
  at, for the object and everything under it.
- **List Inactive And Unreferenced Subtrees** (`world/hygiene_inactive`): nothing can switch them on, and they ship with their meshes. A
  list to look at: what is kept on purpose stays, a leftover goes into the settings' `leftovers`.
- **List Objects Tools Left Behind** (`world/hygiene_leftovers {remove}`): the root objects that are in no scene or carry hide flags,
  which is where a tool's helper for a bake, a preview or a measurement stays when the tool does not take it away. The editor's own
  helpers are in the list too. `remove` destroys the ones named, by their exact names.
- **Check The Channels The Shaders Read** (`world/hygiene_channels`): by the settings' `channelRules`, each a shader's name (a `*` at the
  end for any ending) and what a mesh must carry: `color`, `normal`, `tangent`, `uv0` to `uv7`, `uv1:4` for a uv of at least four
  numbers. A channel a mesh lacks reads as zeros, a colour as white, and a uv of two numbers has a fourth of 1: the surface is then drawn
  by values nobody wrote. The rules that come with the settings: `OTT Labs/Foliage` reads uv1 as four numbers, `OTT Labs/Standard LV
  Atlas*` the colours, uv2 and uv3, `OTT Labs/Wet Metal` uv2 and uv3. A renderer's own vertex streams count as the mesh's. The text begins
  with `ok` or `FAULT`: a check for a release gate.

## Frame cost

What a view costs in the editor, relative. Never measure while another program uses the graphics card.

- **OTT Labs > World Tools > Frame Cost > Time The Scene View** (`world/frame_time {position, yaw, pitch}`): a
  camera with the main camera's settings (HDR, far clip, occlusion culling), MSAA 4 and no post-processing
  renders the pose in five batches, each closed by a one-pixel read back that waits for the card; the answer is
  the median milliseconds a frame. CPU culling and draw submission are in it, the editor's own frame is not:
  compare A against B in one sitting. `only` draws just the renderers under some paths (what a group costs
  alone), `hide` switches objects off for the call (what a group adds to the whole). On a fast card a scene of
  many draws is bound by submission, not by pixels: the number then hardly follows the target's size, and shader
  work shows only on a slow card.
- **Census Of The Scene View** (`world/frame_census`): by group, the renderers in the frustum that belong to no
  LOD group (nothing ever takes them away), how many of them are smaller on the screen than `small`, and what
  the LOD groups show and do not show at that distance. A group is the first two names of a path; `deeperUnder`
  names paths whose children are groups of their own.
- `world/frame_lods {small, medium, large, lod1, lod2}`, in play mode: every LOD group's screen heights as a
  trial, the last level by the group's size class; each trial starts from the groups' own values and `reset` puts
  them back. A group keeps its size and reference point through a trial: setting levels makes Unity measure a
  group anew, and where the stored size is not the measured one the group would change its levels elsewhere
  by itself. Without a value the answer is a hash over all groups' heights, and `list` their sizes and heights.

## From a world's own editor scripts

```csharp
string answer = OTTLabs.WorldTools.WorldTools.Call("world/rain_stop_maps", "{\"write\": false}");
bool ok = OTTLabs.WorldTools.WorldTools.Succeeded(answer);
```

`Call` takes any endpoint's path and a JSON body and returns the JSON answer:
`{"success": true, "result": ...}` or `{"success": false, "error": "..."}`. The assembly it lives in has no
dependencies, so a script that calls it compiles in any project with the package.

What a builder asks for every renderer it makes is typed, in the same assembly:
`OTTLabs.WorldTools.LightVolumeCoverage` (above, under Light volumes).

## The Overview window

**OTT Labs > World Tools > Overview** shows what `world/status` and `world/shaders` answer: what is installed, and
whether every shader compiles and every material has its shader.

## License

MIT, see `LICENSE`.
