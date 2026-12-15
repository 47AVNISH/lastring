# Credits

LastRing ships original procedural art plus a small set of **CC0** (public
domain) models. CC0 requires no attribution, but crediting the authors is the
right thing to do and makes the source of every asset auditable.

## Imported 3D models

| Asset | Files | Author | License | Source |
|---|---|---|---|---|
| Nature Kit | `tree_oak`, `tree_default`, `tree_pineTallA`, `tree_palmTall` | Kenney | CC0 1.0 | https://kenney.nl/assets/nature-kit |
| Car Kit | `car_sedan`, `car_suv`, `car_van` | Kenney | CC0 1.0 | https://kenney.nl/assets/car-kit |
| KayKit City Builder Bits | `dumpster`, `bush`, `box_A`, `box_B`, `bench`, `firehydrant`, `trash_A`, `streetlight`, `watertower` | Kay Lousberg | CC0 1.0 | https://kaylousberg.com |

Files live in `Assets/Resources/Models/Kenney/` and
`Assets/Resources/Models/KayKit/City/`, loaded by
`Assets/Scripts/Unity/ModelLibrary.cs`. Every model is cosmetic: the
simulation owns collision, and the procedural builder remains the fallback if
a file is missing.

### Reviewed and rejected

| Pack | Why it is not shipped |
|---|---|
| KayKit Adventurers (`Knight`/`Rogue`/`Ranger`) | CC0 and technically fine, but the medieval fantasy silhouette does not fit a modern military shooter. Removed in v1.17. |
| *The Hermit's Blessing outfit* | Not usable: the meshes are **Ninja Ripper game rips** (object names end in `.rip`), have no skeleton, skin weights or animation, and carry no license file. Nothing from it is copied into the build. |

## Everything else

The arena, terrain texture, buildings, props, soldiers, weapons, vehicles
(fallback), FX, sky, icons, and audio are generated procedurally from code.
No third-party textures, fonts, or audio are bundled.

## Rules for adding assets

1. Only add assets whose license allows commercial use. Prefer **CC0**.
2. Record the pack, author, license and URL in this file in the same commit.
3. Do not commit **Mixamo** source files to this public repository: the Adobe
   license allows their use in a build, not redistribution as assets.
4. Never commit ripped game assets (PUBG, CODM, Fortnite, Call of Duty, etc.).
5. Keep the raw download out of git; commit only the files the game loads.
