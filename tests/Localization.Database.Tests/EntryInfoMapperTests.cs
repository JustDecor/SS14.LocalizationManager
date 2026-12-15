using Localization.Database.Entities;
using Localization.Database.Translation;
using Localization.Manager.Translation;

namespace Localization.Database.Tests;

public class EntryInfoMapperTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static LocalizationEntry Entry(string hash = "H1", bool current = true) => new()
    {
        Id = 1, EntryKey = "Message:hello", SourceText = "Hello", SourceHash = hash, IsCurrent = current, CreatedAt = T0,
    };

    private static ServerTranslationCandidate Cand(long id, string hash, CandidateQuality quality = CandidateQuality.Usable,
        bool current = true, string repo = "Floof") => new()
    {
        Id = id, Text = "Привіт", Quality = quality, SourceHashAtImport = hash, IsCurrent = current,
        Repository = new Repository { Name = repo }, FirstSeenAt = T0.AddDays(1),
    };

    [Fact]
    public void Map_UsableCandidateWithMatchingHash_IsSuitableRepositoryCandidate()
    {
        LocalizationEntry e = Entry();
        e.Candidates.Add(Cand(5, "H1"));

        EntryInfo info = EntryInfoMapper.Map(e);

        CandidateInfo c = Assert.Single(info.Candidates);
        Assert.True(c.IsSuitable);
        Assert.Equal(CandidateOrigin.Repository, c.Origin);
        Assert.Equal("Floof", c.SourceName);
        Assert.Equal("repo:5", c.Id);
        Assert.Equal(EntryState.CandidatesAvailable, EntryStateResolver.Resolve(info));
    }

    [Fact]
    public void Map_StaleOrBadQualityCandidates_AreNotSuitable_AndNonCurrentAreDropped()
    {
        LocalizationEntry e = Entry();
        e.Candidates.Add(Cand(1, "OLD"));
        e.Candidates.Add(Cand(2, "H1", CandidateQuality.StructureErrors));
        e.Candidates.Add(Cand(3, "H1", current: false));

        EntryInfo info = EntryInfoMapper.Map(e);

        Assert.Equal(2, info.Candidates.Count);
        Assert.True(info.Candidates.All(c => !c.IsSuitable));
        Assert.Equal(EntryState.Untranslated, EntryStateResolver.Resolve(info));
    }

    [Fact]
    public void Map_Approval_IsCurrentOnlyWhenSourceHashUnchanged()
    {
        LocalizationEntry e = Entry("H2");

        EntryInfo stale = EntryInfoMapper.Map(e, new EntryOverlay(Approval: new ApprovalInfo("x", "Привіт", "H1")));
        EntryInfo fresh = EntryInfoMapper.Map(e, new EntryOverlay(Approval: new ApprovalInfo("x", "Привіт", "H2")));

        Assert.Equal(EntryState.Outdated, EntryStateResolver.Resolve(stale));
        Assert.Equal(EntryState.Approved, EntryStateResolver.Resolve(fresh));
    }

    [Fact]
    public void Map_OverlayExtraCandidatesAndFlags_ArePassedThrough()
    {
        var user = new CandidateInfo("u1", "Вітаю", CandidateOrigin.User, null, CandidateStatus.Active, true, T0);
        EntryInfo info = EntryInfoMapper.Map(Entry(), new EntryOverlay(
            ExtraCandidates: new[] { user }, HasActiveVoting: true, LastShownAt: T0.AddDays(2)));

        Assert.Contains(info.Candidates, c => c.Id == "u1");
        Assert.True(info.HasActiveVoting);
        Assert.Equal(T0.AddDays(2), info.LastShownAt);
    }

    [Fact]
    public void Map_TagsAndLength_AreCopied_StateChangedIsLatestEvent()
    {
        LocalizationEntry e = Entry();
        e.Tags.Add(new LocalizationEntryTag { Tag = new TranslationTag { Name = "ManualReview" } });
        e.Revisions.Add(new EntrySourceRevision { RecordedAt = T0.AddDays(5) });
        e.Candidates.Add(Cand(1, "H1"));

        EntryInfo info = EntryInfoMapper.Map(e);

        Assert.Equal(new[] { "ManualReview" }, info.Tags.ToArray());
        Assert.Equal(5, info.SourceTextLength);
        Assert.Equal(T0.AddDays(5), info.StateChangedAt);
    }

    [Fact]
    public void MapCurrent_SkipsEntriesRemovedFromSource()
    {
        var list = new[] { Entry(current: true), Entry(current: false) };
        Assert.Single(EntryInfoMapper.MapCurrent(list));
    }
}
