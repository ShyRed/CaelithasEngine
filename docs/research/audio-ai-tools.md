# Audio, LLM and ComfyUI research (CaelithasEngine)

Date: 2026-12-11. Legend: [V] = page fetched and checked during this research; [M] = from author knowledge of the cited primary source, re-verify before a hard decision (licence thresholds, version support).

## 1. Audio

### Findings
| Option | Licence | Fit |
|---|---|---|
| OpenAL Soft | LGPL-2.0+ [M] https://github.com/kcat/openal-soft | 3D positional, EFX reverb/filters, built-in HRTF; dynamic linking only |
| FMOD | Proprietary, free tier gated by revenue/budget [M] https://www.fmod.com/licensing | Best tooling (Studio), cannot be redistributed in an MIT repo |
| miniaudio | Public domain / MIT-0 [M] https://github.com/mackron/miniaudio | Single C file, device I/O + decoders + basic 3D (attenuation, cones, doppler); no occlusion or reverb zones |
| SDL3 audio | zlib [M] https://wiki.libsdl.org/SDL3/CategoryAudio | Device and stream API only, no 3D mixing |
| Steam Audio | Apache-2.0 [V] https://github.com/ValveSoftware/steam-audio | Occlusion/transmission, reflections, pathing, HRTF; Windows/Linux/macOS/Android/iOS [V]; plugins for FMOD, Wwise, Unity, Unreal [V]; usable from a C API (`phonon.h`) with any mixer [M] https://valvesoftware.github.io/steam-audio/doc/capi/ |
| Resonance Audio | Apache-2.0 [M] https://github.com/resonance-audio/resonance-audio | Ambisonic spatialiser; repository looks unmaintained, re-check before adopting |

- LGPL: allowed in an MIT project if the user can swap the library, which in practice means OpenAL Soft as a separate shared library (`.dll/.so`), never statically linked into a NativeAOT binary. LGPL text: https://www.gnu.org/licenses/lgpl-2.1.html
- Occlusion vs obstruction: occlusion = source fully behind geometry (attenuate and low-pass whole signal); obstruction = direct path blocked but reverb reaches the listener. Wwise's rooms-and-portals model is the common reference: https://www.audiokinetic.com/library/edge/?source=Help&id=understanding_rooms_and_portals [M]
- Geometric acoustics: Steam Audio simulates direct occlusion by raycast, reflections via real-time or baked probes (Embree/Radeon Rays), and pathing for diffraction around corners [M] https://valvesoftware.github.io/steam-audio/doc/mono/guide.html . Cheap alternative for large halls: cast rays around the listener to estimate room size and openness, then drive an aux reverb (EFX decay time, density, late-reverb delay, pre-delay) with crossfades between zones [M].
- Opus (RFC 6716) is the standard for voice: 20 ms frames, VBR, DTX, FEC, 6-510 kbit/s; libopus is BSD-3 https://datatracker.ietf.org/doc/html/rfc6716 , https://opus-codec.org/license/ [M]. Pure C# port Concentus is available under a permissive licence [M] https://github.com/lostromb/concentus
- Procedural audio: Andy Farnell, "Designing Sound" (synthesis models for footsteps, wind, etc.); libpd (BSD) embeds Pure Data https://github.com/libpd/libpd [M]. Adaptive music: horizontal re-sequencing and vertical layering as in FMOD/Wwise. Generative models for music exist (MusicGen code is MIT but weights CC-BY-NC 4.0; Stable Audio Open uses the Stability community licence) so they are poor shipping dependencies [M] https://github.com/facebookresearch/audiocraft , https://huggingface.co/stabilityai/stable-audio-open-1.0 . Rule-based generation (Markov chains, grammars, scale/chord tables) has no licence risk.

### Recommendation
- Define `IAudioDevice`, `IAudioListener`, `IAudioEmitter`, `IReverbZone`, `IAudioStream` in `Caelithas.Audio.Abstractions`. Backends: default `Caelithas.Audio.OpenAL` (dynamic native, EFX reverb, HRTF), optional `.Fmod` (user downloads FMOD themselves; NuGet package contains bindings only, no binaries), optional `.SteamAudio` as an effect layer for occlusion/reflections/HRTF over the OpenAL or miniaudio output.
- Provide an engine-side acoustics module (raycast occlusion plus room-size-driven reverb zones) so the cheap path works with every backend; use Steam Audio for baked/geometric acoustics when large halls matter.
- Voice: Opus encode/decode on a network voice channel (unreliable, sequenced), jitter buffer 40-100 ms, positional via the same emitters.
- Streaming: decode music/ambience on a worker in 4-8 buffers of 50-100 ms (OpenAL `alSourceQueueBuffers`).

### Gotchas
- NativeAOT: p/invoke through `LibraryImport` source generation, not `DllImport` with marshalling that needs runtime stubs; load natives via `NativeLibrary` with RID-specific `runtimes/` paths.
- FMOD and Wwise licences forbid committing their binaries; CI cannot fetch them without credentials.
- HRTF needs headphone detection or user setting; do not force it for speakers.
- Occlusion raycasts must be amortised (N rays per frame, smoothed parameters) or sources flicker when edges are crossed.

## 2. OpenAI-compatible LLM endpoints

### Findings
- OpenAI recommends the Responses API for new projects; Chat Completions remains supported [M] https://platform.openai.com/docs/guides/migrate-to-responses . The official .NET SDK has a `ResponsesClient` and a custom endpoint via `OpenAIClientOptions.Endpoint` for proxies or self-hosted compatible servers [V] https://github.com/openai/openai-dotnet . The README does not state NativeAOT/trimming support [V]; verify with a publish test before depending on it.
- De facto lowest common denominator across local servers is `POST /v1/chat/completions` with SSE streaming (`data: {...}` lines ending in `data: [DONE]`). llama.cpp server exposes it, with tool calling enabled via `--jinja` and JSON-schema constrained output through grammars [M] https://github.com/ggml-org/llama.cpp/tree/master/tools/server . Ollama provides `/v1/chat/completions` (and a newer experimental Responses endpoint) [M] https://docs.ollama.com/openai . LM Studio provides OpenAI-compatible chat, embeddings and responses endpoints [M] https://lmstudio.ai/docs/app/api/endpoints/openai . vLLM serves chat completions, tool calling and guided/structured decoding [M] https://docs.vllm.ai/en/latest/serving/openai_compatible_server.html
- Structured outputs: `response_format: {type:"json_schema", json_schema:{name, strict:true, schema}}`; strict mode requires `additionalProperties:false` and all properties required [M] https://platform.openai.com/docs/guides/structured-outputs . Local servers differ: some honour only `json_object` or ignore `strict`, so always validate on your side.
- Tool calling: send `tools` (function name, description, JSON-schema parameters); model returns `tool_calls` with JSON string arguments; arguments may be invalid JSON on small local models [M] https://platform.openai.com/docs/guides/function-calling
- Microsoft.Extensions.AI defines provider-neutral `IChatClient` that the OpenAI SDK and Ollama clients implement [M] https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai
- Guardrail reference for prompt injection: OWASP Top 10 for LLM Applications, LLM01 https://genai.owasp.org/llmrisk/llm01-prompt-injection/ [M]

### Recommendation
- Ship `Caelithas.Ai.Abstractions` (`IChatModel`: streaming `IAsyncEnumerable<ChatDelta>`, tools, optional JSON schema) and `Caelithas.Ai.OpenAiCompat`, a ~500-line client on `HttpClient` + System.Text.Json source-generated contexts targeting Chat Completions, with a capability probe (does it honour json_schema, tools, stream usage). Optional adapter package to `IChatClient` and a Responses mode behind a flag. This keeps trimming/AOT guaranteed and works with every local server; the official SDK can be a separate backend package once AOT-tested.
- NPC dialogue pattern: server-side (or host-side) generation; stream tokens to the speaker bubble; use small local models with `max_tokens` caps (60-120); keep a persona system prompt plus a short rolling memory summary; prefix-stable prompts so server KV/prompt caches hit; cache by (NPC id, state hash, normalised player utterance) for repeated lines; pre-generate barks offline; fallback to scripted lines on timeout (set a 1.5-3 s first-token budget).
- Actions: only via tool calls or a JSON schema that the game validates against an allow-list (never execute free text); treat player text as untrusted input; run a profanity/PII filter and a length check on output.
- Determinism: LLM output is not reproducible even at temperature 0 with a seed (best effort only), so persist generated text in the save file and in replays and replicate the text, never the prompt, to other clients.

### Gotchas
- SSE parsing must handle partial lines and servers that omit `[DONE]`; do not use `HttpClient.Timeout` for long streams, use `CancellationToken` and a first-token timer.
- Local servers may ignore `model`, reject unknown fields, or lack `stream_options.include_usage`; keep requests minimal.
- Context windows and VRAM are shared with the game's GPU use; offer CPU-only or remote endpoint settings.
- Never ship API keys in the game; use a relay for hosted models.

## 3. ComfyUI API

### Findings
- Flow from the official example: `POST /prompt` with `{prompt, client_id, prompt_id}`; open `WS /ws?clientId=<id>`; a JSON message `{"type":"executing","data":{"node":null,"prompt_id":...}}` signals completion; then `GET /history/{prompt_id}` and `GET /view?filename=&subfolder=&type=` for image bytes; binary websocket frames are latent previews [V] https://github.com/comfyanonymous/ComfyUI/blob/master/script_examples/websockets_api_example.py
- Other routes and messages (`/upload/image` multipart with `image`, `overwrite`, `type`, `subfolder`; `/object_info`; `/queue`; `/interrupt`; ws types `status`, `execution_start`, `execution_cached`, `progress`, `executed`, `execution_error`) [M] https://docs.comfy.org/development/comfyui-server/comms_routes , https://docs.comfy.org/development/comfyui-server/comms_messages
- Workflow API format: export with "Save (API Format)" (dev mode option). The JSON is a flat object keyed by node id, each `{class_type, inputs}`; links are `[sourceNodeId, outputIndex]` [M] https://docs.comfy.org/development/comfyui-server/comms_overview . This differs from the editor's UI graph JSON, which `/prompt` does not accept.
- Seamless textures: set convolution padding to circular during sampling and VAE decode. Community custom nodes do this (for example ComfyUI-seamless-tiling) [M] https://github.com/spinagon/ComfyUI-seamless-tiling ; verify the node works with your checkpoint family.
- PBR maps: generate albedo, then derive normal from height (Sobel) and roughness/AO in C#, or run an intrinsic-decomposition/PBR model workflow; quality varies and needs per-model testing [M]. Deriving maps deterministically in the engine avoids dependence on ComfyUI custom nodes.
- Licence: ComfyUI is GPL-3.0 [M] https://github.com/comfyanonymous/ComfyUI/blob/master/LICENSE . The FSF treats separate programs communicating at arm's length (pipes, sockets) as "mere aggregation", not a derivative work [M] https://www.gnu.org/licenses/gpl-faq.html#MereAggregation . Calling over HTTP therefore does not place your MIT code under GPL. Redistributing ComfyUI itself, or bundling it in your installer, does carry GPL obligations. Model weights and custom nodes carry their own, often non-commercial, licences.

### Recommendation
- `Caelithas.Tools.ComfyUi` (editor/tooling package, not runtime): typed client over `HttpClient` + `ClientWebSocket`, source-generated JSON, workflow templates stored as API-format JSON with `{{placeholder}}` substitution on a parsed `JsonNode` (set seed, prompt, size, filename). Flow: upload references, queue, track progress over ws, fetch via `/history` and `/view`, import to the asset pipeline with metadata (prompt, seed, model hash).
- Do not bundle ComfyUI; document how the user points to their own instance (`http://127.0.0.1:8188`). Record model licences in generated-asset metadata.

### Gotchas
- Always set a stable `client_id`; ws messages only go to the matching client.
- Cached nodes skip execution, so a "node==null" message can arrive with no new output; read `/history`.
- Large filenames/subfolders must be URL-encoded for `/view`; uploads fail on duplicate names unless `overwrite=true`.
- Workflow JSON depends on custom-node versions; pin them in docs and fail with a clear error from `/object_info` checks.
- Output of generative tools is non-deterministic across GPU/driver versions; commit the generated assets, not the generator call.
