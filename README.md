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
| `world/status` | The package's version, what it finds installed beside it, how many of its shaders compile, its endpoints |
| `world/shaders` | Each shader with its compile errors and the number of material assets that use it; materials whose shader is missing |

## The Overview window

**OTT Labs > World Tools > Overview** shows what `world/status` and `world/shaders` answer: what is installed, and
whether every shader compiles and every material has its shader.

## License

MIT, see `LICENSE`.
