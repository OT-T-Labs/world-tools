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

An endpoint that writes assets takes `write: false` where it says so: it then writes nothing and answers how its
result would differ from what is there.

## Settings

A tool keeps what it must know of a world in a settings asset of that world: paths, areas, names of scene objects.
One asset a tool, anywhere under `Assets`. Create it with **Assets > Create > OTT Labs > World Tools**, or with
`world/settings`:

```json
{ "tool": "rain", "create": true, "settings": "Assets/World Tools/Rain.asset",
  "set": { "material": "Assets/Materials/Rain Streaks.mat", "renderers": ["Weather/Rain"],
           "nearArea": { "x": -50, "y": -50, "width": 100, "height": 100 } } }
```

An asset reference is written as the asset's path. An endpoint of a tool finds the only settings asset of its kind;
with several, `settings` names the one to use.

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

## Weather preview

At runtime a world's weather driver sets the shader globals that the sky, the rain bands, the plants and the wet
surfaces read. In edit mode nobody does, and everything shows its default: heavy rain, a gusty wind, the usual
lightning, fog, normal traffic. **OTT Labs > World Tools > Weather Preview** (`world/weather_preview`) sets them for
a look or a render, as if the state had stood for long: by `level` (`off`, `light`, `heavy`, `storm`, with `storm`,
`fogOn` and `trafficLevel`) or by the channels' own numbers; `clear` returns to the default. Nothing is saved.
`world/weather_state` answers what the shaders see now. A lightning flash that a stopped play session left standing
is taken back whenever the editor returns to edit mode.

## Vertex AO

A lightmapped surface has its contact shade from the bake. What is lit by light volumes or probes sees only their
coarse cells: its insides, its undersides and the corners where it meets a wall stay as bright as its open faces. The
vertex AO traces a hemisphere of rays at every vertex against the scene's solid geometry and writes the result into
the alpha of the vertex colour. The Standard LV family and `Wet Metal` multiply their occlusion by it, scaled by the
material's `_VertexAO`.

- **Targets**: active mesh renderers without a lightmap, on the settings' shaders, that nothing moves (a rigid body,
  an animator, a pickup, object sync, a property block, a renderer or transform field of an UdonSharp behaviour) and
  whose mesh is not moved by its vertex shader. `world/vertex_ao_report` lists how many, and why the others are not.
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
   (`maxShared`, `alwaysModels`, `areas`) and budgets.
2. **OTT Labs > World Tools > Vertex AO > Bake And Apply** (`world/vertex_ao_apply`) after a lighting bake, and again
   whenever what stands near the targets changed. It runs for minutes in a large scene. A mesh combiner must be
   reverted first: it draws its outputs in place of the sources.
3. **Revert** (`world/vertex_ao_revert`) before anything rebuilds the models the AO was baked on: a copy would outlive
   its model.

`world/vertex_ao_apply {write: false}` bakes without changing anything and answers how the result differs from what
is applied: `identical` when nothing near the targets changed since.

## From a world's own editor scripts

```csharp
string answer = OTTLabs.WorldTools.WorldTools.Call("world/rain_stop_maps", "{\"write\": false}");
bool ok = OTTLabs.WorldTools.WorldTools.Succeeded(answer);
```

`Call` takes any endpoint's path and a JSON body and returns the JSON answer:
`{"success": true, "result": ...}` or `{"success": false, "error": "..."}`. The assembly it lives in has no
dependencies, so a script that calls it compiles in any project with the package.

## The Overview window

**OTT Labs > World Tools > Overview** shows what `world/status` and `world/shaders` answer: what is installed, and
whether every shader compiles and every material has its shader.

## License

MIT, see `LICENSE`.
