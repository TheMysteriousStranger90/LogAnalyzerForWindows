using LogAnalyzerForWindows.Models;
using Microsoft.EntityFrameworkCore;

namespace LogAnalyzerForWindows.Database;

internal sealed class LogAnalyzerDbContext : DbContext
{
    public DbSet<LogEntryEntity> LogEntries { get; set; } = null!;
    public DbSet<LogEntryDetails> LogEntryDetails { get; set; } = null!;
    public DbSet<EventTypeState> EventTypeStates { get; set; } = null!;
    public DbSet<SeenEventType> SeenEventTypes { get; set; } = null!;

    public LogAnalyzerDbContext(DbContextOptions<LogAnalyzerDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LogEntryEntity>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.Property(e => e.RecordId);
            entity.Property(e => e.LogName).HasMaxLength(256);
            entity.Property(e => e.Timestamp);
            entity.Property(e => e.Level).HasMaxLength(50);
            entity.Property(e => e.Message);
            entity.Property(e => e.EventId);
            entity.Property(e => e.Source).HasMaxLength(256);
            entity.Property(e => e.CreatedAt);
            entity.Property(e => e.SessionId).HasMaxLength(100);
            entity.Property(e => e.Computer).HasMaxLength(256);
            entity.Property(e => e.Fingerprint).HasMaxLength(EventFingerprint.Length);
            entity.Property(e => e.EventDataJson);

            entity.HasOne(e => e.Details)
                .WithOne()
                .HasForeignKey<LogEntryDetails>(d => d.EntryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.Fingerprint)
                .HasDatabaseName("IX_LogEntries_Fingerprint");

            entity.HasIndex(e => new { e.SessionId, e.Fingerprint })
                .HasDatabaseName("IX_LogEntries_SessionId_Fingerprint");

            entity.HasIndex(e => new { e.SessionId, e.Timestamp })
                .HasDatabaseName("IX_LogEntries_SessionId_Timestamp");

            entity.HasIndex(e => new { e.SessionId, e.Level })
                .HasDatabaseName("IX_LogEntries_SessionId_Level");

            entity.HasIndex(e => new { e.SessionId, e.Source })
                .HasDatabaseName("IX_LogEntries_SessionId_Source");

            entity.HasIndex(e => new { e.Level, e.Timestamp })
                .HasDatabaseName("IX_LogEntries_Level_Timestamp");

            entity.HasIndex(e => e.Timestamp)
                .HasDatabaseName("IX_LogEntries_Timestamp");

            entity.HasIndex(e => e.Level)
                .HasDatabaseName("IX_LogEntries_Level");

            entity.HasIndex(e => e.EventId)
                .HasDatabaseName("IX_LogEntries_EventId");

            entity.HasIndex(e => e.Source)
                .HasDatabaseName("IX_LogEntries_Source");

            entity.HasIndex(e => e.SessionId)
                .HasDatabaseName("IX_LogEntries_SessionId");

            entity.HasIndex(e => e.CreatedAt)
                .HasDatabaseName("IX_LogEntries_CreatedAt");
        });

        modelBuilder.Entity<LogEntryDetails>(entity =>
        {
            entity.HasKey(e => e.EntryId);
            entity.Property(e => e.EntryId).ValueGeneratedNever();
        });

        modelBuilder.Entity<EventTypeState>(entity =>
        {
            entity.HasKey(e => e.Fingerprint);
            entity.Property(e => e.Fingerprint).HasMaxLength(EventFingerprint.Length);
            entity.Property(e => e.Mark).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<SeenEventType>(entity =>
        {
            entity.HasKey(e => e.Fingerprint);
            entity.Property(e => e.Fingerprint).HasMaxLength(EventFingerprint.Length);
            entity.HasIndex(e => e.FirstSeen)
                .HasDatabaseName("IX_SeenEventTypes_FirstSeen");
        });
    }
}
