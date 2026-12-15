using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

public sealed class ConstraintTests
{
    [Fact]
    public void Entry_key_must_be_unique()
    {
        using var db = new TestDb();
        using LocalizationDbContext ctx = db.CreateContext();
        ctx.LocalizationEntries.Add(TestDb.NewEntry("Message:a"));
        ctx.SaveChanges();

        using LocalizationDbContext second = db.CreateContext();
        second.LocalizationEntries.Add(TestDb.NewEntry("Message:a"));
        Assert.Throws<DbUpdateException>(() => second.SaveChanges());
    }

    [Fact]
    public void Repository_name_must_be_unique()
    {
        using var db = new TestDb();
        using LocalizationDbContext ctx = db.CreateContext();
        ctx.Repositories.Add(TestDb.NewRepository("same"));
        ctx.SaveChanges();

        using LocalizationDbContext second = db.CreateContext();
        second.Repositories.Add(TestDb.NewRepository("same", RepositoryRole.TranslationSource));
        Assert.Throws<DbUpdateException>(() => second.SaveChanges());
    }

    [Fact]
    public void One_candidate_per_entry_and_repository()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Repository repository = TestDb.NewRepository("src", RepositoryRole.TranslationSource);
            LocalizationEntry entry = TestDb.NewEntry();
            ctx.Add(TestDb.NewCandidate(entry, repository));
            ctx.SaveChanges();
        }

        using LocalizationDbContext second = db.CreateContext();
        LocalizationEntry existingEntry = second.LocalizationEntries.Single();
        Repository existingRepository = second.Repositories.Single();
        second.Add(TestDb.NewCandidate(existingEntry, existingRepository));
        Assert.Throws<DbUpdateException>(() => second.SaveChanges());
    }

    [Fact]
    public void Same_entry_may_have_candidates_from_different_repositories_with_same_text()
    {
        using var db = new TestDb();
        using LocalizationDbContext ctx = db.CreateContext();
        LocalizationEntry entry = TestDb.NewEntry();
        ctx.Add(TestDb.NewCandidate(entry, TestDb.NewRepository("one", RepositoryRole.TranslationSource)));
        ctx.Add(TestDb.NewCandidate(entry, TestDb.NewRepository("two", RepositoryRole.TranslationSource)));
        ctx.SaveChanges();

        Assert.Equal(2, ctx.ServerTranslationCandidates.Count());
        Assert.Single(ctx.ServerTranslationCandidates.Select(c => c.TextHash).Distinct());
    }

    [Fact]
    public void Tag_name_is_unique_and_entry_tag_pair_is_unique()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            var tag = new TranslationTag { Name = "Multiline", IsAutomatic = true };
            LocalizationEntry entry = TestDb.NewEntry();
            ctx.Add(new LocalizationEntryTag { Entry = entry, Tag = tag, AddedAt = TestDb.Now });
            ctx.SaveChanges();
        }

        using (LocalizationDbContext ctx = db.CreateContext())
        {
            ctx.TranslationTags.Add(new TranslationTag { Name = "Multiline" });
            Assert.Throws<DbUpdateException>(() => ctx.SaveChanges());
        }

        using (LocalizationDbContext ctx = db.CreateContext())
        {
            LocalizationEntry entry = ctx.LocalizationEntries.Single();
            TranslationTag tag = ctx.TranslationTags.Single();
            ctx.LocalizationEntryTags.Add(new LocalizationEntryTag { EntryId = entry.Id, TagId = tag.Id, AddedAt = TestDb.Now });
            Assert.Throws<DbUpdateException>(() => ctx.SaveChanges());
        }
    }
}
