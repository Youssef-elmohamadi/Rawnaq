# AI engine

Rawnaq uses its existing Razor Pages monolith, EF Core and MySQL or MariaDB for the processing control plane. The merchant starts an accepted quotation from the project. The web application validates the catalog revision and permissions, calculates the billable groups from the accepted snapshot, and commits the reservation, job and pending dispatch rows together. Windows workers poll through authenticated HTTPS. IIS can recycle or go idle while the pending rows remain durable.

## Provider choices

| Provider | Permitted input | Operation |
| --- | --- | --- |
| Deterministic local images | Authorized product originals or a staff test image | CPU pixel processing using the existing SkiaSharp dependency |
| Selected-project CPU worker | Authorized merchant image leases in a selected Staging or isolated test project | BiRefNet_lite segmentation for removal and positioning, conservative Pillow corrections and composition |
| Local Ollama | Authorized product facts or a staff test sample | Structured text on explicitly allowlisted, already installed local models |
| Gemini | The built-in synthetic tote sample | Explicit admin Playground request with an approved model in a separately configured unbilled project |

Gemini is disabled by default. The adapter requires `AI__Gemini__Enabled`, `AI__Gemini__UnbilledConfirmed`, `AI__Gemini__UnbilledProject`, `AI__Gemini__ApprovedModel` and `AI__Gemini__ApiKey`. Keep the key in the intended environment's protected configuration or secret store. The operator must confirm that the credential belongs to the dedicated project, billing and automatic top-ups are disabled, and the chosen stable model and account have free-tier access. Rawnaq does not discover or assume available quota. Provider configuration also requires a positive daily attempt limit and a concurrency limit. Gemini uses the fixed Google API origin, requests structured JSON, performs one bounded request per explicitly invoked sample, and fails safely on disabled access or quota. Google currently documents `gemini-3.1-flash-lite` as a stable text model with structured output and a listed free tier. Confirm eligibility for the actual project before activation. [Model reference](https://aistudio.google.com/docs/models/gemini-3.1-flash-lite) [Generate Content API](https://aistudio.google.com/api-reference/generate-content)

Google's unpaid-service terms allow submitted content and responses to be used for product improvement and human review. The external adapter uses Rawnaq's own synthetic facts and template. Merchant data, staff-entered facts, screenshots, custom instructions and uploaded assets are confined to the local routes. No paid route or fallback is enabled. [Gemini terms](https://ai.google.dev/gemini-api/terms)

Ollama uses a literal loopback address, an installed model allowlist, structured JSON and the local API. Keep cloud features disabled on the Ollama daemon and limit the daemon's network access. The worker receives only the information needed for its leased operation. [Ollama local FAQ](https://docs.ollama.com/faq) [Ollama generation contract](https://docs.ollama.com/api/generate)

## Catalog fidelity and results

The job snapshots the exact provider model, selected rate version, approved quote, relevant brand context and prompt version or built-in prompt text. The selected catalog revision is checked before reservation. Store settings, product values, prices, identifiers and originals remain authoritative. The parser limits JSON size and depth, accepts the declared fields, rejects markup and unsupported evidence, and separates source-backed phrases from translation drafts. Translation checks numbers and flags the output for comparison with the original. Human review remains necessary for semantic equivalence and product suitability. Missing information is presented as a warning.

Local images support resizing, centering, padding, JPEG/PNG/WebP conversion and encoding, solid-color or transparent backgrounds, bounded brightness and contrast corrections, and overlays using a confirmed measurement string. The removal mode clears a sufficiently uniform background connected to the edges. A complex or ambiguous background yields a reviewable failure without an output. The product pixels are kept apart from the overlay and the original file is untouched. These are deterministic operations. Generative backgrounds, lifestyle scenes and creative variations await a separately approved capability.

The legacy SkiaSharp route retains its original implementation. The selected-project route uses the separately pinned ONNX checkpoint described in [AI Worker](AI_WORKER.md). U2Net and U2NetP were considered but not installed because the rembg code license alone does not establish commercial rights to converted weights. [SkiaSharp license](https://github.com/dotnet/SkiaSharp/blob/main/LICENSE.md) [Rembg weight provenance clarification](https://github.com/danielgatis/rembg/issues/837)

## Queue and credits

Hangfire supports durable storage and separate workers. Official durable stores are SQL Server and Redis, while MySQL and MariaDB depend on community storage packages. A Hangfire server hosted inside IIS also requires an always-running configuration for timely execution. No compatible shared-host MySQL/MariaDB Hangfire storage is approved here. This phase uses the task-authorized database queue with HTTP polling and explicit queue and provider ports. [Hangfire storage overview](https://www.hangfire.io/overview.html) [Hangfire IIS deployment guidance](https://docs.hangfire.io/en/latest/deployment-to-production/making-aspnet-app-always-running.html)

The queue serializes leasing and admission decisions in MySQL, fences assets and reports with short expiring leases, reclaims interrupted local attempts, and checks provider and worker policy at claim time. A routing fallback can select an online compatible local route at admission when explicitly allowed. A queued job keeps its chosen model and prompt. Daily quota exhaustion delays pending local work until the next UTC quota window. Attempts are bounded. An uncertain external sample is recorded and requires a new explicit test to run again.

Results, known outcomes and settlement commit together. A billable group is charged only when every operation required by that accepted price unit succeeds. Partial output remains available for review. Unused credits and trial holds are released. An accepted quote cannot reserve a second time. Cancel stops pending operations; successful work already performed is settled. A transient retry can be expedited while its reservation is still active. Terminal operations require a new approved run. The configured `AI__MaxOperations` bounds the planned batch. The default is 500.

## Administration and retention

Use `/Admin/AI/providers`, `/models`, `/routing`, `/prompts`, `/jobs`, `/workers`, `/usage`, `/playground` or `/errors` under the same prefix. Operations can read administrative metadata. Super Admin and recent MFA are required to change configuration, rotate worker credentials or run Playground samples. Merchant result content is visible through its authorized project. Provider cost is an administrative metric. Usage summaries distinguish reported tokens and durations, configured estimates and unknown costs.

Derived merchant image files are available for 30 days after a job ends. Staff sample image files expire after 24 hours. Run `--cleanup-processing-assets` daily with the runtime identity. The command schedules seven-day and 24-hour notices for an active verified workspace owner through the protected account email outbox. Physical deletion of merchant derivatives waits for mail-provider acceptance of both notices and for the full notice periods to elapse. If no verified owner or working delivery path is available, those files remain private and await operator follow-up. Operation and financial records remain available. Original imports follow catalog retention. The product-by-product approval and export workflow belongs to the next phase.

See [the worker runbook](AI_WORKER.md) and [the Staging runbook](STAGING.md#ai-processing-rollout).
