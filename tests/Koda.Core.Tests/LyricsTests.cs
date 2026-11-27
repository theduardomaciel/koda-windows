namespace Koda.Core.Tests;

/// <summary>
/// The lyrics parsers, against the same contract the sibling app's tests hold:
/// stamps, repeated lines, word timings, duets, and the shapes providers send.
/// </summary>
public class LyricsTests
{
    [Fact]
    public void ParsesStampsAndRepeatedLines()
    {
        var lines = Lyrics.ParseLrc("""
            [ar:Someone]
            [00:13.13] Yeah
            [00:27.16] I've been tryna call
            [01:02.50][02:10.00] Chorus
            not a lyric
            """);

        Assert.Equal(["Yeah", "I've been tryna call", "Chorus", "Chorus"], lines.Select(l => l.Text));
        Assert.Equal(13.13, lines[0].Time, 3);
        Assert.Equal(130, lines[3].Time, 3);
        Assert.Equal([0, 1, 2, 3], lines.Select(l => l.Id));
    }

    [Fact]
    public void FindsTheLineThatHasStarted()
    {
        var lines = Lyrics.ParseLrc("[00:10.00] a\n[00:20.00] b\n[00:30.00] c");

        Assert.Null(Lyrics.IndexOf(5, lines));
        Assert.Equal(0, Lyrics.IndexOf(10, lines));
        Assert.Equal(1, Lyrics.IndexOf(29.9, lines));
        Assert.Equal(2, Lyrics.IndexOf(500, lines));
    }

    [Fact]
    public void ReadsEnhancedLrc()
    {
        var lines = Lyrics.ParseLrc("[00:10.00]<00:10.00>Hello <00:10.50>world\n[00:20.00]Next");

        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal(["Hello", "world"], lines[0].Words.Select(w => w.Text));
        Assert.Equal(10.5, lines[0].Words[0].End, 3);
        Assert.Equal(20, lines[0].Words[1].End, 3);
        Assert.Empty(lines[1].Words);
    }

    [Fact]
    public void LineTimedLrcEndsWhereTheNextLineStarts()
    {
        // A line-timed line has no words to give it an end. Ending it where it starts
        // makes the panel read every gap as an instrumental, and hides the line.
        var lines = Lyrics.ParseLrc("[00:10.00] a\n[00:20.00] b");

        Assert.False(lines[0].IsWordTimed);
        Assert.Equal(20, lines[0].End ?? -1, 3);
        Assert.Null(lines[1].End);
    }

    [Fact]
    public void ReadsTtmlTimes()
    {
        Assert.Equal(27.395, LyricsFormats.TtmlTime("27.395")!.Value, 3);
        Assert.Equal(139.5, LyricsFormats.TtmlTime("2:19.5")!.Value, 3);
        Assert.Equal(3600, LyricsFormats.TtmlTime("1:00:00")!.Value, 3);
        Assert.Equal(0.5, LyricsFormats.TtmlTime("500ms")!.Value, 3);
        Assert.Equal(12, LyricsFormats.TtmlTime("12s")!.Value, 3);
        Assert.Null(LyricsFormats.TtmlTime("abc"));
    }

    [Fact]
    public void UnwrapsTtmlInsideJson()
    {
        var ttml = Fixtures.Text("lyrics-ttml.xml");
        var body = $"{{\"ttml\":{System.Text.Json.JsonSerializer.Serialize(ttml)}}}";

        var lyrics = LyricsClient.DecodeWrapped(System.Text.Encoding.UTF8.GetBytes(body));

        Assert.NotNull(lyrics);
        Assert.Equal(2, lyrics!.Quality);
    }

    [Fact]
    public void AlternatesDuetSingers()
    {
        const string ttml = """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><head><metadata>
            <ttm:agent type="person" xml:id="v1"/><ttm:agent type="person" xml:id="v2"/><ttm:agent type="group" xml:id="v1000"/>
            </metadata></head><body>
            <p begin="1.0" end="2.0" ttm:agent="v1">One</p>
            <p begin="3.0" end="4.0" ttm:agent="v2">Two</p>
            <p begin="5.0" end="6.0" ttm:agent="v1000">All</p>
            </body></tt>
            """;

        var lines = LyricsFormats.ParseTtml(ttml);

        Assert.NotNull(lines);
        Assert.Equal([LyricVoice.Lead, LyricVoice.Duet, LyricVoice.Together], lines!.Select(l => l.Voice));
        Assert.Equal(["One", "Two", "All"], lines.Select(l => l.Text));
        Assert.All(lines, l => Assert.False(l.IsWordTimed));
    }

    [Fact]
    public void ReadsQrc()
    {
        const string qrc = "[1000,2000]Hello (1000,400)world (1400,600)\n[3000,1000]Next (3000,1000)";

        var lyrics = LyricsFormats.ParseAny(qrc);

        Assert.NotNull(lyrics);
        var lines = lyrics!.Lines;
        Assert.Equal(2, lines.Count);
        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal(2, lines[0].Words.Count);
        Assert.Equal(1.0, lines[0].Words[0].Start, 3);
        Assert.Equal(1.4, lines[0].Words[0].End, 3);
        Assert.True(lines[0].Words[0].SpaceAfter);
        Assert.Equal(3.0, lines[1].Time, 3);
    }

    [Fact]
    public void ReadsSpicySyllableTiming()
    {
        const string json = """
            {
              "Type": "Syllable",
              "Content": [
                {
                  "Type": "Vocal",
                  "OppositeAligned": false,
                  "Lead": {
                    "StartTime": 1.0,
                    "EndTime": 2.5,
                    "Syllables": [
                      { "Text": "Hel", "StartTime": 1.0, "EndTime": 1.3, "IsPartOfWord": true },
                      { "Text": "lo", "StartTime": 1.3, "EndTime": 1.6, "IsPartOfWord": false },
                      { "Text": "world", "StartTime": 1.8, "EndTime": 2.5, "IsPartOfWord": false }
                    ]
                  },
                  "Background": [
                    {
                      "StartTime": 2.0,
                      "EndTime": 2.5,
                      "Syllables": [
                        { "Text": "oh", "StartTime": 2.0, "EndTime": 2.5, "IsPartOfWord": false }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        var lyrics = LyricsFormats.ParseSpicy(Json.Parse(json));

        Assert.NotNull(lyrics);
        var line = Assert.Single(lyrics!.Lines);
        Assert.Equal("Hello world", line.Text);
        Assert.Equal(3, line.Words.Count);
        Assert.False(line.Words[0].SpaceAfter);
        Assert.True(line.Words[1].SpaceAfter);
        Assert.True(line.IsWordTimed);
        Assert.Single(line.Background);
        Assert.Equal(1.0, line.Words[0].Start, 3);
    }

    [Fact]
    public void ReadsSpicyLineAndStaticTiming()
    {
        var line = LyricsFormats.ParseSpicy(Json.Parse("""
            { "Body": { "Type": "Line", "Content": [
              { "Text": "One line", "StartTime": 5, "EndTime": 7, "OppositeAligned": true }
            ] } }
            """));

        Assert.NotNull(line);
        var only = Assert.Single(line!.Lines);
        Assert.Equal("One line", only.Text);
        Assert.False(only.IsWordTimed);
        Assert.Equal(LyricVoice.Duet, only.Voice);

        var plain = LyricsFormats.ParseSpicy(Json.Parse("""
            { "Type": "Static", "Lines": [ { "Text": "One" }, { "Text": "Two" } ] }
            """));

        Assert.NotNull(plain);
        Assert.Equal("One\nTwo", plain!.Plain);
    }

    [Theory]
    [InlineData("此歌曲为没有填词的纯音乐,请您欣赏")]
    [InlineData("此歌曲为没有填词的纯音乐，请您欣赏")]
    [InlineData("纯音乐，请欣赏")]
    [InlineData("暂无歌词")]
    public void ANoLyricsNoticeIsNotLyrics(string notice)
    {
        Assert.True(Lyrics.Unsynced(notice).IsPlaceholder);
        Assert.True(Lyrics.Synced(Lyrics.ParseLrc("[00:00.00]" + notice)).IsPlaceholder);
    }

    [Fact]
    public void RealLyricsAreNotMistakenForANotice()
    {
        Assert.False(Lyrics.Unsynced("One\nTwo").IsPlaceholder);
        Assert.False(Lyrics.Synced(Lyrics.ParseLrc(
            "[00:01.00]One\n[00:02.00]此歌曲为没有填词的纯音乐，请您欣赏")).IsPlaceholder);
    }

    [Fact]
    public void TheHeadingBeforeTheIntroBecomesCreditsAtTheEnd()
    {
        var song = new Song("id", "Song Title", "Artist Name", [], null, null, null, false, null);
        var lyrics = Lyrics.Synced(Lyrics.ParseLrc("""
            [00:00.00]Song Title - Artist Name
            [00:00.50]Lyrics by: Jane Doe
            [00:00.60]Pressed by: Some Studio
            [00:12.00]The first real line
            [00:16.00]And the second
            """)).WithCredits([new LyricsCredit("Lyrics from", "Someone", null)]);

        var cleaned = LyricsClient.WithoutLeadingCredits(lyrics, song);

        Assert.Equal(["The first real line", "And the second"], cleaned.Lines.Select(l => l.Text));
        Assert.Equal([0, 1], cleaned.Lines.Select(l => l.Id));
        // The label we do not know becomes a credit too: the break fixed where the heading ended.
        Assert.Equal(["Someone", "Jane Doe", "Some Studio"], cleaned.Credits.Select(c => c.Name));
        Assert.Equal(["Lyrics from", "Lyrics by", "Pressed by"], cleaned.Credits.Select(c => c.Role));
    }

    [Fact]
    public void AShortIntroStillEndsTheHeading()
    {
        var song = new Song("id", "Song Title", "Artist Name", [], null, null, null, false, null);
        var lyrics = Lyrics.Synced(Lyrics.ParseLrc("""
            [00:00.00]Song Title - Artist Name
            [00:00.20]Lyrics by: Jane Doe
            [00:05.00]The first real line
            """));

        var cleaned = LyricsClient.WithoutLeadingCredits(lyrics, song);

        Assert.Equal(["The first real line"], cleaned.Lines.Select(l => l.Text));
        Assert.Equal("Jane Doe", cleaned.Credits[^1].Name);
    }

    [Fact]
    public void ChineseCreditsStayAtTheEnd()
    {
        var song = new Song("id", "Song Title", "Artist Name", [], null, null, null, false, null);
        var lyrics = Lyrics.Synced(Lyrics.ParseLrc("""
            [00:00.00]Song Title - Artist Name
            [00:00.10]作词 : 张三
            [00:00.20]作曲：李四
            [00:11.00]第一句
            [00:15.00]第二句
            """));

        var cleaned = LyricsClient.WithoutLeadingCredits(lyrics, song);

        Assert.Equal(["第一句", "第二句"], cleaned.Lines.Select(l => l.Text));
        Assert.Equal(["作词 张三", "作曲 李四"],
            cleaned.Credits.Select(credit => $"{credit.Role} {credit.Name}"));
    }

    [Fact]
    public void StaticLyricsAreLeftAlone()
    {
        var song = new Song("id", "Song Title", "Artist Name", [], null, null, null, false, null);
        var lyrics = Lyrics.Unsynced("Song Title - Artist Name\nLyrics by: Jane Doe\nOne");

        Assert.Same(lyrics, LyricsClient.WithoutLeadingCredits(lyrics, song));
    }

    [Fact]
    public void ARealOpeningLineSurvivesALongBreak()
    {
        var song = new Song("id", "Song Title", "Artist Name", [], null, null, null, false, null);
        var lyrics = Lyrics.Synced(Lyrics.ParseLrc("""
            [00:00.00]I remember when we were young
            [00:12.00]And the second line
            """));

        Assert.Same(lyrics, LyricsClient.WithoutLeadingCredits(lyrics, song));
    }

    [Fact]
    public void TheSyncLevelTellsSyllablesFromWordsAndLines()
    {
        Assert.Equal(0, Lyrics.Unsynced("one\ntwo").SyncLevel);

        var lines = Lyrics.Synced(Lyrics.ParseLrc("[00:01.00]one\n[00:02.00]two"));
        Assert.Equal(1, lines.SyncLevel);

        var words = Lyrics.Synced(Lyrics.ParseLrc("[00:01.00]<00:01.00>one <00:01.50>two"));
        Assert.Equal(2, words.SyncLevel);

        var syllables = Lyrics.Synced(
            Lyrics.ParseLrc("[00:01.00]<00:01.00>Hel<00:01.30>lo <00:01.60>world"));
        Assert.Equal(3, syllables.SyncLevel);
    }

    [Fact]
    public void TheFinestTimingWinsOverAHigherRankedSource()
    {
        // The reported case: Unison is asked before Spicy, but Spicy has syllables.
        var line = Lyrics.Synced(Lyrics.ParseLrc("[00:01.00]one"));
        var syllables = Lyrics.Synced(
            Lyrics.ParseLrc("[00:01.00]<00:01.00>Hel<00:01.30>lo"));

        var answers = new SortedDictionary<int, Lyrics> { [1] = line, [2] = syllables };

        var chosen = LyricsClient.BestAnswer(answers);
        Assert.NotNull(chosen);
        Assert.Same(syllables, chosen.Value.Lyrics);
    }

    [Fact]
    public void EqualTimingKeepsTheHigherRankedSource()
    {
        var first = Lyrics.Synced(Lyrics.ParseLrc("[00:01.00]one"));
        var second = Lyrics.Synced(Lyrics.ParseLrc("[00:02.00]two"));

        var answers = new SortedDictionary<int, Lyrics> { [0] = first, [1] = second };

        var chosen = LyricsClient.BestAnswer(answers);
        Assert.NotNull(chosen);
        Assert.Same(first, chosen.Value.Lyrics);
    }

    [Fact]
    public void AWaitingSourceOnlyHoldsUpAnAnswerItCouldBeat()
    {
        var sources = new[]
        {
            LyricsSource.BetterLyrics, LyricsSource.Unison, LyricsSource.SpicyLyrics, LyricsSource.Lrclib,
        };
        var line = Lyrics.Synced(Lyrics.ParseLrc("[00:01.00]one"));
        var answers = new SortedDictionary<int, Lyrics> { [1] = line };

        // Spicy is still out and can sync syllables, so the line waits.
        Assert.True(LyricsClient.CouldImprove(answers, [2, 3], sources));

        // Lrclib can only sync lines, and ranks lower than Unison: nothing can improve.
        Assert.False(LyricsClient.CouldImprove(answers, [3], sources));

        var syllables = Lyrics.Synced(
            Lyrics.ParseLrc("[00:01.00]<00:01.00>Hel<00:01.30>lo"));
        answers[2] = syllables;

        // The best possible timing is already in hand.
        Assert.False(LyricsClient.CouldImprove(answers, [3], sources));
    }

    [Fact]
    public void OnlyTheProvidersThatSyncWordsCanBeatALine()
    {
        Assert.Equal(3, LyricsClient.MaxSyncLevel(LyricsSource.SpicyLyrics));
        Assert.Equal(3, LyricsClient.MaxSyncLevel(LyricsSource.Unison));
        Assert.Equal(1, LyricsClient.MaxSyncLevel(LyricsSource.Lrclib));
        Assert.Equal(1, LyricsClient.MaxSyncLevel(LyricsSource.KuGou));
    }

    [Fact]
    public void ReadsSpicyAndUnisonAttribution()
    {
        var spicy = LyricsFormats.SpicyCredits(Json.Parse("""
            { "Body": { "source": "spicy_lyrics", "UploadAttribution": {
              "Uploader": { "username": "spikerko", "url": "https://spicylyrics.org/uid/1" },
              "Maker": { "username": "gc", "url": "https://spicylyrics.org/uid/2" }
            } } }
            """));
        Assert.Equal(["Spicy Lyrics", "spikerko", "gc"], spicy.Select(credit => credit.Name));
        Assert.Equal(["Lyrics from", "Submitted by", "Made by"], spicy.Select(credit => credit.Role));
        Assert.All(spicy, credit => Assert.NotNull(credit.Url));

        var commercial = LyricsFormats.SpicyCredits(Json.Parse("""
            { "Body": { "source": "apple_music" } }
            """));
        Assert.Single(commercial);
        Assert.Equal("Spicy Lyrics", commercial[0].Name);

        var unison = LyricsFormats.UnisonCredits(Json.Parse("""
            { "videoId": "Ugr4KKK_SqY", "submitter": { "displayName": "boidu", "keyId": "abc" } }
            """));
        Assert.Equal(["Unison", "boidu"], unison.Select(credit => credit.Name));
        Assert.Equal("https://unison.betterlyrics.org/song/Ugr4KKK_SqY", unison[0].Url);
        Assert.Equal("https://unison.betterlyrics.org/curator/abc", unison[1].Url);
    }

    /// <summary>Both services return the same Apple-timed lyrics for one song, in different shapes.</summary>
    private static void CheckWordTimed(IReadOnlyList<LyricLine> lines)
    {
        Assert.Equal(35, lines.Count);
        var first = lines[0];
        Assert.Equal(4, first.Words.Count);
        Assert.Equal(27.395, first.Words[0].Start, 3);
        Assert.Equal(27.549, first.Words[0].End, 3);
        Assert.True(first.Words[0].SpaceAfter); // a whole word, then the next one
        // The second line splits a word into two syllables: the first has no space after it.
        var second = lines[1];
        Assert.Equal(9, second.Words.Count);
        Assert.Contains(second.Words, word => !word.SpaceAfter);
        // Backing vocals stay out of the line and keep their own timing.
        var echoed = lines.First(l => l.Background.Count > 0);
        Assert.Equal(5, echoed.Background.Count);
        Assert.Equal(Enumerable.Range(0, 35), lines.Select(l => l.Id));
        Assert.All(lines, l => Assert.Equal(LyricVoice.Lead, l.Voice));
    }

    [Fact]
    public void ReadsAppleTtml()
    {
        var lines = LyricsFormats.ParseTtml(Fixtures.Text("lyrics-ttml.xml"));

        Assert.NotNull(lines);
        CheckWordTimed(lines!);
    }

    [Fact]
    public void ReadsYouLyPlusJson()
    {
        var lines = LyricsFormats.ParseYouLyPlus(Json.Parse(Fixtures.Text("lyrics-youlyplus.json")));

        Assert.NotNull(lines);
        CheckWordTimed(lines!);
    }

    [Fact]
    public void BiniLyricsMatchesOnlyTheSameRecording()
    {
        var hit = Json.Parse("""{"title":"Creep","artist":"Radiohead","duration":238.6}""");
        var song = new Song("XFkzRNyygfk", "Creep", "Radiohead", [], null, 238, null, false, null);
        var otherCut = new Song("x", "Creep (Acoustic)", "Radiohead", [], null, 258, null, false, null);
        var otherArtist = new Song("x", "Creep", "Someone Else", [], null, 238, null, false, null);

        Assert.True(LyricsClient.MatchesBiniLyrics(hit, song));
        Assert.False(LyricsClient.MatchesBiniLyrics(hit, otherCut));
        Assert.False(LyricsClient.MatchesBiniLyrics(hit, otherArtist));
    }
}

