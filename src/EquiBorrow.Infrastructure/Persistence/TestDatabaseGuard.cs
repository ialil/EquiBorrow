using Npgsql;

namespace EquiBorrow.Infrastructure.Persistence;

/// <summary>Destructive test tools (reset, fault injection) only run on a database whose name contains "test".</summary>
public static class TestDatabaseGuard
{
    public static bool IsTestDatabase(string connectionString)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        return !string.IsNullOrWhiteSpace(name) && name.Contains("test", StringComparison.OrdinalIgnoreCase);
    }
}
