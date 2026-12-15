# OTT Labs World Tools: working on the package

This repository is the Unity package `de.ott-labs.world-tools`: the shaders and editor tools that the worlds share.
Its repository is `Y:\Git\world-tools`; the work branch is checked out as a git worktree at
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
- No en or em dashes; plain " - ". Commits say what the change does; no trailers. `main` is the release line: work
  on a branch, never push work in progress to `main`.

## Layout

| Area | Files |
|---|---|
| Module | `Editor/WorldToolsModule.cs`: declarations, annotations and dispatch of every `world/*` endpoint |
| Package facts | `Editor/WorldToolsPackage.cs`: paths, the installed stacks, the shader file lists |
| Shader report | `Editor/WorldToolsShaders.cs`: what `world/shaders` answers |
| Window | `Editor/WorldToolsWindow.cs`: OTT Labs > World Tools > Overview |
| Shaders | `Shaders/*.shader`, `Shaders/*.cginc` |
| Checks | `Tools~/check_comments.py` |

## The worlds

- **OTT City Streets** (`E:\Unity\OTT City Streets`) reads the package. Its own shaders are in
  `Assets/OTT City Streets/Shaders/Street`. Its port tools (`Docs/Scene/port_*.py`) copy no shader any more
  (`Docs/Scene/package_shaders.py`); their edit tables say how the package's files differ from Cyrus Appartment's.
- **Cyrus Appartment** (`E:\Unity\Cyrus Appartment`) still draws with its own copies under `Assets/Cyrus/Shaders`,
  with the same GUIDs. 14 of the files differ from the package's (the edits OTT City Streets needed). Before that
  world reads the package, each difference gets a switch or a default that leaves the Appartment's look as it is,
  checked on its screen; then its copies are deleted in the same step as the package is installed.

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
