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

        // BE-REQ-226: dự án gắn 1 tuyến. FK tổ hợp (TransmissionLineId, RegionId) bảo đảm cùng vùng được tạo bằng SQL
        // trong migration, không khai báo alternate key ở model để vẫn đổi được vùng của tuyến chưa có dữ liệu.
        builder.HasIndex(x => x.TransmissionLineId)
            .HasDatabaseName("IX_InspectionProjects_TransmissionLineId");
        builder.HasOne(x => x.TransmissionLine)
            .WithMany()
            .HasForeignKey(x => x.TransmissionLineId)
            .IsRequired(false)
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
