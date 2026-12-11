# Generative AI

Status: designed, nothing built yet · Packages: `CaelithasEngine.AI` (headless; depends on Core). Editor features live in `CaelithasEngine.Editor`.

Small HTTP clients let a game and its **Editor** use an OpenAI-compatible language model and a ComfyUI image generator. Both sit behind seams, are off by default, and treat every answer as untrusted data with a written or procedural fallback. Nothing here is required to ship a game ([ADR 0012](../adr/0012-generative-ai-over-plain-http.md)).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Language seam | `ILanguageModel.Complete(request, ct)`: one blocking call, run on a worker. Streaming is an optional `onDelta` callback for the Editor | The tick and frame never wait. A blocking call is easy to cancel, test and budget. Streaming adds little for in-game lines |
| Adapter | Own `HttpClient` + source-generated JSON client for Chat Completions | AOT-safe, small, works with all local servers; vendor SDK AOT support unverified |
| Images | `IImageGenerator` + ComfyUI adapter over HTTP and WebSocket | ComfyUI is GPL, so HTTP only, never bundled |
| PBR maps | Derived in C# from the generated albedo | No dependency on custom nodes, deterministic |
| Output | Strict parse, ids checked against the offered list, never executed or formatted | Prompt injection and small-model errors are expected |
| Failure | Deterministic fallback with a counted reason | A player never sees an exception |
| Keys | Env var or OS credential store; never logged, saved or replicated | Keys leak through logs and saves |
| Default | Off. Opt in per game and per Session | Cost, privacy and reproducibility |

## Goals and non-goals

- Goals: optional AI features in game and Editor; works offline with a local server; one place for limits, safety and metrics.
- Non-goals: shipping AI-generated content by default ([overview.md](overview.md#non-goals)); training or hosting models; free text becoming game logic; bundling any model or ComfyUI.

## Design

### Language model seam

`ILanguageModel` takes a `LanguageRequest` (messages, optional JSON schema, optional tools, `maxTokens`, deadline) and returns a `LanguageResult` (text or parsed tool call, token counts, latency, or a failure reason). It runs on a dedicated `AI` worker pool (2 threads by default). The Authority queues requests and polls answers; it never awaits. Late answers (past deadline, or the conversation moved on) are dropped and counted. Default deadlines: 3 s first token for lines, 20 s for Editor tasks.

### OpenAI-compatible adapter

- Chat Completions, with `json_schema` structured output, tool calling and SSE streaming. The Responses API is not used first, because local servers support Chat Completions best [M].
- Works with OpenAI, LM Studio, Ollama, llama.cpp and vLLM. The adapter tries every address a host name resolves to (local servers often bind only IPv4 or only IPv6) and keeps the first that answers.
- A capability probe records what an endpoint honours, so requests stay minimal. Everything below is to verify per version:

| Endpoint | json_schema | Tools | Stream usage | Quirk to verify |
| --- | --- | --- | --- | --- |
| OpenAI | strict | yes | yes | `strict` needs all properties required |
| LM Studio | yes [M] | yes [M] | verify | model must be loaded first |
| Ollama | verify | yes [M] | verify | ignores some fields |
| llama.cpp | grammar based [M] | needs `--jinja` [M] | verify | may ignore `model` |
| vLLM | guided decoding [M] | yes [M] | verify | reject unknown fields |

- Always validate: a server may ignore `strict`, and small models return invalid JSON arguments.
- Timeouts use `CancellationToken` and a first-token timer, not `HttpClient.Timeout`.

### Image seam and ComfyUI adapter

- `IImageGenerator.Generate(ImageRequest, ct)` returns pixels plus provenance.
- ComfyUI flow: `POST /prompt` with a stable `client_id`; progress over `WS /ws`; when the ws reports the prompt finished, read `GET /history/{id}` (cached nodes can finish with no new output); fetch with `GET /view` (URL-encode names). `POST /upload/image` for reference images. Message types and routes beyond the official example are [M]; to verify against the running version.
- Workflows are API-format JSON templates with named parameters (seed, prompt, size, checkpoint) filled in on a parsed document. The adapter checks `/object_info` for required nodes and fails with a clear message.
- **Seamless textures:** a tiling workflow (circular padding nodes, community nodes such as ComfyUI-seamless-tiling [M]) plus a C# check that edges match within a tolerance.
- **PBR:** albedo comes from ComfyUI; normal (from height, Sobel), roughness and height are derived in C#.
- **Asset Cache and provenance:** results are stored under the hash of workflow + parameters + model hash. Each stored **Asset** carries `AI-generated`, prompt, seed and model licence note, so a shipping manifest can exclude or flag it. Output is not reproducible across GPUs and drivers, so the Asset is committed, never regenerated at build time.
- Future content gets its own seam in the same style and under the same provenance rules: `ISpeechSynthesizer` (text to speech for **Speech** lines), audio and 3D meshes.

### Threading

HTTP runs on the `AI` pool, not the `Generation` or `Paths` schedulers. Workers receive immutable requests and return results through a queue the owner drains. Per request: deadline, cancellation token, and an owner id so results for a gone owner are dropped.

### Safety

- Output is data. Parse with a source-generated parser; reject unknown fields; cap length; strip control characters.
- Ids (choice, item, action) must be in the list the prompt offered. Free text is shown, never executed, never used as a format string (BRUTAL's ImGui text calls take printf formats, so UI uses a safe text path).
- Player text is untrusted input to the prompt. Filter output for length and a word list.
- Limits are checked before queueing: per player, per Session, and tokens per day, with defaults of 20 calls per player per minute and a daily token cap set by the game.
- Every failure reason (timeout, parse, invalid id, filtered, limit, offline) has a counter shown in the Debug View.

### In-game uses

- NPC **Dialogue** lines through `IDialogueWriter` (the adapter lives in Gameplay, over this package; [gameplay.md](gameplay.md)); barks (short remarks) pre-generated or cached by NPC, state hash and normalised input; quest flavour text; proposals (a quest, a name) that game rules validate; player-facing assistants.
- Prompts are prefix-stable (persona first), so server caches hit. A short rolling memory summary replaces long history.

### In-editor uses

- Generate a **Recipe** from a description, validated by the Recipe's schema and shown as a preview before it is kept.
- Name and describe content; write material and texture descriptions.
- Textures through ComfyUI, with a tiling preview.
- Explain a **Debug View** reading from its numbers and the docs.
- "Copy as C#": show the code that builds the thing, never apply it silently.

### Determinism, multiplayer, saves

LLM output is not reproducible, even with a seed (best effort only). So generated text is saved with the Dialogue or quest state and sent as text, never regenerated on load. The Authority makes the calls; clients never hold keys and never see prompts.

### Model Kit

`tools/CaelithasEngine.ModelKit` runs fixed scenarios through the real prompt builders against an endpoint. It reports pass rate, fallback reasons, latency and tokens, and `--compare` diffs two runs or two models. It tells a developer whether a small local model is good enough for a feature.

### Licence note

ComfyUI is GPL-3.0 [M]. It is a separate program that we reach only over HTTP and WebSocket, at arm's length, and the GPL FAQ treats separate programs communicating that way as not forming one combined work [M, verify], so the MIT engine is not affected. We never bundle or redistribute it. Models and custom nodes have their own licences, often non-commercial, recorded in provenance.

## API sketch

```csharp
var app = EngineApp.CreateBuilder(args)
    .UseAI(ai => ai
        .UseOpenAICompatible("http://localhost:1234/v1", model: "local")   // key from CAELITHAS_AI_KEY
        .UseComfyUI("http://127.0.0.1:8188")
        .Limits(perPlayerPerMinute: 20, tokensPerDay: 200_000))
    .Build();

// In game, on the Authority: ask, then poll next tick.
var ticket = game.AI.Ask(new LanguageRequest(prompt, schema: LineSchema, deadlineSeconds: 3));
// later: if (ticket.TryTake(out var result) && result.Ok) say(result.Text) else say(writtenLine);

// In the Editor:
var tex = await editor.AI.Images.Generate(new ImageRequest("mossy cobblestone", tileable: true));
```

## Gotchas we design around

- Partial SSE lines and a missing `[DONE]`: a tolerant parser tested with split input.
- A local server bound to one IP family: try all addresses.
- Servers rejecting unknown fields: minimal requests, per-endpoint probe.
- The game's GPU also hosting the model: offer remote or CPU endpoints, and show latency in the Debug View.
- A key in a log or save: keys live in a type that prints as `***` and has no serialiser.
- ComfyUI workflows changing with node versions: pin versions in docs, check `/object_info`.
- Late answers applied to a changed world: owner id and version check before use.

## Debug Views and tests

- Debug Views: calls in flight, latency, tokens, limits, fallback reasons by feature, last prompt and answer (Editor only, keys redacted).
- Tests use a fake endpoint (canned and malformed JSON, slow and cut-off streams, partial SSE). Tests cover strict parsing, id validation, limits, late-answer drops, key redaction, provenance flags, and PBR derivation on fixed images. No test needs a real model.

## Open questions

- Which small local model passes the Model Kit well enough for barks and Dialogue lines at 3 s?
- Does the OpenAI .NET SDK publish under NativeAOT? If yes, offer it as a second adapter.
- Which seamless-tiling approach works across checkpoint families, and does the C# edge check catch failures?
- Where do keys live on Linux without a credential store?

## Sources

- [audio-ai-tools.md](../research/audio-ai-tools.md) sections 2 and 3
- [ADR 0012](../adr/0012-generative-ai-over-plain-http.md), [ADR 0006](../adr/0006-pure-deterministic-generators.md), [ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)
- [gameplay.md](gameplay.md), [editor-and-tools.md](editor-and-tools.md), [assets.md](assets.md)
- OpenAI structured outputs: https://platform.openai.com/docs/guides/structured-outputs; OWASP LLM01: https://genai.owasp.org/llmrisk/llm01-prompt-injection/
- ComfyUI example: https://github.com/comfyanonymous/ComfyUI/blob/master/script_examples/websockets_api_example.py
