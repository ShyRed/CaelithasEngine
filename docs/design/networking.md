# Networking

Status: designed, nothing built yet · Packages: `CaelithasEngine.Networking` (Sessions, Authority, Transport seam, loopback, Replication, Interest, prediction, Voice Chat routing; depends on Universe), `CaelithasEngine.Networking.RakNet` (RakNet Transport, LAN discovery, NAT punch-through; depends on Networking)

Every way to play (solo, splitscreen, LAN, internet, hosting, **Dedicated Server**) runs one **Authority** and talks to it through a **Transport**. The engine decides what each player must know (**Interest**), keeps their copies in line (**Replication**) and hides latency with prediction, interpolation and limited extrapolation. There is no player cap: bandwidth, not a constant, limits how much each player receives.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Model | Server-authoritative fixed-tick state replication; snapshot interpolation for remote entities, prediction plus reconciliation for the owner | Proven (Source, Overwatch); lockstep needs cross-platform determinism. Jolt has an opt-in `JPH_CROSS_PLATFORM_DETERMINISTIC` build flag, but BRUTAL's build may not enable it (verify) |
| One code path | In-process Authority over lock-free loopback, also for splitscreen ([ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)) | No "local mode" bugs |
| Transport | `Transport` seam, 3 delivery modes, channels; loopback and RakNet ship ([ADR 0007](../adr/0007-transport-seam.md)) | Two real adapters keep the seam honest |
| Player limit | None. A per-connection bandwidth budget and a priority accumulator decide what is sent | A constant cap is arbitrary; the budget is the real limit |
| Interest | Per player: Zone and Reference Frame first, then spatial grid, then game rules | Other Orbital Bodies cost almost nothing |
| Tick | 30 Hz Authority tick; owner inputs are numbered 60 Hz steps | Matches [threading.md](threading.md) |
| Messages | Source-generated serializers, quantised, delta against last acknowledged baseline, Brotli q1 for large messages | No reflection (AOT); Brotli level to measure |
| Host migration | Non-goal for v1; a host leaving ends the Session (saves allow resume) | Needs full state transfer; revisit after dedicated scaling |
| Voice Chat | Opus frames on an unreliable-sequenced channel, routed by Interest and audible range | Must not wait behind lost reliable packets |

## Goals and non-goals

- Goals: solo, splitscreen with a shared or separate cameras, LAN, internet, player-hosted and dedicated play; no artificial player cap; no rubber-banding for the owner; Stats replicated with privacy; a swappable Transport.
- Non-goals: deterministic lockstep (maybe an optional module later), host migration, cheat detection beyond server authority and validation, a matchmaking service. NAT punch-through needs a public facilitator that the game operator runs.

## Design

### Session model

A **Session** has one **Authority** and any number of client processes. Roles come from what the app enables (`UseServerDefaults()` or a game with `HostSession()`), see [app-host.md](app-host.md#process-roles). A process may be both Authority and client.

**Local Players**: each has its own Actions, devices, **Views** and a Player id. Several Local Players share one connection and one client world. Join and leave are Authority events (`OnJoin`, `OnLeave`) that run for local and remote players alike. A leaving player's entities are saved, handed to the game's rule, or despawned.

### Transport seam

`Transport` is polled once per tick and per frame. It gives whole messages per connection. Delivery modes: reliable-ordered, unreliable-sequenced (drop stale), unreliable. Channels separate concerns so one stalled reliable stream never blocks another: `Control` (reliable), `Events` (reliable), `State` (unreliable-sequenced), `Input` (unreliable, redundant), `Voice` (unreliable-sequenced). Reliable carries events and spawns, never frequently changing state, to avoid head-of-line blocking.

- **Loopback**: lock-free SPSC queues, one copy per message. Also used by tests.
- **RakNet**: through BRUTAL. NAT punch-through via a facilitator, relay fallback. LAN discovery uses an unconnected ping answered with Session name, player count and protocol version; the ping layout and magic are frozen. RakNet upstream is archived, so we own the native build and security fixes; it stays behind the seam.
- **Simulated Transport**: wraps any adapter with latency, jitter, loss, duplication and reordering. Used by tests and the Editor's lag toggle.

### Handshake and messages

Handshake carries protocol version, a registry fingerprint (hash of all generated message and component ids) and the Generator `Version`s the Session pins ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)), never a Look Revision ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). A mismatch is refused with a readable reason. `Hello` and `Disconnect` layouts are frozen forever so any version can say no politely.

Messages are `readonly record struct`s with a generated id, reader and writer; the id range encodes direction so a misdirected message is dropped. Receive is budgeted per frame, so decode spikes cannot drop frames.

### Replication

Components marked `[Replicated]` (with `[Quantized(min, max, bits)]` on fields, `[Owner]` or `[Private]` scope) get serializers and dirty masks from a source generator. **Ownership**: the Authority owns every entity; a player may be given input control of one or more (character, Vehicle, Mount).

Each tick, per connection, every entity in Interest has a priority accumulator (priority × time since last send × distance factor). Entities are sent highest first until the connection's byte budget is spent (default 64 kB/s down per player, set by `NetSettings`). The remainder carries over. Hence more players raise cost linearly, never a cap, and a slow link degrades update rates smoothly. Fields are sent as deltas against the last state the client acknowledged; a lost packet needs no resend of old state.

Spawn and despawn use **hysteresis**: an entity enters Interest at radius R and leaves at R plus a margin (default 15%). Spawns go nearest first. Parameters that affect prediction (for example a Vehicle's handling) are sent before the state that depends on them. Pure functions of Seed and clock (weather, Rails positions, Generator output) need no bandwidth: both sides compute them.

### Interest

Rules apply in order, cheapest first:

1. **Reference Frame and Zone**: a player on another Orbital Body receives only Sky-level facts (position, light and name of far ships as Sky Objects, at a few Hz). A Zone nobody sees is sent nothing; it runs the Idle tier at 15 Hz ([physics.md](physics.md#simulation-tiers)), or sleeps when it has no players and no dynamic bodies.
2. **Spatial**: a grid per Zone with a per-class radius (characters 300 m, Vehicles 1500 m, large structures further). Dirty entities are re-examined only when the viewer's or the entity's grid cell changed.
3. **Game rules**: `IInterestRule` hook for team visibility, stealth, line of sight. A rule can only remove or add entities; it cannot raise the byte budget.
4. **Scope**: `[Private]` data (**Stats** such as inventory, exact health) goes only to its owner.

Shared camera and splitscreen use the union of all Local Players' Interest.

### Prediction and reconciliation

The owner runs the same pure step function as the Authority (shared rules, no wall-clock reads). Inputs are numbered 60 Hz steps, sent redundantly (last 4 per packet) on `Input`. The Authority keeps a short input buffer and an **input credit**: it may consume steps at the rate time passes, so speed hacks gain nothing and a client can catch up after a hitch. If the buffer runs dry, the last input repeats for up to 100 ms, then the entity stops.

On each state from the Authority the client drops acknowledged inputs, resets to the server state and replays the rest. Error under 5 cm (default) is ignored; up to 1 m is blended over 0.25 s; beyond that, snap. Vehicle and Mount steps are separate pure functions, dispatched outside the hot character step.

### Interpolation and extrapolation

Remote entities keep their last 8 poses. The render clock runs 2 send intervals behind the Authority's, plus a margin for jitter, adapted to what is measured: 67 ms in one process, where a state is sent each Tick of 1/30 s and nothing jitters, and about 100 ms over a network. It is slewed (at most ±2%) toward the target, never jumped. A gap above a teleport threshold is a teleport: no blending. State that begins anew as a whole, such as a level played again, says so by its epoch (`Snapshots<T>`), however small the gap. Free-flying entities pack two 60 Hz step poses into each 30 Hz tick packet, so remote motion does not stutter against the frame.

Extrapolation (dead reckoning) is only for Vehicles and projectiles when the buffer runs dry: at most 250 ms, velocity-based, with eased correction. Collision-heavy bodies freeze instead.

Passengers ride their Vehicle "as drawn in the past", on the same render clock, in the Vehicle's Reference Frame; otherwise they judder.

### Lag compensation

Opt-in per game rule. The Authority keeps 500 ms of history per replicated hit shape. A hit test rewinds targets to the shooter's render time (client time minus interpolation delay), capped at 250 ms so high-ping players cannot shoot into the past.

### Stats

A **Stat** is a replicated component. The owner receives exact values (`[Owner]`); others receive a separate coarse public field (8 bits, 256 steps, for health bars) at low priority. Changes that matter to rules are validated on the Authority; the client predicts only cosmetic effects.

### Voice Chat transport

Opus frames (20 ms, about 24 kbit/s) go as `Voice` messages with speaker id, sequence number and the speaker's Universe Position. The Authority forwards a frame to a listener only if the listener is in the speaker's Interest and within the audible range (default 60 m, game can widen), or both are in a radio or party channel. A talking player counts toward the budget; Voice Chat has fixed priority, but at most 8 simultaneous speakers per listener are forwarded (loudest first). Audio is the bridge: capture, encoding and playback are in [audio.md](audio.md#voice-chat); Networking only routes frames.

### Validation and security

Server authority only; the client is never trusted for position, Stats or time. Every message is validated at the edge: size, id range, field bounds, and rate. Each player has per-tick budgets (messages, bytes, CPU for decode), so a flood costs the flooder ticks, never makes ticks longer. Violations are counted and, past a threshold, disconnect. Transport-level encryption is a Transport capability (RakNet's is basic); the game may add DTLS-like layers later (open question).

### Dedicated server scaling

Zones are the unit of work: each Zone's physics scene is stepped on `Simulation` workers, and Replication encoding is per connection in parallel. Beyond one machine, Zones may run in separate worker processes behind a gateway (later). A player crossing between workers uses a handoff message. This is designed for, not built, in v1.

### Splitscreen and shared camera

Local Players share the process, so Replication to them is free of Transport cost. Splitscreen: one View per player. Shared camera: one View framing all players, and Interest is the union. Both go through the same client world; input devices are assigned per Local Player.

## API sketch

```csharp
var app = EngineApp.CreateBuilder(args)
    .UseGameDefaults()
    .UseNetworking(net => net
        .UseRakNet()
        .Budget(downKbps: 512)
        .InterestRule<TeamVisibility>())
    .Build();

// Host a Session others can find on the LAN or join by address.
await game.Session.HostAsync(new SessionOptions("Kingdoms") { Visibility = Visibility.Lan });
// Join: game.Session.JoinAsync("203.0.113.9:27015");

[Replicated] public partial struct Health
{
    [Quantized(0, 1000, 10), Owner] public float Current;   // exact, owner only
    [Quantized(0, 1000, 8)]        public float Shown;     // coarse public value, 256 steps
    [Quantized(0, 1000, 10)]       public float Max;
}

game.Players.AddLocal(Devices.Gamepad(1)); // splitscreen: second Local Player, own View
```

## Gotchas we design around

- Reliable ordered channels stall on loss: state uses `State`, events use `Events`.
- Interpolation delay too short under jitter causes stutter: it adapts to measured jitter, and the debug overlay shows the current value.
- Client time stamps lie: only step numbers and credit are used.
- Lost spawn then update: updates for unknown entities are ignored and the Authority re-sends spawns until acknowledged.
- Teleport blended as movement: teleports carry a flag and a Reference Frame change.
- Prediction depends on Stats (speed): such parameters arrive first.
- Decode spikes: per-frame receive budget; the rest waits one frame.
- Large Universe Positions: sent as Reference Frame id plus a quantised offset relative to the player's Zone origin, not as doubles.

## Debug Views and tests

- Debug Views: Interest (who sees what, per entity), bandwidth per connection and per channel, priority queue backlog, prediction error, interpolation delay, simulated-latency slider.
- Tests: loopback pairs with fake time; the Simulated Transport at 100 ms ±30 ms and 5% loss must show zero snap corrections for steady walking; bots (scripted headless clients) join a Dedicated Server; allocation tests pin zero bytes per packet and tick; golden tests pin message layouts and the frozen `Hello` and `Disconnect`; `tools/CaelithasEngine.Bench` scenarios: 100, 1,000 and 10,000 bots with fixed seeds, reporting tick time, bytes per player and per-player Interest size.

## Open questions

- What is the tick cost at 1,000 bots on a desktop CPU, and where is the knee? (bench spike)
- Is RakNet's encryption good enough, or do we need our own layer? (review)
- Which Transport carries WebRTC-like punch-through when RakNet's facilitator is unavailable? (Steam, LiteNetLib spike)
- Can extrapolation limits be per Vehicle type or must they be global? (playtest)

## Sources

- [networking-and-architecture research §1](../research/networking-and-architecture.md#1-netcode-model) (netcode families, Replication Graph, Iris, Gaffer, NAT punch-through)
- [ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md), [ADR 0007](../adr/0007-transport-seam.md)
- Gaffer On Games: snapshot interpolation, state synchronisation, snapshot compression (gafferongames.com)
- Valve: Source Multiplayer Networking and Lag compensation (developer.valvesoftware.com)
- Related: [universe.md](universe.md), [physics.md](physics.md), [gameplay.md](gameplay.md), [audio.md](audio.md)
