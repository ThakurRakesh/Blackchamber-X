using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Application.Guardrails;
using CustomLLMStudio.Domain.Operations;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace CustomLLMStudio.Infrastructure.Audit;

/// <summary>Writes inference records in their own scope; previews are DLP-redacted again before storage.</summary>
public sealed class EfInferenceLog : IInferenceLog
{
    private readonly IServiceScopeFactory _scopes;
    private readonly OutputGuard _guard;

    public EfInferenceLog(IServiceScopeFactory scopes, OutputGuard guard)
    {
        _scopes = scopes;
        _guard = guard;
    }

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
