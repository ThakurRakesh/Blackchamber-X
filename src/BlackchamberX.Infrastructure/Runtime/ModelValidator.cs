using System.Security.Cryptography;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Models;

namespace BlackchamberX.Infrastructure.Runtime;

/// <summary>
/// Validates a model file before registration: existence, format sniffing by magic bytes,
/// SHA-512 integrity hash and a rough RAM estimate. Importing never implies the model is
/// runnable — unsupported formats are marked Invalid with a clear reason.
/// </summary>
public sealed class ModelValidator : IModelValidator
{
    /// <summary>Validates a model file before registration.</summary>
    /// <remarks>How it works: Detects the format, hashes it, inspects it and records findings. Purpose: Unsafe model files are rejected.</remarks>
    public async Task<ModelVersion> ValidateAsync(string filePath, string organizationId, CancellationToken ct = default)
    {
        var version = new ModelVersion { OrganizationId = organizationId, FilePath = filePath };
        if (!File.Exists(filePath))
        {
            version.ValidationStatus = ValidationStatus.Invalid;
            version.ValidationError = "file not found";
            return version;
        }

        var info = new FileInfo(filePath);
        version.FileSizeBytes = info.Length;
        version.Format = SniffFormat(filePath);
        if (version.Format == ModelFormat.Unknown)
        {
            version.ValidationStatus = ValidationStatus.Invalid;
            version.ValidationError = "unsupported or unrecognized model format";
            return version;
        }
        if (version.Format is ModelFormat.Onnx or ModelFormat.SafeTensors)
        {
            version.ValidationStatus = ValidationStatus.Invalid;
            version.ValidationError = $"{version.Format} has no runtime in this build; convert to GGUF (e.g. soup export --format gguf)";
            return version;
        }

        await using (var fs = File.OpenRead(filePath))
            version.Sha512 = Convert.ToHexString(await SHA512.HashDataAsync(fs, ct));

        version.Runtime = version.Format == ModelFormat.NativeGpt ? RuntimeNames.Native : RuntimeNames.Ollama;
        version.EstimatedRamBytes = (long)(info.Length * 1.2);
        version.ValidationStatus = ValidationStatus.Valid;
        return version;
    }

    /// <summary>Detects a model file's format.</summary>
    /// <remarks>How it works: Reads magic bytes. Purpose: Format without trusting the extension.</remarks>
    public static ModelFormat SniffFormat(string filePath)
    {
        Span<byte> head = stackalloc byte[8];
        int read;
        using (var fs = File.OpenRead(filePath)) read = fs.Read(head);
        if (read >= 4 && head[0] == 'G' && head[1] == 'G' && head[2] == 'U' && head[3] == 'F') return ModelFormat.Gguf;
        if (read >= 4 && head[0] == 'C' && head[1] == 'L' && head[2] == 'M' && head[3] == 'S'
            && filePath.EndsWith(".clmsgpt.enc", StringComparison.OrdinalIgnoreCase)) return ModelFormat.NativeGpt;

        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".onnx" => ModelFormat.Onnx,
            ".safetensors" => ModelFormat.SafeTensors,
            _ => ModelFormat.Unknown
        };
    }
}
