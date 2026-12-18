using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rasch.Infrastructure.Persistence;
using Rasch.Merchants.Domain;

namespace Rasch.Merchants.Persistence;

public sealed class MerchantsDbContext : ModuleDbContext
{
    public const string SchemaName = "merchants";

    public MerchantsDbContext(DbContextOptions<MerchantsDbContext> options)
        : base(options)
    {
    }

    internal DbSet<Business> Businesses => Set<Business>();

    internal DbSet<Membership> Memberships => Set<Membership>();

    internal DbSet<Invitation> Invitations => Set<Invitation>();

    internal DbSet<KybCase> KybCases => Set<KybCase>();

    internal DbSet<KybCheck> KybChecks => Set<KybCheck>();

    protected override string Schema => SchemaName;
}

internal static class MerchantConstraintNames
{
    public const string MembershipUnique = "ux_memberships_business_id_user_id";
}

internal sealed class MerchantsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<MerchantsDbContext>
{
    public MerchantsDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("RASCH_DESIGN_TIME_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=rasch;Username=rasch;Password=design_time_only";

        var options = new DbContextOptionsBuilder<MerchantsDbContext>();
        PersistenceExtensions.ConfigureModuleDbContext<MerchantsDbContext>(options, connectionString, MerchantsDbContext.SchemaName);
        return new MerchantsDbContext(options.Options);
    }
}

internal sealed class BusinessConfiguration : IEntityTypeConfiguration<Business>
{
    public void Configure(EntityTypeBuilder<Business> builder)
    {
        builder.ToTable("businesses", t => t.HasCheckConstraint("ck_businesses_country_code", "country_code ~ '^[A-Z]{2}$'"));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.LegalName).HasMaxLength(Business.MaxNameLength).IsRequired();
        builder.Property(b => b.TradingName).HasMaxLength(Business.MaxNameLength);
        builder.Property(b => b.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(b => b.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(b => b.CountryCode).HasMaxLength(2).IsFixedLength().IsRequired();
        builder.Ignore(b => b.SettlementCurrency);
        builder.HasIndex(b => b.Status);
    }
}

internal sealed class MembershipConfiguration : IEntityTypeConfiguration<Membership>
{
    public void Configure(EntityTypeBuilder<Membership> builder)
    {
        builder.ToTable("memberships");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Role).HasMaxLength(30).IsRequired();
        builder.HasIndex(m => new { m.BusinessId, m.UserId }).IsUnique().HasDatabaseName(MerchantConstraintNames.MembershipUnique);
        builder.HasIndex(m => m.UserId);
        builder.HasOne<Business>().WithMany().HasForeignKey(m => m.BusinessId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Email).HasMaxLength(254).IsRequired();
        builder.Property(i => i.Role).HasMaxLength(30).IsRequired();
        builder.Property(i => i.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.HasIndex(i => i.TokenHash).IsUnique();
        builder.HasIndex(i => new { i.BusinessId, i.Email });
        builder.HasOne<Business>().WithMany().HasForeignKey(i => i.BusinessId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class KybCaseConfiguration : IEntityTypeConfiguration<KybCase>
{
    public void Configure(EntityTypeBuilder<KybCase> builder)
    {
        builder.ToTable("kyb_cases");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(c => c.RegistrationNumber).HasMaxLength(50);
        builder.Property(c => c.TaxId).HasMaxLength(50);
        builder.Property(c => c.RegisteredAddress).HasMaxLength(500);
        builder.Property(c => c.DirectorsJson).HasColumnName("directors").HasColumnType("jsonb").IsRequired();
        builder.Property(c => c.DecisionNote).HasMaxLength(1000);
        builder.Property<uint>("xmin").IsRowVersion();
        builder.HasIndex(c => c.BusinessId).IsUnique();
        builder.HasIndex(c => c.Status);
        builder.HasOne<Business>().WithMany().HasForeignKey(c => c.BusinessId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class KybCheckConfiguration : IEntityTypeConfiguration<KybCheck>
{
    public void Configure(EntityTypeBuilder<KybCheck> builder)
    {
        builder.ToTable("kyb_checks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.CheckType).HasMaxLength(50).IsRequired();
        builder.Property(c => c.Provider).HasMaxLength(50).IsRequired();
        builder.Property(c => c.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.ProviderReference).HasMaxLength(200);
        builder.Property(c => c.Summary).HasMaxLength(500).IsRequired();
        builder.HasIndex(c => c.CaseId);
        builder.HasOne<KybCase>().WithMany().HasForeignKey(c => c.CaseId).OnDelete(DeleteBehavior.Restrict);
    }
}
