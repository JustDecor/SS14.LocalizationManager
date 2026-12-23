using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Localization.Database.Configurations;

internal sealed class RepositoryConfiguration : IEntityTypeConfiguration<Repository>
{
    public void Configure(EntityTypeBuilder<Repository> b)
    {
        b.ToTable("Repositories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).IsRequired().HasMaxLength(128);
        b.Property(x => x.GitUrl).IsRequired().HasMaxLength(512);
        b.Property(x => x.Branch).IsRequired().HasMaxLength(256);
        b.Property(x => x.LocalePath).IsRequired().HasMaxLength(512);
        b.Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class RepositoryScanConfiguration : IEntityTypeConfiguration<RepositoryScan>
{
    public void Configure(EntityTypeBuilder<RepositoryScan> b)
    {
        b.ToTable("RepositoryScans");
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.CommitHash).HasMaxLength(64);
        b.Property(x => x.Error).HasMaxLength(4000);
        b.HasOne(x => x.Repository).WithMany(r => r.Scans).HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.RepositoryId, x.StartedAt });
    }
}

internal sealed class LocalizationEntryConfiguration : IEntityTypeConfiguration<LocalizationEntry>
{
    public void Configure(EntityTypeBuilder<LocalizationEntry> b)
    {
        b.ToTable("LocalizationEntries");
        b.HasKey(x => x.Id);
        b.Property(x => x.EntryKey).IsRequired().HasMaxLength(512);
        b.Property(x => x.EntryKind).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.FluentId).IsRequired().HasMaxLength(256);
        b.Property(x => x.AttributeName).HasMaxLength(256);
        b.Property(x => x.SourceHash).IsRequired().HasMaxLength(128);
        b.Property(x => x.RelativeFilePath).IsRequired().HasMaxLength(1024);
        b.HasIndex(x => x.EntryKey).IsUnique();
        b.HasIndex(x => x.IsCurrent);
        b.HasOne(x => x.LastSeenScan).WithMany().HasForeignKey(x => x.LastSeenScanId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class EntrySourceRevisionConfiguration : IEntityTypeConfiguration<EntrySourceRevision>
{
    public void Configure(EntityTypeBuilder<EntrySourceRevision> b)
    {
        b.ToTable("EntrySourceRevisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.SourceHash).IsRequired().HasMaxLength(128);
        b.Property(x => x.CommitHash).HasMaxLength(64);
        b.HasOne(x => x.Entry).WithMany(e => e.Revisions).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Scan).WithMany().HasForeignKey(x => x.ScanId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => new { x.EntryId, x.RecordedAt });
    }
}

internal sealed class ServerTranslationCandidateConfiguration : IEntityTypeConfiguration<ServerTranslationCandidate>
{
    public void Configure(EntityTypeBuilder<ServerTranslationCandidate> b)
    {
        b.ToTable("ServerTranslationCandidates");
        b.HasKey(x => x.Id);
        b.Property(x => x.TextHash).IsRequired().HasMaxLength(128);
        b.Property(x => x.SourceHashAtImport).IsRequired().HasMaxLength(128);
        b.Property(x => x.Quality).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.CommitHash).IsRequired().HasMaxLength(64);
        b.Property(x => x.RelativeFilePath).IsRequired().HasMaxLength(1024);
        b.HasOne(x => x.Entry).WithMany(e => e.Candidates).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Repository).WithMany(r => r.Candidates).HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.LastSeenScan).WithMany().HasForeignKey(x => x.LastSeenScanId).OnDelete(DeleteBehavior.SetNull);
        // Один поточний рядок на пару (запис, репозиторій).
        b.HasIndex(x => new { x.EntryId, x.RepositoryId }).IsUnique();
        b.HasIndex(x => x.TextHash);
        b.HasIndex(x => new { x.Quality, x.IsCurrent });
    }
}

internal sealed class TranslationTagConfiguration : IEntityTypeConfiguration<TranslationTag>
{
    public void Configure(EntityTypeBuilder<TranslationTag> b)
    {
        b.ToTable("TranslationTags");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).IsRequired().HasMaxLength(64);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class LocalizationEntryTagConfiguration : IEntityTypeConfiguration<LocalizationEntryTag>
{
    public void Configure(EntityTypeBuilder<LocalizationEntryTag> b)
    {
        b.ToTable("LocalizationEntryTags");
        b.HasKey(x => new { x.EntryId, x.TagId });
        b.Property(x => x.AddedBy).HasMaxLength(32);
        b.HasOne(x => x.Entry).WithMany(e => e.Tags).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Tag).WithMany(t => t.Entries).HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TagId);
    }
}

internal sealed class PollConfiguration : IEntityTypeConfiguration<PollEntity>
{
    public void Configure(EntityTypeBuilder<PollEntity> b)
    {
        b.ToTable("Polls");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Title).IsRequired().HasMaxLength(300);
        b.Property(x => x.SubjectKey).HasMaxLength(512);
        b.Property(x => x.TemplateName).HasMaxLength(128);
        b.Property(x => x.CreatedBy).IsRequired().HasMaxLength(64);
        b.Property(x => x.OptionsJson).IsRequired();
        b.Property(x => x.PolicyJson).IsRequired();
        b.Property(x => x.Status).IsRequired().HasMaxLength(16);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.SubjectKey);
    }
}

internal sealed class PollBallotConfiguration : IEntityTypeConfiguration<PollBallotEntity>
{
    public void Configure(EntityTypeBuilder<PollBallotEntity> b)
    {
        b.ToTable("PollBallots");
        b.HasKey(x => x.Id);
        b.Property(x => x.VoterId).IsRequired().HasMaxLength(64);
        b.Property(x => x.OptionIdsJson).IsRequired();
        b.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.PollId, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.PollId, x.VoterId });
    }
}

internal sealed class PollResultConfiguration : IEntityTypeConfiguration<PollResultEntity>
{
    public void Configure(EntityTypeBuilder<PollResultEntity> b)
    {
        b.ToTable("PollResults");
        b.HasKey(x => x.Id);
        b.Property(x => x.ResultJson).IsRequired();
        b.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.PollId, x.Sequence }).IsUnique();
    }
}

internal sealed class PollMetadataConfiguration : IEntityTypeConfiguration<PollMetadataEntity>
{
    public void Configure(EntityTypeBuilder<PollMetadataEntity> b)
    {
        b.ToTable("PollMetadata");
        b.HasKey(x => new { x.PollId, x.Key });
        b.Property(x => x.Key).IsRequired().HasMaxLength(128);
        b.Property(x => x.Value).IsRequired();
        b.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TranslationDecisionConfiguration : IEntityTypeConfiguration<TranslationDecisionEntity>
{
    public void Configure(EntityTypeBuilder<TranslationDecisionEntity> b)
    {
        b.ToTable("TranslationDecisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.DecisionId).IsRequired().HasMaxLength(64);
        b.Property(x => x.EntryKey).IsRequired().HasMaxLength(512);
        b.Property(x => x.CandidateId).IsRequired().HasMaxLength(128);
        b.Property(x => x.Text).IsRequired();
        b.Property(x => x.SourceHash).IsRequired().HasMaxLength(128);
        b.Property(x => x.Kind).IsRequired().HasMaxLength(16);
        b.Property(x => x.DecidedBy).HasMaxLength(64);
        b.Property(x => x.Comment).HasMaxLength(2000);
        b.HasIndex(x => x.DecisionId).IsUnique();
        b.HasIndex(x => x.EntryKey);
    }
}

internal sealed class ProgressSnapshotConfiguration : IEntityTypeConfiguration<ProgressSnapshotEntity>
{
    public void Configure(EntityTypeBuilder<ProgressSnapshotEntity> b)
    {
        b.ToTable("ProgressSnapshots");
        b.HasKey(x => x.Id);
        b.Property(x => x.ProgressPercent).HasPrecision(5, 1);
        b.Property(x => x.CommitHash).HasMaxLength(64);
        b.HasIndex(x => x.TakenAt);
    }
}

internal sealed class EntryShowConfiguration : IEntityTypeConfiguration<EntryShowEntity>
{
    public void Configure(EntityTypeBuilder<EntryShowEntity> b)
    {
        b.ToTable("EntryShows");
        b.HasKey(x => x.EntryKey);
        b.Property(x => x.EntryKey).HasMaxLength(512);
        b.HasIndex(x => x.LastShownAt);
    }
}

internal sealed class CandidateRejectionConfiguration : IEntityTypeConfiguration<CandidateRejectionEntity>
{
    public void Configure(EntityTypeBuilder<CandidateRejectionEntity> b)
    {
        b.ToTable("CandidateRejections");
        b.HasKey(x => x.Id);
        b.Property(x => x.EntryKey).IsRequired().HasMaxLength(512);
        b.Property(x => x.CandidateId).IsRequired().HasMaxLength(128);
        b.Property(x => x.RejectedBy).IsRequired().HasMaxLength(64);
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.HasIndex(x => new { x.EntryKey, x.CandidateId }).IsUnique();
    }
}

internal sealed class BotSettingConfiguration : IEntityTypeConfiguration<BotSettingEntity>
{
    public void Configure(EntityTypeBuilder<BotSettingEntity> b)
    {
        b.ToTable("BotSettings");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(128);
        b.Property(x => x.Value).IsRequired().HasMaxLength(4000);
        b.Property(x => x.UpdatedBy).HasMaxLength(64);
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLogEntity>
{
    public void Configure(EntityTypeBuilder<AuditLogEntity> b)
    {
        b.ToTable("AuditLog");
        b.HasKey(x => x.Id);
        b.Property(x => x.ActorId).IsRequired().HasMaxLength(64);
        b.Property(x => x.Action).IsRequired().HasMaxLength(64);
        b.Property(x => x.EntryKey).HasMaxLength(512);
        b.Property(x => x.Details).HasMaxLength(2000);
        b.HasIndex(x => x.OccurredAt);
        b.HasIndex(x => x.EntryKey);
    }
}

internal sealed class TranslationProposalConfiguration : IEntityTypeConfiguration<TranslationProposalEntity>
{
    public void Configure(EntityTypeBuilder<TranslationProposalEntity> b)
    {
        b.ToTable("TranslationProposals");
        b.HasKey(x => x.Id);
        b.Property(x => x.ProposalId).IsRequired().HasMaxLength(64);
        b.Property(x => x.EntryKey).IsRequired().HasMaxLength(512);
        b.Property(x => x.Text).IsRequired();
        b.Property(x => x.SourceHash).IsRequired().HasMaxLength(128);
        b.Property(x => x.AuthorId).IsRequired().HasMaxLength(64);
        b.Property(x => x.Status).IsRequired().HasMaxLength(16);
        b.Property(x => x.WarningsJson).IsRequired();
        b.HasIndex(x => x.ProposalId).IsUnique();
        b.HasIndex(x => new { x.EntryKey, x.Status });
    }
}
