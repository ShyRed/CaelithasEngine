# Audio

Status: designed, nothing built yet · Packages: `CaelithasEngine.Audio` (Emitters, Playbacks, buses, Room Acoustics, music director, Speech, Voice Chat capture, encoding and playback, backend seam; depends on Platform, Procedural, Physics and Networking), `CaelithasEngine.Audio.OpenAL` (OpenAL Soft backend; depends on Audio)

Audio gives a game 3D sound that behaves like the world: it fades to zero with distance, is blocked by walls, and rings in large halls. **Speech**, music and positional **Voice Chat** all go through the same **Room Acoustics**, so two players in a cave hear each other with the cave's echo. Sounds and music can be procedural ([procedural.md](procedural.md)).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Backend | `AudioBackend` seam; OpenAL Soft default ([ADR 0008](../adr/0008-openal-and-engine-side-acoustics.md)) | Licence-clean (LGPL, dynamic); engine logic works on any backend |
| Threads | Main decides; audio thread plays. Fixed-size blittable commands through an SPSC ring (drops counted) | One owner per state; no locks |
| Playbacks | Real (default 64) and virtual (512), ranked by priority × audibility | Cheap thousands of Emitters |
| Attenuation | Own curve, exactly zero at max distance | OpenAL's linear-clamped model can reach zero too, but we keep our own curve for shape and control |
| Doppler | Off by default, per-Emitter opt-in | Networked positions wobble |
| Occlusion | Engine rays through Physics' client scene, per-material loss, threat floor, trace budget | OpenAL has no geometry |
| Reverb | Computed from 64 rays, Eyring decay, two EFX slots crossfaded | Large halls without hand-placed zones |
| Voice Chat | Audio is the bridge: capture, Opus (managed codec), jitter buffer and playback as an Emitter here; routing in Networking | Gets occlusion and reverb for free |
| Loudness | Target -23 LUFS integrated | Consistent mix across games |
| Sound licences | Own work, CC0, CC BY 3.0/4.0, MIT/BSD/zlib-style only (no NC, SA or GPL), with a provenance manifest | Licence-clean; no AI-generated audio shipped |
| Missing sound | A short 440 Hz tone in development builds, silence in shipping builds; logged once either way | A hole is audible in development and harmless in release |

## Goals and non-goals

- Goals: positional sound at true scale, believable rooms, Speech with ducking, adaptive music, live Voice Chat inside the world, deterministic headless tests.
- Non-goals: FMOD in the box, Steam Audio at v1 (optional adapter later), a DAW-style authoring tool, shipping AI-generated audio, echo cancellation at v1 (see open questions).

## Design

### Threading and Playbacks

The main thread owns Emitters and decides which **Playbacks** exist, their gains and filters. It writes commands (play, stop, set gain, set position, set filter) to an SPSC ring. The audio thread runs every 5 ms, applies commands, ramps gains and filters over 5–20 ms (no clicks) and refills streams. It never allocates or reads the ECS.

Per frame the mixer ranks all Playbacks by priority × audible loudness. The top N become real, the rest virtual (their clock advances, so a looped waterfall resumes in phase). Caps per sound id prevent 40 identical footsteps: duplicates within 40 ms merge, otherwise the quietest steals the slot. Random containers (variants, pitch and volume jitter) use a seeded stream.

### Emitters and listener

An **Emitter** has a Universe Position in its Reference Frame. The listener is a **View**'s camera. OpenAL has a single listener, so with splitscreen the engine mixes per View: it computes distance gain, occlusion and direction for each View, takes the loudest View per Playback, and places the source relative to the single listener from that View. Other Views' mixes are not played at once; a game may attenuate secondary Views (default 50%). The listener-minus-source vector is computed in double, rotated into camera axes, then cast to float. 3D sounds must be mono; a test rejects stereo ones. A distance delay uses the speed of sound from the `AtmosphereDesc` at the Emitter (about 343 m/s in Earth-like air), capped at 3 s, for far events such as explosions; `Doppler` is opt-in.

### Atmosphere

Sound needs a medium: the **Atmosphere** at the listener and the Emitter sets a density factor ([universe.md](universe.md)). Thin air scales gain and applies a low-pass (above 50% density loss: -6 dB and 2 kHz cutoff, example values). In vacuum, airborne sounds are silent; only contact sound (structure-borne via the player's own Vehicle, suit) is audible, as muffled low-passed copies tagged `Contact`. Underwater is a snapshot (low-pass, bus ducking), entered when the listener is below the Surface's liquid level (`ISurface.SampleLiquid`).

### Room Acoustics

**Occlusion.** Up to 32 Emitters are traced at about 5 Hz each, round-robin, nearby Emitters sharing traces. A ray from head to Emitter sums per-material loss from a table (stone 40 dB, wood 12 dB, glass 8 dB, foliage 3 dB; example values), skipping the material the Emitter or listener sits in. The 9 dB per-ray cap applies to foliage only; solids sum uncapped. Occlusion applies mostly as gain (OpenAL's low-pass is weak) plus a mild low-pass. A **threat floor** keeps warning sounds (alarms, enemy calls) from falling below -18 dB. If the budget is exhausted, last values hold. The queries (`RayMaterials`, [physics.md](physics.md#queries)) run on the client's physics scene on the main thread, not against the Extract.

**Computed reverb.** 64 Fibonacci-sphere rays, rotated each cast, 5 casts a second, around the listener. Hit distances and materials give room size, openness and decay with Eyring's formula, clamped 0.1–6 s. Escaping rays steer the reverb's pan. Averages smooth the result; an update happens only past a "worth hearing" threshold. Two EFX aux slots crossfade (old and new) over 0.5 s. Sky visibility alone is not trusted (glass).

**Listener-room versus emitter-room.** OpenAL applies reverb per slot, not per room, so the decision is practical:

| Case | Treatment |
| --- | --- |
| Emitter and listener in the same room (rays agree, path unobstructed) | Listener slot; Emitter send gain by distance |
| Emitter in a different room from the listener | Direct path gets occlusion; reverb send into the listener slot reduced by occlusion |
| Emitter in a cave, listener outside | The Emitter's room is cast from the Emitter once (cached per cluster, Voice Chat speakers first) into a second slot; send gain follows the leak path loss, so the listener hears occluded dry sound plus the cave's tail |
| Many such Emitters | Slot B belongs to the loudest one; the rest use the listener slot only |

This costs two reverbs and one extra cast set, and is wrong only in edge cases (several caves at once).

### Buses, snapshots and mix

Buses: Master, Music, Ambience, Effects, Speech, Voice Chat, UI. Snapshots (paused, underwater, low health, combat) blend bus gains and filters over 0.2–2 s. A loudness estimator drives a soft master limiter around -23 LUFS integrated, -1 dBTP peak. Speech and Voice Chat duck Music and Ambience by 6 dB with 50 ms attack and 400 ms release.

### Speech

A Dialogue line is an Asset (recorded Ogg/Opus, or synthesised or generated and cached) played from the speaker's Emitter on the Speech bus. Lines queue per speaker (no overlap), can be interrupted with a fade, and expose events (start, word marks if present, end) so the game can drive lip-sync; lip-sync itself is optional and lives in the game. Walla (crowd murmur) comes from procedural syllable generators.

### Music director

A pure, testable director over a tempo map, stem decks and states. Changes are bar-locked: transitions wait for the next bar line (or beat for stingers), and fade stems with equal-power curves. Generated music ([procedural.md](procedural.md)) feeds the same decks.

### Voice Chat

Capture comes from `Platform`'s microphone (48 kHz mono). Modes: push-to-talk (default), level-activated (energy gate with hang time 300 ms), always-on (opt-in). Opus frames (20 ms, about 24 kbit/s, FEC and DTX on) go to [networking.md](networking.md#voice-chat-transport). The codec is a managed, AOT-safe decoder and encoder such as Concentus (permissive licence and AOT behaviour to verify). Fallback: native libopus (BSD-3) through `LibraryImport`.

Receive side: per speaker a jitter buffer (adaptive, 40–100 ms), packet-loss concealment (Opus PLC or fade), then the decoded mono stream is played from the speaker's **Emitter** (a head-position Emitter on their character), so occlusion, distance, Atmosphere and both reverb cases above apply. Two players in a cave: same listener slot, so both hear the cave echo. Per-player mute and volume are local settings and persist. Privacy: the microphone is never opened without an explicit setting; a visible indicator shows when transmitting; no audio is recorded or stored; the game may offer radio or party channels that skip acoustics (flat, stereo-centred, on the Voice Chat bus).

Noise suppression and echo cancellation are open questions; headphones are assumed at v1.

### Formats and streaming

Ogg Vorbis (music, ambience), Opus (Speech, long loops), WAV (short effects). A missing sound plays the placeholder from the table above. Short sounds decode fully on load; long ones stream through 4–8 buffers of 50–100 ms decoded on the `Streaming` worker. HRTF through OpenAL Soft's `ALC_SOFT_HRTF` (to verify), off by default for speakers, on when a headphone setting is chosen. Natives load via `NativeLibrary`; p/invoke uses `LibraryImport`.

### Provenance

Every shipped sound has an entry in a manifest (source, author, licence, URL, hash). A test fails if a file lacks one or has a licence outside the allowed list (own work, CC0, CC BY 3.0/4.0, MIT/BSD/zlib-style). Credits come from the manifest.

## API sketch

```csharp
var app = EngineApp.CreateBuilder(args)
    .UseGameDefaults()
    .UseAudio(a => a.UseOpenAL().VoiceChat(v => v.PushToTalk(Actions.Talk)))
    .Build();

var waterfall = world.CreateEmitter(position, Sounds.Waterfall, loop: true,
    new EmitterOptions { MaxDistance = 300, Priority = Priority.Ambient });

game.Audio.Play(Sounds.Door, at: doorPosition);               // one-shot 3D
game.Audio.Speech.Say(npc.Emitter, line: Lines.Greeting);    // Speech bus, ducks Music
game.Audio.Snapshots.Push(Snapshots.Underwater);             // popped on dispose

game.Audio.VoiceChat.SetPlayerVolume(player, 0.7f);          // local setting
game.Audio.VoiceChat.Mute(player);
game.Audio.VoiceChat.Channel("party").Join(player);          // bypasses acoustics
```

## Gotchas we design around

- Clicks on gain changes: all gains and filters ramp.
- Flicker when a ray edge flips: trace results are smoothed and hysteretic.
- Float jitter far from the origin: listener math in double, camera-relative.
- Networked Emitters wobble: Doppler off by default.
- Reverb flipping on small rays changes: update threshold and two-slot crossfade.
- Stereo in 3D: refused at load.
- Voice Chat gaps: jitter buffer grows on loss, shrinks slowly.
- Warning sounds lost behind walls: threat floor.
- Mic opens without consent: not possible; opt-in and indicator are tested.

## Debug Views and tests

- Debug Views: audio rays (occlusion and reverb), Playback list (real/virtual, rank), bus meters and LUFS, active snapshot, Voice Chat per-speaker jitter and loss, which slot is used.
- Tests: ranking, caps, stealing, occlusion math, reverb choice and the music director are pure and run without a device. The backend is replaced by a recording fake; scripted runs capture a loopback device for loudness (LUFS) checks and render hashes of procedural sounds. A Voice Chat test feeds a recorded Opus stream through a Simulated Transport (loss, jitter) and asserts the jitter buffer output.

## Open questions

- Are Concentus' licence and AOT/trim behaviour acceptable, and is it fast enough for 8 speakers on a worker? (spike)
- Does OpenAL Soft expose `ALC_SOFT_HRTF` on both platforms through BRUTAL's binding? (spike)
- Is the single "second slot" enough for caves with several speakers? (playtest)
- Which echo cancellation and noise suppression can ship licence-clean and AOT-safe? (survey)
- Best per-material loss values; do they need per-body Atmosphere scaling? (measure)

## Sources

- [audio-ai-tools research §1](../research/audio-ai-tools.md#1-audio) (OpenAL Soft, Steam Audio, Opus, Concentus, occlusion models)
- [ADR 0008](../adr/0008-openal-and-engine-side-acoustics.md), [ADR 0007](../adr/0007-transport-seam.md)
- RFC 6716 (Opus), opus-codec.org licence, OpenAL Soft (github.com/kcat/openal-soft)
- Related: [networking.md](networking.md), [universe.md](universe.md), [procedural.md](procedural.md), [gameplay.md](gameplay.md)
