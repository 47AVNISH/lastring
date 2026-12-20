# LastRing relay server

A tiny TCP byte relay for **online** play. The game is still host-authoritative:
one player hosts the match, the relay only forwards bytes between the host and
the joining players, so **nobody has to open a router port or forward 47777**.

LAN play (same WiFi) does not use this at all — it keeps using UDP discovery
and a direct TCP connection.

## Run it

Needs .NET 8 (same SDK the tests use).

```
cd relay
dotnet run -c Release -- 47779
```

or build once and copy the published folder to any always-on PC / VPS:

```
dotnet publish -c Release -o out
out/LastRingRelay.exe 47779        # Windows
dotnet out/LastRingRelay.dll 47779 # Linux/macOS
```

- Port: argument 1, or env `LASTRING_RELAY_PORT`, default **47779/TCP**.
- Open only TCP 47779 (inbound) on the host/VPS firewall; the relay itself
  makes no outbound connections.
- One relay can serve many rooms at once; rooms are keyed by the 4-letter code
  each hosting player generates. A room lives as long as its host stays
  connected.

## Use it in the game

1. **Host**: main menu → `ONLINE PLAY` → Relay server `your.relay.host:47779`
   → `HOST ONLINE`. The lobby shows `HOSTING ONLINE - CODE ABCD`; share the
   code.
2. **Friends**: main menu → `ONLINE PLAY` → same relay address → type the
   code → `JOIN ONLINE`. They land in the host's lobby and the host starts
   like a LAN match.

Builds must match (protocol version is checked in `Hello`).

## Protocol (keep in sync with `Assets/Scripts/Unity/Net/RelayLink.cs`)

```
handshake (ASCII line):  "LR1 HOST <CODE> <NAME>\n"   or   "LR1 JOIN <CODE>\n"
reply line:              "OK\n"  or  "ERR <reason>\n"
host <-> relay frames, little-endian:
  1 OPEN   [u8 1][i32 channel]              relay -> host: joiner arrived
  2 CLOSE  [u8 2][i32 channel]              relay -> host: joiner left
  3 DATA   [u8 3][i32 channel][i32 len][bytes]   both ways
  4 KICK   [u8 4][i32 channel]              host -> relay: drop joiner
joiner <-> relay: raw game bytes after OK (the relay wraps/unwraps them)
```

The relay never parses game messages. Room codes are not secret; this is a
friendly LAN-party relay, not a matchmaking/anti-cheat backend.
