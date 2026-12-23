using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database;

/// <summary>
/// Контекст бази даних.
/// Голосування (Polls*) — журнал для відновлення бота після перезапуску. Рішення по записах, пропозиції,
/// снапшоти прогресу, час останнього показу, відхилення кандидатів, налаштування бота й аудит.
/// Усі часові мітки зберігаються в UTC (Npgsql вимагає зсув 0 для timestamptz).
/// </summary>
public class LocalizationDbContext : DbContext
{
    public LocalizationDbContext(DbContextOptions<LocalizationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<RepositoryScan> RepositoryScans => Set<RepositoryScan>();
    public DbSet<LocalizationEntry> LocalizationEntries => Set<LocalizationEntry>();
    public DbSet<EntrySourceRevision> EntrySourceRevisions => Set<EntrySourceRevision>();
    public DbSet<ServerTranslationCandidate> ServerTranslationCandidates => Set<ServerTranslationCandidate>();
    public DbSet<TranslationTag> TranslationTags => Set<TranslationTag>();
    public DbSet<LocalizationEntryTag> LocalizationEntryTags => Set<LocalizationEntryTag>();
    public DbSet<PollEntity> Polls => Set<PollEntity>();
    public DbSet<PollBallotEntity> PollBallots => Set<PollBallotEntity>();
    public DbSet<PollResultEntity> PollResults => Set<PollResultEntity>();
    public DbSet<PollMetadataEntity> PollMetadata => Set<PollMetadataEntity>();
    public DbSet<TranslationDecisionEntity> TranslationDecisions => Set<TranslationDecisionEntity>();
    public DbSet<ProgressSnapshotEntity> ProgressSnapshots => Set<ProgressSnapshotEntity>();
    public DbSet<TranslationProposalEntity> TranslationProposals => Set<TranslationProposalEntity>();
    public DbSet<EntryShowEntity> EntryShows => Set<EntryShowEntity>();
    public DbSet<CandidateRejectionEntity> CandidateRejections => Set<CandidateRejectionEntity>();
    public DbSet<BotSettingEntity> BotSettings => Set<BotSettingEntity>();
    public DbSet<AuditLogEntity> AuditLog => Set<AuditLogEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LocalizationDbContext).Assembly);
    }
}
