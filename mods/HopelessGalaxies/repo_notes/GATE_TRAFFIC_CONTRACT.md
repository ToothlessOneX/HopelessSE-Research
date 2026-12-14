# Gate traffic contract

**Between:** HopelessGalaxies (HopelessGate, not yet published; local mod folder `HopelessGalaxies`) and
HopelessEncounters (workshop `3787831860`, "HE").

**Status:** the HopelessGalaxies half is BUILT in version 0.5.1 (2026-10-22, `Data/Scripts/HopelessGalaxies/Game/GateApi.cs`).
It has not been seen in game. The HE half is NOT built: it is for an HE session, under HE's own rules and restore
process (`HE_STATE.md`).

**Contract version:** 1.

Written so each half can be built in its own conversation. The rules and the envelope are copied on purpose from
`SYSTEM_MAP_CONTRACT.md`, so an HE session already knows the shape.

---

## 0. The rule that outranks everything

**Neither mod may require the other.** Neither `metadata.mod` lists the other, and nothing breaks when either one
is absent. A world with only HE spawns its encounters exactly as today. A world with only HopelessGalaxies has
gates and no NPC traffic. A world with both gets ships that arrive and leave through gates.

## 1. What the owner asked for

Owner, 2026-10-22, choosing from a list of engine ideas: *"traffic through gates"*. HopelessEncounters ships
arriving and leaving through planet gates, so gates become places where things happen: traders, pirates and
patrols. **What kinds of encounter use gates, and how often, is HE's decision and the owner's.** This contract
only makes it possible.

## 2. Channel

```
HopelessGalaxies publishes on   1786643490     (0x6A7E0222)
```

- The number is fixed for good. It is NOT a workshop id, because HopelessGalaxies has none yet, and changing the
  channel at publication would silently unpair the two mods.
- It is written once, as `GateApi.Channel` on the HopelessGalaxies side. HE should keep it in one place too, as it
  does `GameBridge.MesModMessageId`.
- HE registers a handler for this channel in **`LoadData`**: HopelessGalaxies broadcasts once, from its
  `BeforeStart`. HE unregisters in `UnloadData`.
- HopelessGalaxies does not listen to HE. Version 1 is pull-only.

## 3. The envelope

```csharp
MyTuple<int, object>      // Item1 = contract version (1), Item2 = Dictionary<string, Delegate>
```

These are the same three rules as SYSTEM_MAP_CONTRACT section 3:

1. Check the version first. An unknown version is ignored, never guessed at.
2. Warn once, not once per message.
3. Never throw across the boundary.

## 4. The delegates

All three are answered by the **server**. On a multiplayer client they return an empty list or `"server only"`.
Every one catches everything internally.

### "Gates"

```csharp
Func<List<MyTuple<string, Vector3D, Vector3D, Vector3D, double>>>
```

Returns every standing, working gate. For each one:

| item | meaning |
|---|---|
| 1 | address, text form, e.g. `"07-22-13-31-04-18-03"` (7 glyphs) |
| 2 | world position of the ring's centre |
| 3 | unit vector out of the gate's front (the side ships come out of) |
| 4 | unit vector "up" in the ring's plane (away from the planet on a planet gate) |
| 5 | clear opening radius, metres (a planet gate: 15.1 m) |

The list includes built gates and the planet gates that are already standing. A planned planet gate whose planet
has not spawned is NOT in the list.

### "Arrive"

```csharp
Func<string, long, float, string>     // (address, grid entity id, speed m/s) -> null on success, else the reason
```

The grid's whole physical group comes out of that gate's front, turned to face out of the gate. Its rear starts
8 m clear of the ring, it flies out at `speed`, and it does not spin. The gate opens for 6 s around it, with its
own look and sound.

**Size does not matter** (owner, 2026-10-22: *"ships are way bigger than that gate"*). A ship of any size comes
out, including one much bigger than the 30 m ring. On a planet it is lifted until its lowest point is 5 m clear
of the ground.

- **Typical HE use:** spawn the encounter's prefab anywhere out of sight (as today), then call Arrive the same tick.
- **Refused, with nothing moved:**
  - the gate is busy (a player is dialling or travelling);
  - the space in front of the gate is blocked;
  - the address names no standing gate.
- **On refusal,** HE should fall back to its normal placement or try another gate.

### "OpenFor"

```csharp
Func<string, double, string>     // (address, seconds 1..120) -> null on success, else the reason
```

Opens the gate with **no far end** for that long. Nothing is moved through a one-ended gate. **HE removes its own
ship** when the ship reaches the opening. This is how a departing NPC "leaves through the gate".

- Use the centre and front from "Gates": the ship has crossed when it passes the ring's plane, from front to back,
  inside the opening.
- HopelessGalaxies never deletes another mod's grid.

## 5. What HE has to build (for its own session, under HE's rules)

1. **A HopelessGalaxies bridge,** following HE's integration pattern: only GameBridge touches Keen's API, every
   public GameBridge method gets a SelfTest probe, and the absent case declines quietly.
2. **Registration** on channel `1786643490` in LoadData, with the version-first envelope check.
3. **The owner's decision** on which encounters use gates and how often. Without that decision, nothing should use
   them by default.
4. **A gallery card and doc paragraph** (HE's "every significant feature needs a gallery card" rule). They must
   say plainly that gate traffic only happens when HopelessGalaxies is also installed.

## 6. Not in version 1

- HopelessGalaxies telling HE when a player opens a gate (push events).
- NPC ships DIALLING: an NPC dialling one gate and coming out of another. Possible later through a "Travel"
  delegate. Not built, because it needs HE to decide where its NPCs go.
- Multiplayer clients: everything above is server-side, which is where HE spawns anyway.
