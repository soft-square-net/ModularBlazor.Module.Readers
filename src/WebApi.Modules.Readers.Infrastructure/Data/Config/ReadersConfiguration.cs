using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data.Config;

internal static class Lengths
{
    public const int TenantId = 64;
    public const int UserId = 128;
    public const int Culture = 35;
}

internal sealed class PostExportConfiguration : IEntityTypeConfiguration<PostExport>
{
    public void Configure(EntityTypeBuilder<PostExport> export)
    {
        export.ToTable("PostExports");
        export.Property(e => e.TenantId).HasMaxLength(Lengths.TenantId);
        export.Property(e => e.PublicId).HasMaxLength(PostExport.PublicIdLength);
        export.Property(e => e.Title).HasMaxLength(PostExport.TitleLength);
        export.Property(e => e.Permalink).HasMaxLength(PostExport.PermalinkLength);
        export.Property(e => e.LastError).HasMaxLength(PostExport.TextLength);
        export.Property(e => e.Warnings).HasMaxLength(PostExport.TextLength);
        export.Property(e => e.RemovalReason).HasMaxLength(PostExport.ReasonLength);
        export.Property(e => e.SentReason).HasMaxLength(PostExport.ReasonLength);
        export.Property(e => e.Token).IsConcurrencyToken();
        export.HasIndex(e => new { e.TenantId, e.PostId }).IsUnique();
        // The queue, the status page's list and a renamed section's check.
        export.HasIndex(e => new { e.TenantId, e.Pending, e.Priority, e.NextAttemptAt });
        export.HasIndex(e => new { e.TenantId, e.RequestedAt });
        export.HasIndex(e => new { e.TenantId, e.UnitId });
    }
}

internal sealed class SiteSettingsConfiguration : IEntityTypeConfiguration<SiteSettings>
{
    public void Configure(EntityTypeBuilder<SiteSettings> site)
    {
        site.ToTable("SiteSettings");
        site.Property(s => s.TenantId).HasMaxLength(Lengths.TenantId);
        site.Property(s => s.UpdatedBy).HasMaxLength(Lengths.UserId);
        site.Property(s => s.Version).IsConcurrencyToken();
        site.Ignore(s => s.Values);
        site.HasIndex(s => s.TenantId).IsUnique();
    }
}

internal sealed class ResyncRunConfiguration : IEntityTypeConfiguration<ResyncRun>
{
    public void Configure(EntityTypeBuilder<ResyncRun> run)
    {
        run.ToTable("ResyncRuns");
        run.Property(r => r.TenantId).HasMaxLength(Lengths.TenantId);
        run.Property(r => r.StartedBy).HasMaxLength(Lengths.UserId);
        run.Property(r => r.Problem).HasMaxLength(1000);
        run.Property(r => r.Token).IsConcurrencyToken();
        run.HasIndex(r => r.TenantId).IsUnique();
    }
}

internal sealed class BreakingSendConfiguration : IEntityTypeConfiguration<BreakingSend>
{
    public void Configure(EntityTypeBuilder<BreakingSend> send)
    {
        send.ToTable("BreakingSends");
        send.Property(s => s.TenantId).HasMaxLength(Lengths.TenantId);
        send.Property(s => s.PublicId).HasMaxLength(PostExport.PublicIdLength);
        send.Property(s => s.Culture).HasMaxLength(Lengths.Culture);
        send.Property(s => s.Title).HasMaxLength(1000);
        send.Property(s => s.Url).HasMaxLength(1000);
        send.Property(s => s.SentById).HasMaxLength(Lengths.UserId);
        send.Property(s => s.SentBy).HasMaxLength(256);
        send.HasIndex(s => new { s.TenantId, s.PostId });
    }
}
