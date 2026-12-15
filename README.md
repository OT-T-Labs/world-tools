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
