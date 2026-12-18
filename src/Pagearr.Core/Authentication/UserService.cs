using Dapper;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Authentication;

// Settable properties (not a positional record): Dapper converts SQLite INTEGER (long) to int only for setters.
public sealed record User
{
    public int Id { get; init; }

    public string Username { get; init; } = string.Empty;
}

public sealed class UserService(DbConnectionFactory db)
{
    public const int MinPasswordLength = 8;

    // Verified against when the username does not exist, so both paths take the same time.
    private static readonly string DummyHash = PasswordHasher.Hash(Guid.NewGuid().ToString());

    public bool AnyUsers()
    {
        using var connection = db.Open();
        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM \"Users\"") > 0;
    }

    /// <summary>Creates the first user. Returns null if a user already exists (setup is one-time).</summary>
    public User? CreateFirstUser(string username, string password)
    {
        using var connection = db.Open();
        var inserted = connection.Execute(
            "INSERT INTO \"Users\" (\"Username\", \"PasswordHash\", \"CreatedAt\") " +
            "SELECT @username, @hash, @now WHERE NOT EXISTS (SELECT 1 FROM \"Users\")",
            new { username, hash = PasswordHasher.Hash(password), now = DateTime.UtcNow });
        return inserted == 1 ? Find(username) : null;
    }

    public User? Authenticate(string username, string password)
    {
        using var connection = db.Open();
        var row = connection.QuerySingleOrDefault<UserRow>(
            "SELECT \"Id\", \"Username\", \"PasswordHash\" FROM \"Users\" WHERE LOWER(\"Username\") = LOWER(@username)",
            new { username });

        var valid = PasswordHasher.Verify(password, row?.PasswordHash ?? DummyHash);
        return valid && row is not null ? new User { Id = row.Id, Username = row.Username } : null;
    }

    public User? Find(string username)
    {
        using var connection = db.Open();
        return connection.QuerySingleOrDefault<User>(
            "SELECT \"Id\", \"Username\" FROM \"Users\" WHERE LOWER(\"Username\") = LOWER(@username)",
            new { username });
    }

    private sealed class UserRow
    {
        public int Id { get; set; }

        public string Username { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;
    }
}
