using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Data;

public enum DatabaseProvider { Sqlite }

/// <summary>
/// A registered, read-only data source. The connection string is stored encrypted
/// (<see cref="ProtectedConnectionString"/>) and never returned by the API.
/// </summary>
public sealed class DatabaseConnection : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string OwnerAccountId { get; set; } = string.Empty;
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;
    public string ProtectedConnectionString { get; set; } = string.Empty;
    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

/// <summary>
/// An approved, parameterized SELECT. Agents can only run these templates — never free-form SQL.
/// Parameters are bound, never concatenated.
/// </summary>
public sealed class QueryTemplate : TenantEntity
{
    public string ConnectionId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Sql { get; set; } = string.Empty;
    public List<string> Parameters { get; set; } = new();
    public int MaxRows { get; set; } = 100;
}
