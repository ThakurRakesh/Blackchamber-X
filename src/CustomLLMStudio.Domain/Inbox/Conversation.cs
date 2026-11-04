using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Inbox;

public enum ConversationStatus
{
    Open = 0,
    Pending = 1,
    Resolved = 2,
    Archived = 3
}

/// <summary>
/// A live conversation session between a customer/user and an agent,
/// re-implemented with attribution to the Chatwoot conversation inbox model.
/// </summary>
public sealed class ConversationSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OrganizationId { get; set; } = string.Empty;
    public string AgentId { get; set; } = string.Empty;
    public string? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerEmail { get; set; }
    public string Title { get; set; } = "New Conversation";
    public ConversationStatus Status { get; set; } = ConversationStatus.Open;
    public ClassificationLevel ClassificationCeiling { get; set; } = ClassificationLevel.Unclassified;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public List<ConversationMessage> Messages { get; set; } = new();
}

/// <summary>
/// A message in a conversation session.
/// </summary>
public sealed class ConversationMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string Role { get; set; } = "user"; // user, assistant, system
    public string Content { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
