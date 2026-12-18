using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rasch.Infrastructure.Context;

namespace Rasch.Infrastructure.Audit;

public enum AuditOutcome
{
    Success = 1,
    Failure = 2,
    Denied = 3,
}

/// <summary>
/// One security- or business-relevant event. Append-only: the database rejects updates and deletes.
/// <see cref="Details"/> must never contain secrets, tokens, passwords or full personal identifiers.
/// </summary>
public sealed class AuditEntry
{
    public const int MaxActionLength = 100;
    public const int MaxUserAgentLength = 300;

    private AuditEntry()
    {
        Action = string.Empty;
        ActorType = string.Empty;
    }

    public Guid Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string Action { get; private set; }

    public AuditOutcome Outcome { get; private set; }

    public string ActorType { get; private set; }

    public string? ActorId { get; private set; }

    public string? TargetType { get; private set; }

    public string? TargetId { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public string? CorrelationId { get; private set; }

    public string? Details { get; private set; }

    public static AuditEntry Create(
        IRequestContext context,
        string action,
        AuditOutcome outcome,
        DateTimeOffset now,
        string? targetType = null,
        string? targetId = null,
        IReadOnlyDictionary<string, string?>? details = null,
        string? actorIdOverride = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        return new AuditEntry
        {
            Id = Guid.CreateVersion7(now),
            OccurredAt = now,
            Action = action.Length > MaxActionLength ? action[..MaxActionLength] : action,
            Outcome = outcome,
            ActorType = context.ActorType,
            ActorId = actorIdOverride ?? context.ActorId,
            TargetType = targetType,
            TargetId = targetId,
            IpAddress = context.IpAddress,
            UserAgent = context.UserAgent is { Length: > MaxUserAgentLength } ua ? ua[..MaxUserAgentLength] : context.UserAgent,
            CorrelationId = context.CorrelationId,
            Details = details is null || details.Count == 0 ? null : JsonSerializer.Serialize(details),
        };
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("audit_log");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Action).HasMaxLength(AuditEntry.MaxActionLength).IsRequired();
        builder.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.ActorType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.ActorId).HasMaxLength(100);
        builder.Property(e => e.TargetType).HasMaxLength(50);
        builder.Property(e => e.TargetId).HasMaxLength(100);
        builder.Property(e => e.IpAddress).HasMaxLength(45);
        builder.Property(e => e.UserAgent).HasMaxLength(AuditEntry.MaxUserAgentLength);
        builder.Property(e => e.CorrelationId).HasMaxLength(100);
        builder.Property(e => e.Details).HasColumnType("jsonb");
        builder.HasIndex(e => e.OccurredAt);
        builder.HasIndex(e => new { e.TargetType, e.TargetId });
        builder.HasIndex(e => new { e.ActorType, e.ActorId });
    }
}

/// <summary>Migration SQL making a module's <c>audit_log</c> append-only.</summary>
public static class AuditLogSql
{
    public static string AppendOnly(string schema) => $"""
        CREATE FUNCTION "{schema}".audit_log_reject_mutation() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'audit_log is append-only; % is not permitted', TG_OP USING ERRCODE = 'restrict_violation';
        END;
        $$;

        CREATE TRIGGER trg_audit_log_immutable
            BEFORE UPDATE OR DELETE ON "{schema}".audit_log
            FOR EACH ROW EXECUTE FUNCTION "{schema}".audit_log_reject_mutation();

        CREATE TRIGGER trg_audit_log_no_truncate
            BEFORE TRUNCATE ON "{schema}".audit_log
            FOR EACH STATEMENT EXECUTE FUNCTION "{schema}".audit_log_reject_mutation();
        """;

    public static string DropAppendOnly(string schema) => $"""
        DROP TRIGGER IF EXISTS trg_audit_log_no_truncate ON "{schema}".audit_log;
        DROP TRIGGER IF EXISTS trg_audit_log_immutable ON "{schema}".audit_log;
        DROP FUNCTION IF EXISTS "{schema}".audit_log_reject_mutation();
        """;
}
