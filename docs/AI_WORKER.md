# Windows processing worker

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

Configure the worker machine and firewall so Ollama cannot forward processing content to external hosts. The worker permits only a literal loopback Ollama endpoint and makes outbound HTTPS requests to the configured Rawnaq site. Use separate registrations and secrets for Staging and Production. Gemini's optional synthetic tests use the server settings in [the AI engine runbook](AI_ENGINE.md).
