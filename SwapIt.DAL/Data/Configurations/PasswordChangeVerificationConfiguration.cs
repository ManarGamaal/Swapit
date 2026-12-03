using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SwapIt.DAL.Models;

namespace SwapIt.DAL.Data.Configurations
{
    public class PasswordChangeVerificationConfiguration : IEntityTypeConfiguration<PasswordChangeVerification>
    {
        public void Configure(EntityTypeBuilder<PasswordChangeVerification> builder)
        {
            builder.HasKey(x => x.Id);

            builder.Property(x => x.CodeHash).IsRequired().HasMaxLength(32);
            builder.Property(x => x.CodeSalt).IsRequired().HasMaxLength(16);
            builder.Property(x => x.CreatedAt).IsRequired();
            builder.Property(x => x.LastSentAt).IsRequired();
            builder.Property(x => x.ExpiresAt).IsRequired();
            builder.Property(x => x.Attempts).IsRequired();
            builder.Property(x => x.IsInvalidated).IsRequired();

            builder.HasIndex(x => x.UserId).IsUnique();
            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
