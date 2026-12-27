using Linked;
using Xunit;

namespace PhoneAudio.UnitTests;

public sealed class ArtworkMatcherTests
{
    private static readonly ArtworkTrack Track = new("晴天", "周杰伦", "叶惠美", 269);

    [Fact]
    public void Gate_requires_artist_album_title_and_duration()
    {
        Assert.True(ArtworkMatcher.IsComplete(Track));
        // NetEase lyric rotation: empty artist or zero duration must not query.
        Assert.False(ArtworkMatcher.IsComplete(Track with { Artist = "" }));
        Assert.False(ArtworkMatcher.IsComplete(Track with { Artist = null }));
        Assert.False(ArtworkMatcher.IsComplete(Track with { Album = " " }));
        Assert.False(ArtworkMatcher.IsComplete(Track with { Title = "" }));
        Assert.False(ArtworkMatcher.IsComplete(Track with { DurationSeconds = 0 }));
    }

    [Fact]
    public void Exact_artist_album_title_and_duration_is_accepted()
    {
        int score = ArtworkMatcher.Score(Track, "周杰伦", "叶惠美", "晴天", 269);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
    }

    [Fact]
    public void Wrong_artist_or_wrong_album_is_rejected()
    {
        Assert.Equal(-1, ArtworkMatcher.Score(Track, "林俊杰", "叶惠美", "晴天", 269));
        Assert.Equal(-1, ArtworkMatcher.Score(Track, "周杰伦", "七里香", "晴天", 269));
    }

    [Fact]
    public void Edition_suffix_and_feat_still_match_by_containment()
    {
        var track = new ArtworkTrack("Song", "Artist", "Album", 200);
        int score = ArtworkMatcher.Score(track, "Artist feat. Guest", "Album (Deluxe Edition)", "Song", 201);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
    }

    [Fact]
    public void Far_off_duration_without_title_match_is_rejected()
    {
        // Same artist+album but a different track length and title: this is
        // not the playing track, so do not trust it for the cover either.
        Assert.Equal(-1, ArtworkMatcher.Score(Track, "周杰伦", "叶惠美", "东风破", 320));
    }

    [Fact]
    public void Same_album_other_track_with_close_duration_can_supply_the_cover()
    {
        int score = ArtworkMatcher.Score(Track, "周杰伦", "叶惠美", "东风破", 271);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
    }

    [Fact]
    public void Simplified_metadata_matches_traditional_catalogue()
    {
        // AMS (NetEase) gives Simplified; iTunes TW/HK gives Traditional.
        int score = ArtworkMatcher.Score(Track, "周杰倫", "葉惠美", "晴天", 269);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
        Assert.Equal("周傑倫葉惠美東風破",
            SimplifiedTraditional.ToTraditional("周杰伦叶惠美东风破"));
        // Catalogue keeps 杰 Simplified (周杰倫): folding down must match.
        Assert.Equal("周杰伦叶惠美东风破",
            SimplifiedTraditional.ToSimplified("周杰倫葉惠美東風破"));
    }

    [Fact]
    public void Artwork_url_is_upsized_to_600()
    {
        Assert.Equal(
            "https://is1-ssl.mzstatic.com/image/thumb/Music/abc/600x600bb.jpg",
            ArtworkMatcher.UpsizeArtworkUrl(
                "https://is1-ssl.mzstatic.com/image/thumb/Music/abc/100x100bb.jpg"));
        Assert.Null(ArtworkMatcher.UpsizeArtworkUrl("http://example.com/100x100bb.jpg"));
        Assert.Null(ArtworkMatcher.UpsizeArtworkUrl(null));
    }

    [Fact]
    public void Image_magic_bytes_are_checked()
    {
        Assert.Equal("image/jpeg",
            ArtworkMatcher.ImageMimeType(new byte[] { 0xFF, 0xD8, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal("image/png",
            ArtworkMatcher.ImageMimeType(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(ArtworkMatcher.ImageMimeType(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }));
        Assert.Null(ArtworkMatcher.ImageMimeType(null));
    }

    [Fact]
    public void Album_key_survives_netease_artist_rotation()
    {
        // Real AMS variants seen 2026-12-27: the artist field grows a
        // title segment mid-track; the cover identity must not change
        // (otherwise a found cover is cleared and re-queried as a miss).
        var a = new ArtworkTrack("纯音乐，请欣赏", "DJ OKAWARI/fox capture plan", "Perfect Blue", 279);
        var b = new ArtworkTrack("纯音乐，请欣赏",
            "DJ OKAWARI/fox capture plan/Lightning Moment feat.fox capture plan (闪耀时刻)",
            "Perfect Blue", 279);
        Assert.Equal(a.AlbumKey, b.AlbumKey);
        Assert.Equal("DJ OKAWARI", b.PrimaryArtist);
        int score = ArtworkMatcher.Score(b, "DJ OKAWARI", "Perfect Blue",
            "Lightning Moment (feat. fox capture plan)", 279);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
    }

    [Fact]
    public void Album_key_ignores_track_and_punctuation()
    {
        var a = new ArtworkTrack("晴天", "周杰伦", "叶惠美", 269);
        var b = new ArtworkTrack("东风破", "周杰伦 ", "叶惠美!", 315);
        Assert.Equal(a.AlbumKey, b.AlbumKey);
        Assert.NotEqual(a.TrackKey, b.TrackKey);
    }

    [Fact]
    public void Single_only_release_supplies_cover_when_album_names_differ()
    {
        // Real miss 2026-12-27: NetEase album "Hitorigami", iTunes only
        // carries "Niten Doraku - Single"; AMS title was a credit line and
        // the real title lived in the artist field.
        var track = new ArtworkTrack("作曲: Никита Иванов", "Sprnova/Niten Doraku", "Hitorigami", 158);
        int score = ArtworkMatcher.Score(track, "Sprnova", "Niten Doraku - Single", "Niten Doraku", 158);
        Assert.True(score >= ArtworkMatcher.AcceptScore, $"score={score}");
        // A different album by the same artist is still not a cover source.
        Assert.Equal(-1, ArtworkMatcher.Score(track, "Sprnova", "East Asia", "Niten Doraku", 158));
    }

    [Fact]
    public void Album_entity_deluxe_edition_matches()
    {
        // Real miss 2026-12-27: Elisa's album exists as a Deluxe Version;
        // album-entity search must accept it without track data.
        var track = new ArtworkTrack("mmm...mmm...", "Elisa/Eppure Sentire (Un Senso di Te) (但感觉到你)",
            "Soundtrack '96-'06", 252);
        int score = ArtworkMatcher.ScoreAlbum(track, "Elisa", "Soundtrack '96 - 06 (Deluxe Version)");
        Assert.True(score >= 70, $"score={score}");
        Assert.Equal(-1, ArtworkMatcher.ScoreAlbum(track, "Elisa", "Caterpillar"));
        Assert.Equal(-1, ArtworkMatcher.ScoreAlbum(track, "Someone Else", "Soundtrack '96 - 06"));
    }
}
