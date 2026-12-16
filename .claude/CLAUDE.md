# OTT Labs World Tools: working on the package

This repository is the Unity package `de.ott-labs.world-tools`: the shaders and editor tools that the worlds share.
Its repository is `Y:\Git\world-tools` (origin `ssh://git@git.ott-labs.de:2222/OTT-Labs/world-tools.git`; pushes need
the Pageant variables, see the global notes); the work branch is checked out as a git worktree at
`E:\Unity\OTT City Streets\Packages\de.ott-labs.world-tools`, so Unity edits the files git tracks. It depends on OTT
Labs Editor Core (`Y:\Git\editor-core`); the OTTLabs MCP Server (`Y:\Git\UnityMCP`) serves its endpoints to agents.
Using it is in `README.md`.

## Rules

- C#: namespace `OTTLabs.Editor.World`, types `internal`, in `Editor/` (assembly `OttLabs.WorldTools.Editor`, which the
  core names in its `AssemblyInfo.cs`). The assembly compiles only with Editor Core 1.2.3 or newer (its
  `defineConstraints`): with an older core the tools are absent and the shaders still work.
- Never reference the MCP server: everything goes through the core. A window calls the package's own endpoints with
  `McpToolClient`; with MCP installed, agents call the same endpoints.
- Every tool is an endpoint first (`world/<tool>_<step>`), then a window or menu item under `OTT Labs/World Tools/`
  that calls it. Nothing is reachable from a menu only.
- Nothing names a world: no scene root, path or constant of one project in the code. What differs between worlds is
  an argument of the endpoint or a value of a settings asset in the world's own `Assets/`.
- **A shader's `.meta` never changes.** The worlds' materials name the shaders by GUID. A new shader gets a new GUID;
  an existing one keeps its file name and its `.meta` for good.
- `Shaders/` is one flat folder; includes are by bare name. A world's own shader includes by
  `Packages/de.ott-labs.world-tools/Shaders/<file>`.
- Comments describe the code in the present tense: no world's name, no request, no date, no story of a change, no
  name of a script the file came from. `python Tools~/check_comments.py` lists what breaks this; it must pass before
  a release.
- A behaviour in `Runtime/Udon` keeps the UdonSharp rules of the worlds: no `Update`, `FixedUpdate` or `LateUpdate`
  (delayed events), no public fields (private with a getter), every method that is not a network call begins with
  `_`, nothing synced unless it must be. It names no behaviour of a world: what follows it is a listener that gets
  events. A method with parameters is exported under another name (`__0__SetRain`): only UdonSharp code calls it.
- No en or em dashes; plain " - ". Commits say what the change does; no trailers. `main` is the release line: work
  on a branch, never push work in progress to `main`.

## Layout

| Area | Files |
|---|---|
| Package module | `Editor/WorldToolsModule.cs`: `world/status`, `world/shaders`, `world/settings` |
| Package facts | `Editor/WorldToolsPackage.cs`: paths, the installed stacks, the shader file lists |
| Shader report | `Editor/WorldToolsShaders.cs`: what `world/shaders` answers |
| Settings | `Editor/WorldToolsSettings.cs`: the tool-to-settings-type table, finding the asset a call means, any settings asset as JSON and back (serialized properties; an asset reference is its path) |
| For world scripts | `Editor/Api/` (assembly `OttLabs.WorldTools.Api.Editor`, no references, auto-referenced): `OTTLabs.WorldTools.WorldTools.Call`; it finds `Editor/WorldToolsBridge.cs` by name. Also what a world's builders call for every renderer, typed: `LightVolumeCoverage` (the tools' assembly references this one and uses the same class) |
| Window | `Editor/WorldToolsWindow.cs`: OTT Labs > World Tools > Overview |
| Rain | `Editor/Rain/`: `WorldRainSettings` (the asset), `WorldRain` (blockers, stop maps, tile mesh, probe), `WorldRainModule` (the `world/rain_*` endpoints and the menu) |
| Vertex AO | `Editor/VertexAO/`: `WorldVertexAOSettings` (the asset), `WorldVertexAO` (scope, targets, casters, records, the entry points), `WorldVertexAOBake` (rays, refinement, the mesh of a job), `WorldVertexAOWrite` (what a bake writes, and a bake against what is applied), `WorldVertexAOModule` (the `world/vertex_ao_*` endpoints and the menu) |
| Weather | `Editor/Weather/WorldWeatherPreview.cs`: `world/weather_preview`, `world/weather_state`, the menu, and `WorldWeatherFlashReset`; `WorldWeatherSettings` (the asset) and `WorldWeatherDriver` (`world/weather_driver`: the driver on its object, filled from the settings; UdonSharp's editor is reached by name) |
| Runtime | `Runtime/Udon/` (assembly `OttLabs.WorldTools.Udon`, with its UdonSharp assembly asset): `WorldWeather`, the weather driver, and its program asset. What the worlds' own behaviours call and follow |
| Atlas | `Editor/Atlas/`: `WorldAtlasSettings` (the asset), `WorldAtlasManifest` (the manifest's classes, pieces and rows), `WorldAtlas` (arrays, table, materials, the build and the report), `WorldAtlasMesh` (a mesh's slots as rows, in the split and the plain form; the apply), `WorldAtlasModule` (the `world/atlas_*` endpoints and the menu) |
| Light volumes | `Editor/LightVolumes/`: `WorldLightVolumesSettings` (the asset), `WorldLightVolumes` (the volumes, the kinds of voxels, the refill, one voxel), `WorldLightVolumesProbes` (the coverage endpoint and the probe pass, on `LightVolumeCoverage` of `Editor/Api/`), `WorldLightVolumesShaders` (the shader check), `WorldLightVolumesSetup` (the set-up object and the volumes from the settings' boxes: it compares first and touches a scene only where it differs), `WorldLightVolumesModule` (the `world/light_volumes_*` endpoints and the menu). VRC Light Volumes and Bakery are read by name: the assembly references neither |
| Rain exposure | `Editor/Exposure/`: `WorldExposureSettings` (the asset: the wet materials with their dry twins, the measure), `WorldExposure` (the things, the rays against the rain tool's blockers, the materials, the report), `WorldExposureModule` (the `world/exposure_*` endpoints and the menu) |
| Wet mask | `Editor/WetMask/`: `WorldWetMaskSettings` (the asset, one a mask), `WorldWetMask` (the texels of the surfaces, the rain's height buffers, corners, moss sources, the combine, the comparison with a file, the probe), `WorldWetMaskNoise` (the noise in world space), `WorldWetMaskModule` (`world/wet_mask_bake`, `world/wet_mask_probe`, the menu) |
| Frame cost | `Editor/FrameCost/`: `WorldFrameCost` (the timing of a view, the census of its frustum, the trial of LOD distances), `WorldFrameCostModule` (the `world/frame_*` endpoints and the menu). No settings: everything is an argument |
| Light probes | `Editor/Probes/`: `WorldProbesSettings` (the asset), `WorldProbes` (the area, the proxies for a calculation, the cleaning), `WorldProbesSetup` (the groups from a list of places: Magic Light Probes' manager, its group's fields and serialized values by name), `WorldProbesModule` (the `world/probes_*` endpoints and the menu). Bakery's light meshes are found by name |
| Bake | `Editor/Bake/`: `WorldBakeSettings` (the asset: Bakery's values, the card's record, the world's own steps as pipeline steps in JSON, which of the tools' steps run), `WorldBake` (Bakery's two storages by name; the proof that a bake wrote its lightmaps; the chain's steps and their start through `pipeline/run`, which is the MCP server's own endpoint and is reached through its dispatcher `OTTLabsMCPHandlers.HandleParsed` by name: `McpToolClient` reaches modules only), `WorldBakeModule` (the `world/bake_*` endpoints and the menu) |
| Lightmaps | `Editor/Lightmaps/`: `WorldLightmapSettings` (the asset: the folder of the group assets, the aims, the measures), `WorldLightmapBakery` (Bakery by name: the group asset, the selector, the project settings, its xatlas library bound to delegates), `WorldLightmapPacking` (a member's measure, both packers as Bakery runs them, the density along a texel's longer side), `WorldLightmapChecks` (shared texels, the texels of the next and of the last bake, the replay), `WorldLightmapGroups` (sizes, packers, assets, selectors), `WorldLightmapModule` (the `world/lightmap_*` endpoints and the menu) |
| Occlusion | `Editor/Occlusion/`: `WorldOcclusionSettings` (the asset: the occluder rules, the openings, what is never culled, the area, Umbra's values, the record's path, the scan's measures), `WorldOcclusionStandIns` (an occluder's mesh without what lies in the openings: the clipping, the mesh asset, the EditorOnly object), `WorldOcclusion` (the flags, the area and the values; the fingerprint; the data the saved scene points at; the bake; the record), `WorldOcclusionProbe` (rays against the occluders as mesh colliders in a preview physics scene: eyes inside solids, blockers), `WorldOcclusionScan` (the scan through the MCP server's `audit/false_culls` and `render/shot`, reached through its dispatcher by name; the three confirming views; the record's tally), `WorldOcclusionModule` (the `world/occlusion_*` endpoints and the menu) |
| Never seen | `Editor/Seen/`: `WorldSeen` (the things: copies of renderers that draw a number, LOD groups, the faces of a mesh by footprints; what hides nothing; the six views of a spot and their count; the report and the picture), `WorldSeenModule` (`world/seen_scan` and the menu). The views are rendered with `Shaders/Seen ID.shader` as a replacement shader. No settings: everything is an argument |
| Size | `Editor/Size/`: `WorldSizeSettings` (the asset: the groups a build's assets are weighed in), `WorldSize` (the last build's report by type and asset, the SDK's limits, the groups' trial bundles, two builds compared, the renderers' inventory), `WorldSizeModule` (`world/build_report`, `world/size_*`, `world/renderer_inventory` and the menu) |
| Release gate | `Editor/Gate/`: `WorldGateSettings` (the asset: the scene, the audits, the waivers, the world's checks as JSON), `WorldGate` (the editor's state, the checks, the audits read to their last finding, the waivers, the four lists), `WorldGateModule` (`world/release_gate` and the menu). The MCP server's endpoints are reached through its dispatcher by name |
| Static combine | `Editor/Combine/`: `WorldCombineSettings` (the asset: the groups and their grid, the shaders that may merge, what marks a mover, the root, the mesh folder, the record), `WorldCombine` (the members, the cells, the light and reflection tests, the merged meshes and LOD groups, the record, the revert, the state, the inspections; its entries run by the settings `Use` names), `WorldCombineModule` (the `world/combine_*` endpoints and the menu) |
| Diet | `Editor/Diet/`: `WorldDietSettings` (the asset: the mesh folders, the uv limit), `WorldDiet` (meshes marked not readable, the scene's textures set to Kaiser mipmaps, a shader's variants compiled for a build), `WorldDietModule` (`world/diet_meshes`, `world/diet_mips`, `world/shader_variants` and the menu) |
| Build and upload | `Editor/Build/`: `WorldBuildSettings` (the asset: the scene, the world on VRChat, the AI usage disclosure, the records), `WorldBuildModule` (`world/test_build_start`, `world/test_build_status`, `world/upload_plan`, the menu; it reaches the SDK assembly by name). `Editor/Sdk/` is the assembly `OttLabs.WorldTools.Sdk.Editor`, the only code that references the VRChat SDK: `WorldSdkBuild` (the test build), `WorldSdkUpload` (the plan, and the upload as a menu item) |
| Light meshes | `Editor/Api/LightMeshes.cs` (public, in the API assembly, for a world's builders: the light material, a renderer or a pane made a light mesh, the MLP Light, the reports; Bakery's and Magic Light Probes' types and fields by name), `Editor/LightMeshes/WorldLightMeshModule.cs` (the endpoints and the menu) |
| Sky and reflections | `Editor/Sky/`: `WorldSkySettings` (the asset: the sky material, the cubemap, what is held while it bakes, the fog, the horizon's readers), `WorldSky` (the sky on the scene, the bake of the sky alone, the record of what a bake read, the state), `WorldReflectionProbes` (baked box probes from a list of places; which probe a renderer mirrors), `WorldSkyModule` (the `world/sky_*` and `world/reflection_*` endpoints and the menu) |
| Foliage | `Editor/Foliage/`: `WorldFoliageSettings` (the asset: the model, the material, the root, the mesh folder, what holds a plant, the wind, the leaf sheet), `WorldFoliage` (an area's mesh from the model's, the plants that nothing holds, the scene's objects, the boxes against the wind, the report), `WorldFoliageModule` (the `world/foliage_*` endpoints and the menu) |
| Mesh surgery | `Editor/Surgery/`: `WorldSurgerySettings` (the asset: the folder of the meshes, the split's margin), `WorldSurgery` (a mesh's channels in their forms; the cut along a box's faces, piece by piece; the way back; the subset of a mesh; the split with Bakery's storage rows by name; the proof), `WorldSurgeryModule` (the `world/mesh_*` endpoints and the menu, which reads boxes from the selection) |
| Scene hygiene | `Editor/Hygiene/`: `WorldHygieneSettings` (the asset: the editor-time types, referrers that do not count, what is kept, the leftovers, the trace points' mark, the flag names, the channel rules), `WorldHygiene` (what is an editor-time component; who references whom; the taggable subtrees; the referrers of one object; inactive and unreferenced; hidden root objects; the channels by rule), `WorldHygieneModule` (the `world/hygiene_*` endpoints and the menu) |
| Progress | `Editor/WorldProgress.cs`: the bar of a long step, its scopes, the table of the long endpoints, Cancel |
| Solids | `Editor/WorldSolids.cs`: what is solid geometry for a point of light; the light volume refill and the probe tool share the rule |
| Comparing | `Editor/WorldToolsCompare.cs`: two meshes, two materials: what differs, for `write: false` and for leaving alone what would come out the same |
| Shaders | `Shaders/*.shader`, `Shaders/*.cginc` |
| Checks | `Tools~/check_comments.py` |

## A tool

- One folder under `Editor/`, with a module of its own (`IMcpModule`; the core finds every module), the logic in a
  static class, and a settings class when the tool needs to know things of a world.
- A settings class is a `public sealed class ... : ScriptableObject` with `[CreateAssetMenu(menuName = "OTT Labs/World
  Tools/...")]`, its file named after it, registered in `WorldToolsSettings._types`. A reference to a model file is
  typed `GameObject`: `world/settings` gives it the file's main object. Its `.meta` never changes: the
  worlds' assets name the script by GUID. Fields are plain data with tooltips; generated assets are named by path
  (they may not exist yet), existing ones by reference.
- An endpoint that writes assets has `write` (default true): with false it writes nothing and reports how its result
  differs from what is there. That is the check when a tool is moved in from a world: the new tool against the old
  one's output, texel for texel or byte for byte.
- Write a generated asset in place (a mesh through `Clear` and its setters, a texture through `SetPixelData`), save
  with `AssetDatabase.SaveAssetIfDirty` on the assets the tool wrote, never `SaveAssets`.
- A step that changes nothing marks nothing dirty.
- A module is created on any thread: its class has no static constructor that touches Unity. What must run at load
  is a class of its own with `[InitializeOnLoad]`.
- Never copy the properties of a material that may have just been loaded (`CopyPropertiesFromMaterial` from a
  template of the settings): until it is first read it holds only what its file names, the copy is as incomplete,
  and a texture slot the file does not name cannot be set on the copy afterwards (Unity logs "doesn't have a texture
  property"). Copy from `new Material(template)`.
- A mesh asset a world marks not readable for its build is read by the editor all the same: compare it, do not skip it.
- `LODGroup.SetLODs` makes Unity measure the group anew: its `size` and `localReferencePoint` change wherever the
  stored ones are not what Unity measures. Whatever sets levels keeps both and puts them back.
- The MCP server cuts an answer at 100,000 characters (it says so, and names a file with the whole answer). An
  endpoint that lists gives `list` and `offset`, or a switch that leaves the detail out.
- A tool with many outputs is checked by a whole build into a trial folder: a second settings asset whose folders
  are the trial's, then the trial's files against the world's byte for byte (asset ids mapped). The world's own
  callers name their settings asset, so a second one does not stop them.
- A test that opens a scratch scene ends by putting the world's lightmaps back (Bakery's `ftLightmaps.RefreshFull`):
  an additive scene that comes and goes empties them in the editor. A scratch scene is saved into a scratch folder
  before anything in it is identified: objects of an untitled scene have no ids.

## The worlds

- **OTT City Streets** (`E:\Unity\OTT City Streets`) reads the package. Its own shaders are in
  `Assets/OTT City Streets/Shaders/Street`. Its port tools (`Docs/Scene/port_*.py`) copy no shader any more
  (`Docs/Scene/package_shaders.py`); their edit tables say how the package's files differ from Cyrus Appartment's.
- **Cyrus Appartment** (`E:\Unity\Cyrus Appartment`) still draws with its own copies under `Assets/Cyrus/Shaders`,
  with the same GUIDs. 14 of the files differ from the package's (the edits OTT City Streets needed). Before that
  world reads the package, each difference gets a switch or a default that leaves the Appartment's look as it is,
  checked on its screen; then its copies are deleted in the same step as the package is installed. It moves last,
  when every tool is in the package.
  Its rain values, for its settings asset (from its `Assets/Cyrus/Editor/RainFollow.cs`): material
  `Assets/Cyrus/Materials/Rain Streaks.mat`, renderers `Rain` and `Rain/Rain Storm Layer`, tile mesh
  `Assets/Cyrus/Models/Rain/Rain Follow.asset`, drop sets 1660 / 17280 / 10380 (tiles 24 / 60 / 104, heights 16 / 32 /
  32, the third fading in from 24 to 30), near map `Assets/Cyrus/Textures/Rain/Rain Stop House.asset` over x -20 to
  20, z -10 to 24 at 0.06 m, far map `Rain Stop City.asset` over 1,200 m at 2 m, top 700, bottom -700, skip roots
  `Rain`, `Fog`, `Storm FX`, `Sleep Zones`, `Debug Fog Probes`, `Room Mirrors`, and the skip shaders of its tool's list
  that the package's default does not name.
  Its vertex AO, for its settings asset (from its `Assets/Cyrus/Editor/VertexAO.cs`): mesh folder
  `Assets/Cyrus/Models/Vertex AO`, records `Docs/Rendering/vertex_ao.json`, blocked by
  `Docs/Rendering/combine_recipe.applied.json`; growth 12 and the budget list of its `Params.budgetUnder`; shaders
  without the cut-outs but with `Cyrus/Volcano Base`; colour-blind `OTT Labs/Beacon` and `OTT Labs/Wet Facade`; not
  occluding `OTT Labs/Window Blind`, `OTT Labs/Vault Shade`, `FX/MirrorReflection`, `OTT Labs/Mirror Clear`,
  `OTT Labs/Rain Glass`; also occluding its depth diet's queue (`DepthDiet.Queue`); skip path
  `OtterApartment/Skyroof Frame/`, skip name ending `Mirror Glass`; still paths `Vaporizers/Volcano/Volcano Base` and
  `Vaporizers/Volcano/Herb Chamber`; ignored behaviour `ApartmentAmbience`; no `maxShared`. Its tool takes what the
  PUBLIC renderer and transform fields of its behaviours name as moved; the package takes only the settings'
  `movedPaths`, so those objects are listed there (the report's `namedByBehaviours` names the candidates). Its scope is "inside a
  room or inside the building's outside box": the rooms of its `ProbeSides.IsInside` and the box (-15.5, -1.5, -5.5)
  to (15.5, 27, 21) become `areas`. Three things its tool does that the package's does not yet: every placement gets
  a whole copy (no shared mesh and stream: its records have no `stream`, which the package reads as a copy), one
  bake for all levels of detail together (the package traces a level against its own level), and `Preview`, which
  draws a trial bake for one render.
  Its atlas (`Assets/Cyrus/Editor/MaterialAtlas.cs`) has the package's back end (arrays by size class, the table of
  16 texels a row with the wet layer in texels 8 to 15, the row in the vertex colour) but another front end: it reads
  no manifest, it converts the scene. It picks the renderers with two or more Standard LV or Bakery/Standard slots,
  makes the rows from their materials, takes each slice from the imported texture mip by mip on the GPU
  (`Hidden/OTT Labs/Atlas Mip Blit`), keeps a fifth channel (occlusion arrays of their own), writes a mesh copy a
  renderer, records everything by id (`Docs/Rendering/material_atlas.json`) and has `Revert`, `Swap`, `AB` and
  `Twin`. It has two materials, `Standard LV Atlas` and `Standard LV Atlas Wet`, no cut-outs, no half sizes, and its
  assets are named `Atlas ...` under `Assets/Cyrus/Textures/Atlas`. For that world the package needs that front end
  beside the manifest's: rows and slices from scene materials, the array builder that reads imported textures, the
  records and the revert.
  Its light volume refill (`Assets/Cyrus/Editor/LightVolumeDilate.cs`) is the package's algorithm. For its settings
  asset: passes 3, cavity 2; foliage shaders `OTT Labs/Foliage` and `OTT Labs/Plant Solid`; void shell
  `Apartment Extension/Elevator Shaft`; skip root `__MLP Solid Proxies`; its rooms are what its
  `ProbeSides.IsInside` answers (boxes to list in `indoors`). Two things its tool does after writing that the
  package's does not: `PostBake.StampVolumes()` (its post-bake record) and `LightVolumesBuilder.RegenerateAtlas()`
  (the package asks the setup component to pack the atlas).
  Its other light volume tools: `LightingAudit.ProbeLit` lists the renderers lit by probes with their shaders (the
  package's `world/light_volumes_shaders` judges the same set and `world/light_volumes_probes` switches off what the
  volumes light alone; that world has no coverage tool, its builders set the probes by hand, so `probePaths`,
  `ownLight` and `flatAmbient` for its settings asset come from a first run of the two endpoints there, with
  `write: false`). Not in the package yet: `LightVolumeMaterials.Convert` (every probe-lit renderer on Bakery/Standard
  or Unity's Standard gets a copy of its material on `OTT Labs/Standard LV`). Its `LightVolumesBuilder.Build` is the
  package's `world/light_volumes_setup`: its two boxes become `volumes` of its settings asset (Light Volume Apartment
  (-11.3, -0.6, -2.5) to (11.3, 7.6, 19.4) at 4 voxels a metre, weight 2; Light Volume Envelope (-15.5, -4.5, -6.5)
  to (13, 18, 21) at 2, weight 1), set-up name `Light Volumes`, soft edge 0.5, probes mixed in, no sharp bounds. VRC
  Light Volumes finds one set-up an editor session and collects every volume of every loaded scene, so a set-up made
  from nothing cannot be tried in a scratch scene beside a world's: the endpoint is checked on a world's own scene,
  set wrong on purpose and loaded again from disk.
  Its bake chain is `Docs/Rendering/tools/bake_full.py`, a driver script of its own. In the package's chain its own
  steps become entries of its bake settings: before the checks its combiner, its facade pieces and its vertex
  packing reverted; after the bake its post-bake record (`PostBake`); last those three applied again and its
  occlusion bake. Bakery's values for its settings asset are those of its scene's storage (shadowmask, MonoSH, L1
  probes); its `BakeryTools` (light samples, selected groups, seams) is not in the package: the chain clamps the
  samples through the MCP server's `bakery/light_samples`, and a bake of selected groups alone is not a mode of the
  chain yet.
  Its probe tool (`Assets/Cyrus/Editor/ProbePlacement.cs`, driven by `Docs/Rendering/tools/mlp_probes.py`) is the
  package's algorithm. For its settings asset: group `MLP Combined Volume`; area the box (-15.5, -3.3, -6.5) to
  (12.5, 14.7, 20.5), which its tool uses only while the group has no probes (the package always counts the
  settings' boxes as well as the probes); margin 1; layer mask 1; proxy root `__MLP Solid Proxies`; void shell
  `Apartment Extension/Elevator Shaft`; light radius 0.25 (what its driver passes).
  It has no rain exposure tool: its wet surfaces are dried by room boxes and baked masks. When it moves, the
  package's exposure asks its scene for the first time; its pair would be its atlas's two materials, `Standard LV
  Atlas Wet` and `Standard LV Atlas`.
  Its wet mask baker (`Assets/Cyrus/Editor/WetFacadeBaker.cs`) is the package's algorithm: on a test scene the two
  give the same mask, byte for byte. For its settings asset: target `OtterApartment/Appartment Outside`, mapping
  Uv0 (Uv1 while its facade is on tile pieces: `_UVSec` 1), size 2048, cell 0.04, dilate 12, `wallFootBelow` 13,
  `ledgeAbove` 0.5; stains: its smoothness map's alpha from 0.62 over 0.25 (on tile pieces the macro map's blue,
  from 0.343 over 0.714: the same threshold after its 0.5 + 0.35 b); its storm wind 1.8 at speed 13 is its rain
  material's. Two differences to settle on its screen: what stops rain was every renderer under `OtterApartment`,
  glass included, and is the rain settings' list in the package; corners asked the scene's own colliders and ask
  mesh colliders of the solids in the package. Its moss sources come from its greenery's source pieces (uv2 and uv3
  hold root and kind): an exporter to the JSON file is still to write (ivy leaf 0.18 / 1.6 / 0.035, ivy root 0.20 /
  2.0 / 0.09, strand root 0.26 / 2.6 / 0.8, stem 0.10 / 2.5 / 0.15, planter foot 0.16 / 1 / 0.25 as radius / down /
  weight). Not in the package yet: its splash floor mask (`BakeSplashMask`: top-down, where rain reaches the
  balcony floor, bound to the splash materials), `MossSpots`, and its other wet tools (`WetMetal.cs`, `WetMoss.cs`,
  `WetFacadeLean.cs`, `WearMaskBaker.cs`, `WearBake.cs`).
  Its lightmap groups are made by hand through `Assets/Cyrus/Editor/LmGroupTools.cs`: `Create` copies a template
  group and gives it a name and a size, `Assign` points the renderers under some paths at it, `SetResolution` and
  `SetScale` tune one group or renderer. The package's `world/lightmap_groups` takes the same as `{name, members,
  size, packing}`; a member there is one renderer, so the paths' children are listed by the caller. Its groups keep
  Bakery's Auto packer: a first `world/lightmap_texels` there says which of them xatlas stretches. Not in the
  package: `ForgetPaddingAdjustment` (a model that ships its own lightmap UVs leaves Bakery's padding records) and
  `RestoreModelChild`.
  Its weather is driven by its terminal (`TerminalApplication.sbn`, regions Rain, Weather and Storm), with the
  same globals, values, fades and strike timing as the package's driver. When it moves, the terminal calls the
  driver's `_SetRain`, `_SetStorm`, `_SetFog` and `_SetTraffic` and its ambience becomes a listener; the driver's
  `setQualityGlobals` is off there, since its terminal sets `_UdonDepthOff` and `_UdonQuality` by its quality modes.

  Its occlusion (`Docs/Rendering/Occlusion.md` there) follows the same rule, set by hand. For its settings asset:
  occluders `OtterApartment/Appartment` and `OtterApartment/Appartment Outside` (one rule: prefix
  `OtterApartment/Appartment`, `only` the empty rest and ` Outside`), `Apartment Extension/Bathroom Shell`,
  `Apartment Upper/Upper Bath Shell` and the five `Upper Shell ...` room shells; the area's centre (-1.5, 8, 7), its
  size 29 x 19 x 27; Umbra's values 1 / 0.25 / 100. Its scan renders 352 x 320 at a field of view of 95 and counts
  from 20 pixels (`scanWidth`, `scanHeight`, `fov`, `minPixels`); its spots are a grid of 0.5 m shifted by 0.13 m,
  which its own script makes. Different there: what a mover carries has no occludee flag either (the package
  leaves occludee flags as they are), and its occlusion is baked again after every combiner apply, which is a
  `last` step of its bake settings. Its rain glass shares a named GrabPass between the renders of one editor frame:
  the three confirming views are what keeps that out of a scan's result.

  Its size tools are `Assets/Cyrus/Editor/MemoryAudit.cs` (`BuildBundle`: the last build's report) and its
  `SdkSizeLimits`: the package's `world/build_report` and `world/size_limits` are the same reading. Its settings
  asset needs only the groups its assets are weighed in.

  `Assets/Cyrus/Editor/UploadAudit.cs` there asks size questions of a build (why an asset is in it, its textures,
  its slots): it is no gate. The checks it runs before an upload become entries of its release gate settings, and
  its waivers are written as its audits' findings are read for the first time in full.

  Its sky bakes are `Assets/Cyrus/Editor/SkyBakes.cs` (`All`): the reflection cubemap at 256
  (`Assets/Cyrus/Cyrus Appartment/SkyReflection.asset`, by its `SceneLook.BakeSkyReflection`), a second cubemap at 128
  for the Bakery sky light (`SkyLight.asset`, by `SkyCubemapBaker`, from roof height), the sky light's link, and every
  reflection probe's bake, all with `_SkyNoFx` 1 and `_SkyBakeTime` 7600 held. For its settings asset: those two
  globals, and `storedEncoded` off, since its reflection is not converted to linear light and its haze values were
  tuned on those numbers. The second cubemap is a `world/sky_bake` with `to` and its own size; the eye height of that
  one differs, so it wants a second settings asset or an argument. Its `SkyCompensation` is not in the package.

  Its greenery is `Assets/Cyrus/Editor/GreeneryBuilder.cs`, another front end than the package's: its source is not a
  model but pieces under the scene root `Greenery`, which it merges by area (a piece up to 6 m stays in one area,
  longer runs split leaf by leaf) into `Greenery Combined` with a mesh an area under
  `Assets/Cyrus/Models/Plants/Greenery Combined`. It writes a probe anchor into uv1's third number (the package
  writes 0) and keeps the anchors' light in an atlas of its own (`Greenery Probes.asset`, refreshed after a bake by
  a hook), maps the pieces' materials onto one plant atlas (`Docs/Plants/plant_atlas.json`), and has the kinds pot,
  bark, foliage, stem, leaf, ivy (0 to 5). The same measures: a wall within 0.12 m of an ivy leaf, something within
  0.15 m for a strand to hang from, a box wider by 0.4 m. Its `GreeneryFitCheck` asks more than the package's
  build: leaves that poke through a surface, strands without a hold, planters off the floor, against colliders made
  from every visible renderer. For that world the package needs that front end beside the model's, or its anchors
  give way to the light volumes first.

  Its `Assets/Cyrus/Editor/ColliderCut.cs` gives a collider a copy of the render mesh without the triangles that lie
  whole in boxes (positions only), and `Restore` puts the render mesh back: in the package `world/mesh_cut` with
  `apply: "collider"`, `whole: true`, `bare: true` and `to`, and `world/mesh_cut_restore`. Its stair's boxes and
  asset: `-6.10 2.98 3.90 -4.05 3.39 6.00` on `OtterApartment/Appartment`, into
  `Assets/Cyrus/Models/Colliders/Appartment Collider.asset`. Its box test is `Bounds.Contains`, whose limits are a
  float's rounding off the numbers given; the package compares with the numbers as given.

  Its `Assets/Cyrus/Editor/EditorOnlyAudit.cs` is the package's `world/hygiene_editoronly`, `_referrers` and
  `_inactive`, with the same rule. For its settings asset: the default types; `leftovers` `OtterApartment/Skyscraper`,
  `OtterApartment/Skyscraper2`, `Lighting/Cube`, `Fog/Fog Sea Volume`, `Fog/Fog Wisps Volume`, `Fog/Fog Deck Mid
  Volume`, `Fog/Fog Deck Low Volume`. Its audit leaves its combiner's sources to the combiner (by its recipe's
  paths); the package needs no such list, since a merged source is tagged by the combine while it is merged and
  draws while it is not. Not in the package: `OcclusionAreaTagTest` (it proved there that Unity's occlusion bake
  reads a tagged area), `Roots` and `StaticFlags` (overviews). Its `SceneJanitor.cs` is `world/hygiene_leftovers`;
  its lists of big, high and text-like objects were for one hunt and are not in the package.

## The bake chain

`world/bake_run` only composes steps and hands them to `pipeline/run`; every step is an endpoint or a world's public
static method, so each can be tried alone. A new step of the package goes into `WorldBake.Steps` in the order a
bake needs it; a step that can run twice without harm is marked `idempotent`, so a domain reload in its middle
issues it again. A step that waits for something a later editor tick writes (the light volume atlas) is a `poll`
or a `wait_files`, never a call that blocks: the write happens on the main thread the call would hold.
A pipeline keeps the first 1,500 characters of a step's answer: an endpoint the chain calls says its sums and its
verdict first and its lists last.
Two sets of renders compare only in the same editor state: after a scene is loaded the editor shows no reflection
probe, right after a bake it shows the new ones. Load the saved scene before both sets.

## Occlusion

The fingerprint's text keeps its form (a line a renderer, the named area and Umbra's values last): a world's
recorded fingerprints stay valid across package versions only while it does. The number of scan hits is not a
result: the small views differ by whatever moves, and the same scan gives another count each run. The confirmed
false culls are the result, and they repeat pixel for pixel. A ray that meets two occluders at one distance is
judged by rule (`WorldOcclusionProbe.First`), since the physics engine's order of such hits depends on what else
is in the scene. The bake and the scan are tried in a small scene of their own, opened as the only scene: a wall,
a thing behind it, and the wall then drawn by a material that shows nothing, which is a false cull on purpose.

A renderer without the occludee flag is still culled: Unity tests its box against the occluders at run time
(`Renderer.allowOcclusionWhenDynamic`, on by default), and that test fails where the occluders are not the truth
(a floor whose hole is made in the stencil) and for a thin merged mesh along a wall. `neverCulled` switches it off
for the renderers a world names, and the prepare step never switches it on: a world's own tools set it off for
reasons of their own. It is no part of the fingerprint, since a bake does not read it. A scan with level views
only misses what is seen through a floor: the poses a world gives look down and up too.

Stand-ins (`WorldOcclusionStandIns`): the clipping peels off what lies beyond each of a box's six planes and drops
the rest; a corner on a plane belongs to both sides, so a face that lies in a plane comes back whole, and a face
whose pieces are not smaller than it stays the triangle it was. The boxes are cut a millimetre smaller than given:
a shaft's sides are stored a float's rounding inside the box that spans the shaft, and without the skin they are
cut away with the lid. The area opened is the check: one sheet over an opening gives the opening's area less the skin. A
stand-in holds positions and triangles only, has no occludee flag (an EditorOnly object must not be in the bake's
list of renderers a build then misses), and its line of the fingerprint ends with a hash of its mesh, since an
opening does not show in the bounds. The inside probe and the blockers go by the occluder flag, so they see the
stand-in and not the mesh it stands for.

## Sky and reflections

A cubemap in use as the scene's reflection is never written in place: the bake deletes the asset and creates it anew (the GUID stays: two bakes
into one path give the same one), and `world/sky_apply` puts the new object on the scene. Stale goes by the record in the
cubemap's meta `userData` (`sky ` and a hash of the material's JSON and the shaping settings); file times are the fallback for a cubemap
without one, and a checkout turns them round. A test that calls a world's old sky step runs that step's real bake when the cubemap is
stale: look at what the old entry point writes before calling it. The probe endpoints have no settings: a world's places come from its own
layout, so the list is an argument. `world/reflection_probes_setup` removes what the list does not name, so a caller sends the whole list.

## Foliage

The occludee flag belongs to the occlusion step, which takes it from a renderer of `hugeFrom` metres or more: the foliage build sets it on
an area it makes and neither judges nor changes it on an area that is there, or the two steps would undo each other for ever. A plant is
asked of the physics scene as it stands at the call: colliders that are switched off (merged props' sources) hold nothing. A test with
`solidLayers` 0 is the bad input: every plant that needs a hold must go, and the triangles kept and dropped must add up to the model's.

## Probe groups

Magic Light Probes writes a group's work folder itself, with a backslash where the set-up writes a slash: the two strings are compared as
folders, or the step and the tool would rewrite each other's for ever. A serialized object reference's instance number is another at
every load: a test that hashes "every serialized value" leaves `m_FileID` and a text's letters out. A group made anew differs from one
that was calculated in the tool's own record (its lists of what it found); the set-up neither writes nor judges that. `lightMeshes`
makes every light mesh's trace points anew, so it is no part of a compare and is asked for by the caller.

## Mesh surgery

A box's corners are used as they are given: a `Bounds` stores centre and half size and gives back limits that are a float's rounding off,
which moves a cut. A cut of a cut mesh is not the same mesh again: where a face lies in a box's side, rounding leaves slivers inside that
the second cut takes, so the source is always the uncut mesh. A triangle counts as cut only when what lies inside has an area (1e-10 m2);
pieces thinner than that are dropped. A channel is written in the form the source has it: `SetUVs` with a list of four-number vectors
makes a uv of four numbers whatever the source had, and `SetColors` with floats makes float colours of bytes. The split's proof lays the
mesh into the first part's place: parts stand where the object stood, and a part that was moved fails the proof. Bakery's storage is
reached by name (`ftLightmapsStorage`, its lists as `IList`); without Bakery a split writes no rows and says 0.

## Scene hygiene

The reference scan reads every serialized property of every kept component, which takes seconds in a scene of thousands of objects: it
runs once a call and is shared by what the call asks. An empty leaf is never taggable and keeps what is above it from the tag: an anchor
may be found by name. A reference from a component that is itself editor time keeps nothing. Whether a record's references count is a
world's word (`ignoredReferrers`), given only after a build: a baker's storage lists every light of its last bake, and by the plain rule
that keeps each of them in the build. A channel rule is tested with a mesh that lacks the channel: the check must find it. A renderer's
`additionalVertexStreams` stand in for the mesh's channels, as the vertex AO writes its colours there.

## Progress

A step that can block the editor for more than a moment shows a progress bar: this is a rule for every tool, new or moved. `WorldProgress`
holds the table of the long endpoints (`Long`: the bar's title, and whether it can be cancelled); each module's `TryHandle` opens the scope
for the paths it owns in its first line, and a loop calls `WorldProgress.Report(what, share)`, which does nothing outside a scope and draws
ten times a second at most. A new long endpoint gets a line in the table and reports from its main loop. Cancel only on a step that reads:
the step asks `WorldProgress.Cancelled` between its pieces and answers with an error that holds `WorldProgress.CancelledText`. The button's
answer arrives only when the bar is drawn, so a `Report(..., now: true)` stands before the question. The frame cost tools show no bar: it
would be in what they time. A scope open at a domain reload is forgotten, and its bar is cleared on load (a flag in SessionState).
Whether the bar is on screen can be read without a picture of the screen: the editor's process has a window with the bar's title.

## Build and upload

An upload is started by a person, from the menu, and no endpoint, script or agent starts one: `WorldSdkUpload` has no public method that
uploads, and none is to be added. What an agent can do is read the plan. The upload cannot be tried without uploading: a change to it is
checked by the plan's text, by reading, and by the person's next upload. EditorCore's module types are internal and open to the main
assembly's name only, so the module lies in the main assembly and calls the SDK assembly's public statics by reflection; the SDK assembly
sees the settings class, which is public. A local test build saves nothing itself but refuses unsaved changes: a world's script saves first.

## Never seen

A number is drawn exactly or the count is wrong: the number goes to the shader as a vector (a colour property is
converted between colour spaces), the views are rendered into a linear target, and a part's faces get corners of
their own with one colour each. A number blended across a face that shares corners with a neighbour marks
buildings as seen that are not, and can leave a visible one without a pixel. A part's rule is checked against a
mark the mesh's maker left in it (a seed in a uv channel, a colour): the share of the area whose face carries the
mark of the thing it is sorted to. A renderer whose place is no plain position, rotation and scale (a turned
child of an unevenly scaled parent) is copied as a mesh in world space. Expected pixel counts in a test are the
pixel centres a face covers, not its area.

## Release gate

An answer of the MCP server is cut twice: an audit lists at most 1,000 findings (`max` is clamped), and an answer
over the server's character budget loses the end of its lists unless the call passes `_maxChars`. A caller that
judges findings must know both: `total` against the length of `findings`, and `bySeverity` for the errors. The
gate's descent (`WorldGate.All`) asks an audit by `root`, an object at a time; a finding there counts only when its
path lies under that object, since an audit asked for a part of the scene adds findings about the part as a whole.
The whole scene's answer and the objects' answers overlap, so a finding counts as often as the larger of the two
lists it. A descent stops where siblings share a name: a path then names the first of them only.
A waiver is tested against real findings of every rule it names; one that matches nothing is a waiver in name.

## Assets written in a loop

`AssetDatabase.CreateAsset` reads other assets back from their files: an asset changed in memory and only marked
dirty loses the change when the next asset of the loop is created. A new asset takes its values before
`CreateAsset`; a changed one is saved at once (`AssetDatabase.SaveAssetIfDirty`), as `world/lightmap_groups` does.

## When you add or change an endpoint

Declare it in `WorldToolsModule.Tools()` (schema, description, a `returns` line), annotate it in `_annotations`, add
it to `_deferring` if it waits and to `SceneWriters` if it changes scene objects, dispatch it in `TryHandle`. Add it
to the README's table.

## Build and test

- The package compiles in the project it is checked out in: `editor/compile_status` through that editor's MCP server.
- `world/shaders` after any change to `Shaders/`: no errors, no material without a shader.
- A change to a shader is looked at on the screen of both worlds.

## Releases

Bump `version` and `url` in `package.json`, `CHANGELOG.md`, commit on `main`, tag `vX.Y.Z`, push the tag
(`.forgejo/workflows/release.yml`). Editor Core first when it changed.
