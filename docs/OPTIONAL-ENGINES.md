# Optional local engines

These actions run only when invoked. Discovery never installs or starts an engine, downloads a model, or loads ONNX Runtime into the main application. Supply existing absolute executable/model paths. Configure executables in `dependencyPaths` in the app's JSON settings; Umi-OCR is the explicit loopback URL exception.

| Action | Dependency key | Adapter interface | Required options |
|---|---|---|---|
| `media.speech.transcript` | `whisper`, plus FFmpeg | whisper.cpp `whisper-cli`; tested Windows CPU build `b5907` | Existing local `model`; `language` defaults to `en` |
| `media.speech.subtitles` | `whisper`, plus FFmpeg | whisper.cpp 1.9.6 `whisper-cli` | Local `model`, `language`, SRT/VTT choice |
| `image.ocr.umi` | `umi-ocr` | Umi-OCR Rapid 2.1.5 `/api/ocr` | Existing HTTP service on an explicit loopback IP |
| `text.grammar.local` | `languagetool`, `java` | LanguageTool 6.6 command-line JAR, Java 21 | Language code |
| `image.upscale.local` | `realesrgan` | Real-ESRGAN ncnn Vulkan 0.2.0 | Local model directory/name and scale |
| `image.background.local` | `background-removal` | Separate `CtxDrop.BackgroundRemoval` module | Local U2-Net-compatible ONNX model and expected SHA-256 |
| `doc.layout.local` | `mineru` | MinerU 4.4.3 `mineru-kit parse` | Local model directory; Basic or native Flash tier |
| `audio.stems.local` | `demucs` | Demucs 4.0.1; CPU torch/torchaudio 2.8.0 | Local repository, eight-hex model signature, SHA-256, explicit trust |

FFmpeg and ffprobe are needed for audio preparation, image validation and media preflight. New FFmpeg input plans allow only file and pipe protocols, including nested playlist references. These adapters do not authorize remote media fetching. A local engine remains executable code: these limits are operation boundaries, not security sandboxes or network firewalls.

## Configuration and behavior

For example, set `dependencyPaths.whisper` to your local `whisper-cli.exe` and select its existing model in the action dialog. No default model is silently selected. A hash establishes model identity; it does not establish model safety, accuracy, rights or redistribution permission. Whisper uses a bounded owned model snapshot and verifies its identity before and after execution. Demucs similarly freezes its selected weights into an owned repository and requires an expected SHA-256 plus explicit trust because its legacy PyTorch model format can execute code. Its scoped legacy-loader override never changes the parent environment.

**Transcribe speech to text** saves a separate UTF-8 `_transcript.txt` file without timestamps.
Use `media.speech.transcript` in the CLI and in MCP action calls. It is supported on Windows for
individual local WAV, MP3, FLAC, Ogg/Opus, MP4/M4A/MOV, Matroska, and WebM files on fixed NTFS
drives, up to 256 MiB. It reads the first audio track. Video without audio fails without a transcript.
No model or executable is installed by this action. Links, network paths, online-only files, and playlist
inputs are not accepted; external MOV data references are disabled. Blank or invalid UTF-8 output
is rejected. Speech recognition can be wrong; review the output before relying on it. Use the existing
subtitle action for timestamps. Windows CLI and MCP checks used a synthetic English WAV and MP4,
FFmpeg, and the [upstream `b5907` prerelease](https://github.com/ggml-org/whisper.cpp/releases/tag/b5907)
CPU engine with `ggml-tiny.en.bin`. Both produced plain UTF-8 text, preserved the inputs, and removed
temporary speech files on success. This tests one engine/model pair and selected formats, not accuracy,
other languages or models, or the stock v1.9.6 binary for this action. Tools and models are not bundled.

```powershell
CtxDrop.exe plan media.speech.transcript --set "model=C:\Models\ggml-base.en.bin" "C:\Media\interview.mp4"
CtxDrop.exe run media.speech.transcript --set "model=C:\Models\ggml-base.en.bin" "C:\Media\interview.mp4"
```
Umi-OCR must already be running. Only explicit `http://127.0.0.1:PORT` or IPv6 loopback addresses are accepted. DNS names, credentials, paths, queries, redirects and proxies are rejected. Images are capped at 16 MiB and responses at 4 MiB. This is the sole added HTTP adapter; it never starts a GUI or persistent service. The stock Windows 2.1.5 fixture required an 8.3 launch alias because its Rapid plugin failed under a long path. This is a qualification limitation of that fixture, not a product workaround.

LanguageTool receives a bounded UTF-8 text snapshot and writes a JSON report. Suggestions never modify the source. Java home and temporary storage are scoped to owned operation staging. Real-ESRGAN needs both selected `.param` and `.bin` files; no implicit model fetching is supported. Its x4 family uses scale four; animevideov3 uses the matching scale-specific model files. Native model paths are restricted below the stock CLI's fixed buffer length. Its output must match the requested dimensions and remain within 20 million pixels. The real fixture qualified animevideov3 at scale two, not every model family.

MinerU uses its stateless 4.4.3 CLI entrypoint, a private local configuration, CPU ONNX backend, no VLM endpoint, offline Hugging Face settings, disabled update checks and disabled MinerU telemetry. Inherited `MINERU_*` settings are cleared first. The selected local environment must contain a sibling Python executable. An isolated Python bootstrap calls `onnxruntime.disable_telemetry_events()` before importing MinerU and never searches a different global Python. The child receives `ORT_DISABLE_TELEMETRY=1` before native initialization. For ONNX Runtime 1.32 this also disables its 1DS startup uploader; older Windows runtimes may emit minimal initialization ETW events before the API can run. This is not a network-capture or zero-third-party-events claim. Basic needs a complete locally provisioned official model repository. Flash uses native text, with optional model inference disabled; it does not claim model-based layout reconstruction. Missing models fail locally. Application execution never runs `models download`. External provisioning is a separate explicit operation. Real Basic and Flash execution were both qualified with the separately supplied official models; a Flash test alone does not qualify Basic.

Stem separation accepts known audio duration up to 30 minutes and 64 MiB source files. FFmpeg first creates a local PCM snapshot capped at 256 MiB. Demucs receives that snapshot, an explicit local repository, CPU-only execution, zero shifts and one job. Exact tool/version combinations above were tested; arbitrary upgraded engine interfaces are not promised.

## Limits and state

Engines have bounded stdout/stderr, maximum line lengths, stall limits and whole-process deadlines. The host cancels owned child processes on request. Folder-producing engines are monitored through filesystem events for 512 MiB, 1,000 entries, depth eight and unsupported links. Event overflow fails closed. This provides early termination and final validation, not a hard disk quota: a child can write before an event is delivered. Private engine caches and working files use a unique directory under the documented app temporary boundary and are removed on handled exits. Outputs use the normal new-file/new-folder transaction and never overwrite sources.

The optional background-removal executable is built, packed and qualified separately. It is not a dependency of the main application or Desktop. Its original managed CPU evaluator supports the documented U2netp ONNX profile, with bounded parsing, a last-use tensor arena, tiled SIMD convolution and at most four workers. It ships no native ONNX Runtime or VC140 redistributable DLLs and rejects unsupported models and nonfinite or constant masks. See its [module contract](../src/CtxDrop.BackgroundRemoval/README.md). `tools/test-background-consumer.ps1` verifies inference from actual packed artifacts in a new consumer, source preservation, overwrite refusal, cleanup and copied license notices. No model is included in a package.

## Primary interfaces

- [whisper.cpp CLI](https://github.com/ggml-org/whisper.cpp/tree/v1.9.6/examples/cli)
- [Umi-OCR HTTP API](https://github.com/hiroi-sora/Umi-OCR/wiki/HTTP-API)
- [LanguageTool command-line use](https://dev.languagetool.org/command-line)
- [Real-ESRGAN ncnn Vulkan](https://github.com/xinntao/Real-ESRGAN-ncnn-vulkan)
- [MinerU 4.4.3 CLI](https://github.com/opendatalab/MinerU/blob/mineru-4.4.3-released/docs/en/usage/cli_tools.md)
- [Demucs local model repository](https://github.com/facebookresearch/demucs)

Tools, weights and their licenses remain separately supplied. License strings and identity hashes alone do not grant redistribution rights.
