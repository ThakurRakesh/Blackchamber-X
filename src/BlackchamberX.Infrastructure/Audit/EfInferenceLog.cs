using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Guardrails;
using BlackchamberX.Domain.Operations;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace BlackchamberX.Infrastructure.Audit;

/// <summary>Writes inference records in their own scope; previews are DLP-redacted again before storage.</summary>
public sealed class EfInferenceLog : IInferenceLog
{
    private readonly IServiceScopeFactory _scopes;
    private readonly OutputGuard _guard;

    /// <summary>Creates the ef inference log.</summary>
    /// <remarks>How it works: Stores its dependencies (scopes, guard). Purpose: Created by dependency injection or by its owner.</remarks>
    public EfInferenceLog(IServiceScopeFactory scopes, OutputGuard guard)
    {
        _scopes = scopes;
        _guard = guard;
    }

    /// <summary>Stores a record of one model call.</summary>
    /// <remarks>How it works: Truncates previews and saves the row. Purpose: Inference history for audits.</remarks>
    public async Task RecordAsync(InferenceRecord record, CancellationToken ct = default)
    {
        if (record.ResponsePreview is not null)
            record.ResponsePreview = _guard.Apply(record.ResponsePreview, SecurityLabel.Of(ClassificationLevel.TopSecret)).Text;
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDbContext>();
        db.InferenceRecords.Add(record);
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
