using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Infrastructure.Persistence.Configurations;

public class InspectionProjectConfiguration : IEntityTypeConfiguration<InspectionProject>
{
    public void Configure(EntityTypeBuilder<InspectionProject> builder)
    {
        builder.ToTable("InspectionProjects", t =>
        {
            t.HasCheckConstraint("CK_InspectionProjects_Status", "\"Status\" IN ('Draft', 'Active', 'Completed', 'Cancelled')");
            t.HasCheckConstraint("CK_InspectionProjects_DateRange", "\"EndDate\" > \"StartDate\"");
        });
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ProjectCode)
            .HasMaxLength(InspectionProject.ProjectCodeMaxLength)
            .IsRequired();
        builder.Property(x => x.Name)
            .HasMaxLength(InspectionProject.NameMaxLength)
            .IsRequired();
        builder.Property(x => x.Description)
            .HasColumnType("text");
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasDefaultValue(InspectionProjectStatus.Draft);
        builder.Property(x => x.EarlyCloseReason)
            .HasMaxLength(InspectionProject.EarlyCloseReasonMaxLength);
        builder.Property(x => x.Version)
            .IsConcurrencyToken();

        builder.HasIndex(x => x.ProjectCode)
            .HasDatabaseName("UX_InspectionProjects_ProjectCode")
            .IsUnique()
            .HasFilter("NOT \"IsDeleted\"");
        builder.HasIndex(x => new { x.RegionId, x.Status })
            .HasDatabaseName("IX_InspectionProjects_RegionId_Status");

        builder.HasOne(x => x.Region)
            .WithMany()
            .HasForeignKey(x => x.RegionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Manager)
            .WithMany()
            .HasForeignKey(x => x.ManagerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.ClosedBy)
            .WithMany()
            .HasForeignKey(x => x.ClosedById)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class InspectionProjectTowerConfiguration : IEntityTypeConfiguration<InspectionProjectTower>
{
    public void Configure(EntityTypeBuilder<InspectionProjectTower> builder)
    {
        builder.ToTable("InspectionProjectTowers");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.IsInspected)
            .HasDefaultValue(false);

        builder.HasIndex(x => new { x.ProjectId, x.TowerId })
            .HasDatabaseName("UX_InspectionProjectTowers_ProjectId_TowerId")
            .IsUnique()
            .HasFilter("NOT \"IsDeleted\"");
        builder.HasIndex(x => x.TowerId)
            .HasDatabaseName("IX_InspectionProjectTowers_TowerId");

        builder.HasOne(x => x.Project)
            .WithMany(p => p.Towers)
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Tower)
            .WithMany()
            .HasForeignKey(x => x.TowerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class MissionSpanConfiguration : IEntityTypeConfiguration<MissionSpan>
{
    public void Configure(EntityTypeBuilder<MissionSpan> builder)
    {
        builder.ToTable("MissionSpans");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.SnapshotGeom)
            .HasColumnType("geometry(LineString,4326)")
            .IsRequired();
        builder.Property(x => x.SpanCodeSnapshot)
            .HasMaxLength(MissionSpan.SpanCodeSnapshotMaxLength)
            .IsRequired();

        builder.HasIndex(x => x.SnapshotGeom)
            .HasDatabaseName("IX_MissionSpans_SnapshotGeom")
            .HasMethod("gist");
        builder.HasIndex(x => new { x.MissionId, x.SpanId })
            .HasDatabaseName("UX_MissionSpans_MissionId_SpanId")
            .IsUnique()
            .HasFilter("NOT \"IsDeleted\"");

        builder.HasOne(x => x.Mission)
            .WithMany(m => m.MissionSpans)
            .HasForeignKey(x => x.MissionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Span)
            .WithMany()
            .HasForeignKey(x => x.SpanId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
