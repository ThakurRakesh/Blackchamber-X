# Security

This file gives the security rules for this repository.
Each app must apply these rules before release.

## Encryption

1. Encrypt stored and sensitive data with AES-256-GCM.
2. Use post-quantum cryptography for key exchange and signatures: ML-KEM and ML-DSA (native .NET).
3. Hash passwords with a slow hash (Argon2id or PBKDF2 with a high iteration count).
4. Do not write your own crypto algorithm. Use the .NET `System.Security.Cryptography` types.

## Config secrets

1. Store each secret in config as AES-256-GCM ciphertext with the `enc:` prefix.
2. Supply the decryption key at runtime through an environment variable, user-secrets, or the OS keystore.
3. Do not commit the key to the repository.
4. Let `ConfigProtector` decrypt `enc:` values at startup.

WARNING: Do not commit a plain-text password, API key, or token. If you commit one by mistake, rotate it at once.

## Superadmin account

1. Seed the superadmin account from encrypted config.
2. Do not write the password in source code or in documents.

## Binary protection (DLL locks)

1. Obfuscate release builds.
2. Sign binaries with a strong name and Authenticode, or sign the APK.
3. Use NativeAOT where the platform supports it.
4. Run an integrity check (hash or signature) at startup.
5. If the check fails, stop the app and exit cleanly.

CAUTION: Do not use self-destruct or self-delete code. It can damage user devices and break store rules.

## Web and API rules

1. Validate all input on the server.
2. Use parameterized queries. Do not build SQL from strings.
3. Encode output to stop cross-site scripting (XSS).
4. Use anti-forgery tokens on forms.
5. Turn on rate limiting.
6. Add bot protection on public forms.
7. Use HTTPS only. Turn on HSTS.
8. Give each user the minimum permissions (role-based access control).
9. Do not put personal data in URLs.
10. Log security events. Do not log secrets or personal data.

## Dependencies

1. Run `dotnet list package --vulnerable` before each release.
2. Update packages that have known vulnerabilities.
3. Prefer in-house code to packages with license limits.

## Checklist

1. Sensitive data uses AES-256-GCM.
2. No secrets are in the repository.
3. Binaries are signed and checked at startup.
4. Input is validated. Queries are parameterized.
5. Rate limiting and anti-forgery are on.
