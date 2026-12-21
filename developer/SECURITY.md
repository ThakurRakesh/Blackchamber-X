# Security: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| AES-GCM / AES encryption | 12 | `src/BlackchamberX.Infrastructure/Security/AesGcmStreamingCrypto.cs` |
| Password hashing | 16 | `src/BlackchamberX.Application/Abstractions/Ports.cs` |
| Secure random | 22 | `src/BlackchamberX.Cli/Program.cs` |
| Encrypted config values (enc:) | 15 | `src/BlackchamberX.Api/Program.cs` |
| Possible hard-coded secret | 8 | `src/BlackchamberX.Infrastructure/Services/AuthService.cs` |
| Secure storage (MAUI / DPAPI) | 2 | `src/BlackchamberX.Infrastructure/Security/StudioKeyRing.cs` |
| Integrity check (anti-tamper) | 49 | `src/BlackchamberX.Api/Program.cs` |

## Found in this repository

### AES-GCM / AES encryption

Found **12** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/Security/AesGcmStreamingCrypto.cs` | 32 | `AesGcmStreamingCrypto` | `EncryptAsync` |
| `src/BlackchamberX.Infrastructure/Security/BcxFileCrypto.cs` | 191 | `BcxFileCrypto` | `EncryptGcmAsync` |
| `src/BlackchamberX.Infrastructure/Security/ConfigProtector.cs` | 34 | `ConfigProtector` | `Encrypt` |

**Example from this repo**

```csharp
ciphertext.WriteByte(Version);
await ciphertext.WriteAsync(noncePrefix, ct);

using var aes = new AesGcm(key.Span, TagSize);
var buffer = new byte[ChunkSize];
long counter = 0;

while (true)
```

**When:** Use AES-256-GCM to encrypt stored or sensitive data.

**Why:** GCM gives secrecy and tamper detection.

**How:**

1. Use a 256-bit key from a secure source.
2. Use a new 12-byte nonce for each encryption.
3. Store nonce + tag + ciphertext together.

**Use case in this repo:** `AesGcmStreamingCrypto.EncryptAsync` in `src/BlackchamberX.Infrastructure/Security/AesGcmStreamingCrypto.cs` uses this. The class encrypts data.

**Test example**

```csharp
[Fact]
public void EncryptAsync_EncryptDecrypt_RoundTrip()
{
    // Arrange: create AesGcmStreamingCrypto with test data. Adapt the arguments.
    var sut = new AesGcmStreamingCrypto(/* test dependencies */);

    // Act
    var result = sut.EncryptAsync(/* input */);

    // Assert: decrypt(encrypt(x)) equals x, and a changed byte fails.
    Assert.NotNull(result);
}
```

**Impact:** Data at rest is protected.

| Pros | Cons |
|------|------|
| Strong, fast | Key management is your job |
| Built into .NET |  |

### Password hashing

Found **16** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Abstractions/Ports.cs` | 119 | `IPasswordHasher` | `Run` |
| `src/BlackchamberX.Domain/Identity/Account.cs` | 25 | `Account` | `Run` |
| `src/BlackchamberX.Infrastructure/Security/Argon2PasswordHasher.cs` | 9 | `Argon2PasswordHasher` | `Run` |

**Example from this repo**

```csharp
    string Unprotect(string protectedValue);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string encoded);
}
```

**When:** Use a slow hash for passwords.

**Why:** Fast hashes are easy to brute-force.

**How:**

1. Use Argon2id or PBKDF2 with 100,000+ iterations.
2. Use a random salt for each password.
3. Compare in fixed time.

**Use case in this repo:** `IPasswordHasher.Run` in `src/BlackchamberX.Application/Abstractions/Ports.cs` uses this. The class stores password hashes.

**Test example**

```csharp
[Fact]
public void Run_CorrectPassword_Verifies()
{
    // Arrange: create IPasswordHasher with test data. Adapt the arguments.
    var sut = new IPasswordHasher(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the correct password verifies and a wrong one fails.
    Assert.NotNull(result);
}
```

**Impact:** Stolen hashes are hard to crack.

| Pros | Cons |
|------|------|
| Strong protection | CPU cost per login |

### Secure random

Found **22** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Cli/Program.cs` | 43 | `Cli` | `RunAsync` |
| `src/BlackchamberX.Infrastructure/Security/AesGcmStreamingCrypto.cs` | 27 | `AesGcmStreamingCrypto` | `EncryptAsync` |
| `src/BlackchamberX.Infrastructure/Security/Argon2PasswordHasher.cs` | 22 | `Argon2PasswordHasher` | `Hash` |

**Example from this repo**

```csharp
return args.FirstOrDefault() switch
{
    "status" => await StatusAsync(args),
    "keygen" => Print(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
    "protect" when args.Length >= 2 => Print(ConfigProtector.Encrypt(args[1], RequireKey())),
    "reveal" when args.Length >= 2 => Print(ConfigProtector.Decrypt(args[1], RequireKey())),
    "integrity" => Integrity(args),
    "train" when args.Length >= 3 => await TrainAsync(args),
```

**When:** Use it for tokens, keys, salts, and nonces.

**Why:** `Random` is predictable.

**How:**

1. Call `RandomNumberGenerator.GetBytes(n)`.

**Use case in this repo:** `Cli.RunAsync` in `src/BlackchamberX.Cli/Program.cs` uses this. The class makes secure random values.

**Test example**

```csharp
[Fact]
public void RunAsync_Tokens_AreUnique()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Cli.RunAsync(/* input */);

    // Assert: two tokens are different.
    Assert.NotNull(result);
}
```

**Impact:** Tokens cannot be guessed.

| Pros | Cons |
|------|------|
| Secure | Slower than Random |

### Encrypted config values (enc:)

Found **15** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Program.cs` | 22 | `Program` | `Run` |
| `src/BlackchamberX.Cli/Program.cs` | 44 | `Cli` | `RunAsync` |
| `src/BlackchamberX.Infrastructure/Runtime/AnthropicModelRuntime.cs` | 136 | `AnthropicModelRuntime` | `ResolveApiKey` |

**Example from this repo**

```csharp
var builder = WebApplication.CreateBuilder(args);

// ---- decrypt enc: config values (key from CLMS_CONFIG_KEY; never committed)
ConfigProtector.DecryptInPlace(builder.Configuration);

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
```

**When:** Use `enc:` values for each secret in config.

**Why:** Plain secrets in the repo can leak.

**How:**

1. Encrypt the value with AES-256-GCM.
2. Store it as `enc:<base64>`.
3. Supply the key in an environment variable.

**Use case in this repo:** `Program.Run` in `src/BlackchamberX.Api/Program.cs` uses this. Config secrets are encrypted.

**Test example**

```csharp
[Fact]
public void Run_EncValue_IsDecrypted()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Program.Run(/* input */);

    // Assert: an enc: value is decrypted at startup.
    Assert.NotNull(result);
}
```

**Impact:** A leaked repo does not leak secrets.

| Pros | Cons |
|------|------|
| Safe repo | Key must be supplied at runtime |

### Possible hard-coded secret

Found **8** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/Services/AuthService.cs` | 44 | `AuthService` | `Run` |
| `tests/BlackchamberX.Tests/ApiIntegrationTests.cs` | 36 | `StudioFactory` | `Run` |

**Example from this repo**

```csharp
public sealed class AuthService
{
    public const string ApiKeyPrefix = "***";

    private readonly StudioDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditSink _audit;
```

**When:** Never put a secret in source code.

**Why:** Anyone with the code gets the secret.

**How:**

1. Move the value to an `enc:` config value or an environment variable.
2. Rotate the secret if it was real.

**Use case in this repo:** `AuthService.Run` in `src/BlackchamberX.Infrastructure/Services/AuthService.cs` uses this. The code has a literal that looks like a secret (value masked).

**Test example**

```csharp
[Fact]
public void Run_NoSecretInSource()
{
    // Arrange: create AuthService with test data. Adapt the arguments.
    var sut = new AuthService(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the value comes from config, not code.
    Assert.NotNull(result);
}
```

**Impact:** Credential leak risk.

| Pros | Cons |
|------|------|
| None | Leak risk |

### Secure storage (MAUI / DPAPI)

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/Security/StudioKeyRing.cs` | 95 | `StudioKeyRing` | `Wrap` |

**Example from this repo**

```csharp
    return Prefix + "passphrase:" + Seal(key, kek, salt);
}
case "dpapi" when OperatingSystem.IsWindows():
    return Prefix + "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(key, Encoding.UTF8.GetBytes("blackchamber-x-master"), DataProtectionScope.LocalMachine));
default:
{
    var salt = RandomNumberGenerator.GetBytes(16);
    return Prefix + "machine:" + Seal(key, MachineKek(keyFilePath, salt), salt);
```

**When:** Use the OS secure store for tokens and keys on devices.

**Why:** The OS protects them with hardware keys.

**How:**

1. Use `SecureStorage.SetAsync`.
2. Handle the case when the store is empty.

**Use case in this repo:** `StudioKeyRing.Wrap` in `src/BlackchamberX.Infrastructure/Security/StudioKeyRing.cs` uses this. The app stores secrets in the OS store.

**Test example**

```csharp
[Fact]
public void Wrap_StoredValue_IsReadBack()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = StudioKeyRing.Wrap(/* input */);

    // Assert: a stored value can be read back.
    Assert.NotNull(result);
}
```

**Impact:** Device theft does not expose secrets easily.

| Pros | Cons |
|------|------|
| OS protection | Platform differences |

### Integrity check (anti-tamper)

Found **49** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Program.cs` | 9 | `Program` | `Run` |
| `src/BlackchamberX.Cli/Program.cs` | 24 | `Cli` | `Run` |
| `src/BlackchamberX.Domain/Audit/AuditEvent.cs` | 28 | `AuditEvent` | `Canonical` |

**Example from this repo**

```csharp
using BlackchamberX.Infrastructure.Services;

// ---- anti-tamper: refuse to run if a signed release has been modified (never deletes anything)
var integrityKey = BlackchamberX.Domain.Common.Env.Get("INTEGRITY_PUBLIC_KEY");
var integrity = IntegrityGuard.Verify(AppContext.BaseDirectory, integrityKey);
if (!integrity.Ok)
{
    Console.Error.WriteLine($"Integrity check failed: {integrity.Message}");
```

**When:** Check the app binaries at startup.

**Why:** It detects modified files.

**How:**

1. Compute the hash of the main assemblies.
2. Compare with the signed value.
3. If the check fails, exit cleanly.

**Use case in this repo:** `Program.Run` in `src/BlackchamberX.Api/Program.cs` uses this. The app checks itself at startup.

**Test example**

```csharp
[Fact]
public void Run_ModifiedFile_FailsCheck()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Program.Run(/* input */);

    // Assert: a changed file fails the check.
    Assert.NotNull(result);
}
```

**Impact:** Tampered builds do not run.

| Pros | Cons |
|------|------|
| Tamper detection | Must update hashes each release |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| Post-quantum crypto (ML-KEM / ML-DSA) | Use ML-KEM for key exchange and ML-DSA for signatures. |
| Weak hash (MD5 / SHA1) | Do not use MD5 or SHA1 for security. |
| SQL built from strings | Do not build SQL with string joins or interpolation of user input. |
| Authorization | Use it on each endpoint that needs a logged-in user or a role. |
| Rate limiting | Use it on public endpoints. |
| Anti-forgery / HTTPS / HSTS | Use them on each web app. |
| CORS allows any origin | Do not allow any origin on an API with auth. |

---

## Reference (general rules)

The rules below apply to all repositories.


This file gives the security rules for this repository.
Each app must apply these rules before release.

### Encryption

1. Encrypt stored and sensitive data with AES-256-GCM.
2. Use post-quantum cryptography for key exchange and signatures: ML-KEM and ML-DSA (native .NET).
3. Hash passwords with a slow hash (Argon2id or PBKDF2 with a high iteration count).
4. Do not write your own crypto algorithm. Use the .NET `System.Security.Cryptography` types.

### Config secrets

1. Store each secret in config as AES-256-GCM ciphertext with the `enc:` prefix.
2. Supply the decryption key at runtime through an environment variable, user-secrets, or the OS keystore.
3. Do not commit the key to the repository.
4. Let `ConfigProtector` decrypt `enc:` values at startup.

WARNING: Do not commit a plain-text password, API key, or token. If you commit one by mistake, rotate it at once.

### Superadmin account

1. Seed the superadmin account from encrypted config.
2. Do not write the password in source code or in documents.

### Binary protection (DLL locks)

1. Obfuscate release builds.
2. Sign binaries with a strong name and Authenticode, or sign the APK.
3. Use NativeAOT where the platform supports it.
4. Run an integrity check (hash or signature) at startup.
5. If the check fails, stop the app and exit cleanly.

CAUTION: Do not use self-destruct or self-delete code. It can damage user devices and break store rules.

### Web and API rules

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

### Dependencies

1. Run `dotnet list package --vulnerable` before each release.
2. Update packages that have known vulnerabilities.
3. Prefer in-house code to packages with license limits.

### Checklist

1. Sensitive data uses AES-256-GCM.
2. No secrets are in the repository.
3. Binaries are signed and checked at startup.
4. Input is validated. Queries are parameterized.
5. Rate limiting and anti-forgery are on.

