# LastRing

A **4v4 battle royale and respawn shooter for phones and PCs over local WiFi** - no internet, no
servers, no accounts. One player hosts, everyone on the same network joins,
two teams of four fight across a shrinking-zone arena, or pick **Team
Deathmatch**, **Domination** or **Gun Game** for a short respawn match.

Built with **Unity 6** + a pure-C# game core that runs headless (the whole
match simulation is unit-tested with `dotnet`).

📘 **[Technical Design Document](Docs/TechnicalDesign.md)** — architecture, every system,
tuning knobs, the free-asset pipeline, and the roadmap.

```
royale/
├── Assets/
│   ├── Scripts/
│   │   ├── Core/          # pure C# — weapons, zone, match rules, protocol
│   │   └── Unity/         # third-person controller, touch input, LAN sockets, HUD
│   │       └── Net/       # TCP game socket + UDP LAN discovery
│   ├── Editor/SceneBuilder.cs   # generates the scene + player settings
│   └── Scenes/Main.unity        # generated (empty — everything is code-built)
├── tests/                 # dotnet test runner for the game core
├── Packages/manifest.json
└── ProjectSettings/
```

## Play it (editor)

1. Install **Unity 6** (6000.3.x) via Unity Hub.
2. **Open the project**: Unity Hub → *Add* → select this `royale` folder.
3. Open `Assets/Scenes/Main.unity` and press **Play**.
4. One player clicks **HOST GAME**, everyone else clicks the room that appears
   (or joins by IP). The host presses **START MATCH** once each team has a
   player.

The game bootstraps itself even in an empty scene — the camera, lighting,
arena and UI are all created from code.

## Controls

| Action | Desktop | Touch |
|---|---|---|
| Move | WASD | left-side virtual stick |
| Look | mouse | drag on the right half |
| Fire | left mouse | FIRE button |
| Jump | Space | JUMP |
| Reload | R | R |
| Swap weapon slot | Q | SWAP |
| Grenade | G | G button |
| Medkit | H | M button |
| Revive a downed teammate | F | REVIVE button |
| Class ability | C | ABILITY button |
| Enter / exit vehicle | E | ENTER |
| Drive (first seat = wheel) | WASD | left stick |
| Sprint | Shift | push the stick to the edge |
| Pause / menu | Esc | II button |
| Preview the touch layout | F1 | — |
| End a solo practice round now | F9 | — |

## Build for phones (same WiFi)

1. Install the **Android Build Support** module first (Unity Hub → *Installs* →
   select Unity 6 → *Add Modules*), then *File → Build Settings* → pick
   **Android** (or iOS) → *Switch Platform*.
2. Connect the phone, *Build And Run* (Android needs the usual SDK/NDK setup
   in *Preferences → External Tools*; iOS needs a Mac — Xcode).
3. Everyone connects to the **same WiFi**. The host's game appears in the join
   list automatically; if your network blocks broadcasts, type the host's IP
   (shown while hosting) into *Join by IP*.
4. Windows firewall: allow Unity/player traffic on first run — LAN discovery
   uses **UDP 47778**, the game runs on **TCP 47777**.

Landscape orientation is preconfigured. Everything (arena, weapons, sounds,
UI) is generated at runtime — the build has no asset bundles to ship.
The art is a hybrid: procedural weapons and street furniture, plus
**CC0** imported sets loaded by `ModelLibrary.cs` and normalised at runtime:
Kenney trees/rocks/cars and KayKit **City Builder** props (dumpsters, bushes,
crates, streetlights, benches, hydrants, bins, rooftop water towers). City
blocks are assembled from KayKit `building_A..F` modules inside their existing
collision boxes. Soldiers are procedural, built from primitives in
`PlayerVisual.cs` — two-segment arms, a two-handed weapon hold, aim / sprint /
reload poses and a live Locker turntable preview (v1.21). Team-coloured
emissive accents (helmet band, back plate, pads) keep the operator readable
against the map (v1.23). Every imported
model is cosmetic
and falls back to its procedural stand-in if the file is missing, so collision
and the seeded map stay identical. Guns keep their rarity accents and muzzle
flashes; buildings keep their window frames, awnings, balconies, parapets and
roof machinery. Cars lean into turns and darken as their hull takes damage. See
`Docs/CREDITS.md` for asset provenance.

## Play over the internet (relay)

Same WiFi? Skip this section - LAN discovery needs no server at all. Across
different networks, run the tiny byte relay once on any always-on PC or VPS.
It only forwards bytes; the hosting player's game is still the server:

```
cd relay
dotnet publish -c Release -o out
out/LastRingRelay.exe 47779          # Windows
dotnet out/LastRingRelay.dll 47779   # Linux / macOS
```

Open inbound **TCP 47779** on that machine - that is the only port anyone
ever touches, and no player needs router port forwarding (all connections
are outbound). In the game: **ONLINE PLAY** -> type `relayhost:47779` ->
**HOST ONLINE** -> share the 4-letter code on the lobby screen; friends
enter the same address plus that code -> **JOIN ONLINE**. The address and
last code are remembered. See `relay/README.md` for the wire protocol.

## Game modes

* **Battle Royale** - the full loop: loot, buy stations, vehicles, airdrops,
  DBNO revives and a shrinking zone; last team standing wins.
* **Team Deathmatch** - your loadout primary, 2.5 s respawns, first team to 40
  eliminations; no zone and no ground loot.
* **Domination** - three flags (A/B/C) with clear rings on every map. Stand
  in a ring to capture (7 s solo, faster with more bodies); every flag held
  pays one point per second, first team to 200 wins (8 min cap).
* **Gun Game** - every elimination promotes you one step: rifle, SMG,
  shotgun, DMR, sniper, pistol. A pistol kill finishes the match for your
  team; dying respawns you with your current ladder weapon.

Respawn modes share the same no-loot, no-zone loop and hand every player a
full-magazine loadout. The simulation still runs at a fixed 50 Hz; remote
players are rendered on an interpolated clock (120 Hz browsers included), so
a 50 Hz host looks smooth on a 120 Hz phone without raising network cost.

## Loadouts and killstreaks

The **LOADOUT** sheet (main menu) picks your spawn primary: rifle, SMG,
shotgun, DMR or sniper. It applies to every mode except Gun Game, which owns
the ladder; loot, buys and pickups still replace the gun mid-life.

**Killstreaks** are earned per life and reset on death: **UAV** at 3 kills
(reveals enemies on your team's minimap for 20 s), **SUPPLY** at 5 (refills
magazine, reserve, vest and grenades) and **AIRSTRIKE** at 7 (five bombs walk
a 10 m line across the aim point). Call them from the strip under the score
bar, by tapping it on a phone, or with keys **6/7/8** on desktop. Gun Game
has no streaks.

**SOLO practice** fills both sides with host-driven bots (three teammates and
four opponents) so any ruleset can be played alone. Bots move with wall
sliding, hold line of sight, strafe and burst-fire through the same sim APIs a
client uses; they appear in snapshots, the scoreboard and the kill feed. Bots
exist **only** in solo - a hosted LAN match is always humans only.

## Game rules

* 4v4, first team wiped out loses; if time or the zone runs out, the team with
  more survivors wins (ties broken by fewer deaths).
* The zone shrinks in phases — hold, close, hold, close — and burns anyone
  outside it.
* Weapons: **Rifle** (full-auto), **Shotgun** (8-pellet burst), **Pistol**
  (semi-auto, hard-hitting) in **two swappable slots** — loot fills the free
  slot, Q/SWAP toggles.
* **CODM-style loot** respawns across the map: weapons roll a **rarity**
  (common → legendary, scaling damage/mag/spread) plus **attachments**
  (scope, grip, stock, extended mag…), and there are level 1–3 **vests**
  (absorb damage until they break) and **helmets** (blunt headshots),
  **grenades** (thrown with falloff damage), **medkits** (2.2 s channel,
  cancelled by moving or taking damage) and **credits**.
* **DBNO knockdowns & revives**: lethal *player* damage drops you to your
  knees instead of eliminating you — you bleed out in 20 s unless a
  teammate channels a **5 s revive** next to you (moving, taking damage or
  walking out of range breaks the channel; you come back with 50 HP).
  Any damage while downed finishes you, and the zone is instantly lethal
  to a downed player. Downed players can only crawl; shooting, reloading,
  swapping, throwing, healing and looting are all blocked. The knocker
  gets the elimination credit on a bleed-out.
* **Vehicles**: five seeded 4-seat hulls (600 HP) are parked around the map —
  walk up and press **E / ENTER** to take the first free seat (seat 1 is the
  wheel: WASD / the left stick steers and throttles, forward and reverse).
  Mounted players can't shoot, throw, heal, revive or loot, so a ride is a
  trade-off. The hull is a target for everyone: at 0 HP it explodes, ejects
  every rider for 55 blast damage and stays as a burnt wreck, and a moving
  hull rams anyone it runs over (up to 40 damage).
* **Airdrops**: at 1:00 and then every 1:30 a crate parachutes into the
  circle — everyone sees **AIRDROP INCOMING** and the falling crate shows on
  the minimap. It can't be looted until it touches down, and it never
  respawns once taken. Inside is a guaranteed **Epic or Legendary gun** with
  attachments; the landing spot is seeded, inside the zone and clear of
  buildings, so both teams race for the same drop.
* **Buy stations**: three seeded terminals (cyan dots on the minimap) serve
  a fixed five-item menu — **VEST MK II $75, HELMET MK II $50,
  MEDKIT $40, FRAG GRENADE $30, EPIC GUN $150**. Stand within 3.5 m and the
  panel opens (keys **1-5** on desktop, tap the rows on touch); the host
  validates station, reach, credits and caps on every purchase, and each
  elimination pays **50 credits** toward the shop.
* **Classes**: pick one of four before the match starts — **FIELD MEDIC**
  (RESTORE: instant +40 HP, +30 HP to allies within 6 m), **SCOUT** (REVEAL:
  tags every enemy within 25 m on the friendly minimaps for 6 s), **BREACHER**
  (OVERCHARGE: your damage ×1.5 for 6 s, bullets and vehicles alike) and
  **SPRINTER** (SLIPSTREAM: +35 % move speed for 6 s). Each has a 40–45 s
  cooldown shown on the HUD chip (tap it, or press **C** on desktop); abilities
  need a live, un-downed, un-seated player to fire.
* Respawns are on a timer during the match; the zone decides stalemates.
* **Mobile UX pass**: landscape-only (both ways — flipping the phone is fine),
  a notch-safe canvas (`Screen.safeArea` shifts both the HUD and the touch
  hit-tests together), and touch input aligned with desktop (dragging the stick
  or the camera up means *up* — the axes share one screen→GUI conversion).
  On desktop, **F1** previews the full touch HUD with clickable buttons, so
  the mobile layout can be tested without a phone.
* **Motion aim (gyro)**: an optional absolute-attitude gyro adds fine aim on
  top of touch drag (sensitivity + invert in Settings). It reads deltas in the
  Earth-fixed frame, so screen orientation and walking do not drift the view.
* **In-game map maker**: **MAP MAKER** on the main menu opens a top-down
  orthographic view of the selected arena with a 2 m grid. Pick a piece from
  the palette (wall, crate, container, low wall, tower, barrier, doorway,
  pillar), tap a cell to place, drag to paint a line, two-finger drag to pan
  and pinch to zoom (scroll + right-drag on desktop). Pieces go down *after*
  the procedural map, so nothing moves - they only add cover, and the editor
  refuses cells the arena already occupies. A layout is capped at 240 pieces
  (the editor counts up to it), **UNDO/REDO** steps a whole stroke at a time
  (Ctrl+Z / Ctrl+Y on desktop), and **COPY/IMPORT** move a layout through the
  clipboard as the same `v1;…` code the host ships to clients - so a built map
  can be shared over any chat app with no server and no account. The layout
  saves per arena and travels to every joining client in the handshake, so all
  eight players fight over the same hand-built cover.
* **Progression**: every finished match pays XP for kills, damage and the
  result (practice pays 75 %), stored locally in `PlayerPrefs`. Levels run to
  50 with rank bands (**Recruit → Private → … → Colonel → Warlord → Legend**),
  the menu shows a level badge, rank, XP bar and match count, and the results
  screen itemises the payout and calls out a level-up. Solo now shows that
  results screen too, with PLAY AGAIN wired to the practice round.
* **Gun feel**: sustained fire opens the cone (bloom) on top of the per-weapon
  spread, aimed fire grows it at a third of the rate and recovers faster, and
  the crosshair gap tracks the live spread so the reticle never lies. Recoil
  keeps its weapon-specific climb with a little alternating sway.
* **120 Hz-ready rendering**: the host still simulates at 50 Hz and streams
  30 Hz snapshots, but remote bodies replay stamped poses on a render clock,
  so a 120 Hz phone draws smooth motion instead of 30 Hz stepping - no extra
  bandwidth.
* **LAN robustness**: the scoreboard shows live round-trip ping (green under
  80 ms, amber under 160 ms, red above), and a client that loses the host
  before or after a match retries the same address up to three times, four
  seconds apart, instead of dumping the player to the menu. A mid-match drop
  still ends cleanly - rejoining with a new id would leave a ghost scoreboard
  row.

## Architecture

* **`Assets/Scripts/Core`** — engine-agnostic game logic (deterministic RNG,
  binary protocol, zone simulation, match rules). No `UnityEngine` reference,
  so it compiles and runs under plain .NET.
* **`Assets/Scripts/Unity`** — thin presentation layer: third-person
  CharacterController, twin-stick touch input, snapshot interpolation for
  remote players, procedural arena, IMGUI HUD + minimap.
* **`Net/`** — host-authoritative TCP (length-prefixed binary frames,
  `Proto`), UDP broadcast room discovery. The host runs the simulation at
  50 Hz and streams 30 Hz snapshots; clients predict their own movement and
  run a deterministic copy of the zone.

### Test the core

```powershell
cd tests
dotnet run
```

63 tests cover the RNG, the wire protocol (including stream reassembly),
the shrinking zone, damage/respawn/pickup rules, the loot system (rarity,
attachments, armor/helmet damage rules, grenades, medkit channels, weapon
slots), DBNO knockdowns/revives (bleed-out credit, channel cancels, downed
action guards, snapshot/event round-trips), vehicles (seeded spawn clear of
solids, seat mounting and validation, driving/steering/reverse, ram damage
and cooldown, shooting hulls by negative hit id → wreck + eject + blast,
downed-rider seat self-heal, mounted action guards), airdrops (schedule
timing, in-zone/solid-free placement, fall → land → collectible, Epic+
payload, no respawn, event round-trips), buy stations (deterministic
placement, reach/state/credit/cap gates, all five offers, kill-credit
funding, message/event round-trips), classes (lobby pick gating, ability
cooldown/effect rules — healing, reveal, overcharge, slipstream — plus snapshot
and event round-trips), Domination (capture progress, contest stalls, flag
scoring, protocol v9 flag round-trips), Gun Game (kill promotion, tier kept on
respawn, pistol finish) and a full simulated 4v4 match to completion. The map
maker's layout format is covered by encode/decode round-trips, replace/erase
semantics, bounds and palette guards, rotated footprints, tolerant parsing
of a malformed join payload and the 240-piece budget (including truncating an
oversized shared code); progression is covered by level-band boundaries, the
cap, the XP curve and per-match payout rules.

### Compile check (no Unity license needed)

```powershell
cd tools/compile-check
dotnet build
```

Compiles **every script under `Assets/` against the real Unity reference
assemblies** of the installed editor — catches API mismatches without opening
Unity or activating a license.

Alternatively, with a licensed editor, regenerate the scene + validate:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe" -batchmode -nographics -quit `
  -projectPath (Resolve-Path .) -executeMethod LastRing.EditorTools.SceneBuilder.BatchCheck `
  -logFile build_check.log
```

Exits non-zero if any script fails to compile, and regenerates
`Assets/Scenes/Main.unity` (also available as *LastRing → Create Main Scene*
in the editor menu).

## Troubleshooting

* **Room doesn't appear** — check both devices are on the same WiFi, some
  routers isolate clients (disable "AP/client isolation" or "guest network").
  Use *Join by IP* with the address shown on the host.
* **Join fails immediately** — a match may be running (joining mid-match is
  refused); wait for the lobby.
* **Firewall prompt** — allow it, or discovery/joins will time out.
