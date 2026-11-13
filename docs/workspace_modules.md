# Workspace Modules Reference (v1.6)

**Custom LLM Studio** · offline, scope-locked AI

Six modules converted to .NET from the reference repos, plus bot protection and real speech-to-text. All of them live in `CustomLLMStudio.Infrastructure/Workspace` and `Api/Endpoints/WorkspaceEndpoints.cs`.

![Studio home](images/console_home_workspace.png)

## Architecture

```
Browser / CLI / OpenAI SDK
        │
        ▼
 BotProtection middleware ── scanner UA block · honeypots · per-IP limits · proof-of-work
        │
        ▼
 WorkspaceEndpoints ──► ProjectService      ─┐
                    ──► SchedulingService   ─┼─► WorkspaceDbContext (data/workspace.db, SQLite WAL)
                    ──► MediaLibrary        ─┘        │
                    │                                  └─► IArtifactStorage (AES-256-GCM, disk or Azure Blob)
                    ──► SeoAnalyzer (pure .NET)
                    ──► SpeechSynthesisService ─► Piper (sherpa-onnx, in-process)   → fallback: piper / espeak-ng exe
                    ──► ImageGenerationService ─► stable-diffusion.cpp (in-process) → fallback: AUTOMATIC1111 server
                    ──► WhisperTranscriber     ─► whisper.cpp (Whisper.net, in-process) → fallback: whisper-cli exe
                    ──► MediaModelManager      ─► {data}/models/media/{id} + HMAC-signed manifest
```

`workspace.db` is a separate database next to `studio.db`, so existing installs get the new tables automatically on startup (`EnsureCreated`) without a migration. Every row carries `OrganizationId`; every query filters on the caller's organization.

## Projects (OpenProject)

| Method | Route | Body / query |
| :--- | :--- | :--- |
| GET | `/studio/projects` | |
| POST | `/studio/projects` | `{ name, identifier?, description? }` (identifier is slugified and unique per organization) |
| GET | `/studio/projects/{idOrIdentifier}` | Summary: total, open, closed, overdue, hours, `percentDone` (weighted by estimate) |
| GET | `/studio/projects/{id}/work-packages` | `?status=InProgress&assignee=<accountId>` |
| POST | `/studio/projects/{id}/work-packages` | `{ subject, type, priority, assigneeAccountId?, parentId?, startDate?, dueDate?, estimatedHours }` |
| PATCH | `/studio/work-packages/{id}` | Any of `subject, description, status, priority, assigneeAccountId, dueDate, percentDone, spentHours`. Setting `Done` sets 100 % |
| DELETE | `/studio/work-packages/{id}` | Children are re-parented to the deleted item's parent |

Types: `Task, Feature, Bug, Milestone, Epic`. Statuses: `New, InProgress, OnHold, Review, Done, Rejected`. Priorities: `Low, Normal, High, Immediate`.

![Projects](images/console_projects.png)

## Scheduling (cal.diy / Cal.com)

| Method | Route | Notes |
| :--- | :--- | :--- |
| POST | `/studio/scheduling/event-types` | `{ title, durationMinutes (5-480), bufferMinutes, minimumNoticeMinutes, timeZone, availability: ["Mon 09:00-17:00", …], location }` |
| GET | `/studio/scheduling/event-types` | Includes `bookingUrl` |
| GET | `/book/{eventTypeId}` | **Public.** Title, duration, time zone |
| GET | `/book/{eventTypeId}/slots?from=2026-11-10&days=7` | **Public.** Free start times in UTC |
| POST | `/book/{eventTypeId}` | **Public.** `{ startUtc, name, email, notes? }` → 409 if the slot was taken |
| GET | `/studio/scheduling/bookings` | `?includeCancelled=true` |
| POST | `/studio/scheduling/bookings/{id}/cancel` | |
| GET | `/studio/scheduling/bookings/{id}/ics` | RFC 5545 calendar file |

Slots respect the host's existing bookings (across all their event types), buffers, minimum notice and daylight-saving gaps. A booking re-checks the slot inside a lock before saving.

![Scheduling](images/console_scheduling.png)

## SEO audit (open-seo)

`POST /studio/seo/audit` with `{ html, focusKeyword?, siteHost? }` returns a 0-100 score, the issues list (`error` −15, `warning` −6, `info` −2), word count, Flesch reading ease, heading outline, image/alt counts, internal vs external links, viewport/OpenGraph/JSON-LD/noindex flags and the top ten keywords. It never fetches URLs, so it works air-gapped.

Agents that list `seo.audit` in `AllowedTools` get it through routing rule **R7** ("seo audit …" followed by pasted HTML).

![SEO audit](images/console_seo_audit.png)

## Media models (built-in engines)

| Method | Route | Notes |
| :--- | :--- | :--- |
| GET | `/studio/media-models` | Catalogue with install state and live progress, plus installed and imported models |
| POST | `/studio/media-models/{id}/install` | Admin. Starts a background download: `queued → downloading → verifying → extracting → installed` |
| POST | `/studio/media-models/{id}/cancel` | Admin. Stops a running download |
| POST | `/studio/media-models/import?kind=SpeechToText\|TextToSpeech\|Image&fileName=…&name=…` | Admin. Raw `application/octet-stream` body, streamed to disk (up to 16 GB) |
| DELETE | `/studio/media-models/{id}` | Admin. Unloads the engine and deletes the folder |

Catalogue: `whisper-tiny-en`, `whisper-base-en`, `whisper-base`, `whisper-small` (MIT weights) and `piper-en-us-ljspeech-medium` (public-domain training data). Each entry pins the publisher's SHA-256; a mismatch deletes the download.

Only models without usage restrictions are listed. Hindi and other Piper voices built on non-commercial datasets, and all Stable Diffusion releases (OpenRAIL-M, SD-Turbo licence), are not offered. Import them yourself if you accept their terms, or train an in-house model.

Guards: admin-only and audited; HTTPS to `ModelDownloadHosts` only; downloads larger than the catalogue size are cut off; `.tar.bz2` extraction refuses `../` paths and links; imports check the file type (ggml/GGUF magic); the manifest HMAC uses the studio master key, so a model folder copied from elsewhere or edited on disk is ignored.

Engines are cached per model file. Whisper and Piper run up to half the cores in parallel; image generation runs one at a time because it uses every core.

![Media models](images/console_media_models.png)

## Voice studio (VoiceStudio)

- `POST /studio/voice/tts` `{ text (≤5000 chars), voice?, speed (0.5-2) }` → `audio/wav`. Add `?save=true` to keep it in the media library (`X-CLMS-Media-Id` header).
- `POST /v1/audio/speech` — OpenAI-compatible. OpenAI voice names (`alloy`, `nova`…) map to the default voice.
- `voice` = an installed voice id (e.g. `piper-en-us-ljspeech-medium`); empty uses the default voice. An uninstalled catalogue voice returns 409.
- Engine order: built-in Piper voice → external Piper/espeak-ng executables → HTTP 503 telling you to install a voice. The response header `X-CLMS-TTS-Engine` says which one ran (`piper:<id>`).

![Voice studio](images/console_voice_studio.png)

## Image studio (open-higgsfield)

- `GET /studio/images/status` → `{ available, server }`
- `POST /studio/images/generate` `{ prompt, negativePrompt?, width, height, steps, cfgScale, seed, model? }` — sizes snap to multiples of 64 (256-1536). Images are saved encrypted to the media library.
- `POST /v1/images/generations` — OpenAI-compatible (`b64_json`).
- Runs stable-diffusion.cpp in-process with an imported image model (`model` = its id). No image model is offered for download because the public ones carry usage restrictions. SD-class models are trained at 512 px; smaller images come out soft.
- With no image model installed, an external AUTOMATIC1111 / Forge / SD.Next server at `Studio:Media:StableDiffusionUrl` is used if it's reachable (egress policy applies).

![Image studio](images/console_image_studio.png)

## Recordings (Cap + openwhispr)

- `POST /studio/recordings` multipart: `file` (video/audio/image, ≤60 MB), `title`, `transcribe=false` to skip the transcript.
- `GET /studio/media?kind=Recording|Speech|Image`, `GET /studio/media/{id}`, `GET /studio/media/{id}/content` (supports HTTP range for video seeking), `DELETE /studio/media/{id}` (owner or admin).
- `POST /studio/media/{id}/share` `{ hours }` → `/share/{assetId.expiry.HMAC-SHA384}`. Anyone with the link can stream the file until it expires; changing any part of the token gives 404.
- `POST /v1/audio/transcriptions` — OpenAI-compatible (`response_format`: `json`, `text`, `verbose_json`).

Transcripts come from the built-in whisper.cpp model. WAV and MP3 decode in .NET; other formats need ffmpeg. Without a speech-to-text model, the upload still works and the transcript says that no engine is configured.

![Recordings](images/console_recordings.png)

## Bot-interference protection

| Setting (`Studio:BotProtection`) | Default | Effect |
| :--- | :--- | :--- |
| `Enabled` | `true` | Master switch |
| `RequestsPerMinutePerIp` | `1200` | Every route |
| `AuthRequestsPerMinutePerIp` | `20` | `/studio/auth/*`, `POST /studio/accounts*` |
| `PublicRequestsPerMinutePerIp` | `30` | `/book/*`, `/share/*` |
| `BlockedUserAgents` | sqlmap, nikto, nuclei, … | HTTP 403 |
| `HoneypotPaths` | `/wp-login.php`, `/.env`, … | HTTP 404 and the IP is blocked for `PenaltyMinutes` (15) |
| `RequireProofOfWork` | `false` | Sign-in and bookings need `X-CLMS-PoW: {challenge}:{nonce}` where `SHA-256` has `ProofOfWorkDifficulty` (18) leading zero bits |

Challenges come from `GET /studio/bot/challenge`, are HMAC-signed (nothing stored to issue them), expire in two minutes and can be used once. The web console solves them in the browser with WebCrypto. For multi-node deployments put the same limits on the load balancer as well, because the counters here are per node.

## Configuration (`Studio:Media`)

```json
"Media": {
  "ModelDownloadsEnabled": true,
  "ModelDownloadHosts": [ "huggingface.co", "github.com" ],
  "ModelDirectory": "",
  "DefaultSpeechToTextModel": "",
  "DefaultVoice": "",
  "DefaultImageModel": "",
  "FfmpegExecutable": "ffmpeg",
  "StableDiffusionUrl": "http://127.0.0.1:7860",
  "ImageTimeoutSeconds": 300,
  "ShareLinkHours": 72,
  "MaxRecordingBytes": 62914560
}
```

Optional external fallbacks (`PiperExecutable`, `PiperVoiceModel`, `EspeakExecutable`, `WhisperExecutable`, `WhisperModel`) are still read but not needed.

## Tests

`ApiIntegrationTests`: projects roll-up and overdue, scheduling slots / 409 conflict / `.ics`, SEO scoring, encrypted recordings and signed share links, TTS and image engines failing cleanly, scanner blocking.
`MediaEngineTests`: WAV encode/decode and stereo mixdown, resampling, PNG encoder, `.tar.bz2` path-traversal guard, pinned catalogue, import validation, tampered manifest and swapped model file ignored, admin-only install and host allowlist, and a real Piper → whisper round trip that runs when `CLMS_TEST_MEDIA_MODELS` points at a model folder.
`WorkspaceUnitTests`: proof-of-work (verify, replay, forgery), rate limit and honeypot penalty box, whisper SRT parsing, availability parsing, SEO helpers.
