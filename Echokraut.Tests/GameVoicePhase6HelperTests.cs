using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional.GameVoice;
using Echokraut.Services;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Services;
using Moq;
using Xunit;

namespace Echokraut.Tests;

/// <summary>Story progress table (§11.4): ScenarioTree rows → patches, tokens → patches, reached.</summary>
public sealed class StoryProgressTableTests
{
    // A slice of the real ScenarioTree (2026-11-15): T_VER key, first quest, sort key.
    private static readonly ScenarioTreeRow[] Rows =
    {
        new(65575, "T_VER200_01_Gri_01", 10),
        new(65564, "T_VER200_01_Gri_03", 30),
        new(65588, "T_VER240_01_01", 7010),
        new(65899, "T_VER250_01_01", 8010),
        new(65906, "T_VER250_01_09", 8090),     // first quest of 2.55 (merged into T_VER250)
        new(69893, "T_VER600_01_01", 36710),
        new(70062, "T_VER610_01_01", 37900),
        new(70063, "T_VER610_01_02", 37910),
        new(70280, "T_VER650_01_01", 38300),
        new(70287, "T_VER655_01_01", 38370),
        new(70396, "T_VER700_01_01", 38400),
    };

    private static uint Previous(uint q) => q == 70062 ? 70000u : q - 1;

    private static StoryProgressTable Table() => StoryProgressTable.Build(Rows, Previous);

    [Fact]
    public void Build_TakesTheFirstQuestPerPatch_InStoryOrder()
    {
        var t = Table();
        Assert.Equal(new[] { "T_VER200", "T_VER240", "T_VER250", "T_VER255", "T_VER600", "T_VER610", "T_VER650", "T_VER655", "T_VER700" },
            t.Patches.Select(p => p.Key));
        var p610 = t.Patches.Single(p => p.Key == "T_VER610");
        Assert.Equal(70062u, p610.FirstQuest);
        Assert.Equal(70000u, p610.GateQuest);
    }

    [Theory]
    [InlineData("06100", "T_VER610")]   // 6.1 MSQ
    [InlineData("06101", "T_VER610")]   // 6.1 side content
    [InlineData("06006", "T_VER600")]   // 6.0 part 6
    [InlineData("06505", "T_VER655")]   // 6.55
    [InlineData("06500", "T_VER650")]
    [InlineData("02505", "T_VER255")]   // 2.55 from the merged-patch table
    [InlineData("07000", "T_VER700")]
    [InlineData("06010", "T_VER600")]   // the plan's old "6.1" example: it is 6.0 (part 10), the trap the research found
    public void TokenMapsToItsPatch(string token, string key)
    {
        Assert.True(Table().TryKeyForToken(token, out var k));
        Assert.Equal(key, k);
    }

    [Theory]
    [InlineData("08000")] // future patch
    [InlineData("abc")]
    [InlineData(null)]
    public void UnknownTokens_AreNotPlaced(string? token) => Assert.False(Table().TryKeyForToken(token, out _));

    [Fact]
    public void HighestReached_BinarySearch_GateOrFirstQuest()
    {
        var t = Table();
        var done = new HashSet<uint> { 65575, 65588, 65899, 65905, 69892, 69893, 70000 }; // gate of 6.1 done
        Assert.Equal("T_VER610", t.HighestReached(done.Contains));
        Assert.Equal("", t.HighestReached(_ => false));
        Assert.Equal("T_VER700", t.HighestReached(_ => true));
    }

    [Fact]
    public void IsReached_ComparesStoryOrder()
    {
        var t = Table();
        Assert.True(t.IsReached("06100", "T_VER610"));
        Assert.True(t.IsReached("06006", "T_VER610"));
        Assert.False(t.IsReached("06505", "T_VER610"));
        Assert.False(t.IsReached("06100", ""));          // before the first voiced patch
        Assert.False(t.IsReached("08000", "T_VER700"));  // unknown boundary = not reached
        Assert.True(t.Compare("T_VER700", "T_VER610") > 0);
    }

    [Theory]
    [InlineData(70062u, "T_VER610")]  // first quest of 6.1
    [InlineData(70063u, "T_VER610")]  // later 6.1 MSQ quest
    [InlineData(65906u, "T_VER255")]  // merged 2.55 quest lands in 2.55, not 2.5
    [InlineData(69893u, "T_VER600")]
    public void KeyForQuest_MainScenario(uint quest, string key)
    {
        var t = Table();
        Assert.True(t.IsMainScenario(quest));
        Assert.Equal(key, t.KeyForQuest(quest, _ => 0));
    }

    [Fact]
    public void KeyForQuest_SideQuest_FollowsItsPreviousQuests()
    {
        // side quest 69901 → 69900 → 69893 (6.0 MSQ); its id lies before 6.1 too → 6.0, whenever it is played
        var previous = new Dictionary<uint, uint> { [69901] = 69900, [69900] = 69893 };
        var t = Table();
        Assert.False(t.IsMainScenario(69901));
        Assert.Equal("T_VER600", t.KeyForQuest(69901, q => previous.GetValueOrDefault(q)));
        Assert.Equal("T_VER600", t.KeyForQuest(69950, q => q == 69950 ? 69951u : 69950u)); // cycle ends, id decides
    }

    [Fact]
    public void KeyForQuest_SideQuestAddedLater_CountsWhereItUnlocks_IdOnlyWithoutChain()
    {
        // created after the first 6.1 quests (id > 70063) but playable after the 6.0 MSQ quest → 6.0
        var t = Table();
        Assert.Equal("T_VER600", t.KeyForQuest(70100, q => q == 70100 ? 69893u : 0u));
        Assert.Equal("T_VER610", t.KeyForQuest(70100, _ => 0));  // no chain: the id decides
        Assert.Equal("T_VER200", t.KeyForQuest(65570, _ => 0));  // lowest ids: ARR
        Assert.Null(t.KeyForQuest(65000, _ => 0));               // below every MSQ id, no chain
    }
}

/// <summary>Story patch of a line (§11.4): accepted quest, any MSQ quest, accepted MSQ, progress.</summary>
public sealed class StoryContextResolverTests
{
    private static readonly AcceptedQuest Msq700 = new(70396, "T_VER700", true);
    private static readonly AcceptedQuest Side600 = new(90002, "T_VER600", false);
    private static readonly AcceptedQuest Msq600 = new(69893, "T_VER600", true);

    private static readonly Dictionary<uint, IReadOnlySet<string>> Texts = new()
    {
        [70396] = StoryContextResolver.Shingles("The new continent awaits, and Tural is calling us onward to its golden cities"),
        [90002] = StoryContextResolver.Shingles("I have studied the aetherial currents of this land for many years, friend"),
        // sheet text of the 6.0 quest: the player-name macro is gone after ExtractText
        [69893] = StoryContextResolver.Shingles("If they were indeed made thralls, it seems safe to assume that these entities are of a kind with the Ascians, ."),
    };

    private static StoryContext? Resolve(string? line, AcceptedQuest[] accepted, params AcceptedQuest[] mainScenario) =>
        StoryContextResolver.Resolve(line, accepted, q => Texts.TryGetValue(q, out var w) ? w : new HashSet<string>(),
            mainScenario, "T_VER700");

    [Fact]
    public void LineOfAnAcceptedSideQuest_TakesThatQuestsPatch()
    {
        // the resolved macro (", Alisaie") breaks only the triples around it
        var ctx = Resolve("I have studied the aetherial currents of this land for many years, Alisaie.", new[] { Msq700, Side600 });
        Assert.Equal(new StoryContext("T_VER600", StoryContextSource.LineQuest, 90002), ctx);
    }

    [Fact]
    public void LineBeforeAcceptingAnMsqQuest_IsFoundInTheMainScenario()
    {
        // New Game+ chapter start: the quest is not accepted yet (sequence 0), only side quests are
        var ctx = Resolve("If they were indeed made thralls, it seems safe to assume that these entities are of a kind with the Ascians, Ren.",
            new[] { Side600 with { PatchKey = "T_VER700" } }, Msq700, Msq600);
        Assert.Equal(new StoryContext("T_VER600", StoryContextSource.LineQuestNotAccepted, 69893), ctx);
    }

    [Fact]
    public void AcceptedQuest_WinsOverTheMainScenarioSearch() =>
        Assert.Equal(StoryContextSource.LineQuest,
            Resolve("I have studied the aetherial currents of this land for many years", new[] { Side600 }, Msq700, Msq600)!.Source);

    [Fact]
    public void UnmatchedLine_TakesTheAcceptedMainScenarioQuest() =>
        Assert.Equal(new StoryContext("T_VER700", StoryContextSource.AcceptedMainScenario, 70396),
            Resolve("Something nobody wrote in any quest at all", new[] { Side600, Msq700 }, Msq600));

    [Fact]
    public void SharedCommonWords_DoNotMatch() =>
        // every single word occurs in the 6.0 text, but no triple of them does
        Assert.Equal(StoryContextSource.Progress,
            Resolve("the Ascians are safe, it seems, if they made a kind of thralls", Array.Empty<AcceptedQuest>(), Msq600)!.Source);

    [Fact]
    public void NewGamePlus_AcceptedReplayedQuest_IsLowerThanProgress() =>
        Assert.Equal("T_VER600", Resolve(null, new[] { Msq600 })!.PatchKey);

    [Fact]
    public void NoQuest_FallsBackToProgress_OrUnknown()
    {
        Assert.Equal(new StoryContext("T_VER700", StoryContextSource.Progress), Resolve("Hello there my friend", Array.Empty<AcceptedQuest>()));
        Assert.Null(StoryContextResolver.Resolve("x", Array.Empty<AcceptedQuest>(), _ => new HashSet<string>(), Array.Empty<AcceptedQuest>(), null));
    }

    [Fact]
    public void ShortLine_DoesNotGuessAQuest() =>
        Assert.Equal(StoryContextSource.AcceptedMainScenario, Resolve("many years, friend", new[] { Side600, Msq700 })!.Source);

    [Fact]
    public void Shingles_WordTriples_AndJapaneseCharacterTriples()
    {
        Assert.Equal(new[] { "the land of", "land of old" }.ToHashSet(), StoryContextResolver.Shingles("The land, of old!"));
        Assert.Equal(new[] { "こんに", "んにち", "にちは" }.ToHashSet(), StoryContextResolver.Shingles("こんにちは"));
        Assert.Empty(StoryContextResolver.Shingles("two words"));
    }
}

/// <summary>Epoch choice by progress (§11.4).</summary>
public sealed class GameVoiceEpochsTests
{
    [Fact]
    public void StartTokens() =>
        Assert.Equal(new string?[] { null, null, "06100", "06100" },
            new[] { "", "Pre06100", "Post06100", "From06100" }.Select(GameVoiceEpochs.StartToken));

    [Fact]
    public void UnknownProgress_TakesTheNewest() =>
        Assert.Equal("From07000", GameVoiceEpochs.Choose(new[] { "From07000", "Pre06100", "From06100" }, null));

    [Theory]
    [InlineData("06006", "Pre06100")]
    [InlineData("06100", "From06100")]
    [InlineData("06500", "From06100")]
    [InlineData("07000", "From07000")]
    public void LatestReachedEpoch(string reached, string expected) =>
        Assert.Equal(expected, GameVoiceEpochs.Choose(new[] { "Pre06100", "From06100", "From07000" },
            t => string.CompareOrdinal(t, reached) <= 0));

    [Fact]
    public void NoSplit_IsTheOnlyEpoch() => Assert.Equal("", GameVoiceEpochs.Choose(new[] { "" }, _ => false));

    [Fact]
    public void OnlyALaterEpochHasClips_StillSpeaks() =>
        Assert.Equal("Post06100", GameVoiceEpochs.Choose(new[] { "Post06100" }, _ => false));
}

/// <summary>Voice-change detection (§11.3) on synthetic vectors — never real game data.</summary>
public sealed class SpeakerChangeDetectorTests
{
    private static readonly Random Rng = new(42);

    /// <summary>A voice = a direction; each clip = voice + noise.</summary>
    private static float[] Clip(int voice, double noise = 0.25)
    {
        var v = new float[16];
        v[voice] = 1f;
        v[15] = 3f; // shared component every encoder has (why centring matters)
        for (var i = 0; i < v.Length; i++) v[i] += (float)((Rng.NextDouble() - 0.5) * noise);
        return v;
    }

    private static List<SpeakerSample> Token(params (string Patch, int Voice)[] patches) =>
        patches.SelectMany(p => Enumerable.Range(0, 3).Select(_ => new SpeakerSample(p.Patch, Clip(p.Voice)))).ToList();

    private static float[] RunMean(params List<SpeakerSample>[] tokens) =>
        SpeakerChangeDetector.Mean(tokens.SelectMany(t => t).Select(s => s.Vector));

    [Fact]
    public void FindsTheBoundary()
    {
        var yshtola = Token(("05000", 1), ("05100", 1), ("06000", 1), ("06100", 2), ("06200", 2), ("06300", 2));
        var others = Token(("05000", 5), ("06000", 6), ("07000", 7));
        var found = SpeakerChangeDetector.Detect(yshtola, RunMean(yshtola, others), SpeakerChangeDetector.ThresholdFor("xtts-v2-speaker"));
        var s = Assert.Single(found);
        Assert.Equal("06100", s.BoundaryToken);
        Assert.Equal((3, 3), (s.PatchesBefore, s.PatchesAfter));
    }

    [Fact]
    public void SteadyVoice_NoBoundary()
    {
        var alphinaud = Token(("02200", 3), ("03000", 3), ("04000", 3), ("05000", 3), ("06000", 3), ("07000", 3));
        var others = Token(("05000", 5), ("06000", 6));
        Assert.Empty(SpeakerChangeDetector.Detect(alphinaud, RunMean(alphinaud, others), 0.32));
    }

    [Fact]
    public void OnlyTheLastPatchDiffers_IsNotABoundary()
    {
        // The measured false positive: the newest session alone sounds "different".
        var t = Token(("05000", 3), ("06000", 3), ("07000", 3), ("07500", 4));
        Assert.Empty(SpeakerChangeDetector.Detect(t, RunMean(t, Token(("05000", 5))), 0.32));
    }

    [Fact]
    public void TwoChanges_AreBothFound()
    {
        var t = Token(("03000", 1), ("03100", 1), ("04000", 2), ("04100", 2), ("05000", 3), ("05100", 3));
        var found = SpeakerChangeDetector.Detect(t, RunMean(t, Token(("05000", 6))), 0.32);
        Assert.Equal(new[] { "04000", "05000" }, found.Select(f => f.BoundaryToken));
    }

    [Fact]
    public void TooFewPatches_NoBoundary()
    {
        var t = Token(("03000", 1), ("05000", 2), ("05100", 2));
        Assert.Empty(SpeakerChangeDetector.Detect(t, RunMean(t), 0.0));
    }

    [Fact]
    public void Thresholds_AreStrictForUnknownEncoders()
    {
        Assert.True(SpeakerChangeDetector.IsCalibrated("xtts-v2-speaker"));
        Assert.False(SpeakerChangeDetector.IsCalibrated("qwen-1.7b-xvector"));
        Assert.True(SpeakerChangeDetector.ThresholdFor("qwen-1.7b-xvector") > SpeakerChangeDetector.ThresholdFor("xtts-v2-speaker"));
    }
}

/// <summary>Suggestions for unmatched tokens (§11.5 report).</summary>
public sealed class GameVoiceMatchSuggesterTests
{
    private static readonly string[] Names = { "Sphene", "Vrtra", "Y'shtola", "Thancred", "G'raha Tia", "Count Edmont de Fortemps" };

    [Theory]
    [InlineData("NEWSPHENE", "Sphene")]
    [InlineData("VRITRA", "Vrtra")]
    [InlineData("EDMONT", "Count Edmont de Fortemps")]
    [InlineData("YSHTOLA", "Y'shtola")]
    public void BestSuggestion(string token, string expected) =>
        Assert.Equal(expected, GameVoiceMatchSuggester.Suggest(token, Names).First().NpcName);

    [Fact]
    public void Unrelated_NoSuggestion() => Assert.Empty(GameVoiceMatchSuggester.Suggest("MYSTERYVOICE", Names));

    [Fact]
    public void Similarity_IsLevenshteinBased()
    {
        Assert.Equal(1.0, GameVoiceMatchSuggester.Similarity("abc", "abc"));
        Assert.Equal(0.6, GameVoiceMatchSuggester.Similarity("vritr", "vrtra"), 3); // 2 edits / 5
    }
}

/// <summary>Layering + repo export of the central mapping files (§11.5).</summary>
public sealed class GameVoiceMappingServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ek-gvm-" + Guid.NewGuid().ToString("N"));
    private readonly ILogService _log = new Mock<ILogService>().Object;

    public GameVoiceMappingServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private const string RemoteAliases =
        "{ \"version\": 1, \"aliases\": [ { \"ShortName\": \"ICEHEART\", \"NpcName\": \"Remote Ysayle\" }, { \"ShortName\": \"NEWONE\", \"NpcName\": \"Somebody\" } ] }";

    private const string RemoteSplits =
        "{ \"version\": 2, \"splits\": [ { \"npcName\": \"Y'shtola\", \"language\": \"DE\", \"boundaryPatches\": [\"06100\"] } ] }";

    private GameVoiceMappingService Create(Func<string, CancellationToken, Task<string>>? fetch, string? aliasesUrl = "a", string? splitsUrl = "s") =>
        new(_log, _dir, aliasesUrl, splitsUrl, fetch);

    private static string OwnerOf(GameVoiceMappingService m, string token) =>
        m.Aliases.Single(a => a.ShortName == token).NpcName!;

    [Fact]
    public async Task Order_EmbeddedThenRemoteThenLocal()
    {
        File.WriteAllText(Path.Combine(_dir, GameVoiceMappingService.AliasOverrideFile),
            "{ \"version\": 1, \"aliases\": [ { \"ShortName\": \"NEWONE\", \"NpcName\": \"Local Wins\" } ] }");
        using var m = Create((url, _) => Task.FromResult(url == "a" ? RemoteAliases : RemoteSplits));
        var changed = 0;
        m.Changed += () => changed++;

        Assert.Equal("Ysayle", OwnerOf(m, "iceheart")); // embedded until the remote copy arrives
        await m.RemoteLoad;

        Assert.Equal("Remote Ysayle", OwnerOf(m, "iceheart"));
        Assert.Equal("Local Wins", OwnerOf(m, "newone"));
        Assert.True(m.Splits.HasSplit("Y'shtola", "DE"));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task RemoteFailure_KeepsTheEmbeddedCopy()
    {
        using var m = Create((_, _) => Task.FromException<string>(new HttpRequestExceptionStub()));
        await m.RemoteLoad;
        Assert.Equal("Ysayle", OwnerOf(m, "iceheart"));
    }

    [Fact]
    public void NoUrls_NoFetch()
    {
        var called = false;
        using var m = Create((_, _) => { called = true; return Task.FromResult(""); }, null, null);
        Assert.False(called);
        Assert.Contains(m.Aliases, a => a.ShortName == "mysteryvoice");
    }

    [Fact]
    public void SetLocalAlias_SavesRaisesAndWins_RemoveFallsBack()
    {
        using var m = Create(null);
        var changed = 0;
        m.Changed += () => changed++;

        m.SetLocalAlias(new GameVoiceAliasEntry { ShortName = "ICEHEART", Disabled = true });
        Assert.True(m.Aliases.Single(a => a.ShortName == "iceheart").Disabled);
        Assert.Contains("\"Disabled\": true", File.ReadAllText(Path.Combine(_dir, GameVoiceMappingService.AliasOverrideFile)));

        m.RemoveLocalAlias("iceheart");
        Assert.False(m.Aliases.Single(a => a.ShortName == "iceheart").Disabled);
        Assert.Equal(2, changed);
    }

    [Fact]
    public void ExportForRepo_SortedDeduplicatedInTheResourceFormat()
    {
        using var m = Create(null);
        m.SetLocalAlias(new GameVoiceAliasEntry { ShortName = "AAAFIRST", NpcName = "First" });
        m.SetLocalAlias(new GameVoiceAliasEntry { ShortName = "iceheart", NpcName = "Ysayle Dangoulain" });
        var path = Path.Combine(_dir, "harvest", "game_voice_aliases_for_repo.json");

        var count = m.ExportAliasesForRepo(path);

        var file = System.Text.Json.JsonSerializer.Deserialize<GameVoiceAliasFile>(File.ReadAllText(path))!;
        Assert.Equal(count, file.Aliases.Count);
        Assert.Equal(1, file.Version);
        Assert.Equal("aaafirst", file.Aliases[0].ShortName);
        Assert.Equal(file.Aliases.Select(a => a.ShortName).OrderBy(x => x, StringComparer.Ordinal), file.Aliases.Select(a => a.ShortName));
        Assert.Single(file.Aliases, a => a.ShortName == "iceheart");
        Assert.Equal("Ysayle Dangoulain", file.Aliases.Single(a => a.ShortName == "iceheart").NpcName);
        Assert.DoesNotContain("\"NpcId\"", File.ReadAllText(path));   // unset fields stay out, like the resource
        Assert.DoesNotContain("\"Disabled\"", File.ReadAllText(path));
    }

    [Fact]
    public void ShippedSplits_LoadWithoutWarnings_AndUseRealTokens()
    {
        var log = new Mock<ILogService>();
        using var m = new GameVoiceMappingService(log.Object, _dir, null, null, null);
        log.Verify(l => l.Warning(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EKEventId>()), Times.Never);
        Assert.True(m.Splits.HasSplit("Y'shtola", "DE"));
        Assert.Equal("Post06100", m.Splits.ResolveEpoch("Y'shtola", "DE", "vo_voiceman_06100_000010"));
        Assert.Equal("Pre06100", m.Splits.ResolveEpoch("Y'shtola", "DE", "vo_voiceman_06006_000010"));
    }

    private sealed class HttpRequestExceptionStub : Exception { }
}

/// <summary>Disabled / ambiguous tokens in the speaker map (§11.5).</summary>
public sealed class GameVoiceSpeakerMapPhase6Tests
{
    private static readonly Dictionary<uint, string> English = new()
    {
        [1] = "Y'shtola", [2] = "Alphinaud", [3] = "Alphinaud Leveilleur", [4] = "Thancred",
    };

    [Fact]
    public void DisabledAlias_OwnsNothing_LaterEntryWins()
    {
        var map = GameVoiceSpeakerMap.Build(new[] { "yshtola", "thancred" }, English, new[]
        {
            new GameVoiceAliasEntry { ShortName = "YSHTOLA", Disabled = true },
            new GameVoiceAliasEntry { ShortName = "THANCRED", Disabled = true },
            new GameVoiceAliasEntry { ShortName = "THANCRED", NpcName = "Thancred" },
        }, out _);
        Assert.Null(map.OwnerOf("yshtola"));
        Assert.Contains("yshtola", map.DisabledTokens);
        Assert.Equal("thancred", map.OwnerOf("thancred"));
    }

    [Fact]
    public void SharedFirstName_ExactFullNameWins_NotAmbiguous()
    {
        var map = GameVoiceSpeakerMap.Build(new[] { "alphinaud" }, English, null, out _);
        Assert.Equal("alphinaud", map.OwnerOf("alphinaud"));
        Assert.DoesNotContain("alphinaud", map.AmbiguousTokens);
    }
}

/// <summary>The "Assign game voices" walk through the batch report (§11.5).</summary>
public sealed class GameVoiceAssignmentSessionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ek-gva-" + Guid.NewGuid().ToString("N"));
    private readonly GameVoiceMappingService _mapping;

    public GameVoiceAssignmentSessionTests()
    {
        Directory.CreateDirectory(_dir);
        _mapping = new GameVoiceMappingService(new Mock<ILogService>().Object, _dir, null, null, null);
    }

    public void Dispose()
    {
        _mapping.Dispose();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static GameVoiceUnmatchedToken Entry(string token, params string[] suggestions) => new()
    {
        Token = token, Clips = 5, Samples = new List<string> { "a line" },
        Suggestions = suggestions.Select(s => new GameVoiceMatchCandidate(s, 0.9)).ToList(),
    };

    private static GameVoiceUnmatchedReport Report() => new()
    {
        Unmatched = { Entry("spheneyoung", "Sphene"), Entry("strangehooded"), Entry("iceheart", "Ysayle") },
        Ambiguous = { Entry("alphinaud", "Alphinaud Leveilleur") },
    };

    [Fact]
    public void AlreadyCoveredTokens_AreLeftOut()
    {
        // iceheart is in the embedded GameVoiceAliases.json.
        var s = new GameVoiceAssignmentSession(_mapping, Report());
        Assert.Equal(3, s.Count);
        Assert.Equal("spheneyoung", s.Current!.Token);
        Assert.Equal("Sphene", s.SuggestedName);
    }

    [Fact]
    public void Assign_Disable_Skip_Back_WriteTheLocalFile()
    {
        var s = new GameVoiceAssignmentSession(_mapping, Report(), () => new DateTime(2026, 11, 15));

        Assert.True(s.Assign("Sphene"));
        Assert.True(s.Disable());
        s.Back();
        Assert.Equal("strangehooded", s.Current!.Token);
        s.Skip();
        Assert.Equal("alphinaud", s.Current!.Token);
        Assert.False(s.Assign("  "));                 // empty name does nothing
        s.Skip();
        Assert.Null(s.Current);

        var local = _mapping.LocalAliases.ToDictionary(a => a.ShortName);
        Assert.Equal("Sphene", local["spheneyoung"].NpcName);
        Assert.Contains("2026-11-15", local["spheneyoung"].Comment);
        Assert.True(local["strangehooded"].Disabled);
        Assert.Equal((1, 1), (s.Assigned, s.Disabled));
    }

    [Fact]
    public void Load_MissingOrBrokenFile_IsNull()
    {
        Assert.Null(GameVoiceAssignmentSession.Load(Path.Combine(_dir, "nope.json")));
        var broken = Path.Combine(_dir, "broken.json");
        File.WriteAllText(broken, "{ not json");
        Assert.Null(GameVoiceAssignmentSession.Load(broken));
    }
}

/// <summary>Per-NPC override text field (§11.5).</summary>
public sealed class GameVoiceNpcOverrideTests
{
    [Fact]
    public void RoundTrip()
    {
        var d = new Dictionary<string, string>();
        Assert.Equal("", GameVoiceNpcOverride.Display(d, "DE|x"));
        Assert.True(GameVoiceNpcOverride.Apply(d, "DE|x", " -"));
        Assert.Equal("", d["DE|x"]);
        Assert.Equal("-", GameVoiceNpcOverride.Display(d, "DE|x"));
        Assert.True(GameVoiceNpcOverride.Apply(d, "DE|x", "Mystery Voice"));
        Assert.Equal("mysteryvoice", d["DE|x"]);
        Assert.Equal("MYSTERYVOICE", GameVoiceNpcOverride.Display(d, "DE|x"));
        Assert.False(GameVoiceNpcOverride.Apply(d, "DE|x", "MYSTERYVOICE"));
        Assert.True(GameVoiceNpcOverride.Apply(d, "DE|x", ""));
        Assert.Empty(d);
    }
}
