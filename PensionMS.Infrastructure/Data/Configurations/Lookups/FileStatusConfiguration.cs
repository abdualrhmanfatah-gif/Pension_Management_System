using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Lookups;

namespace PensionMS.Infrastructure.Data.Configurations.Lookups;

public class FileStatusConfiguration : IEntityTypeConfiguration<FileStatus>
{
    public void Configure(EntityTypeBuilder<FileStatus> builder)
    {
        builder.HasKey(e => e.StatusID);

        builder.Property(e => e.StatusName).HasMaxLength(100).IsRequired();
        builder.Property(e => e.StatusColor).HasMaxLength(50);
        builder.Property(e => e.Description).HasMaxLength(500);

        builder.HasData(
            new FileStatus { StatusID = 1, StatusName = "جديد", StatusColor = "outline", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new FileStatus { StatusID = 2, StatusName = "نشط", StatusColor = "success", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new FileStatus { StatusID = 4, StatusName = "انتهى استحقاقه", StatusColor = "secondary", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new FileStatus { StatusID = 6, StatusName = "معلق", StatusColor = "warning", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
        );
    }
}
