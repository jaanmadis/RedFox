using Microsoft.EntityFrameworkCore;
using RedFox.Models;

namespace RedFox.Data;

public class RedFoxDbContext : DbContext
{
    public RedFoxDbContext(DbContextOptions<RedFoxDbContext> options) : base(options)
    {
    }

    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Conversation> Conversations => Set<Conversation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Conversation>().Property(c => c.IsIgnored).HasDefaultValue(false);
        modelBuilder.Entity<Message>().HasIndex(m => new { m.Timestamp, m.Id });
        modelBuilder.Entity<Message>().Property(m => m.Fingerprint).HasMaxLength(64);
        modelBuilder.Entity<Message>().HasIndex(m => m.Fingerprint).IsUnique();
        modelBuilder.Entity<Message>()
            .HasOne<Conversation>().WithMany()
            .HasForeignKey(m => m.ConversationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
