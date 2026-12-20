# LastRing — Technical Design Document

**Version covered:** v1.13 (`rev=r8`, protocol v9)
**Last updated:** 2026-12-12
**Audience:** you (owner/designer/programmer), plus any future collaborator.
**Purpose:** explain how the game works today, where every system lives, how to change it safely, how to source free art, and what the next milestones are.

> **How to read this doc**
> - Chapters 1–3 are the mental model. Read these first.
> - Chapters 4–6 are reference: find the file, find the knob.
> - Chapter 7–8 is the art pipeline and the free-asset shopping list you asked for.
> - Chapters 9–11 are day-to-day workflow.
> - Chapters 12–13 are the roadmap and the honest list of weak points.

---

## 0. TL;DR

LastRing is a **4v4, same-WiFi, host-authoritative shooter** built in Unity 6 with a **pure-C# simulation core** (`Assets/Scripts/Core`) and a thin Unity presentation layer (`Assets/Scripts/Unity`). There are no asset bundles and no scene content: the arena, soldiers, guns, vehicles, FX and HUD are all generated from code at runtime.

- Match sizes: **8 players max** (4 Alpha vs 4 Bravo), no bots.
- Modes: **Battle Royale**, **Team Deathmatch**, **Domination**, **Gun Game**.
- Network: TCP `47777` for gameplay, UDP `47778` for room discovery.
- Rates: **50 Hz simulation**, **20 Hz snapshots**, **interpolated rendering** up to 120 Hz.
- Core is deterministic and runs headless; **51 tests** cover it.

The biggest current constraints are: hit detection is **client-reported** (fine on a trusted LAN, not for ranked online), the HUD is **IMGUI** (fast to build, not cheap to draw), and there is **no in-game editor, accounts, matchmaking or anti-cheat** yet.

---

## 1. Product overview

### 1.1 One-sentence pitch
A premium-feeling, pick-up-and-play 4v4 shooter that needs nothing but a WiFi router — phones and PCs in the same room, no internet, no accounts, no downloads.

### 1.2 Pillars
1. **Instant LAN play.** Host in one tap, others see the room automatically.
2. **Console-grade feel on a phone.** Twin-stick + gyro, 120 Hz-aware rendering, aim assist, readable HUD.
3. **Fast rounds.** 4–8 minute matches, respawns, no downtime.
4. **Original content.** Every asset is generated or licensed; no ripped game data.
5. **Tiny build.** No asset bundles, ~16 MB APK.

### 1.3 Non-goals (for now)
- Online matchmaking / ranked seasons.
- Persistent progression, battle passes, monetisation.
- Photoreal art.
- Bots / offline AI opponents.
- Cross-platform account sync.

---

## 2. Current build status (v1.23)

| Item | Value |
|---|---|
| Unity | 6000.3.x (Unity 6) |
| `bundleVersion` | `1.23` |
| Android `versionCode` | `24` |
| Diag revision | `r14` |
| Protocol | `11` (v11 adds loadout/streak fields + UAV timers) |
| APK | `Builds/Android/LastRing.apk` (~24.1 MB) |
| Windows player | `Builds/Windows/LastRing.exe` |
| Core tests | 67/67 passing |
| APK symbol check | 130/130 (`APK23_VERIFY_OK`) |

### 2.1 Feature inventory

**Working today**
- LAN discovery + join by IP, up to 8 players, host migration is *not* supported (host leaves = match ends).
- 5 maps, seeded and identical on every client: four seeded city variants plus
  **WORKS**, a hand-authored arena (3 lanes, a walk-through two-storey centre
  building with a roof deck, gantry, container yard) that is 180° rotationally
  symmetric.
- Battle Royale: loot with rarity/attachments, armour, helmets, grenades, medkits, credits, DBNO + revives, vehicles, airdrops, buy stations, 4 classes, shrinking zone.
- TDM: chosen loadout primary, 2.5 s respawns, first to 40, 7-minute cap.
- Domination: 3 flags, capture rings, 1 pt/flag/s, first to 200, 8-minute cap.
- Gun Game: 6-step ladder, pistol kill ends the match, tier persists through death.
- Touch controls, gamepad-free desktop controls, gyro aim, ADS with per-weapon reticles, FPP/TPP toggle, settings, locker/skins, HUD customiser, pause, results/scoreboard.
- **Loadouts & killstreaks (v1.20):** a menu loadout picks the spawn primary (rifle/SMG/shotgun/DMR/sniper; Gun Game ignores it) and three scorestreaks (UAV 3 kills, supply 5, airstrike 7) reset on death and are called from the HUD or keys 6–8.
- **Online play (v1.22):** the menu's `ONLINE PLAY` sheet hosts or joins a
  match through a self-hosted byte relay (`relay/`, one inbound TCP port,
  default 47779) with a 4-letter room code. The relay only forwards bytes -
  the hosting player's game is still authoritative and the wire protocol is
  unchanged; same-WiFi LAN play needs no relay at all.
- **Street dressing v2 (v1.22):** the kit's painted crosswalk and lane-arrow
  decals (atlas `T_Street_Decals`, wear and cracks included) on every
  junction approach, with the old procedural bars kept as fallback.
- **Street dressing v3 (v1.23):** kit sidewalk slabs with rounded corner
  returns at every junction, plus planter rows and bollards that skip the
  crossing lanes — renderers and plain box colliders only, no simulation
  solids.
- **Readability + audio (v1.23):** emissive team accents (helmet band, back
  plate, pads) and lifted kit palette floors so the operator reads against
  the map; procedural SFX for reload, weapon swap and lobby outcomes (a deny
  buzz on a failed connect, a confirm chime on a live one). Every touch
  button uses one neutral slate grey — pressed/active, cooldown and
  unavailable states differ only in opacity, not hue. Lighting keeps the
  shadow side legible with **ambient alone** — a second directional light was
  tried first and removed: in the built-in forward renderer it draws the whole
  scene twice per frame and cost phones ~120 → 40-60 fps.
- **Operator pass (v1.21):** the primitive soldier is the game's character style — two-segment arms in a shared two-handed gun hold (hip / ADS / sprint / reload blends), brighter team stripes (helmet band, chest stripe, armband), thigh holster/pouch, balaclava + goggles, and a live rotating **Locker turntable** rendered from the real `PlayerVisual`. The imported Grab3D bodies were removed.
- **Modular city**: every block 4×4 m or larger is assembled from CC0 KayKit `building_A..F` modules inside its existing collision box; a missing pack falls back to the procedural box.
- **In-game map maker**: per-arena 2 m grid, eight-piece palette (incl. a walk-through doorway and a thin pillar), tap/drag placement, undo/redo per stroke, clipboard share codes (`COPY`/`IMPORT`), 240-piece budget, pinch zoom + two-finger pan, autosave, host-validated layout shipped in `Welcome`.
- **Progression**: per-match XP (kills, damage, result), 50 levels, ten rank bands, local profile in `PlayerPrefs`, menu badge + XP bar, itemised results payout and level-up callout; solo plays the same results screen.
- **Gun feel**: per-weapon recoil climb plus bloom (spread growth while firing, faster recovery while aiming) and a crosshair whose gap tracks the live spread.
- 120 Hz-ready interpolation (30 Hz snapshots + short extrapolation), FPS cap setting, MSAA/shadow quality.
- **LAN robustness**: scoreboard ping readout (client RTT), host-enforced client timeout, lobby auto-reconnect (3 tries, 4 s apart) after a dropped connection.

**Deliberately missing**
- Online ranked, accounts, MMR, seasons.
- Spawn/flag/vehicle placement in the map maker (cover only for now).
- Server-authoritative hit validation.
- Voip, friends list, party system.
- Mid-match reconnect with identity preservation (a live drop still ends cleanly).
- Spectator mode, host migration.

---

## 3. Architecture

### 3.1 Layers and the dependency rule

```
┌──────────────────────────────────────────────────────────────┐
│  Assets/Scripts/Unity          presentation, input, HUD      │
│  GameManager · HUD · InputManager · LocalPlayer · visuals    │
└───────────────▲──────────────────────────────┬───────────────┘
                │ reads/writes state           │ sends intents
┌───────────────┴──────────────────────────────▼───────────────┐
│  Assets/Scripts/Unity/Net      sockets, framing, discovery   │
│  HostServer · ClientNet · Discovery                          │
└───────────────▲──────────────────────────────┬───────────────┘
                │ byte[] frames                │
┌───────────────┴──────────────────────────────▼───────────────┐
│  Assets/Scripts/Core          pure C#, NO UnityEngine        │
│  Rules · MatchSim · ZoneSim · Proto · ByteIO · Prng          │
└──────────────────────────────────────────────────────────────┘
```

**The rule that keeps this clean:** `Core` must never `using UnityEngine`. That is why the simulation is testable with `dotnet run` and why the same code runs on host and client. If you need a Unity type inside `Core`, you are probably putting presentation logic in the wrong layer.

`Core` files use only `System`, `System.Collections.Generic`, `System.Math` etc. `Rules.cs` owns every tuned constant — treat it as the game's config file.

### 3.2 Frame and tick model

```
Unity Update (variable, up to 120 fps)
  ├─ InputManager reads touch/mouse/keyboard → LocalPlayer
  ├─ LocalPlayer predicts own movement (CharacterController)
  ├─ HUD.OnGUI draws (IMGUI, variable)
  └─ GameManager pushes state

Host only, fixed step:
  accumulator += dt
  while accumulator >= 0.02:        // 50 Hz
      Sim.Tick(0.02)                // authoritative rules
      accumulator -= 0.02
  every 0.05 s:                     // 20 Hz
      SendSnapshot()

Everyone, every frame:
  Remotes[i].RenderInterpolated(renderTime)
```

Key constants: `SimStep = 0.02f`, `SnapshotHz = 20`, `Rules.InterpDelay = 0.12f`.

### 3.3 Authority model

| Thing | Authority | Notes |
|---|---|---|
| Player movement | **Client-predicted** | Client sends `ClientState`; host stores it and rebroadcasts in snapshots. |
| Hits | **Client-reported** | Client raycasts locally, sends `hitId`, distance, pellets; host validates rate/ammo but trusts the hit. |
| Damage, death, respawn | **Host** | `MatchSim.ApplyHit`, `Kill`, respawn timers. |
| Loot pickup | **Host** | Validates range and pickup state. |
| Zone | **Host**, deterministic copy on clients | Clients run `ZoneSim` from the same seed. |
| Score, mode state | **Host** | Snapshots + events. |
| Cosmetics/settings | **Local** | Never affect the sim. |

This is the classic LAN trust model: cheap, zero lag on your own shots, trivially cheatable by a modified client. Chapter 12 explains what must change for ranked online.

### 3.4 Match lifecycle

```
Menu ──Host──► Lobby ◄──Join── Menu
                 │ host START MATCH
                 ▼
             Countdown (3..2..1)
                 ▼
              Playing ──► Finished ──► Results ──► Lobby / Menu
```

`GameState` enum lives in `Rules.cs`: `Lobby`, `Countdown`, `Playing`, `Finished`.
`GameManager.State` mirrors it for the UI; `MatchSim.State` is the source of truth.

---

## 4. Simulation reference (`Assets/Scripts/Core`)

### 4.1 Units and conventions

| Quantity | Convention |
|---|---|
| Distance | metres |
| Time | seconds |
| Yaw | degrees, 0 = +Z, clockwise when viewed from above |
| Pitch | degrees, positive = up |
| Position | `X, Y, Z`; **Y is feet**, not centre |
| Map | 120 × 120 m, `MapHalfSize = 60` |
| Player capsule | radius 0.4, height 1.8 |
| Collision | 2D AABB (`MatchSim.Solid`) + circle-vs-rect resolution; no physics engine in Core |

**Why 2D collision?** The arena is flat with box obstacles. A 2D solver is deterministic, cheap, and identical on every device. Unity's `CharacterController` mirrors the same blockers for the local player so prediction feels right. Do not add a MeshCollider to gameplay geometry — it will not match the sim.

### 4.2 `Rules.cs` — the tuning file

Everything gameplay-facing is a `const` here. Change a value, rebuild, every mode and both peers agree. Highlights:

| Group | Constant | Value | Meaning |
|---|---|---|---|
| Team | `TeamSize` | 4 | per team |
| Team | `MaxPlayers` | 8 | lobby cap |
| Movement | `PlayerSpeed` | 6.2 | m/s walk |
| Movement | `SprintMultiplier` | 1.45 | sprint |
| Movement | `JumpSpeed` | 7.0 | m/s |
| Movement | `Gravity` | 18 | m/s² |
| Health | `PlayerMaxHp` | 100 | |
| BR | `MapHalfSize` | 60 | 120×120 map |
| BR | `MatchTimeLimit` | 480 | 8 min |
| BR | `ZoneStartRadius` | 56 | |
| BR | `ZoneEndRadius` | 4 | |
| BR | `ZoneDamagePerSec` | 6 | outside zone |
| BR | `ZonePhaseWait` / `ZoneShrinkTime` | 18 / 14 | per phase |
| TDM | `TdmKillsToWin` | 40 | |
| TDM | `TdmTimeLimit` | 420 | 7 min |
| TDM | `TdmRespawnSec` | 2.5 | |
| Dom | `DomCaptureRadius` | 6.5 | flag ring |
| Dom | `DomCaptureSec` | 7 | solo capture |
| Dom | `DomScoreLimit` | 200 | |
| Dom | `DomTimeLimit` | 480 | 8 min |
| Dom | `DomRespawnSec` | 3 | |
| GG | `GunGameSteps` | 6 | ladder length |
| GG | `GunGameTimeLimit` | 480 | 8 min |
| Loot | `WeaponPickupCount` etc. | 14/6/4/6/5/6 | per-map spawn counts |
| Net | `ProtocolVersion` | 9 | handshake gate |
| Net | `SnapshotHz` | 20 | snapshots/sec |
| Net | `InterpDelay` | 0.12 | render buffer |

> `SimStep` is **not** in `Rules.cs`; it is `private const float SimStep = 1f / 50f` in `GameManager.cs` because it drives the Unity accumulator, not the rules.

**Domination flags** (also in `Rules.cs`, used by both sim and world builder):
`A(-32, 4)`, `B(32, 4)`, `C(0, -34)`. `Rules.NearDomPoint(x, z, margin)` keeps procedural geometry out of the rings.

**Weapon table** (`Weapons` static class):

| Weapon | Damage | Pellets | Range | Fire interval | Mag | Reload | Spread (hip/ADS) |
|---|---|---|---|---|---|---|---|
| Rifle | 22 | 1 | 70 | 0.11 s | 30 | 1.8 s | 2.4 / 0.7 |
| SMG | 14 | 1 | 46 | 0.065 s | 32 | 1.6 s | 3.4 / 1.2 |
| Shotgun | 9 | 8 | 22 | 0.85 s | 6 | 2.4 s | 6.5 / 5.0 |
| DMR | 40 | 1 | 110 | 0.30 s | 10 | 2.2 s | 1.1 / 0.22 |
| Sniper | 78 | 1 | 180 | 1.05 s | 5 | 2.8 s | 1.4 / 0.04 |
| Pistol | 26 | 1 | 40 | 0.24 s | 12 | 1.3 s | 1.8 / 0.9 |

Rarity (`Common..Legendary`) and attachments are bit flags in `Rules.cs`; `Weapons.Roll` scales damage/mag/spread. If you add a weapon: enum + `Def` + `Get()` case + `RollableCount` + tests + `Skins` colours.

### 4.3 `PlayerState` — one struct per player

Fields worth knowing (`MatchSim.cs`):

- Identity: `Id`, `Name`, `Team`, `Alive`, `Connected`.
- Transform: `X, Y, Z`, `Yaw`, `Pitch`, `Grounded`, `Moving`.
- Loadout: `Gun1`, `Gun2`, `ActiveSlot`, `CurGun`, `Ammo`, `ReserveAmmo`.
- Survivability: `Hp`, `ArmorLevel`, `ArmorHp`, `HelmetLevel`, `Downed`, `BleedLeft`, `ReviveProgress`, `RespawnTimer`, `SpawnProtect`.
- Economy: `Credits`, `Grenades`, `Medkits`.
- Class: `ClassId`, `AbilityCd`, `AbilityT`.
- Loadout: `Loadout` (primary index; persists across deaths).
- Killstreaks: `StreakKills` (this life), `StreakUsed` (bitmask this life).
- Mode: `GunTier` (Gun Game ladder index).
- Stats: `Kills`, `Deaths`, `DamageDealt`.
- Vehicle: `VehicleId`, `VehicleSeat` (`-1` = on foot).

`PlayerState` is plain data. All rules live in `MatchSim` methods, not on the state object.

### 4.4 `MatchSim` — the referee

`MatchSim` is constructed with a `seed` and a `Rules`-driven map. It owns:

- `Tick(dt)` — advances timers, zone, mode scoring, respawns, airdrops.
- `StartMatch()`, `EndMatch(reason)`, `CheckWin()`.
- Combat: `CanFire`, `ConsumeShot`, `ApplyHit`, `Kill`, `Respawn`.
- Economy: `TryPickup`, `TryBuy`, `TryThrowGrenade`, `StartMedkit`.
- DBNO: `Down`, `StartRevive`, `FinishRevive`, `BleedOut`.
- Vehicles: `TryEnterVehicle`, `ExitVehicle`, `TickVehicles`.
- Classes: `UseAbility`, `TickAbilities`.
- Loadouts & streaks: `UseStreak`, `TickStrikes`; per-team UAV timers `UavA`/`UavB`.
- Mode logic: `TickDomination`, `TickGunGame`, `PlaceTdmSpawn`, `NearDomPoint`.

**Mode branching** is centralised:
```csharp
bool IsRespawnMode(MatchMode m) =>
    m == MatchMode.Tdm || m == MatchMode.Domination || m == MatchMode.GunGame;
```
If you add a mode, add it to this predicate, the lobby UI, the HUD, the snapshot writer, and the results logic. The compiler will not remind you — chapter 11 has the checklist.

**Gun Game promotion:** on a kill, `GunTier++` and the player is handed `Rules.GunGameWeapon(tier)`. A kill at the final tier (pistol) ends the match. Dying keeps your tier and respawns you with it.

**Domination:** for each flag, count attackers/defenders inside radius; capture progresses at `dt / DomCaptureSec` scaled by body count; contested stalls; owner scores `DomScorePerPoint` per second. `Capturing` is part of the snapshot so the HUD bar is truthful.

### 4.5 `ZoneSim`

Deterministic phase machine: hold → shrink → hold → … Each phase has a target centre and radius. It runs on host and on clients from the same seed, so the visual ring matches. `ZoneRenderer.cs` draws it; `HUD.DrawZoneStatus` shows phase/timer.

If you change zone timing, change `Rules.Zone*` only. Do not touch `ZoneSim` maths unless you also update the zone tests.

### 4.6 Combat and damage pipeline

```
Client input
  → LocalPlayer raycast (Unity colliders for hit geometry)
  → Fire message: origin, direction, hitId, distance, headshot, pellets
  → HostServer: Sim.ConsumeShot() (rate + ammo)
  → Sim.ApplyHit(shooter, victimId, distance, headshot, pellets)
       ├─ range falloff
       ├─ helmet → headshot reduction
       ├─ vest → absorbs ArmorAbsorbFrac until ArmorHp = 0
       ├─ class overcharge multiplier
       ├─ DBNO check (lethal player damage → Down, not Kill)
       └─ Kill → credits, score, Gun Game tier, kill feed event
  → Damaged / Killed / Downed events to clients
```

Hit geometry is **Unity-side** (the client's raycast). The sim only receives an id and a distance. See 13.1 for the trust implications.

### 4.7 Loot, economy, airdrops, buy stations

- `Rules.LootKind`: weapon, armour, helmet, grenade, medkit, credits, ammo.
- Spawn counts per map live in the `Style` table in `WorldBuilder.cs`.
- Rarity/attachments roll deterministically from the match seed (`Prng`).
- Buy stations: 3 per map, 3.5 m reach, five fixed offers, host validates everything.
- Airdrops: first at 60 s, then every 90 s, 7 s fall, Epic+ gun, never respawns.

### 4.8 DBNO, vehicles, classes

- **DBNO:** lethal *player* damage downs instead of kills in BR; 20 s bleed-out; 5 s revive channel; any damage while downed finishes; zone is instantly lethal when downed. Downed players can only crawl.
- **Vehicles:** 5 hulls, 600 HP, 4 seats, seat 1 drives; mounted players cannot shoot/heal/revive/loot; ram damage up to 40; explosion ejects + 55 blast damage; wreck persists.
- **Classes:** Medic (instant +40 self, +30 allies in 6 m), Scout (reveal enemies within 25 m for 6 s), Breacher (+/-1.5 damage for 6 s), Sprinter (+35% speed for 6 s). 40-45 s cooldowns.
- **Loadouts (v1.20):** `Loadouts.Weapon(idx)` picks the primary handed out by `Respawn` / `BeginMatch`: rifle, SMG, shotgun, DMR, sniper. The menu writes `Settings.LoadoutPrimary`; the host stamps it on its own `PlayerState` and a client sends `PickLoadout` after `Welcome`. Gun Game always overwrites the spawn gun with the ladder; loot, buys and pickups still replace it mid-life.
- **Killstreaks (v1.20):** kills since the last death gate UAV (3), SUPPLY (5) and AIRSTRIKE (7). `UseStreak` is host-authoritative: it validates the count and a per-life used mask, applies the effect and fires `OnStreakUsed`. UAV is a per-team 20 s timer synced in the snapshot and read by the minimap; SUPPLY refills mag/reserve, vest and grenades; AIRSTRIKE schedules five bombs along a 10 m line 1.4 s after the call, each damaging a 5.5 m radius (danger close). Every death wipes kills and used; Gun Game has no streaks.

---

## 5. Networking (`Assets/Scripts/Unity/Net` + `Core/Proto.cs`)

### 5.1 Discovery (`Discovery.cs`)

- UDP **47778**, broadcast every ~1 s from the host.
- Packet: room name, host IP, player count, mode, protocol version.
- Clients listen and populate the join list; manual IP entry bypasses discovery.

### 5.2 Transport and framing (`HostServer.cs`, `ClientNet.cs`)

- TCP **47777**, length-prefixed frames: `u16 length` + `u8 type` + payload (`Proto.HeaderSize = 3`).
- `ByteIO` provides little-endian read/write helpers.
- One thread per client on the host; a receive thread on the client. Unity main thread drains a queue — never touch `Transform` from the socket thread.

### 5.3 Message types (`Proto.cs`)

| Range | Direction | Examples |
|---|---|---|
| 1-20 | client -> host | `Hello`, `ClientState`, `Fire`, `Reload`, `SwitchSlot`, `StartMatch`, `PickupCollect`, `Leave`, `Ping`, `ThrowGrenade`, `UseMedkit`, `Revive`, `VehicleInput`, `EnterVehicle`, `ExitVehicle`, `Buy`, `PickClass`, `UseAbility`, `PickLoadout`, `UseStreak` |
| 32–38 | host → client | `Welcome`, `PlayerJoined`, `PlayerLeft`, `Snapshot`, `Event`, `Pong`, `Error` |

Events (`Event` message, sub-type 1-27) are one-shot notifications: `Damaged`, `Killed`, `Respawned`, `MatchStarted`, `MatchEnded`, `ZoneUpdate`, `PickupTaken`, `SlotSwitched`, `Reloaded`, `Countdown`, `StateChanged`, `Fired`, `GrenadeThrown`, `GrenadeExploded`, `MedkitStarted`, `ArmorBroke`, `Downed`, `Revived`, `ReviveState`, `VehicleEnter`, `VehicleExit`, `VehicleDestroyed`, `AirdropSpawned`, `AirdropLanded`, `ItemBought`, `AbilityUsed`, `StreakUsed`.

`ClientState` carries a flag byte of its own: `1 grounded · 2 moving · 4 aiming (ADS)`. The aim bit is presentation only — the host mirrors it into snapshot flag `32` so other players raise their weapon when you do. Flag bits never bump `ProtocolVersion` (an old build simply reads the extra bits as 0).

### 5.4 Snapshot layout (v11)

Written at 20 Hz by `HostServer.WriteSnapshot`, read by `ClientNet`/`GameManager`:

```
f32  matchTime
u8   state (GameState)
u8   playerCount
  per player:
    i32 id, f32 x, y, z, yaw, pitch, f32 hp,
    u8 flags (1 alive · 2 grounded · 4 moving · 8 protected · 16 downed · 32 aiming),
    u8 weaponId, i32 ammo, f32 fireCooldown, i32 respawnInt,
    u8 activeSlot,
    gun1 { u8 base, u8 rarity, u8 attachments, i32 mag, i32 reserve },
    gun2 { u8 base, u8 rarity, u8 attachments, i32 mag, i32 reserve },
    u8 armorLevel, f32 armorHp, u8 helmetLevel,
    u8 grenades, u8 medkits, i32 credits,
    u8 classId, f32 abilityCd, f32 abilityT, u8 medkitActive,
    u8 downed, u8 bleedPct, u8 revivePct,
    u8 vehicleId (255 = none), u8 vehicleSeat (255 = none),
    u8 gunTier,
    u8 loadout, u8 streakKills, u8 streakUsed
u8   domCount (0 unless Domination)
  per flag: u8 owner, u8 progress (0..100), u8 capturingTeam
i32  domScoreAlpha, domScoreBravo
u8   grenadeCount
  per grenade: i32 id, f32 x, y, z
u8   vehicleCount
  per vehicle: id, x, y, z, yaw, hp, driverId, seats…
zone { cx, cz, radius, phase, shrinking, timer }
f32  uavSecondsAlpha, uavSecondsBravo
```

Team is **not** in the player row; it arrives once in `Welcome`/`PlayerJoined`. Weapon inventory is sent in full so the HUD can draw both slots without extra messages.

When you add a field: bump `ProtocolVersion`, append it at the **end** of each row, update both writer and reader, and add a round-trip test (`tests/Program.cs`). Never reorder fields — an old build must fail `Hello` cleanly rather than misparse.

### 5.5 Interpolation (the "120 Hz" feature)

Simulation stays at 50 Hz, snapshots at 30 Hz (`Rules.SnapshotHz`). Rendering
is decoupled:

- Every remote pose is timestamped (`PlayerVisual.QueueSnapshot(time, …)`).
- Host stamps with its monotonic `_simClock`; clients stamp with `Time.time`.
- Render one step behind the clock and lerp between the two bracketing poses:
  - host: `_simClock - SimStep`
  - client: `Time.time - Rules.InterpDelay` (0.10 s)
- When the render clock runs past the newest sample (one late packet), the
  visual extrapolates for up to 1.5 sample spans along the last known velocity
  instead of freezing. A freeze is one dropped pose; at 120 Hz that is four
  frames of stutter, which is why the short extrapolation exists.
- A 120 Hz display therefore draws a new interpolated pose every frame instead of stepping at 30 Hz.

**Cost:** zero extra bandwidth. **Trade-off:** remotes are shown ~100 ms in the past (hides jitter/loss); your own movement is client-predicted, so it still feels instant.

### 5.6 Interpolation edge cases

- A sample gap larger than 1.5 spans, or a jump over 10 m (10 000 in squared
  units), snaps instead of extrapolating/sliding: respawns, vehicles, revives.
- Teleports/respawns must call `PlayerVisual.Teleport` to clear the queue; otherwise the body slides across the map.
- Pistol/sniper one-shots and DBNO transitions should not be interpolated across the death – `SetDead` clears the buffer.

---

### 5.7 Client health: ping readout and lobby auto-reconnect (v1.19)

`GameManager` already pings every 2 s to keep NAT mappings alive; the sequence
is now kept so the matching `Pong` yields a round-trip sample
(`PingMs`, smoothed 3:1) which the scoreboard shows green < 80 ms, amber
< 160 ms, red above. The host keeps its existing per-client timeout
(`Rules.ClientTimeout`) and removes the player from the sim, so a phone that
sleeps cannot stay on the field as a ghost.

On a client-side drop, `TickClient` retries the *same address* up to three
times, 4 s apart, but only while the game is in `Lobby` or `Finished`. A
mid-match drop still ends cleanly: the host has already removed that id, and
rejoining would create a second player with a fresh id (a ghost scoreboard
row), so the honest behaviour is to leave. A fatal host `Error` (busy, wrong
build) sets `_fatalError`, which suppresses retries — retrying a refusal just
delays the message. A successful `Welcome` refreshes the three-try budget.

**Three bugs this pass found and fixed** (all were invisible until host and
client ran side by side on one PC):

1. **No `Hello`.** The host creates a `PlayerState` and answers `Welcome` only
   after `Msg.Hello`, and the client never sent one — so a join could sit
   forever waiting for a roster the host was never asked to build. The client
   now sends `Hello(name)` from the frame loop the moment TCP is up (never
   from the connect thread, which must not touch Unity).
2. **Self-inflicted timeout.** `LastRecvTime` started at 0, so the very first
   `TickClient` compared `Time.time` (minutes into a session) against
   `ClientTimeout` (6 s) and hung up on its own host before `Welcome` landed.
   The grace window now starts at `ConnectStartedAt` / the `Hello` send.
3. **Empty client scoreboard.** `DrawScoreboard` reads `Sim.Players`, which on
   a client is not stepped and was never filled, so TAB showed team headings
   over nothing; its "SCOREBOARD" title also used the 72 px `_title` in a
   40 px row and rendered as a row of bars. `Welcome` and `PlayerJoined` now
   mirror the roster into `Sim.Players` (id/name/team only) and the title
   uses `_h1`.

`Application.runInBackground` is on, so a PC rig can keep the client window
ticking (and reconnecting) while the host window has focus. The diag log now
falls back to `lastring_diag_<ticks>.log` when a second instance owns the
usual name, and writes `NOTE` lines for join/welcome/drop/reconnect/refusal —
LAN bugs are almost always "who dropped whom, and when".

### 5.8 Online play via relay (v1.22)

Same game protocol, different transport. `RelayLink.cs` multiplexes many
clients over **one outbound TCP connection to a relay** (`relay/`, default
port **47779**) instead of the host listening on 47777:

- Handshake is two ASCII lines: `LR1 HOST <CODE> <NAME>` / `LR1 JOIN <CODE>`,
  answered `OK` or `ERR <reason>`.
- Afterwards the host speaks framed multiplexed bytes -
  `[u8 type][i32 channel][i32 len][payload]` with `OPEN`=1, `CLOSE`=2,
  `DATA`=3, `KICK`=4 - while a joiner just sends raw game bytes (the relay
  wraps/unwraps them). Constants live in `RelayProtocol`.
- The relay **never parses game messages** and runs no simulation: the host
  stays authoritative, `Proto`/`MatchSim` are untouched, and `Rules.ProtocolVersion`
  stays 11. A missing relay or a bad code fails before the lobby with a
  status line, never mid-match.
- `HostServer.StartRelay` hands the read thread's channels to the same
  `Client`/`TcpConn` pipeline as a direct connection; `ClientNet.ConnectRelay`
  ends in an ordinary `TcpConn`, so everything above the socket (Hello,
  Welcome, snapshots, reconnect) is identical for LAN and online clients.
- UI: `HUD.DrawOnline` (relay address + `HOST ONLINE` / code + `JOIN ONLINE`),
  persisted in `set.relay` / `set.joincode`; the host lobby shows
  `HOSTING ONLINE - CODE XXXX`. `runInBackground` keeps the other window
  ticking during two-window tests.

## 6. Presentation layer (`Assets/Scripts/Unity`)

### 6.1 Bootstrap (`GameBootstrap.cs`, `Assets/Editor/SceneBuilder.cs`)

The scene `Assets/Scenes/Main.unity` is intentionally almost empty. `GameBootstrap` creates the `GameManager`, camera, lighting and HUD at runtime. `Assets/Editor/SceneBuilder.cs` regenerates the scene and player settings; menu item **LastRing → Create Main Scene**.

Implication: **you can delete the scene and regenerate it.** Nothing important is stored in the scene file.

### 6.2 `GameManager.cs` (~3300 lines) — the conductor

Owns app state, networking, local player, remotes, HUD-facing state, and all glue.

Key fields: `Mode` (`AppMode` = Menu/Host/Client), `State` (`GameState`), `Sim`, `Server`, `Net`, `MyId`, `MyTeam`, `Local`, `Remotes`, `DomOwner/DomProgress/DomCapturing`, `DomScoreA/B`, `GunTier`, `Fpp`, `Paused`.

Key methods:
- `HostGame(solo)` — rebuild world, create sim, start server, spawn local player.
- `JoinGame(address)` — connect, handshake, wait for `Welcome`.
- `BackToMenu()` — tear everything down.
- `WireHostEvents()` — map sim callbacks to network events/HUD.
- `PlayAgain()`, `SelectMap(id)`, `ToggleFpp()`.

**Edit here for:** match flow, mode selection, who spawns where, HUD state plumbing, pause/results transitions.

### 6.3 `LocalPlayer.cs` — prediction and movement

`TickMovement(dt)` reads input, moves a `CharacterController`, applies gravity/jump/sprint/crouch (if present), and resolves against the same `WorldBuilder.Solids` rects. `ApplySnapshotState` reconciles with the host when needed.

`Unstick`/`GroundProbe` are deliberate hacks for the flat-but-boxy arena. Be careful changing them; they prevent the capsule clipping into ramps and pillars.

**Edit here for:** movement feel, acceleration, camera-relative input, step-up height, collision padding.

### 6.4 `PlayerVisual.cs` — the body you see

Builds the primitive operator (segmented torso, two-segment arms with shoulder/elbow pivots, legs, helmet band, chest stripe, backpack, gun), poses the two-handed hold from `AimPose` / `SprintPose` / `ReloadPose` weights while the legs run the procedural walk cycle, handles hit flashes, downed collapse, nameplates and the FPP viewmodel. Also owns the interpolation buffer (`QueueSnapshot`, `RenderInterpolated`). The same class is rendered into the Locker's turntable RenderTexture via `HUD.UpdateOpPreview`.

Gun visuals come from `Skins` + weapon id; `DisplayWeapon` is synced from the authoritative snapshot each tick so the body always holds the right gun.

**Edit here for:** soldier proportions, colours, animation speed, muzzle flash, nameplate style, FPP arms.

### 6.5 `WorldBuilder.cs` (~1000 lines) — the arena

Pipeline:
1. `Build(MapId)` clears the world and picks a `Style` (palette, counts, features).
2. Ground plane + textured terrain patch.
3. Gameplay structures (buildings, walls, crates) — these register `Obstacles` (minimap rects) and `Solids` (sim collision).
4. Rocks, cover.
5. **Polish** (visual only): outfield, distant mountains, lamps, signs, street props.
6. Loot spawns, buy stations, vehicles, player spawn search.

**The seeded contract:** every random draw happens in a fixed order from `MapSeed`. `Style` counts are part of that order. If you insert a new random call before existing ones, the whole map changes and both peers still agree — but hand-tuned positions (flags, stations, vehicles) may break. Add polish **after** gameplay structures, or use a separate `Prng` stream.

**Collision contract:** `AddObstacle(x, z, w, d, top)` pushes both a minimap `Rect` and a `MatchSim.Solid`. If a visual model is bigger than its solid, players will clip visually or shoot through invisible walls. Keep them in sync.

**Fifth map: WORKS (v1.20).** The other four arenas are one seeded city with
different palettes, counts and a `CenterKind` landmark — which is exactly why
they read as variants of one street. `MapId.Works` takes a different path:
its `Style` counts are all zero (no seeded city at all) and `BuildCenter`
case 4 calls `BuildWorks`, a hand-written layout: a 20 × 16 m two-storey
building you can run *through* (four doorways, a 6 m light well) and stand
*on* (roof deck, parapet, two 24° ramps), a container zig-zag on the north
lane, low cover and a wreck on the south lane, a gantry and four floodlight
masts for silhouette. Every piece is emitted through a local `Box` helper that
adds the mesh and the solid in one call, and through `Pair`, which also emits
the 180° twin — so the map is symmetric by construction, not by review. The
±x spawn lanes (|x| &gt; 38) and the three Domination rings stay clear because
flags, loot, buy stations, vehicles and airdrops are all placed against
`Solids`.

**Scenery audit (v1.20).** `AuditScenery()` runs at the end of every build and
logs any renderer whose bounds exceed 8 m outside the known arena shells, into
`WorldBuilder.BigScenery` (diag header, `big=`) and the player log. It exists
because the "giant pipe you can walk through" players reported turned out to
be the imported KayKit streetlight: it imports lying on its side, so a
height-fit scaled its *arm* to 5.5 m and each lamp became a ~20 m tube. The
audit names that object instead of leaving it to guesswork, and the streetlight
swap is now disabled.

**Perimeter and horizon (v1.19):** the 7 m border wall used to read as one flat
dark plane in shadow, so each side now carries a plinth, two reveal bands and
pilasters every 12 m as **decals** (colliders destroyed) while the original
four AABBs remain the whole wall for the sim. The outfield changed from one
ring of large spheres (isolated "eggs" that fog washed out) to two staggered
rings — 22 far domes (30–70 m tall, 180–340 m out) and 15 nearer hills
(14–34 m tall, 70–150 m out) with darker tints — so the ridge reads as
continuous terrain at every yaw. The draw count changed (26 → 22 + 15), but
these are dressing draws made after gameplay structures inside the dressing
stream, so they cannot move a building, crate or spawn.

#**Downtown facades (v1.20).** The seeded office/warehouse/villa get a real
building from the Quaternius Downtown kit: `DressBuilding` hides the box's
renderers, keeps its collider, spawns the kit model centred on the footprint
(`ModelLibrary.SpawnCentred`, which corrects the pack's inconsistent pivots),
and re-fits by width if the model would overhang the collision box. The kit's
atlases are committed beside the FBX so Unity binds them on import. A building
dressed this way is flagged in the `buildings` tuple, so neither the KayKit
module assembler nor the rooftop-prop pass touches it again.

### 6.6 `HUD.cs` (~2100 lines) - IMGUI UI

All UI is `OnGUI` with a design canvas of **1280×720**, scaled by `HudLayout.Scale`, translated by `HudLayout.SafeOriginPx` so notches don't cover buttons. Touch hit-testing uses the same `HudLayout` conversion (`PxToGui`), which is why buttons and taps agree.

Screens: menu, host/client lobby, class picker, pause, settings, locker, loadout, HUD editor, combat HUD (with the killstreak strip), buy menu, scoreboard, results, connecting.

Combat HUD pieces: top bar (scores/timer/mode line), compass, Domination flag chips, Gun Game ladder, minimap, weapon slots, utility buttons, kill feed, banners/toasts, damage indicators, hitmarker, zone status, world labels, touch controls.

**Edit here for:** any layout/text/colour. Keep drawing and hit-testing in the same coordinate space; never hard-code pixel positions that assume a specific aspect ratio.

**Performance note:** IMGUI rebuilds layout every frame and allocates. It is fine at 60–120 Hz on a mid phone for this amount of UI, but it is the main CPU cost after rendering. If you ever need headroom, migrate combat HUD to uGUI/UI Toolkit — not before.

### 6.7 `InputManager.cs` + `HudLayout`

- Twin-stick: left half = movement stick, right half = look drag.
- Buttons: fire, jump, reload, swap, grenade, medkit, revive, ability, enter/exit vehicle, sprint, pause.
- Desktop: WASD, mouse, Space, R, Q, G, H, F, C, E, Shift, Esc, F1 (touch HUD preview).
- Gyro: absolute-attitude deltas, applied on top of touch aim; sensitivity + invert in Settings; `GyroMode` off/always/ADS-only.
- `Settings.FpsCap`: 0 = display (up to 120), 1 = 60, 2 = 90, 3 = 120.

`HudLayout.W/H` (1280×720) and `Scale` are the single source of truth for both drawing and hit-testing. If you move a button, move it here or in the HUD constants — not in two places.

### 6.8 Supporting systems

| File | Responsibility |
|---|---|
| `CameraRig.cs` | TPP/FPP camera, shoulder offset, collision, recoil kick, ADS zoom |
| `Fx.cs` | Procedural skybox material, muzzle/impact/explosion FX, hit flashes |
| `Sfx.cs` | Procedurally synthesised gunshots, reloads, footsteps, UI clicks |
| `Tracers.cs` | Pooled tracer lines for `Fired` events |
| `ZoneRenderer.cs` | Zone wall/ring visual from `ZoneSim` |
| `Skins.cs` | Outfit/weapon/vehicle palettes and material tinting |
| `VehicleVisual.cs` | Primitive car bodies, wheels, lean, damage darkening, wreck |
| `Icons.cs` | Procedural icon textures for the HUD |
| `HudConfig.cs` | HUD customiser layout persistence |
| `Settings.cs` | PlayerPrefs-backed options + `Apply()` |
| `BotBrain.cs` (Core) | Solo-practice opponent: target selection, LOS, wall-sliding movement, burst fire |
| `BotDirector.cs` | Host-side bot roster; forwards bot shots to the tracer/broadcast path |

### 6.9 Solo bots

Bots are **not** a second simulation. A bot is an ordinary
`PlayerState` driven by `BotBrain` on the host, and it uses the same
`ConsumeShot` / `ApplyHit` calls a client's `Fire` message ends in. That keeps
one authority, one snapshot format and one set of rules.

- **Spawn:** `GameManager.HostGame(solo: true)` adds three bots to the player's
  team and four to the other through `HostServer.AddBot`, then starts the
  countdown. Hosted LAN matches never call this path.
- **Perception:** every 0.2 s a brain picks the nearest visible enemy
  (`HasLineOfSight` samples the segment against `Solid`, respecting wall
  height, so low cover can be shot over). It prefers standing threats over
  downed ones.
- **Movement:** advance / strafe / back off, plus a whisker fan that rotates
  the heading when the direct path is blocked, and body separation so bots do
  not stack into one point. No pathfinding graph is needed on maps this open.
- **Fire:** burst-fire (4-9 rounds) with a reaction delay armed only when a
  new target is acquired (re-arming it every sense cycle would keep bots from
  ever pulling the trigger), range-scaled accuracy and a tighter aim gate at
  knife range.
- **Limits:** no looting, no vehicles, no revives, no grenades. Bots use the
  starting rifle (or the Gun Game ladder) and will not complete a BR inventory
  loop. That is deliberate for v1; the sim APIs are there to grow them.

---

### 6.10 Map maker (`Core/MapLayout.cs`, `Unity/MapStore.cs`, `HUD.DrawMapEditor`)

**Data model.** A layout is a list of pieces on a 2 m grid
(`MapLayout.Cell = 2`, radius 28 cells = ±56 m, inside the 60 m arena half):

```
struct Piece { byte Type; sbyte X, Z; byte Rot; }   // rot = quarter turns
```

Eight palette entries (indices are serialised, never reorder): 0 wall, 1 crate,
2 container, 3 low wall, 4 tower, 5 barrier, 6 doorway, 7 pillar. 6 and 7 were
appended after v1.18 shipped, so older saved layouts still decode (and older
builds simply dropped the unknown types). `MapLayout.Extent(type, rot)`
is the single source of truth for footprint and height: the editor swatch,
the placed mesh and the `MatchSim.Solid` all read it, so a wall can never be
wider than the thing bullets stop on.

The **doorway** is the one piece that is not a single AABB: it registers one
solid per gatepost with a 1.1 m gap between them, and its minimap/overlay
drawing shows the two posts rather than the gap, so the sim, bullets and the
top-down view agree that a player can walk through it.

**Encoding.** `"v1;t,x,z,r;…"` – a 60-piece layout is ~600 bytes and travels in
`Welcome` as a normal string. `Decode` is deliberately tolerant: a malformed
row is dropped, not thrown, because the payload arrives mid-join, and it stops
at `MaxPieces` so a shared code cannot smuggle a match-killing solid count past
the editor.

**Apply order (the invariant).** `WorldBuilder.Build` runs the seeded
procedural pass exactly as before, batches it, and only then calls
`ApplyLayout()`. Pieces are parented to a separate `MapPieces` root and their
solids are the last entries in `Solids`/`Obstacles`; `ApplyLayout` remembers
the first index of each list, so a re-apply truncates back to it and rebuilds.
A layout edit therefore never disturbs a building, tree, crate, loot spawn,
flag, station or vehicle. The dressing pass already uses its own `Prng`; the
layout uses no RNG at all.

**Occupancy.** `WorldBuilder.CellBlocked(x, z)` tests the cell's full square
against the *pre-layout* solids. The editor greys the cell and refuses the
tap; `ApplyLayout` repeats the test so a stale client cannot spawn a piece
inside a building. Spawn search already avoids solids, so a layout cannot trap
a player.

**Editor.** `GameManager.Editing` swaps the menu for a top-down orthographic
camera (`MapFitSize` fits the ring between the editor bars; `MapZoom` 1–4 with
pinch/wheel; `MapPanX/Z` clamped to the ring). `HUD.DrawMapEditor` projects
cell centres through that camera with `HudLayout.PxToGui`, which makes every
cell an exact square on screen. One finger/tap places, drag paints, two
fingers pan and pinch, right-drag + wheel do the same on desktop. Live
re-application is throttled to 0.3 s during a drag so a phone does not rebuild
the arena on every cell touched; the 2D overlay updates instantly.

**Editing tools (v1.19).** A stroke – from finger-down to finger-up – is one
undo step, held as a snapshot of the encoded layout in `_mapUndo` (16 deep,
`_mapRedo` cleared on a new edit); `UNDO`/`REDO` buttons plus Ctrl+Z / Ctrl+Y
on desktop replay them, and a pinch or pan ends the stroke so a camera move
cannot merge two separate paints. `COPY` puts the layout code on the system
clipboard and `IMPORT` reads one back; an unrecognised code restores the old
layout rather than wiping it. The **240-piece budget** (`MapLayout.MaxPieces`)
is enforced in `Add` (replace is still allowed at the cap) and shown as
`count/240` in the title bar; the budget exists because `Solids` is scanned
linearly by movement, bullets and bots every tick.

**Persistence.** `MapStore` keeps one text layout per arena
(`PlayerPrefs "mml.<mapId>"` plus `mml.on`). The host sends its layout in
`Welcome`; a client decodes it, sets `MapLayout.Enabled` from whether the
string is non-empty, builds and refreshes. A host with no layout sends `""`,
so clients get the clean procedural map.

**Cost.** A typical layout is 10–60 pieces → 20–150 extra primitives and the
same number of solids. `Solids` is scanned linearly by movement and bullets, so
keep a layout in the low hundreds; the editor shows the live count.

**How to add a piece type:** append to `Name`, `ColorOf` and `Extent` (never
insert), add a case in `WorldBuilder.BuildPiece`, bump `Palette`, and add an
extent assertion to the map-layout tests.

### 6.11 Progression (`Core/Progression.cs`, `Unity/Profile.cs`, HUD)

Progression is local by design: no account, no server, no purchases, just a
PlayerPrefs record of play. `Progression` is pure C# (and tested):

* `Step(level) = 50 + 18·(level−1)` XP to advance, 0 at `MaxLevel = 50`;
  `TotalFor(level)` is its running sum, `LevelAt(xp)` inverts it, and
  `XpInto`/`XpNeed` drive the bar.
* Ten rank bands: Recruit 1–5, Private 6–10, Corporal 11–15, Sergeant 16–20,
  Lieutenant 21–25, Captain 26–30, Major 31–35, Colonel 36–40, Commander
  41–45, Warlord 46–49, Legend at 50.
* `MatchXp(kills, damage, win/draw, practice)` itemises base 50, 12/kill
  (≤ 40 kills), damage/120 (≤ 120), result 20/25/60, then applies a 0.75
  practice multiplier. The kill and damage caps stop one lopsided round from
  skipping the curve.

`Profile` owns the persisted keys (`pr.xp`, `pr.matches`, `pr.wins`,
`pr.kills`, `pr.deaths`), clamps a corrupt negative total, and exposes
`LastAward` for the results screen (XP before/after, level before/after,
whether it levelled). `GameManager.TickProgress` banks the award **once** per
match from the game loop — armed again when the state returns to Playing or
Countdown — so opening the results screen cannot double-award, and a client
banks its own scoreboard row rather than the host's.

The menu draws a level badge, rank, `into / need XP` and match count plus an
amber XP bar; `DrawResults` adds the payout strip (level, `+XP`, the itemised
parts and the bar) and colours the line gold on a level-up. Solo matches now
show this results screen as well, with PLAY AGAIN restarting practice through
the same `PlayAgain` handshake the host uses.

## 7. Art pipeline



### 7.1 Why a hybrid, and what size really costs

APK size is a weak argument on its own: this game is ~16 MB and a phone has
gigabytes free. The real constraints are:

- **Collision:** the sim owns collision (`MatchSim.Solid`). A mesh cannot
  define gameplay space without desyncing the two peers.
- **Consistency:** a photoreal pack next to primitive soldiers looks worse
  than a coherent stylised set. Matching scale, palette and silhouette
  matters more than triangle count.
- **Draw calls / fill rate:** a 200k-tri car or 40 unique materials will
  cost frame time on a mid-range phone long before it costs megabytes.
- **Determinism and reuse:** the arena is a pure function of a seed. Imported
  props must not reshuffle the seeded layout or change collision.

So the pipeline is **hybrid**: original procedural systems stay authoritative,
and a small curated CC0 set upgrades the silhouettes. Every imported model is
optional — `ModelLibrary` returns null and the procedural stand-in remains.

### 7.2 What ships today

**Procedural (authoritative / fallback)**
- Buildings: glass office (glazing, mullions, floor bands, awning, roof AC),
  ribbed warehouse (roller doors, skylights, canopy), gabled villa (framed
  windows, porch, balcony, pitched roof, parapet).
- Soldiers: primitive bodies with helmet/vest/gun, procedural walk cycle, hit flash.
- Guns: per-weapon silhouettes with rarity accents and muzzle flash.
- Ground: seeded mottled texture generated into a `Texture2D`.
- Props: dumpsters, jersey barriers, planters, lamps, signs, crates, low walls.
- Vehicles: boxy fallback hulls with wheels, lean and damage darkening.

**Imported CC0 (`Assets/Resources/Models/`)**
- Kenney: trees (`tree_oak`, `tree_default`, `tree_pineTallA`, `tree_palmTall`),
  rocks, cars (`car_sedan`, `car_suv`, `car_van`).
- KayKit City Builder: `dumpster`, `bush`, `box_A`, `box_B`, `streetlight`,
  `bench`, `firehydrant`, `trash_A`, `watertower` as street and roof dressing.
Characters are **procedural** (v1.21 operator pass); the v1.20 Grab3D
  experiment was removed for style and weight reasons (see `Docs/CREDITS.md`).

Trees and rocks are swapped **after** the procedural version is built: the
old renderer is disabled while its collider and `Solid` footprint stay put.
That keeps the seed stream and the sim layout byte-identical. Cars replace the
box hull inside `VehicleVisual`; the sim treats every vehicle as the same
radius, so this is cosmetic too.

Street dressing follows the same rule. A lamp post keeps its 5.5 m collision
box and swaps only the pole/arm/head meshes for the KayKit streetlight. Props
with no procedural stand-in (bench, hydrant, bin, water tower) are spawned by a
**second** `Prng` seeded from `seed ^ 0x51DEC0DE`, after every gameplay
structure has been placed, so adding or removing dressing cannot shift a
building, tree, crate or loot spawn. Credits: `Docs/CREDITS.md`.

**Buildings are assembled from modules.** `WorldBuilder.AssembleBlock` replaces
each procedural block that is at least 4×4 m with a grid of KayKit
`building_A..F` modules inside the same footprint, hides the box that stood
there and leaves the `Solid` untouched. A module is *not* a storey: it is a
complete 2 m shop or apartment with its own plinth, roof slab and rooftop
water tower, one to three storeys tall. So modules are tiled **once** across
the footprint and stretched in height to the collision height — never stacked,
because a stacked module's roof and tank end up inside the next one, which
reads as open scaffolding with barrels growing out of the walls. The grid
(`nx`, `nz` 1–3) and the module are chosen per building to minimise horizontal
distortion, height is exact, and the extra `watertower` roof prop is skipped on
assembled blocks (every module already has one). The dressing `Prng` drives
nothing in the assembler, so a missing pack merely leaves the procedural box
visible.

**Soldiers stay procedural.** A CC0 medieval character set was evaluated and
dropped: the silhouette does not fit a modern military shooter, and the
hand-supplied *Hermit's Blessing* outfit turned out to be a Ninja Ripper game
rip with no skeleton or license. `PlayerVisual` therefore keeps building the
operator from primitives (helmet with brim and visor, NVG stub, plate carrier,
belt pouches, backpack and bedroll, boots, knee pads, gloves) with a
procedural walk cycle, hit flash and the `GunPivot` weapon/FPP viewmodel.

### 7.3 Mobile budgets (targets)

| Asset | Tris | Materials | Texture |
|---|---|---|---|
| Character | ≤ 8k | 2–3 | 1× 1024 or vertex colour |
| Building module | ≤ 2k | 1–2 | tiling 512–1024 |
| Vehicle | ≤ 8k | 4–6 | 1–2× 1024 |
| Prop | ≤ 500 | 1 | vertex colour or 256 |
| Scene total | < 250k visible | < 150 draw calls | ASTC 4×4/6×6 |

Also: one realtime directional light + baked ambient, shadows only on the local player and nearby buildings, LOD groups at 0/35/80 m, and no post-processing stack on mobile.

### 7.4 How to add a procedural building (no external assets)

In `WorldBuilder.cs`:
1. Add a builder method `BuildTower(float x, float z, float yaw, Prng rng)`.
2. Compose it from `Make(PrimitiveType.Cube/Sphere/Cylinder, …)`.
3. Call `AddObstacle(x, z, w, d, top)` for the **footprint** (one solid per building is enough; do not add one per decorative cube).
4. Call it from the map's structure loop, before the polish section, and only using the shared `rng` if you accept reshuffling the map.
5. Add a minimap colour if it should read differently.

Rules: keep the solid slightly larger than the visual base, keep the roof under `top`, and never place a building within `Rules.NearDomPoint` or a spawn lane (`NearTeamBase`).

### 7.5 How the imported-model pipeline works

`Assets/Scripts/Unity/ModelLibrary.cs` is the whole pipeline. It:

- loads a prefab from `Resources/Models/Kenney/<key>` and caches it (missing
  keys are cached too, so a pack-less build costs one lookup per key);
- instantiates it under a parent at a world position/yaw;
- strips colliders and rigidbodies (the sim owns collision);
- scales it uniformly to a target **height**, **length** or **width**, then
  drops its lowest vertex onto the ground — so the source pack's units never
  matter;
- recolours untextured nature parts through a `MaterialPropertyBlock`:
  leaves take the map's canopy colour, bark takes the procedural brown, rocks
  take the same stone colour the procedural rock would have drawn. The shared
  imported material is never mutated, so each map keeps its palette;
- optionally applies layer 8 so vehicle hitboxes are raycastable.

Callsites use it defensively:

```csharp
var model = ModelLibrary.Spawn("tree_oak", _root, new Vector3(x, 0f, z),
    yaw, 6.6f, ModelLibrary.Fit.Height);
if (model == null) { /* procedural tree already built */ }
```

**Adding another model**
1. Drop the `.fbx` in `Assets/Resources/Models/Kenney/`.
2. Record the pack/license in `Docs/CREDITS.md`.
3. Call `ModelLibrary.Spawn(...)` from the builder, keeping the existing
   procedural object (disable its renderer) or its `Solid` footprint.
4. Build. Unity imports the FBX on the next build; no prefab authoring needed.

**Characters (v1.21 operator pass).** The block operator is the game's
character style. It is built from primitives with two-segment arms
(shoulder -> elbow -> glove): a shared two-handed hold is posed from three
weights (`AimPose`, `SprintPose`, `ReloadPose`) that GameManager writes from
the same blends that move `GunPivot`, so the hands follow the weapon through
hip, ADS, sprint and reload. Remotes infer a sprint from speed and follow
pitch through the gun pivot. The Locker's WEAPON FINISH now also drives the
Kenney kit gun's two-tone colours on the local player (it was ignored before
v1.21). The v1.20 Grab3D bodies were removed (see `Docs/CREDITS.md`).

**Buildings are last.** Kenney's city kits are modular walls/roofs/windows,
not whole buildings; using them means writing a module assembler that emits
the same footprint as `AddObstacle`. The current procedural typologies already
do that, so the win is smaller than for characters or trees.

**Validate:** compile check, tests, Windows build, spawn screenshot, then a
60-second soak on the target phone and a draw-call check in the Profiler.

### 7.6 The collision contract (read before importing anything)

- Gameplay collision is **never** the mesh. It is `MatchSim.Solid` (2D AABB).
- If the visual model's base is wider than its solid, players will appear to clip.
- If the solid is wider than the model, players will shoot an invisible wall.
- Doorways must be either fully open (no solid) or fully blocked. The sim has no "hole in a box" concept.
- Ramps/stairs are not supported by the sim; use flat roofs or teleport volumes.

---

## 8. Free asset sourcing guide

You asked: **"if I want free character, building, car designs, what should I search for?"** Here is the practical answer.

### 8.1 License cheat sheet (safest → riskiest)

| License | Commercial use | Attribution | Redistribute raw files | Notes |
|---|---|---|---|---|
| **CC0 / Public Domain** | Yes | No | Yes | Best for shipping. Kenney, Quaternius. |
| **CC-BY 4.0** | Yes | **Yes** | Yes | Add a credits screen entry. |
| **Mixamo (Adobe)** | Yes | No | **No** (no raw redistribution) | Great rigs + animations; account required. |
| **Unity Asset Store EULA** | Yes, in a built game | Usually no | **No** | Free packs are fine inside your game; don't ship the raw assets. |
| **Sketchfab (per model)** | Depends | Depends | Depends | Filter to CC0/CC-BY; check each model. |
| **"Free" aggregation sites** | Varies | Varies | Varies | Often re-uploads with unclear provenance. Avoid. |

**Rule of thumb:** if the page does not state a license in one click, do not use it. Keep a `Docs/CREDITS.md` from day one.

### 8.2 Where to search, with exact queries

#### Characters (rigged, humanoid)
- **Mixamo** — https://www.mixamo.com — search `soldier`, `swat`, `ranger`, `casual`. Free rig + thousands of animations ("Rifle Idle", "Walk", "Run", "Death"). Best animation source by far.
- **Quaternius** — https://quaternius.com — "Ultimate Modular Men", "Universal Base Characters". CC0, low-poly, game-ready.
- **Kenney** — https://kenney.nl/assets — "Animated Characters 2", "Mini Characters", "Blocky Characters". CC0.
- **Unity Asset Store** (filter **Free**) — search `low poly humanoid`, `modular soldier`, `stylized character`. Check the EULA.
- **Sketchfab** — filter **Downloadable + CC0**, search `low poly soldier rigged`, `modular character`.
- Queries: `"low poly humanoid rigged fbx cc0"`, `"modular soldier character free"`, `"psx style character free"`, `"rigged character no attribution"`.

#### Buildings / environment
- **Kenney City Kit** — "City Kit (Commercial)", "City Kit Suburban", "Building Kit", "Fantasy Town Kit". CC0, modular tiles, perfect for this game's scale.
- **Quaternius** — "Modular Buildings", "Cyberpunk City", "Medieval Village". CC0.
- **Poly Haven** — https://polyhaven.com — PBR materials (concrete, brick, asphalt, roof tiles) under CC0. Use these on your procedural boxes for an instant realism jump.
- **Unity Asset Store free** — search `modular building`, `low poly city`, `POLYGON Starter Pack`.
- Queries: `"modular building kit low poly cc0"`, `"modular city kit fbx free"`, `"cc0 concrete texture pbr"`, `"free warehouse 3d model low poly"`.

#### Cars / vehicles
- **Kenney Car Kit** / "Racing Kit" / "Vehicle Kit" — CC0, low-poly, wheels separate.
- **Quaternius** — "Cars", "Ultimate Vehicles". CC0.
- **Sketchfab** — CC0, `low poly car`, `armored truck`.
- Queries: `"low poly car pack cc0"`, `"kenney car kit"`, `"free vehicle pack fbx low poly"`, `"game ready car 3d model cc0"`.

### 8.3 What to avoid

- **Ripped assets** from PUBG/CODM/Fortnite/Call of Duty. Illegal to ship, and easy to detect.
- **"Free" sites that hide the license** (many Free3D / CGTrader listings are account-gated or non-commercial).
- **High-poly hero assets** without LODs — a 200k-tri car will kill a phone.
- **Packs with baked lighting** into textures — they fight the procedural sky/ambient.
- **Mixamo raw files in the repo** — allowed in a build, not to redistribute as an asset pack. This repo is public, so keep them out of git or add them to `.gitignore`.

### 8.4 Recommended starter set (if you want to upgrade art now)

1. **Kenney City Kit (Commercial) + Suburban** → replace the three building typologies and street props. CC0, modular, tiny.
2. **Kenney Car Kit** → replace the boxy cars. CC0.
3. **Quaternius Universal Base Characters** → replace the primitive soldier body. CC0.
4. **Mixamo animations** → idle/walk/run/aim/fire/reload/death. Free, but keep out of the public repo.
5. **Poly Haven materials** → concrete/asphalt/brick/roof. CC0.

That combination can be under ~15 MB compressed if you trim textures and combine meshes, and it will look dramatically more "modern" than primitives.

### 8.5 Import checklist (per pack)

- [ ] License recorded in `Docs/CREDITS.md`.
- [ ] Files under `Assets/Resources/Models/<Pack>/`.
- [ ] Scale correct (1 unit = 1 m); test against a 1.8 m player capsule.
- [ ] Materials converted to the mobile-friendly shader; no post-processing dependencies.
- [ ] Textures ≤ 1024, ASTC compressed, no alpha where unneeded.
- [ ] LODs or a cull distance set.
- [ ] Collision **not** imported; footprint added via `AddObstacle`.
- [ ] Draw calls measured in the Profiler on device.
- [ ] APK size delta recorded.

---

## 9. Build, test, release

### 9.1 Commands

```powershell
# Core unit tests (no Unity needed)
cd "C:\Users\avnis\Documents\Default Project\royale\tests"
dotnet run

# Compile every script against real Unity assemblies (no license needed)
cd "C:\Users\avnis\Documents\Default Project\royale\tools\compile-check"
dotnet build

# Regenerate scene + validate with a licensed editor
& "C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe" -batchmode -nographics -quit `
  -projectPath "C:\Users\avnis\Documents\Default Project\royale" `
  -executeMethod LastRing.EditorTools.SceneBuilder.BatchCheck -logFile build_check.log
```

Windows and Android builds are driven by the temp scripts `build_c2.ps1` and `build_apk.ps1`; both run Unity in batch mode and must be **polled from the log** (`build_player.log` / `build_apk.log`) because Unity's process can exit before the build finishes writing.

### 9.2 Version bump checklist (do all of these together)

- [ ] `ProjectSettings/ProjectSettings.asset` → `bundleVersion`.
- [ ] `ProjectSettings/ProjectSettings.asset` → `AndroidBundleVersionCode` (+1).
- [ ] `GameManager.DiagRev` → next `rN`.
- [ ] `Rules.ProtocolVersion` → +1 **only if** the wire format changed.
- [ ] `README.md` feature list.
- [ ] `tests/Program.cs` round-trip test for any new snapshot field.
- [ ] Run tests → compile check → Windows build → APK → `verify_apk*.ps1`.
- [ ] Commit + push.

### 9.3 Diagnostics (`lastring_diag.log`)

Written next to the executable. Two header lines, then 0.1 s rows. If a second
instance on the same PC already holds the file (host + client on one machine),
the newcomer writes `lastring_diag_<ticks>.log` beside it instead of going
silent.

```
# rev=r13 v1.22 cols=612 phys=0 err=none
# scr=1920x1080 sa=0,0,1920,1080 sc=1.50 g=1280x720 so=0,0 touch=0 gyro=0 gyros=False gy=0 inv=False gyr=0/0 mode=3 map=2 fps=60 hz=60 hudc=1 huds=1
12.3 rev=r13 y=0.08 vy=-2.3 g=1 sg=1 pr=1 hy=0.00 far=1 fh=0.00 raw=1 en=1 pz=0 fpp=1 mm=3 map=2 dm=0-0 gt=0 rc=0.0 dp=15 bl=12 ml=4 lv=3 xp=164 ping=-1 bs=0 bt=2 x=-42.1 z=-2.9 Host Playing
```

- `rev` → build fingerprint. **Always ask for this line, not "which build".**
- `cols` → registered colliders; `0` or a sudden drop means `WorldBuilder` threw.
- `err` → build exception message, if any.
- `sc`/`g`/`so` → screen scale and safe-area origin; if these disagree, taps miss.
- `mm` → current mode (0 BR, 1 TDM, 2 Dom, 3 Gun Game); `map`; `dm` → domination score; `gt` → gun tier.
- `ml` → map-maker pieces applied to the arena; `lv`/`xp` → the local profile; `ping` → client round-trip in ms (`-1` on the host or before the first Pong).
- `gyr` → applied gyro yaw/pitch; `gyros` → sensor availability.
- `hz` → display refresh; `fps` → measured.
- `sk` → streak kills / used mask (`7/4` = 7 kills, airstrike used); `ua` → UAV seconds left for the local team.
- `gun` → `kit:blasterX` when the imported blaster loaded, `proc` for the fallback.
- Solo-only QA keys: **F9** ends the practice round, **F10** grants full streak progress.

### 9.4 Soak scripts

The temp scripts `soak_tdm.ps1`, `soak_modes.ps1`, `soak_ads.ps1`, `soak_touch.ps1` launch the Windows player, click through the 1280×720 menu by GUI coordinate, take screenshots and assert on the diag log.

**Important:** the first click after `SetForegroundWindow` is often eaten by focus activation. Every soak now does a **warm-up click** at `(1180, 650)` before the real click. If a mode soak reports `PLAYING=False`, check the warm-up first.

Menu coordinates (GUI units at 1280×720): mode row 1 `y≈297`, mode row 2 `y≈343`, map row `y≈389`, launch row `y≈443`.

---

## 10. Debugging playbook

| Symptom | Likely cause | Where to look |
|---|---|---|
| Buttons draw but taps miss | `HudLayout` scale/safe-area mismatch | diag `# scr=` line, `HudLayout.Update`, `PxToGui` |
| Arena half-empty, colliders `0` | `WorldBuilder.Build` threw | diag `err=`, wrap the builder step |
| Remote players slide/rubber-band | interpolation buffer starved or teleport not cleared | `PlayerVisual.RenderInterpolated`, `Teleport`, `SetDead` |
| Shots do no damage | client raycast missed, or host rejected rate/ammo | `HostServer` `Msg.Fire`, `Sim.ConsumeShot` |
| Kill counts disagree | event applied twice or missed | `WireHostEvents`, `AddKill` |
| Mode doesn't start | `IsRespawnMode` / HUD gating / `StartMatch` | `Rules.IsRespawnMode`, `MatchSim.Tick`, `HUD.DrawHostLobby` |
| Flag bar shows wrong team | `Capturing` not synced | `SnapDomPoint`, `HostServer.WriteSnapshot`, `SyncDomFromSim` |
| Gun Game body holds old gun | `DisplayWeapon` not updated | `GameManager` tick, `PlayerVisual` |
| Join fails instantly | protocol mismatch or match running | `Hello` handler, `ProtocolVersion` |
| Gyro drifts when walking | using device-local instead of Earth-fixed deltas | `InputManager` gyro block |
| FPS pinned to 60 | `Application.targetFrameRate` or `FpsCap` | `Settings.Apply`, `RefreshRate()` |

**Fast loop:** compile check (3 s) → tests (5 s) → Windows build (~2 min) → soak (1–2 min). Do not open the Unity editor for logic-only changes.

---

## 11. "How do I change X?" cookbook

| Goal | Files to touch |
|---|---|
| Tune damage / fire rate / mag | `Core/Rules.cs` (`Weapons`) + tests |
| Change movement speed / jump / gravity | `Core/Rules.cs`; `LocalPlayer.TickMovement` for feel |
| Change round length / score limit | `Core/Rules.cs` (`Tdm*`, `Dom*`, `GunGame*`, `MatchTimeLimit`) |
| Add a map | `WorldBuilder.MapId`, `MapNames`, `Style` case, `MapCount`, minimap palette |
| Add a mode | `Rules.MatchMode`, `MatchSim` branch + `IsRespawnMode`, `HUD` mode grid + score bar + results, `Proto` if new state, `GameManager` sync, tests |
| Add a weapon | `WeaponId`, `Weapons.Def`, `Get()`, `RollableCount`, `Skins` colours, `PlayerVisual` model, `HUD` reticle, tests |
| Add a pickup type | `Rules.LootKind`, `MatchSim` spawn/collect, `Proto` snapshot row, `WorldBuilder` visual, `HUD` label |
| Add a class | `Rules.PlayerClass`, `MatchSim.UseAbility`, `HUD` picker, `Proto` class id, tests |
| Add a killstreak | `Rules.Streaks` (name/threshold), `MatchSim.UseStreak` + `TickStrikes`, `HUD.DrawStreaks`, `Proto` (index/target), tests |
| Add a loadout primary | `Loadouts` in `Rules.cs`, `MatchSim.Respawn`/`BeginMatch`, `HUD.DrawLoadout`, tests |
| Change HUD layout | `HUD.cs` + `HudLayout`; keep draw and hit-test in sync |
| Change touch button positions | `HudLayout` constants, `HUD.DrawTouchControls`, `InputManager` hit-tests |
| Change menu flow | `HUD.DrawMenu`, `DrawHostLobby`, `GameManager.HostGame/JoinGame/BackToMenu` |
| Change netcode rates | `Rules.SimStep`, `SnapshotHz`, `InterpDelay`; `GameManager` accumulator; `PlayerVisual` |
| Add a snapshot field | append in `HostServer.WriteSnapshot` **and** `Proto.ReadSnapshot`, bump `ProtocolVersion`, round-trip test |
| Change art | `WorldBuilder` (world), `PlayerVisual` (soldiers), `VehicleVisual` (cars), `Skins` (palettes) |
| Import external models | chapter 7.5 + `ModelLibrary` (to be added) |
| Change sky/lighting | `GameManager` render settings, `Fx.Sky()` |
| Change audio | `Sfx.cs` |
| Change settings screen | `Settings.cs`, `HUD.DrawSettings` |

### Add-a-mode checklist (the compiler won't catch these)

1. `MatchMode` enum value + `IsRespawnMode`.
2. `MatchSim` init: spawns, loadout, timers, win condition, `Tick` branch.
3. `GameManager`: mode selection persistence, state sync, score fields.
4. `Proto`: any new snapshot state + event.
5. `HUD`: menu tile, mode line, score bar, minimap, results text.
6. `WorldBuilder`: clear the geometry the mode needs (rings, lanes).
7. Tests: at least spawn, win, and snapshot round-trip.
8. README + this doc.

---

## 12. Roadmap

### 12.1 v1.14 — polish and correctness (2–3 days)

- Fix README drift: test count (51), `Assets/Editor` path, mode list.
- Replace the remaining "guess" UI states with authoritative data (e.g. any score bar still inferred).
- Add a real `ModelLibrary` + one imported CC0 pack behind a setting, to prove the pipeline without committing to it.
- Split the HUD into `Hud/Menu.cs`, `Hud/Combat.cs`, `Hud/Overlays.cs` (partial classes, no behaviour change). `HUD.cs` is 2100 lines and slowing every edit.
- Add a `BuildInfo` static (version, protocol, rev) shown on the menu, so testers can screenshot it.
- Add reconnect-lite: if a client drops in the lobby, allow rejoin; in-match rejoin stays unsupported.

### 12.2 Online ranked (the big one)

**What "ranked" actually requires**

1. **Identity** — accounts (email/device/Steam/Apple/Google). Minimum: a stable player id + display name.
2. **Matchmaking** — a queue service that groups 8 players by MMR and latency, then assigns a match server.
3. **Authoritative server** — the host-authority model must become a dedicated server (headless Unity or a C# server using `Core`). Otherwise the host can cheat and clients can spoof hits.
4. **Server-side hit validation** — move raycasts into the sim: `Fire` sends origin/direction only; the server raycasts against `Solid` + player capsules using the same 2D geometry. Add lag compensation (rewind ~100 ms) or accept "shoot where they are now".
5. **MMR** — Glicko-2 or Elo per mode; placement matches; seasonal soft reset.
6. **Persistence** — profiles, match history, bans. A small Postgres + REST/gRPC service is enough.
7. **Anti-cheat** — server authority, rate limits, sanity checks (speed, teleport, fire rate), and client integrity attestation. Do not promise kernel anti-cheat.
8. **Infrastructure** — relay or direct UDP with NAT punch-through. Options:
   - **Unity Relay/Lobby** (fastest, paid at scale).
   - **Epic Online Services** (free tier, C++/C# SDK).
   - **Steam Datagram Relay** (if you ship on Steam).
   - **Custom**: a small UDP relay (e.g. Rust/Go) + a REST matchmaker; cheapest at low volume, most work.
9. **Ops** — regions, autoscaling, metrics, crash reporting, a staging environment.

**Realistic sequencing**
- **Phase A:** dedicated headless server on LAN (no accounts). Proves server authority and removes host advantage.
- **Phase B:** direct-IP online + a tiny matchmaker (one region). Accounts optional (device id).
- **Phase C:** MMR, seasons, leaderboards, reconnect.
- **Phase D:** anti-cheat hardening, regions, store integration.

**Cost note:** a ranked shooter is a live service. Even a small one needs a server budget (~$20–100/month at low volume), monitoring, and someone on call. Be deliberate before starting.

**What I would do first:** Phase A. It improves the LAN game (no host advantage), reuses `Core`, and is a prerequisite for everything else. It is also the change that makes `Fire` server-validated — the single biggest correctness win.

### 12.3 In-game map creator ("Forge") – the PUBGM World of Wonder analogue

**Status: Phase 1 + 2 shipped** (see §6.10): per-arena 2 m grid, **eight**
cover pieces (including a walk-through doorway and thin pillar), tap/drag/pinch
editor, per-stroke undo/redo, clipboard share codes, a 240-piece budget,
autosave, and the layout carried in `Welcome`. The rest of this section is the
plan for the phases after that.

**Why it is feasible here:** maps are already data, not scenes. `WorldBuilder` is a deterministic function of `(MapId, seed)`. A custom map is just a *layout* the host validates and everyone rebuilds locally.

**Data model (compact, text/JSON or binary)**
```
MapLayout {
  version, name, author, seed,
  rules { mode, scoreLimit, timeLimit, zone },
  props [ { kind, x, y, z, yaw, scale, tint } ],
  spawns { alpha[], bravo[] },
  flags[], stations[], vehicles[],
  budget { tris, props, lights }
}
```
Share it as a **short code** (base64 of a compressed binary layout) or a LAN-shared file. No asset downloads: prop `kind` maps to an existing procedural builder. If you later add imported packs, `kind` can reference a pack id that both peers already have.

**Editor UX (minimum viable)**
- Orbit/pan/zoom camera, grid snap (1 m / 0.5 m), surface snap.
- Prop palette (buildings, trees, props, vehicles) with a ghost preview.
- Place / move / rotate / scale / delete; multi-select; undo/redo (command stack).
- Spawn + flag + station placement with validation overlays.
- Budget meter (props, tris, lights) and a "playtest" button that launches the layout locally.
- Save / load / share code; host validates on receive.

**Host validation (critical)**
- Version + budget limits.
- Every spawn outside solids, inside the map, on the ground.
- Flags/stations reachable (flood fill or simple clearance).
- No props overlapping spawns/flags.
- Reject silently-broken layouts with a readable reason.

**Protocol impact**
- `Hello` carries an optional layout hash.
- Host sends the layout once on join (or clients paste the code).
- Clients rebuild with the same deterministic builder; the host remains authoritative for collision.

**Effort estimate:** 2–4 weeks for a usable v1 (editor camera, placement, save/load, validation, LAN share), plus art/UX polish. Do it **after** dedicated servers, because both touch spawn/collision authority.

**What not to do:** a full node-graph scripting system, terrain sculpting, or arbitrary mesh import. Those turn a 4-week feature into a 6-month engine project.

### 12.4 Longer term

- **Spectator + replay** (snapshot ring buffer; cheap because snapshots are already compact).
- **Killcam** (same buffer, replayed from the victim's POV).
- **Progression** (XP, challenges, cosmetics) — needs accounts.
- **VOIP** (positional, opus; WebRTC or a native plugin).
- **More maps/modes** (Capture the Flag, Search & Destroy, Free-for-All).
- **Accessibility** (colour-blind palettes, remappable touch, aim-assist strength, text size).
- **Localisation** (the HUD strings are hard-coded English today).

---

## 13. Risks and technical debt

### 13.1 Security / fairness
- **Client-reported hits.** A modified client can claim any hit. Acceptable on a trusted LAN; unacceptable online. Fix in Phase A (server raycast + lag compensation).
- **Client-reported positions.** Speed/teleport cheats are possible. Add server sanity checks (max speed, max step) even on LAN.
- **No encryption or auth.** Anyone on the WiFi can join. Fine for friends; add a lobby PIN for public-ish events.

### 13.2 Performance
- **IMGUI HUD** allocates every frame. Watch GC spikes on low-end phones; migrate if needed.
- **Procedural world** creates many small GameObjects. Batching helps, but draw calls will grow with imported art. Budget early.
- **TCP** head-of-line blocking: one lost packet stalls snapshots. On a clean LAN this is fine; on flaky WiFi, consider UDP for snapshots later.

### 13.3 Maintainability
- `GameManager.cs` (~3300 lines) and `HUD.cs` (~2100 lines) are too big. Split into partial classes before adding major features.
- `WorldBuilder`'s seeded RNG stream is order-sensitive; adding a random call shifts the map. Document and isolate polish into its own stream.
- README has drifted (test count, editor path). Fix in v1.14.
- No `.asmdef`s: any script can reference any other. That is convenient now, risky later. Add asmdefs for `Core`, `Unity`, `Net`, `Editor` when the team grows.

### 13.4 Content
- Procedural art has a ceiling. The imported-model pipeline (7.5) is the escape hatch.
- Only 4 maps and 6 weapons. Mode variety compensates, but content is the long-term retention lever.
- No progression means no reason to return after the novelty. That is a product decision, not a bug.

### 13.5 Product
- **No online = no ranked.** Be explicit with players: this is a LAN party game until Phase B.
- **Host advantage** is real even on LAN (zero-latency host). Dedicated servers fix it.
- **Map creator is a trap** if built before the core is stable. Keep it on the roadmap, not in the sprint.

---

## 14. Glossary

| Term | Meaning |
|---|---|
| **Alpha/Bravo** | The two teams. |
| **ADS** | Aim down sights. |
| **BR** | Battle Royale. |
| **DBNO** | Down But Not Out — crawling, revivable state. |
| **Dom** | Domination. |
| **GG** | Gun Game. |
| **Host authority** | The host's simulation is the truth; clients send intents. |
| **Interpolation** | Rendering between two received poses. |
| **MMR** | Matchmaking rating. |
| **Prediction** | Locally simulating your own movement before the host confirms. |
| **Snapshot** | Full world state sent at 20 Hz. |
| **Solid** | A 2D AABB used by the sim for collision. |
| **TDM** | Team Deathmatch. |
| **Tick** | One fixed simulation step (0.02 s). |
| **Zone** | The shrinking battle-royale circle. |

---

### Appendix A — File map (quick reference)

```
royale/
├─ Assets/
│  ├─ Editor/SceneBuilder.cs          # scene + player settings generator
│  ├─ Resources/                      # fx_sky, fx_sprite, fx_standard materials
│  ├─ Scenes/Main.unity               # near-empty; bootstrapped from code
│  └─ Scripts/
│     ├─ Core/                        # pure C#, no UnityEngine
│     │  ├─ Rules.cs                  # ALL tuning constants + weapons
│     │  ├─ MatchSim.cs               # the referee (1687 lines)
│     │  ├─ ZoneSim.cs                # deterministic zone phases
│     │  ├─ Proto.cs                  # wire format (838 lines)
│     │  ├─ ByteIO.cs                 # little-endian reader/writer
│     │  └─ Prng.cs                   # deterministic RNG
│     └─ Unity/                       # presentation
│        ├─ GameBootstrap.cs
│        ├─ GameManager.cs            # conductor (3310 lines)
│        ├─ LocalPlayer.cs            # prediction + CharacterController
│        ├─ PlayerVisual.cs           # soldier body + interpolation
│        ├─ WorldBuilder.cs           # procedural arena (998 lines)
│        ├─ HUD.cs                    # IMGUI UI (2098 lines)
│        ├─ InputManager.cs           # touch/mouse/gyro + HudLayout
│        ├─ HudConfig.cs              # HUD customiser persistence
│        ├─ CameraRig.cs              # TPP/FPP camera
│        ├─ Settings.cs               # options + PlayerPrefs
│        ├─ Skins.cs                  # cosmetic palettes
│        ├─ VehicleVisual.cs          # car bodies
│        ├─ ZoneRenderer.cs           # zone wall
│        ├─ Tracers.cs                # tracer pool
│        ├─ Fx.cs                     # sky + FX
│        ├─ Sfx.cs                    # procedural audio
│        ├─ Icons.cs                  # procedural HUD icons
│        └─ Net/
│           ├─ HostServer.cs          # authoritative host (543 lines)
│           ├─ ClientNet.cs           # client socket
│           └─ Discovery.cs           # UDP room discovery
├─ tests/Program.cs                   # 51 core tests (dotnet run)
├─ tools/compile-check/               # compiles Assets/ against Unity refs
├─ Builds/Windows/                    # player + lastring_diag.log
├─ Builds/Android/LastRing.apk
├─ Docs/TechnicalDesign.md            # this file
├─ README.md
└─ ProjectSettings/
```

### Appendix B — Mental model in five sentences

1. `Core` is the game; `Unity` is a camera and a controller for it.
2. The host runs `MatchSim.Tick` at 50 Hz and broadcasts 20 Hz snapshots.
3. Clients predict their own movement, send intents, and interpolate everyone else 120 ms in the past.
4. Everything you tune lives in `Rules.cs`; everything you see lives in `WorldBuilder`/`PlayerVisual`/`HUD`.
5. New content is a constant + a builder + a test + a HUD line — in that order.
