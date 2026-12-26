using Microsoft.EntityFrameworkCore;

namespace ReportApi.Data;

/// <summary>A template: its editable draft and a pointer to the latest published version.</summary>
public sealed class TemplateEntity
{
    public Guid Id { get; set; }
    public required string TenantId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string DraftJson { get; set; }
    /// <summary>Goes up by one on every save. It is the ETag, and it stops two people overwriting each other.</summary>
    public int DraftRevision { get; set; }
    public int? PublishedVersion { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    /// <summary>Set when the template is archived. An archived template is hidden and cannot be rendered until it is restored.</summary>
    public DateTime? ArchivedAtUtc { get; set; }
    public List<TemplateVersionEntity> Versions { get; set; } = [];
}

/// <summary>One published version. Rows are written once and never changed.</summary>
public sealed class TemplateVersionEntity
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public required string TenantId { get; set; }
    public int Version { get; set; }
    public required string Json { get; set; }
    public DateTime PublishedAtUtc { get; set; }
}

/// <summary>An image in a tenant's asset library. Written once; never replaced or deleted.</summary>
public sealed class AssetEntity
{
    public Guid Id { get; set; }
    public required string TenantId { get; set; }
    public required string Key { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int SizeBytes { get; set; }
    public required byte[] Content { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>One face of a font a tenant uploaded: a family in one weight, upright or italic. Written once.</summary>
public sealed class FontEntity
{
    public Guid Id { get; set; }
    public required string TenantId { get; set; }
    public required string Family { get; set; }
    public int Weight { get; set; }
    public bool Italic { get; set; }
    /// <summary>woff2, woff, ttf or otf, judged by the file's content.</summary>
    public required string Format { get; set; }
    public required string FileName { get; set; }
    public int SizeBytes { get; set; }
    public required byte[] Content { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// A queued batch. The row holds what happened to it and, for a while, its output.
/// The data the host sent is never stored: it lives in memory until the batch has run.
/// </summary>
public sealed class JobEntity
{
    public Guid Id { get; set; }
    public required string TenantId { get; set; }
    public required string TemplateKey { get; set; }
    public int Version { get; set; }
    public required string Format { get; set; }
    /// <summary>queued, running, succeeded, partial (some documents failed) or failed.</summary>
    public required string Status { get; set; }
    public int Total { get; set; }
    public int Done { get; set; }
    public int Failed { get; set; }
    /// <summary>What went wrong, per document, as JSON. Never holds request data.</summary>
    public string? FailuresJson { get; set; }
    public string? OutputFileName { get; set; }
    public string? OutputContentType { get; set; }
    public byte[]? Output { get; set; }
    public string? WebhookUrl { get; set; }
    public string? WebhookResult { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

public sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
{
    public DbSet<FontEntity> Fonts => Set<FontEntity>();
    public DbSet<JobEntity> Jobs => Set<JobEntity>();
    public DbSet<TemplateEntity> Templates => Set<TemplateEntity>();
    public DbSet<TemplateVersionEntity> TemplateVersions => Set<TemplateVersionEntity>();
    public DbSet<AssetEntity> Assets => Set<AssetEntity>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<TemplateEntity>(e =>
        {
            e.ToTable("Templates");
            e.HasKey(x => x.Id);
            e.Property(x => x.TenantId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.DraftRevision).IsConcurrencyToken();
            // The tenant is part of every key and index, so no query can cross tenants by accident.
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<AssetEntity>(e =>
        {
            e.ToTable("Assets");
            e.HasKey(x => x.Id);
            e.Property(x => x.TenantId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(200).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(50).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        });

        model.Entity<FontEntity>(e =>
        {
            e.ToTable("Fonts");
            e.HasKey(x => x.Id);
            e.Property(x => x.TenantId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Family).HasMaxLength(100).IsRequired();
            e.Property(x => x.Format).HasMaxLength(10).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.TenantId, x.Family, x.Weight, x.Italic }).IsUnique();
        });

        model.Entity<JobEntity>(e =>
        {
            e.ToTable("Jobs");
            e.HasKey(x => x.Id);
            e.Property(x => x.TenantId).HasMaxLength(64).IsRequired();
            e.Property(x => x.TemplateKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.Format).HasMaxLength(10).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.OutputFileName).HasMaxLength(200);
            e.Property(x => x.OutputContentType).HasMaxLength(100);
            e.Property(x => x.WebhookUrl).HasMaxLength(500);
            e.Property(x => x.WebhookResult).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.CreatedAtUtc });
            e.HasIndex(x => x.ExpiresAtUtc);
        });

        model.Entity<TemplateVersionEntity>(e =>
        {
            e.ToTable("TemplateVersions");
            e.HasKey(x => x.Id);
            e.Property(x => x.TenantId).HasMaxLength(64).IsRequired();
            e.HasIndex(x => new { x.TemplateId, x.Version }).IsUnique();
            e.HasIndex(x => x.TenantId);
        });
    }
}
