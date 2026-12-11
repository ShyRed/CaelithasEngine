# Generative AI through small engine clients, with output treated as untrusted

The engine talks to language models through an `ILanguageModel` seam, and to image generators through an `IImageGenerator` seam. The default adapters are small source-generated `HttpClient` clients:

- One for the OpenAI-compatible Chat Completions API (`json_schema` structured output, streaming). It works with OpenAI, LM Studio, Ollama, llama.cpp and vLLM.
- One for ComfyUI's HTTP and WebSocket API, called over the network only and never bundled, because ComfyUI is GPL.

We rejected vendor SDKs because their NativeAOT support is unverified and they pull in large dependency trees.

Model output is data, never code. It is parsed strictly and validated against what the prompt offered. Every failure falls back to deterministic content, such as the written Dialogue line, with a counted reason. Keys come from environment variables or the OS credential store, and are never logged, saved or replicated.
