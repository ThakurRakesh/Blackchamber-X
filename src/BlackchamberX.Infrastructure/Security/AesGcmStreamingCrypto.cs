using System.Buffers.Binary;
using System.Security.Cryptography;
using BlackchamberX.Application.Abstractions;

namespace BlackchamberX.Infrastructure.Security;

/// <summary>
/// Chunked streaming AES-256-GCM envelope with bounded memory. Each 64 KiB chunk gets a unique
/// nonce (random 4-byte file prefix + 8-byte counter) and its own 16-byte tag; the chunk index
/// and a final-chunk flag are bound into the AEAD associated data, so truncation or reordering
/// fails authentication. Output is written chunk-by-chunk, never buffering the whole file.
///
/// Envelope: [MAGIC(4)] [VER(1)] [NONCE_PREFIX(4)] then repeated
/// [LEN(4) big-endian] [NONCE_SUFFIX(8)] [TAG(16)] [CIPHERTEXT(LEN)].
/// </summary>
public sealed class AesGcmStreamingCrypto : ICryptoProvider
{
    private static readonly byte[] Magic = "CLMS"u8.ToArray();
    private const byte Version = 1;
    private const int ChunkSize = 64 * 1024;
    private const int TagSize = 16;

    /// <summary>Encrypts a stream with AES-256-GCM in chunks.</summary>
    /// <remarks>How it works: Random nonce prefix, per-chunk counter nonce, AAD with the counter and final flag. Purpose: Large files encrypted at rest without loading them in memory.</remarks>
    public async Task EncryptAsync(Stream plaintext, Stream ciphertext, ReadOnlyMemory<byte> key, CancellationToken ct = default)
    {
        if (key.Length != 32) throw new ArgumentException("AES-256 requires a 32-byte key.", nameof(key));

        var noncePrefix = RandomNumberGenerator.GetBytes(4);
        await ciphertext.WriteAsync(Magic, ct);
        ciphertext.WriteByte(Version);
        await ciphertext.WriteAsync(noncePrefix, ct);

        using var aes = new AesGcm(key.Span, TagSize);
        var buffer = new byte[ChunkSize];
        long counter = 0;

        while (true)
        {
            var read = await ReadFullyAsync(plaintext, buffer, ct);
            var isFinal = read < ChunkSize;

            var nonce = new byte[12];
            noncePrefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), counter);

            var cipher = new byte[read];
            var tag = new byte[TagSize];
            var aad = BuildAad(counter, isFinal);
            aes.Encrypt(nonce, buffer.AsSpan(0, read), cipher, tag, aad);

            var len = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(len, read);
            await ciphertext.WriteAsync(len, ct);
            await ciphertext.WriteAsync(nonce.AsMemory(4, 8), ct);
            await ciphertext.WriteAsync(tag, ct);
            await ciphertext.WriteAsync(cipher, ct);

            counter++;
            if (isFinal) break;
        }
    }

    /// <summary>Decrypts a chunked AES-256-GCM stream.</summary>
    /// <remarks>How it works: Checks every chunk's tag and the final flag, so truncation and reordering fail. Purpose: Reading encrypted files.</remarks>
    public async Task DecryptAsync(Stream ciphertext, Stream plaintext, ReadOnlyMemory<byte> key, CancellationToken ct = default)
    {
        if (key.Length != 32) throw new ArgumentException("AES-256 requires a 32-byte key.", nameof(key));

        var header = new byte[9];
        if (await ReadFullyAsync(ciphertext, header, ct) != header.Length)
            throw new CryptographicException("Truncated header.");
        if (!header.AsSpan(0, 4).SequenceEqual(Magic)) throw new CryptographicException("Bad magic.");
        if (header[4] != Version) throw new CryptographicException("Unsupported version.");
        var noncePrefix = header.AsSpan(5, 4).ToArray();

        using var aes = new AesGcm(key.Span, TagSize);
        var meta = new byte[4 + 8 + TagSize];
        long counter = 0;
        var sawFinal = false;

        while (true)
        {
            var metaRead = await ReadFullyAsync(ciphertext, meta, ct);
            if (metaRead == 0) break;                 // clean EOF after a final chunk
            if (metaRead != meta.Length) throw new CryptographicException("Truncated chunk header.");

            var len = BinaryPrimitives.ReadInt32BigEndian(meta.AsSpan(0, 4));
            var nonce = new byte[12];
            noncePrefix.CopyTo(nonce, 0);
            meta.AsSpan(4, 8).CopyTo(nonce.AsSpan(4));
            // verify the counter we expect is the counter encoded in the nonce (order integrity)
            if (BinaryPrimitives.ReadInt64BigEndian(nonce.AsSpan(4)) != counter)
                throw new CryptographicException("Chunk out of order.");
            var tag = meta.AsSpan(12, TagSize).ToArray();

            var cipher = new byte[len];
            if (await ReadFullyAsync(ciphertext, cipher, ct) != len)
                throw new CryptographicException("Truncated ciphertext.");

            var isFinal = len < ChunkSize;
            var plain = new byte[len];
            aes.Decrypt(nonce, cipher, tag, plain, BuildAad(counter, isFinal));
            await plaintext.WriteAsync(plain, ct);

            counter++;
            if (isFinal) { sawFinal = true; break; }
        }

        if (!sawFinal) throw new CryptographicException("Stream ended before a final chunk (possible truncation).");
    }

    /// <summary>Builds a chunk's additional data.</summary>
    /// <remarks>How it works: Counter and final flag. Purpose: Binds chunk order.</remarks>
    private static byte[] BuildAad(long counter, bool isFinal)
    {
        var aad = new byte[9];
        BinaryPrimitives.WriteInt64BigEndian(aad, counter);
        aad[8] = (byte)(isFinal ? 1 : 0);
        return aad;
    }

    /// <summary>Reads until the buffer is full or the stream ends.</summary>
    /// <remarks>How it works: Loops over ReadAsync. Purpose: Exact chunk reads.</remarks>
    private static async Task<int> ReadFullyAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
