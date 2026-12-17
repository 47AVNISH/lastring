# Imported models

Everything in this folder is loaded at runtime by
`Assets/Scripts/Unity/ModelLibrary.cs` through `Resources.Load`. The folder is
small on purpose: every file here ships inside the APK.

## Contents

| File | Used by | Notes |
|---|---|---|
| `tree_oak.fbx`, `tree_default.fbx` | `WorldBuilder.BuildTree` (broadleaf) | |
| `tree_pineTallA.fbx` | `WorldBuilder.BuildTree` (pine) | |
| `tree_palmTall.fbx` | `WorldBuilder.BuildTree` (palm) | |
| `rock_*.fbx` | `WorldBuilder` rock line | |
| `car_sedan.fbx`, `car_suv.fbx`, `car_van.fbx` | `VehicleVisual.Build` | |
| `Textures/colormap.png` | car kit atlas | Required by the car materials |
| `KayKit/City/dumpster.fbx`, `bush.fbx`, `box_A.fbx`, `box_B.fbx` | `WorldBuilder` street furniture | |
| `KayKit/City/streetlight.fbx` | `WorldBuilder` lamp posts | Same 5.5 m collision box as the procedural pole |
| `KayKit/City/bench.fbx`, `firehydrant.fbx`, `trash_A.fbx` | `WorldBuilder` dressing pass | Own `Prng`, own footprint |
| `KayKit/City/watertower.fbx` | `WorldBuilder` rooftops | Visual only |
| `KayKit/City/citybits_texture.png` | city bits atlas | Shared by every KayKit prop |
| `KayKit/City/building_A..F.fbx` | not wired yet | Modular 2 m city pieces, kept for the block assembler |
| `Characters/hooded-rogue-rigged.fbx`, `guitarist-rigged.fbx`, `samurai-rigged.fbx` | `PlayerVisual.TryCharacterBody` (Locker → CHARACTER MODEL) | Local player only; optional body, procedural soldier stays the fallback |
| `Characters/<name>_basecolor.jpg` | same | Base-colour atlas extracted verbatim from the FBX's embedded `Content` (the importer leaves it unmapped, so the body would render white) |

Sources: [Kenney](https://kenney.nl) Nature Kit and Car Kit,
[KayKit](https://kaylousberg.com) City Builder Bits and
[Grab3D](https://grab3d.com/models/characters/hooded-rogue/) character rigs,
all **CC0 1.0**. See `Docs/CREDITS.md`.

## Rules

1. **Collision is owned by the simulation.** Imported meshes are visual only;
   `ModelLibrary.Spawn` strips colliders and rigidbodies. Gameplay footprints
   still come from `WorldBuilder.AddObstacle` / `MatchSim.Solid`.
2. **Never replace, only overlay.** Procedural builders run first and their
   renderers are hidden when a model exists. A missing file must leave the
   procedural stand-in visible.
3. **Name the file after the `ModelLibrary` key.** `Resources.Load` takes the
   path without the extension: `Models/Kenney/tree_oak`.
4. **Keep the source units.** `ModelLibrary` normalises scale and grounds the
   lowest vertex, so a 1 m or 100 m asset both work. Do not pre-scale in the
   editor.
5. **Import settings:** scale factor 1, generate colliders **off**, normals
   import on, read/write off, mesh compression medium. Materials extract as
   embedded sub-assets.
6. **License first.** Only CC0 / permissive assets that may be redistributed.
   Record pack, author, license and URL in `Docs/CREDITS.md` in the same
   commit. Never commit Mixamo source files or ripped game assets.
