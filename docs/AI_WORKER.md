# Windows processing worker

## Staging CPU image processing

Use Windows PowerShell from the repository root. Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/ImageWorker/Worker.ps1 -Action Install` with Python 3.14 x64 and .NET 10 installed. This creates a dedicated venv, caches validated weights under the current user's LocalAppData/Rawnaq/ImageWorker and installs desktop shortcuts. Setup stores a random worker credential under Windows user DPAPI. Only the digest belongs in Admin/AI/workers. After MFA register a dedicated active image-only worker with text disabled, then enter its GUID locally. Never reuse an administrator credential.

The installed worker targets https://rawnaq-test.runasp.net/ only. Start or Restart with blank scope sends heartbeats only. The optional EnableStartup action installs a monitor-only logon shortcut. DisableStartup removes it. Stop requests graceful cancellation. Status and Diagnostics show session counters, recent heartbeat and local resource use. Benchmark runs separately over ten cached public Unsplash photos, downloading missing test inputs only. No merchant inputs are sent to third-party services.

Publish the matching Web build before enabling the new route. Configure Admin/AI/providers with name Rawnaq CPU Laptop, LocalImage, model `rawnaq-birefnet-lite-v1`, Staging, priority 0, active, no fallback, 240 seconds, one retry, one concurrent operation and a suggested test cap of 100 attempts/day. Leave cost and currency unset until measured. Ensure no competing active route wins on the selected services. Start with BackgroundRemoval only. ImageResize uses foreground segmentation too. ImageEnhancement and LightingCorrection use conventional corrections on the original. Each selected service produces an independent output. Do not enable generation, variations, dimension overlays or staff Playground for this route. Only configure for a controlled Staging test window. Provider activation is site-wide, so other projects can queue even when the laptop does not claim them.

In Admin/Billing/pricing keep the approved rate if present. For an unpriced test service only, a suggested synthetic Staging setting is one credit per Image, EGP, provider cost blank, Active and Trial checked, effective now in UTC. Never overwrite historical prices or grant credits. Check the quote explicitly before accepting. Using the trial consumes the allowed successful uses.

In Start, enter workspace/project from /Account/Projects/{workspace}/{project}/processing and confirm START only for a dedicated test project. All eligible pending operations within that selection may run. Stop after the test. No scope survives restart. The dedicated /internal/ai-worker/claim-selected route prevents old servers from ignoring the selection. Project selection narrows scheduling and does not replace server-side worker authentication, merchant authorization or lease checks. The ordinary claim route excludes this model. Existing workers use the legacy protocol below.

Optional site settings for new jobs are AI__LocalImages__Size (1200, 128–2400), Padding (80, up to one quarter of size), Format (Webp, Png or Jpeg), Quality (88, range 35–100), Background (#RRGGBB), Style (solid, gradient or studio), EndColor (#RRGGBB), Reflection (false), Brightness and Contrast (−12 through 12). Prefix each key with AI__LocalImages__. Transparent WebP is the removal default. Use #FFFFFF for white. Composition is deterministic. The operation snapshot retains image options. Review thin details, reflective surfaces and translucent materials.

### Model and verification

The [original model card](https://huggingface.co/ZhengPeng7/BiRefNet_lite) and [ONNX conversion](https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/tree/de15b22ba131738a16dff04aab8bdf8dc32e3ac1) specify MIT. Preserve [the MIT notice, Copyright (c) 2024 ZhengPeng](https://github.com/ZhengPeng7/BiRefNet/blob/main/LICENSE) with redistributed copies. See the [author's comments on commercial use and training datasets](https://huggingface.co/ZhengPeng7/BiRefNet/discussions/23). Production remains gated pending separate approval. The scripts pin both weight hashes. No weights or laptop credentials belong in Git.

For the real inference integration check, install the worker, run Benchmark once and set RAWNAQ_TEST_SEGMENTATION to the installation directory only for the disposable AiProcessingTests run. The test uses synthetic actors, in-memory private file storage, EF and an ASP.NET Core test host. It exercises CSV mapping, JPEG upload, trial, authenticated worker endpoints, ONNX inference, delivery and settlement. It does not assert live IIS upload behavior.

Run the worker on a trusted Windows machine with the .NET 10 SDK and network access to the Rawnaq HTTPS site. The local image path uses the pinned SkiaSharp Windows runtime assets. Ollama is optional. No hosted database connection, Python runtime, GPU or inbound listener is required.

## Installation and identity

From the Rawnaq repository on the worker machine, install the project's pinned dependencies and generate a machine credential.

```powershell
dotnet restore src/Rawnaq.Worker
dotnet run --project src/Rawnaq.Worker -c Release -- --new-key
```

Keep the printed secret in the machine's protected secret store. Enter only its SHA-256 registration digest under **AI management → Workers** and save after staff MFA verification. Enable the worker's image and/or local text capability. Copy the generated worker ID from its record. Assign compatible active provider routes and set the timeout, retry count, concurrency and daily attempt limits for each route. The deterministic image model identifier is `rawnaq-image-v1`.

For a test session, provide the HTTPS site origin, worker ID and secret in process environment variables. Avoid copying the worker secret into a command history, transcript, repository or deployment profile.

```powershell
$env:RAWNAQ_WORKER_URL = 'https://your-staging-site.example'
$env:RAWNAQ_WORKER_ID = '00000000-0000-0000-0000-000000000000'
$workerSecret = Read-Host 'Worker secret' -AsSecureString
$env:RAWNAQ_WORKER_SECRET = [System.Net.NetworkCredential]::new('', $workerSecret).Password
dotnet run --project src/Rawnaq.Worker -c Release --no-restore
```

Set `RAWNAQ_WORKER_IMAGES=0` for a text-only worker. Stop with Ctrl+C. The worker reports its capabilities while polling, renews its bounded lease during execution, and cleans its temporary files when streams close. The server rejects stale reports and retains pending work during downtime. For credential rotation, generate a replacement key, save the digest on the existing worker record, and restart the worker with the new secret. Disabling the record revokes it and expires its active lease. Back up the database and private files without storing the plaintext worker secret alongside them.

## Optional local Ollama

Install Ollama separately from its official Windows installer. Set `OLLAMA_NO_CLOUD=1` for the Ollama daemon and keep it listening on loopback. Select an approved and already installed local model whose original license permits your use. Qwen2.5 1.5B Instruct is an Apache 2.0 option to evaluate for lower-resource machines. The 7B variant needs more memory and should be evaluated separately for Arabic quality and speed. Confirm the underlying model license and quantization provenance. [Ollama Windows documentation](https://docs.ollama.com/windows) [Qwen2.5 1.5B Instruct license](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct/blob/main/LICENSE) [Local-only Ollama](https://docs.ollama.com/faq)

The worker does not install Ollama or pull models. Verify the approved model appears in the local daemon's `/api/tags` and in the worker status after startup. Set an explicit local endpoint and the allowed installed model identifiers, then use the same identifier on the provider record.

```powershell
$env:OLLAMA_NO_CLOUD = '1'
$env:RAWNAQ_OLLAMA_ENDPOINT = 'http://127.0.0.1:11434/'
$env:RAWNAQ_OLLAMA_MODELS = 'qwen2.5:1.5b'
dotnet run --project src/Rawnaq.Worker -c Release --no-restore
```

Configure the worker machine and firewall so Ollama cannot forward processing content to external hosts. The worker permits only a literal loopback Ollama endpoint and makes outbound HTTPS requests to the configured Rawnaq site. Use separate registrations and secrets for Staging and Production.

Web executes external tests, content generation and approved image edits directly. See [provider operations](AI_PROVIDERS.md). No Google key, updated executable, restart or Google API access is needed on a compatible desktop worker. Local workers continue to poll only for their own supported jobs. A selected-project worker's monitor-only heartbeat updates last contact without advertising readiness. Its next scoped poll signals readiness for the selected project only. The routing board indicates recent capability, not authorization for an arbitrary project. See [the AI engine runbook](AI_ENGINE.md#gemini-operator-workflow).
