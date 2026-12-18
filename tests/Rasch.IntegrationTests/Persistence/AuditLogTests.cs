using Npgsql;
using Rasch.IntegrationTests.Infrastructure;
using Shouldly;

namespace Rasch.IntegrationTests.Persistence;

[Collection(ApiTestGroup.Name)]
public sealed class AuditLogTests
{
    private readonly RaschApiFactory _factory;

    public AuditLogTests(RaschApiFactory factory)
    {
        _factory = factory;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SecurityEvents_AreAuditedWithoutSecrets()
    {
        TestUser user = await new AuthFlow(_factory).CreateUserAsync();

        await using NpgsqlConnection connection = new(_factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        await using NpgsqlCommand command = new(
            "SELECT action, coalesce(details::text, '') FROM identity.audit_log WHERE target_id = @id ORDER BY occurred_at", connection);
        command.Parameters.AddWithValue("id", user.UserId.ToString());

        var rows = new List<(string Action, string Details)>();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                rows.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        rows.Select(r => r.Action).ShouldBe(
        [
            "identity.user.registered",
            "identity.email.verified",
            "identity.login.password_verified",
            "identity.mfa.enrolled",
            "identity.login.succeeded",
        ], ignoreOrder: true);
        rows.ShouldAllBe(r => !r.Details.Contains(user.Password) && !r.Details.Contains("rss_"));
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("merchants")]
    [InlineData("ledger")]
    public async Task AuditLog_IsAppendOnly(string schema)
    {
        _ = _factory.Server;
        await using NpgsqlConnection connection = new(_factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);

        Guid id = Guid.NewGuid();
        await using (NpgsqlCommand insert = new(
            $"INSERT INTO {schema}.audit_log (id, occurred_at, action, outcome, actor_type) VALUES (@id, now(), 'test.event', 'Success', 'system')", connection))
        {
            insert.Parameters.AddWithValue("id", id);
            (await insert.ExecuteNonQueryAsync(Ct)).ShouldBe(1);
        }

        foreach (string sql in new[]
        {
            $"UPDATE {schema}.audit_log SET action = 'tampered' WHERE id = @id",
            $"DELETE FROM {schema}.audit_log WHERE id = @id",
            $"TRUNCATE {schema}.audit_log",
        })
        {
            await using NpgsqlCommand mutate = new(sql, connection);
            mutate.Parameters.AddWithValue("id", id);
            await Should.ThrowAsync<PostgresException>(() => mutate.ExecuteNonQueryAsync(Ct));
        }
    }
}
