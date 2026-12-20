# Changelog

## 0.1.1

- **Vertex AO**: a refinement pass traces only the edges that no earlier pass traced. An edge traced and left whole
  keeps its ends and its middle, so it is traced once instead of in every pass. Where the refinement goes deep, the bake
  traces about half the rays (143 renderers at growth 12: 1.05 to 0.55 billion rays, 285 to 154 s); where most models
  stop after the first pass, a few per cent (2,291 renderers at growth 4: 1.90 to 1.76 billion rays, 527 to 478 s).
- **Vertex AO, changed result**: points of one pass that lie within 0.1 mm of each other are traced once, as the first
  of them in the pass. With fewer points in a pass that is sometimes another of them, so a bake is not bit for bit the
  one 0.1.0 makes; each version gives the same result every time. Measured on 143 renderers: of 1,012,647 original
  vertices 99.95 % keep their shade exactly, 84 differ by more than 1/255, the largest by 10/255, and the mean is the
  same.

## 0.1.0

- **Shaders**: 27 shaders and their 25 include files in `Shaders/`: the Standard LV surface family, the material
  atlas, wet surfaces, rain and fog, sky, towers, traffic, signs, fire, steam, water, foliage. They keep the asset
  GUIDs they had in the worlds they come from, so those worlds' materials find them here.
- **Endpoints**: `world/status` and `world/shaders`.
- **Window**: OTT Labs > World Tools > Overview.
- **Settings**: a tool's values for one world in a settings asset; `world/settings` reads, changes and creates them.
- **Rain**: `world/rain_stop_maps`, `world/rain_tile_mesh`, `world/rain_use_tile`, `world/rain_probe`,
  `world/rain_preview`, the menu OTT Labs > World Tools > Rain, and the rain settings asset.
- **For editor scripts**: `OTTLabs.WorldTools.WorldTools.Call(path, json)` reaches every endpoint.
- **Vertex AO**: `world/vertex_ao_report`, `world/vertex_ao_apply`, `world/vertex_ao_revert`, `world/vertex_ao_drop`,
  `world/vertex_ao_swap`, `world/vertex_ao_debug`, `world/vertex_ao_strength`, `world/vertex_ao_stats`, the menu OTT
  Labs > World Tools > Vertex AO, and the vertex AO settings asset. The debug shader is `Hidden/OTT Labs/Vertex AO
  Debug`.
- **Weather preview**: `world/weather_preview`, `world/weather_state`, the menu OTT Labs > World Tools > Weather
  Preview; the lightning flash goes back to none when the editor returns to edit mode.
- **Atlas**: `world/atlas_report`, `world/atlas_build`, `world/atlas_mesh`, `world/atlas_apply`, the menu OTT Labs >
  World Tools > Atlas, and the atlas settings asset. The build reads a manifest of classes, pieces and rows and makes
  the texture arrays, the table, the six atlas materials and the rows' own materials. The helper shader of the array
  builder is `Hidden/OTT Labs/Atlas Mip Blit`.
- **Vertex AO**: a bake without writing compares meshes that are marked not readable as well. What moves while the
  world runs is the settings' `movedPaths`, no longer read off the public fields of UdonSharp behaviours; the report
  names what the behaviours' serialized fields point at that takes AO without a decision.
- **Light volumes**: `world/light_volumes_report`, `world/light_volumes_refill`, `world/light_volumes_voxel`,
  `world/light_volumes_atlas`, the menu OTT Labs > World Tools > Light Volumes, and the light volume settings asset:
  the voxels inside solids, hollows and plants take the light of the air beside them.
- **Light volumes**: `world/light_volumes_coverage` (where the volumes light alone), `world/light_volumes_probes`
  (light probes only on the renderers the volumes do not light alone) and `world/light_volumes_shaders` (every
  shader in the scene and where its ambient light comes from; a gate for the ones that read no volume), with their
  menu items and the settings' `probePaths`, `ownLight` and `flatAmbient`. For editor scripts:
  `OTTLabs.WorldTools.LightVolumeCoverage` (`Usage`, `Share`, `AtVertices`).
- **Light probes**: `world/probes_prepare`, `world/probes_restore`, `world/probes_clean`, the menu OTT Labs > World
  Tools > Light Probes, and the light probes settings asset: proxy colliders for what a probe calculation would not
  take for solid, and the probes inside closed geometry, in closed shells and on light meshes removed.
- **Settings**: a layer mask is read and written as its number.
- **Rain exposure**: `world/exposure_scan`, `world/exposure_apply`, the menu OTT Labs > World Tools > Rain Exposure,
  and the rain exposure settings asset: every thing drawn by a material with a wet layer is asked by rays whether
  rain reaches it, and what none reaches is drawn by the material's dry twin.
- **Wet mask**: `world/wet_mask_bake` and `world/wet_mask_probe`, the menu OTT Labs > World Tools > Wet Mask, and the
  wet mask settings asset: the mask of `OTT Labs/Wet Facade` (moss, rain exposure, puddle depth, corners) baked from
  the scene, in a uv set or over world x and z, compared with the mask on disk at every bake.
- **Frame cost**: `world/frame_time`, `world/frame_census`, `world/frame_lods` and the menu OTT Labs > World Tools >
  Frame Cost: what a view costs to draw in the editor, what it has in its frustum, and a trial of LOD distances in
  play mode that keeps every group's size.
- **Weather driver**: the UdonSharp behaviour `OTTLabs.WorldTools.Udon.WorldWeather` in `Runtime/Udon` (rain level,
  storm, fog, traffic, lightning with a flash that cannot strobe, thunder; listeners get `_OnWeather`, `_OnTraffic`
  and `_OnThunder`), `world/weather_driver`, the menu OTT Labs > World Tools > Weather Driver, and the weather
  settings asset. The package depends on the VRChat Worlds SDK.
- **Lightmaps**: `world/lightmap_groups` (Bakery lightmap groups sized from their surface and their aim, the packer
  chosen by a prediction of both of Bakery's packers), `world/lightmap_overlaps` (lightmap texels two charts of a
  renderer share), `world/lightmap_texels` (texels near square and dense enough, predicted and baked),
  `world/lightmap_replay`, the menu OTT Labs > World Tools > Lightmaps, and the lightmap settings asset.
- **Bake**: `world/bake_run` (a full Bakery bake with the checks before it, the proof that it wrote its lightmaps and
  its follow-up, as one editor pipeline of the OTT Labs MCP server; a world's own steps come from the settings),
  `world/bake_verify`, `world/bake_settings` (Bakery's values for the scene and its record of the graphics card), the
  menu OTT Labs > World Tools > Bake, and the bake settings asset.
- **Light volumes**: `world/light_volumes_setup` makes the set-up object and a volume a box from the settings'
  `volumes`; `world/light_volumes_atlas` takes `ifOlderThanLightmaps` and `check` and answers the state of the atlas
  file. The report's and the refill's answers begin with their sums over all volumes.
- **Occlusion**: `world/occlusion_prepare` (occlusion flags by a rule of path prefixes, the Occlusion Area, Umbra's
  values; what the settings' `neverCulled` names carries no occludee flag and is not culled by its box at run time
  either; an occluder with faces in one of the settings' `openings` leaves the occluding to a stand-in, its mesh
  without what lies in the boxes, EditorOnly and never drawn, by the shader `Hidden/OTT Labs/Occluder Stand-in`),
  `world/occlusion_state` (missing, stale or current, by a fingerprint of what a bake reads),
  `world/occlusion_bake`, `world/occlusion_scan` (false culls from the poses a world gives, every hit confirmed by
  three renders, the outcome kept in the bake's record), `world/occlusion_inside`, `world/occlusion_blockers`, the
  menu OTT Labs > World Tools > Occlusion, and the occlusion settings asset.
- **Never seen**: `world/seen_scan` (what no player sees from the spots a world gives: things by their renderers,
  LOD groups under a root, or the faces of one mesh sorted by footprints; per thing the spots it shows from, its
  pixels and its best spot), the menu OTT Labs > World Tools > Never Seen, and the replacement shader `Hidden/OTT
  Labs/Seen ID`.
- **Size**: `world/build_report` (what the last build holds, with report.txt and assets.tsv), `world/size_groups`
  (what each group of assets costs in the download, built alone as a compressed bundle; the last build's report is
  kept), `world/size_compare`, `world/size_limits`, `world/renderer_inventory`, the menu OTT Labs > World Tools >
  Size, and the size settings asset.
- **Release gate**: `world/release_gate` (errors, warnings, upload blockers and notes from the editor's state, the
  shaders, the VRChat SDK, the OTT Labs MCP server's audits with a world's waivers, and a world's own checks, which
  are entries of the settings; every finding of an audit is read, past the 1,000 one answer lists), the menu OTT Labs
  > World Tools > Release Gate, and the release gate settings asset.
- **Static combine**: `world/combine_plan`, `world/combine_apply`, `world/combine_revert`, `world/combine_state`,
  `world/combine_inspect` (placed props merged by cells into LOD groups, a submesh a material, where their light and
  reflections stay what they were; the sources off and out of a build, and back by the record), the menu OTT Labs >
  World Tools > Static Combine, and the static combine settings asset.
- **Diet**: `world/diet_meshes` (generated meshes marked not readable where nothing needs them readable),
  `world/diet_mips` (the scene's textures on Kaiser mipmaps), `world/shader_variants` (a shader's variants compiled as a
  build compiles them), the menu OTT Labs > World Tools > Diet, and the diet settings asset.
- **Build and upload**: `world/test_build_start` and `world/test_build_status` (a local test build by the VRChat SDK),
  `world/upload_plan` (what an upload would send, read-only), the menu item OTT Labs > World Tools > Build > Upload
  World... (the upload, which no endpoint starts), the build and upload settings asset, and the assembly
  `OttLabs.WorldTools.Sdk.Editor` for what touches the VRChat SDK (Worlds SDK 3.11.0-beta.3 or newer).
- **Light meshes**: `OTTLabs.WorldTools.LightMeshes` for a world's builders (a renderer or a lit pane made a Bakery
  light mesh with its Bakery/Light material and its MLP Light), `world/light_meshes`, `world/light_mesh_configure`,
  `world/light_mesh_pane`, `world/light_mesh_mlp`, `world/lights_in_box`, `world/light_probe_at`, and the menu OTT Labs >
  World Tools > Light Meshes.
- **Sky and reflections**: `world/sky_apply` (the skybox, the fog in the sky's haze colour, the sky's cubemap as the
  scene's reflection), `world/sky_bake` (the sky alone into a cubemap in linear light; the horizon's brightness told to
  the materials that fade into it), `world/sky_state` (what the cubemap holds, and whether it is stale by a record of
  what was baked), `world/reflection_probes_setup` (baked box probes from a list of places),
  `world/reflection_anchors` (which probe a renderer mirrors), the menu OTT Labs > World Tools > Sky And Reflections,
  and the sky settings asset.
- **Foliage**: `world/foliage_build` (a mesh asset and a renderer an area from a plant generator's model, with uv1 as
  the four numbers the foliage shader reads, the box wider than the vertices by the wind's sway, and without the
  plants that no wall or ground holds), `world/foliage_sway` (the boxes against the strongest wind),
  `world/foliage_report`, the menu OTT Labs > World Tools > Foliage, and the foliage settings asset.
- **Mesh surgery**: `world/mesh_cut` (boxes of the world cut out of an object's mesh, every channel kept in its form;
  several boxes, whole triangles only, a bare mesh for a collider), `world/mesh_cut_restore`, `world/mesh_split` (the
  triangles in a box as an object of their own that keeps the lightmap and gets its row in Bakery's storage),
  `world/mesh_split_proof`, the menu OTT Labs > World Tools > Mesh Surgery, and the mesh surgery settings asset.
- **Scene hygiene**: `world/hygiene_editoronly` (subtrees that are provably bake or editor time only tagged EditorOnly,
  by a scan of every reference of the scene), `world/hygiene_referrers`, `world/hygiene_inactive`,
  `world/hygiene_leftovers` (hidden root objects tools left behind), `world/hygiene_channels` (meshes that lack a
  channel their shader reads, by rules), the menu OTT Labs > World Tools > Scene Hygiene, and the scene hygiene
  settings asset.
- **Light probes**: `world/probes_setup` (the Magic Light Probes groups from a list of places: made, placed, sized,
  handed their compute shaders and work folder, set to the settings' `groupValues`; a compare first), and the
  settings' `toolFolder`, `toolsRoot`, `cornerSpacingShare`, `cornerSpacingLeast` and `groupValues`.
- **Settings**: an asset reference written as a model file's path is the model, not the first of its parts.
- **Sky**: a bake saves the materials it tells the horizon to, and no other asset.
- **Progress**: every endpoint that can take long shows the editor's progress bar while it runs, with what it is at
  and how far in the longest steps, and a Cancel button on the release gate and the false-cull scan.
- **Vertex AO**: the report's `namedByBehaviours.undecidedNames`.
- **Vertex AO**: the settings' `copyEachPlacement` gives every placement a mesh copy of its own instead of one shared
  mesh and a colour stream a placement, for a mesh combiner that leaves renderers with extra vertex streams alone.
- **Shader switches**, each off or at the value that keeps what the shader drew before:
  - `OTT Labs/Standard LV Atlas`: `_VertexShelter` (the rain shelter from the vertex colour's blue) and
    `_DecalPullUV3` (the decal pull from uv3 z and w), for meshes whose colours and uv3 carry other data.
  - `OTT Labs/Standard LV Transparent`: `_DIFFUSE_NOT_PREMULTIPLIED`, the diffuse added whole at any alpha.
  - `OTT Labs/Wet Facade`, `OTT Labs/Shower Water` and `OTT Labs/Bath Steam`: `_LightVolumes` (off: the renderer's
    light probe).
  - `OTT Labs/Rooftop Fog`: `_FOG_ABOVE_ONCE` (the top or underside colour once for the stack) and `_SliceGap`.
  - `OTT Labs/Shower Water`: `_TailDrift`, which way a streak's tail points along the drift.
  - `OTT Labs/Bath Steam`: `_SOFT_CONTACT` (a soft contact with the depth texture) and `_EdgeOffset`.
- **Wet Facade**: the splash rings are only worked out where a splash is set.
