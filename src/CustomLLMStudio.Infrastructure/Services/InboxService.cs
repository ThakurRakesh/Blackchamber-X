using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Application.Chat;
using CustomLLMStudio.Domain.Agents;
using CustomLLMStudio.Domain.Inbox;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CustomLLMStudio.Infrastructure.Services;

public sealed record CreateInboxSessionDto(string AgentSlug, string? Title = null, string? CustomerName = null, string? CustomerEmail = null);
public sealed record PostInboxMessageDto(string Content);

/// <summary>
/// Conversation session and inbox management for customer-facing chat widgets and agents.
/// Re-implemented with attribution to the Chatwoot inbox architecture.
/// </summary>
public sealed class InboxService
{
    private readonly StudioDbContext _db;
    private readonly ChatGateway _chat;
    private readonly AgentAdminService _agents;

    public InboxService(StudioDbContext db, ChatGateway chat, AgentAdminService agents)
    {
        _db = db;
        _chat = chat;
        _agents = agents;
    }

    public async Task<ConversationSession> CreateSessionAsync(
        StudioPrincipal caller, CreateInboxSessionDto dto, CancellationToken ct = default)
    {
        var resolved = await _agents.ResolveForChatAsync(caller, dto.AgentSlug, ct);

        var session = new ConversationSession
        {
            OrganizationId = caller.OrganizationId,
            AgentId = resolved.Agent.Id,
            Title = string.IsNullOrWhiteSpace(dto.Title) ? $"Chat with {resolved.Agent.Name}" : dto.Title.Trim(),
            CustomerName = dto.CustomerName,
            CustomerEmail = dto.CustomerEmail,
            ClassificationCeiling = resolved.Version.ClassificationCeiling,
            Status = ConversationStatus.Open,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow
        };

        _db.ConversationSessions.Add(session);
        await _db.SaveChangesAsync(ct);
        return session;
    }

    public async Task<IReadOnlyList<ConversationSession>> ListSessionsAsync(
        StudioPrincipal caller, ConversationStatus? status = null, int limit = 50, CancellationToken ct = default)
    {
        var query = _db.ConversationSessions.AsNoTracking()
            .Where(s => s.OrganizationId == caller.OrganizationId);

        if (status.HasValue)
        {
            query = query.Where(s => s.Status == status.Value);
        }

        return await query.OrderByDescending(s => s.UpdatedUtc)
            .Take(Math.Clamp(limit, 1, 100))
            .ToListAsync(ct);
    }

    public async Task<(ConversationSession Session, IReadOnlyList<ConversationMessage> Messages)> GetSessionAsync(
        StudioPrincipal caller, string sessionId, CancellationToken ct = default)
    {
        var session = await _db.ConversationSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.OrganizationId == caller.OrganizationId && s.Id == sessionId, ct)
            ?? throw StudioException.NotFound($"Conversation session '{sessionId}' not found.");

        var messages = await _db.ConversationMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedUtc)
            .ToListAsync(ct);

        return (session, messages);
    }

    public async Task<(ConversationMessage UserMessage, ConversationMessage AssistantMessage)> SendMessageAsync(
        StudioPrincipal caller, string sessionId, string content, CancellationToken ct = default)
    {
        var session = await _db.ConversationSessions
            .FirstOrDefaultAsync(s => s.OrganizationId == caller.OrganizationId && s.Id == sessionId, ct)
            ?? throw StudioException.NotFound($"Conversation session '{sessionId}' not found.");

        var userMsg = new ConversationMessage
        {
            SessionId = sessionId,
            Role = "user",
            Content = content.Trim(),
            CreatedUtc = DateTime.UtcNow
        };
        _db.ConversationMessages.Add(userMsg);
        await _db.SaveChangesAsync(ct);

        // Load recent history
        var history = await _db.ConversationMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedUtc)
            .Take(50)
            .Select(m => new ChatTurn(m.Role, m.Content))
            .ToListAsync(ct);

        // Call agent via ChatGateway (enforces topic gating, DLP, injection screening, and scope containment)
        var (chatResult, _) = await _chat.ChatAsync(
            caller,
            session.AgentId,
            history,
            maxTokens: null,
            temperature: null,
            seed: null,
            sessionId: session.Id,
            ct: ct);

        var botReply = chatResult.Refused
            ? (chatResult.RefusalReason ?? "I cannot answer this request within my approved scope.")
            : chatResult.Text;

        var assistantMsg = new ConversationMessage
        {
            SessionId = sessionId,
            Role = "assistant",
            Content = botReply,
            CreatedUtc = DateTime.UtcNow
        };
        _db.ConversationMessages.Add(assistantMsg);

        session.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return (userMsg, assistantMsg);
    }

    public async Task<ConversationSession> ResolveSessionAsync(
        StudioPrincipal caller, string sessionId, CancellationToken ct = default)
    {
        var session = await _db.ConversationSessions
            .FirstOrDefaultAsync(s => s.OrganizationId == caller.OrganizationId && s.Id == sessionId, ct)
            ?? throw StudioException.NotFound($"Conversation session '{sessionId}' not found.");

        session.Status = ConversationStatus.Resolved;
        session.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return session;
    }
}
