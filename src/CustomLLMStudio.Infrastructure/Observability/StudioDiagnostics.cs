using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace CustomLLMStudio.Infrastructure.Observability;

/// <summary>
/// Observability primitives (OpenTelemetry Metrics & Distributed Tracing) for the Studio.
/// </summary>
public static class StudioDiagnostics
{
    public const string ServiceName = "CustomLLMStudio";
    public const string ServiceVersion = "1.0.0";

    public static readonly ActivitySource ActivitySource = new(ServiceName, ServiceVersion);
    public static readonly Meter Meter = new(ServiceName, ServiceVersion);

    // Metrics
    public static readonly Counter<long> ChatRequestsTotal =
        Meter.CreateCounter<long>("clms_chat_requests_total", "requests", "Total number of chat turns processed.");

    public static readonly Histogram<double> ChatDurationSeconds =
        Meter.CreateHistogram<double>("clms_chat_duration_seconds", "s", "End-to-end chat turn duration in seconds.");

    public static readonly Counter<long> TokensGeneratedTotal =
        Meter.CreateCounter<long>("clms_tokens_generated_total", "tokens", "Total tokens emitted across all model runs.");

    public static readonly Counter<long> GuardrailRefusalsTotal =
        Meter.CreateCounter<long>("clms_guardrail_refusals_total", "refusals", "Requests refused by outside-the-model guardrails.");

    public static readonly Counter<long> InjectionsBlockedTotal =
        Meter.CreateCounter<long>("clms_injections_blocked_total", "attempts", "Detected prompt injection attempts quarantined.");

    public static readonly Counter<long> DocumentsIngestedTotal =
        Meter.CreateCounter<long>("clms_documents_ingested_total", "documents", "Total documents processed into vector store.");
}
