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

    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<ConversationTag> ConversationTags => Set<ConversationTag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tag>().Property(t => t.Name).HasMaxLength(100);
        modelBuilder.Entity<Tag>().Property(t => t.NormalizedName).HasMaxLength(100);
        modelBuilder.Entity<Tag>().HasIndex(t => t.NormalizedName).IsUnique();
        modelBuilder.Entity<ConversationTag>().HasKey(t => new { t.ConversationId, t.TagId });
        modelBuilder.Entity<ConversationTag>().HasOne<Conversation>().WithMany()
            .HasForeignKey(t => t.ConversationId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ConversationTag>().HasOne<Tag>().WithMany()
            .HasForeignKey(t => t.TagId).OnDelete(DeleteBehavior.Cascade);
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
