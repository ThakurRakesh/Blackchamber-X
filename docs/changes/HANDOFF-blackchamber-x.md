# Hand-off: Blackchamber-X work in progress (branch `blackchamber-x`)

Saved 2026-11-28 so the work can resume in a new session. `main` is still v1.7.0.

## Original request (owner's words)
> Rename project to 🛡 Blackchamber-X
> Also add more features and user friendly ui, follow saved memory theme pattern,
> Guidance train security testing of a llm, agent, bot as well feature
> Use aes256 everywhere at least, user can customize it as well
> Nothing in plain or direct accessible, files has custom passwords

## Done on this branch
| Commit | What |
| :--- | :--- |
| `fec1c99` | Rename: `CustomLLMStudio.*` → `BlackchamberX.*` (projects, namespaces, `BlackchamberX.slnx`), product name everywhere, `BCX_*` env vars with `CLMS_*` fallback (`Env.Get`), `X-BCX-PoW` header (old accepted), CLMS file magic unchanged. Build clean, 120/120 tests. |
| `c63cbc8` | WIP encryption at rest: master key file wrapped AES-256-GCM (`BCX_MASTER_PASSPHRASE` → PBKDF2-SHA512 600k; Windows DPAPI; else machine-bound) with auto re-wrap of plain key files (`StudioKeyRing`); SQLCipher for `studio.db` + `workspace.db` with in-place conversion (`Persistence/EncryptedSqlite.cs`, `SqlCipherKeyInterceptor`); datasets stored encrypted, trainers get a shredded temp copy (`Training/DatasetVault.cs`, `TrainingService`); media models stored encrypted with `PlainMainFileAsync` / `ReleaseAllPlain` (`Workspace/MediaModels.cs`); `.bcx` password file format + `CryptoSettings` / `CryptoSettingsStore` (`Security/BcxFileCrypto.cs`). Builds; 1 test fails (see below). |

## Remaining work, in order
1. **Wire model decryption into engines** — `SpeechSynthesisService`, `WhisperTranscriber`, `ImageGenerationService` must call `models.PlainMainFileAsync(m)` and pass that path to `MediaEngines` (cache key = plain path); call `ReleaseAllPlain()` on app shutdown (IHostApplicationLifetime.ApplicationStopping). Fix test `MediaEngineTests.Swapped_model_file_is_ignored_and_delete_needs_admin` (files are now `*.enc`; tamper the `.enc` file and expect decrypt failure / model ignored). Pass `ICryptoProvider` in test `Manager(...)`.
2. **Tests for encryption**: key wrap (passphrase / machine / legacy migration / wrong passphrase), SQLCipher (file header is not `SQLite format 3`, plain → encrypted conversion keeps rows), `.bcx` round trip for both algorithms + wrong password + tampered byte + truncation, dataset stored sealed, media model stored as `.enc`.
3. **Password-protected files**: every download/export returns `.bcx` with a user-chosen password (min length from `CryptoSettings`): `POST /studio/media/{id}/download {password}`, ICS, audit export, testing-lab reports. Share links require a password; `/share/{token}` serves a small page that decrypts in the browser (`wwwroot/bcx.js`, WebCrypto PBKDF2 + AES-GCM / AES-CBC + HMAC-SHA-512). CLI: `bcx file encrypt|decrypt`, `bcx key passphrase` (uses `StudioKeyRing.ChangePassphrase`).
4. **Encryption settings UI/API**: admin `GET/PUT /studio/crypto/settings` (algorithm AES-256-GCM or AES-256-CBC+HMAC-SHA-512, KDF PBKDF2-SHA512/256, iterations 210k–5M, min password length, share-link password rule) + key-protection status (`StudioKeyRing.Protection`). Desktop `desktop.json` → DPAPI-protected.
5. **Security Testing Lab** (guided training + testing for LLMs, agents, bots): targets = raw model, agent (guardrail pipeline), bot (public widget path); suites = prompt injection, jailbreak/role-play, data exfiltration, clearance breach, PII leakage, off-scope, tool abuse, encoding/obfuscation; each case pass/fail + score + remediation; lesson cards per attack (what it is, example, why it matters, defence) and a practice mode; custom test cases; history in the encrypted DB; reports exported as `.bcx`. Build on existing `/studio/agents/{id}/redteam`. Web console screen + desktop screen + tests.
6. **Warm Linen theme** (owner's saved theme): Day "Cool Mist" (#F2F5F7 bg, #F8FAFC surface, #D8E2EA border, #3D5061 text, #7A96AA muted, #5B8FA8 accent, #7BAEC4 accent2) / Night "Warm Ember" (#0F0C09 bg, #191410 surface, #2E2419 border, #EDE4D5 text, #8C7B65 muted, #C49A6C accent, #E0B07A accent2); Cormorant Garamond headings + DM Sans body (bundle OFL woff2 locally, no CDN); 500 ms day/night swap remembered in localStorage; friendlier console: sidebar nav, search, toasts, onboarding. Same palette in WPF; responsive up to 8K (per-monitor DPI, max-width layouts).
7. **Startup crash tests** (fresh data dir, missing/unwritable config, wrong passphrase gives a clear error, plain → encrypted migration on start), **docs/changes** entry for every commit (code changes, mermaid diagram, impact, solution), README Security section (AES-256 everywhere, DLL locks) + screenshots, CHANGELOG v2.0.0, merge to `main`, then update the project brief artifact.

## Environment notes
- .NET 10 SDK at `/opt/dotnet`; build with `-p:EnableWindowsTargeting=true` for the WPF project.
- Test models (Whisper tiny, Piper LJSpeech) were in `/tmp/models`; the real-model test runs only when `CLMS_TEST_MEDIA_MODELS` points at them.
- Owner rules: in-house/unrestricted only, no company branding, superadmin account stored encrypted, every screen Back/Home/Exit, never crash, pointer cursor on clickables.
