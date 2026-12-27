using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Linked;

/// <summary>
/// Album artwork lookup. AMS/ANCS never provide cover art, so (when the
/// "联网获取封面" setting is on) the host queries the public iTunes Search
/// API with artist + album, scores candidates strictly, downloads the
/// 600x600 artwork and hands the page a data URI. A wrong cover is worse
/// than the placeholder: incomplete metadata, an unstable title, or a
/// candidate that does not match artist + album (+ duration/title) all
/// result in no artwork. Results are cached on disk per artist+album so a
/// track change within one album, or a replay, does not re-query.
/// </summary>
internal sealed record ArtworkTrack(string Title, string Artist, string Album, double DurationSeconds)
{
    /// <summary>Identity of the playing track (title included: lyric-rotation changes it).</summary>
    public string TrackKey =>
        ArtworkMatcher.Normalize(Artist) + "|" + ArtworkMatcher.Normalize(Album) + "|" +
        ArtworkMatcher.Normalize(Title) + "|" + Math.Round(DurationSeconds);

    /// <summary>
    /// First slash-separated artist segment. NetEase packs rotating
    /// artist/title variants into the AMS artist field
    /// ("DJ OKAWARI/fox capture plan" then ".../Lightning Moment feat.…"),
    /// so the full string is not a stable identity; the first segment is.
    /// </summary>
    public string PrimaryArtist =>
        string.IsNullOrWhiteSpace(Artist) ? Artist : Artist.Split('/')[0].Trim();

    /// <summary>Cover identity: artwork belongs to the album, not the track.</summary>
    public string AlbumKey =>
        ArtworkMatcher.Normalize(PrimaryArtist) + "|" + ArtworkMatcher.Normalize(Album);

    /// <summary>
    /// Plausible real titles. NetEase rotates credits/lyrics through the
    /// AMS title field, but packs "Artist/RealTitle" into the artist field
    /// (seen 2026-12-27: "Sprnova/Niten Doraku", "Elisa/Eppure Sentire…"),
    /// so the segments after the primary artist are title candidates too.
    /// A segment can also be a collaborator ("DJ OKAWARI/fox capture
    /// plan"); scoring still requires artist + duration to agree, so a
    /// collaborator segment cannot produce a false cover on its own.
    /// </summary>
    public IEnumerable<string> TitleCandidates
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) yield return Title.Trim();
            if (string.IsNullOrWhiteSpace(Artist)) yield break;
            string[] segments = Artist.Split('/');
            for (int i = 1; i < segments.Length; i++)
            {
                string segment = segments[i].Trim();
                if (segment.Length > 0 &&
                    !string.Equals(segment, Title?.Trim(), StringComparison.OrdinalIgnoreCase))
                    yield return segment;
            }
        }
    }
}

internal static class ArtworkMatcher
{
    /// <summary>Minimum score for accepting a candidate (see Score).</summary>
    public const int AcceptScore = 75;

    /// <summary>
    /// Lookup gate: artist, album, title and a real duration must all be
    /// present. NetEase Music rotating lyric lines through the AMS title
    /// field usually arrives with an empty artist or a zero duration, and
    /// must never trigger a query.
    /// </summary>
    public static bool IsComplete(ArtworkTrack track) =>
        track != null &&
        !string.IsNullOrWhiteSpace(track.Title) &&
        !string.IsNullOrWhiteSpace(track.Artist) &&
        !string.IsNullOrWhiteSpace(track.Album) &&
        track.DurationSeconds > 0;

    /// <summary>
    /// Lowercase, drop punctuation/spaces/symbols, keep letters and digits
    /// (incl. CJK), and fold Traditional to Simplified so AMS metadata
    /// (周杰伦/叶惠美) matches TW/HK catalogue entries (周杰倫/葉惠美).
    /// </summary>
    public static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        value = SimplifiedTraditional.ToSimplified(value.Trim());
        var sb = new StringBuilder(value.Length);
        foreach (char ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    private static int NameScore(string wanted, string candidate, int exact, int contained)
    {
        string w = Normalize(wanted);
        string c = Normalize(candidate);
        if (w.Length == 0 || c.Length == 0) return -1;
        if (w == c) return exact;
        // Containment covers "Album (Deluxe)" vs "Album", "Artist feat. X"
        // vs "Artist". Require a meaningful length so "A" cannot match all.
        if (Math.Min(w.Length, c.Length) >= 2 && (w.Contains(c) || c.Contains(w))) return contained;
        return -1;
    }

    /// <summary>
    /// Scores one iTunes candidate, or -1 to reject. Artist and album must
    /// both match (that pair is what identifies a cover); duration and
    /// title then separate editions/versions of the same album.
    /// </summary>
    public static int Score(ArtworkTrack track, string artist, string album, string title, double durationSeconds)
    {
        if (!IsComplete(track)) return -1;
        // Full artist string or its primary segment, whichever matches
        // better (packed NetEase variants vs plain catalogue names).
        int artistScore = Math.Max(
            NameScore(track.Artist, artist, 40, 30),
            NameScore(track.PrimaryArtist, artist, 40, 30));
        if (artistScore < 0) return -1;
        int albumScore = NameScore(track.Album, album, 40, 30);

        // The AMS title is often a credit/lyric line; the real title may
        // only exist as an artist-field segment (see TitleCandidates).
        int titleScore = 0;
        foreach (string candidate in track.TitleCandidates)
            titleScore = Math.Max(titleScore, NameScore(candidate, title, 20, 12));
        int durationScore;
        double durationDiff = durationSeconds > 0
            ? Math.Abs(durationSeconds - track.DurationSeconds)
            : double.MaxValue;
        if (durationSeconds > 0)
        {
            if (durationDiff <= 3) durationScore = 20 - (int)Math.Round(durationDiff * 2);
            else if (durationDiff <= 6) durationScore = 5;
            else if (titleScore >= 20 && albumScore >= 0) durationScore = 0; // same song, different edit; cover is the album's
            else return -1; // duration far off and title does not confirm: not this track
        }
        else
        {
            durationScore = 0;
        }

        if (albumScore >= 0)
            return artistScore + albumScore + titleScore + durationScore;

        // Single/EP fallback: NetEase names the album ("Hitorigami") while
        // iTunes only carries the single ("Niten Doraku - Single"), so the
        // album names can never match even though it is the same song.
        // Accept only when the candidate collection is named after the
        // track itself and artist, title and duration all agree closely;
        // a different album by the same artist is still rejected.
        string albumNorm = Normalize(album);
        bool collectionIsSingle = track.TitleCandidates.Any(candidate =>
        {
            string titleNorm = Normalize(candidate);
            return titleNorm.Length >= 2 && albumNorm.Contains(titleNorm);
        });
        if (collectionIsSingle && artistScore >= 40 && titleScore >= 12 && durationDiff <= 3)
            return AcceptScore + titleScore + durationScore;
        return -1;
    }

    /// <summary>
    /// Scores an album-entity candidate (no track title/duration). Artist
    /// and album must both match and at least one must be exact, so a
    /// deluxe/edition suffix still passes ("Soundtrack '96 - 06 (Deluxe
    /// Version)") while a merely similar album does not.
    /// </summary>
    public static int ScoreAlbum(ArtworkTrack track, string artist, string album)
    {
        if (!IsComplete(track)) return -1;
        int artistScore = Math.Max(
            NameScore(track.Artist, artist, 40, 30),
            NameScore(track.PrimaryArtist, artist, 40, 30));
        int albumScore = NameScore(track.Album, album, 40, 30);
        if (artistScore < 0 || albumScore < 0) return -1;
        if (artistScore < 40 && albumScore < 40) return -1;
        return artistScore + albumScore;
    }

    /// <summary>iTunes returns 100x100 artwork URLs; the same path serves 600x600.</summary>
    public static string UpsizeArtworkUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        string sized = Regex.Replace(url, @"\d+x\d+(bb)?(?=\.|$)", "600x600bb");
        return sized.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? sized : null;
    }

    /// <summary>Returns the image MIME type for JPEG/PNG/WebP magic bytes, else null.</summary>
    public static string ImageMimeType(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 12) return null;
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
            return "image/webp";
        return null;
    }
}

internal sealed class ArtworkLookup
{
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly AppLog _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _memoryCache = new(); // albumKey -> data URI
    private readonly Dictionary<string, DateTime> _missUntil = new(); // albumKey -> retry time

    public ArtworkLookup(AppLog log)
    {
        _log = log;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneAudio/0.1");
        return client;
    }

    private static string CacheDirectory => Path.Combine(AppPaths.DataDir, "artwork");

    private static string CacheFileFor(string albumKey)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(albumKey));
        return Path.Combine(CacheDirectory, Convert.ToHexString(hash).ToLowerInvariant() + ".img");
    }

    /// <summary>
    /// Returns a data URI for the track's album cover, or null to keep the
    /// placeholder. Never throws; network failure is just a miss.
    /// </summary>
    public async Task<string> GetDataUriAsync(ArtworkTrack track)
    {
        if (!ArtworkMatcher.IsComplete(track)) return null;
        string albumKey = track.AlbumKey;
        lock (_gate)
        {
            if (_memoryCache.TryGetValue(albumKey, out string cached)) return cached;
            if (_missUntil.TryGetValue(albumKey, out DateTime until) && DateTime.UtcNow < until) return null;
        }

        string fromDisk = TryReadDiskCache(albumKey);
        if (fromDisk != null)
        {
            lock (_gate) _memoryCache[albumKey] = fromDisk;
            return fromDisk;
        }

        string dataUri = null;
        SearchOutcome best = new(null, -1, null, null, null);
        try
        {
            // Search recall was the 2026-12-27 miss cause: the cover was
            // auto-queried on every track, but CN/TW/US song search did not
            // surface e.g. Elisa's Italian album or a single-only release.
            // Widen in stages and stop at the first confident match; the
            // album cache + 15-minute miss window bound the request count.
            //  1) song search, artist+album, CN/TW/US (original route)
            //  2) album-entity search, artist+album, CN/TW/IT/JP/HK/US
            //  3) song search, artist+real-title segment, CN/TW/US/JP
            var attempts = new List<(string Query, string Entity, string Country, bool Traditional)>();
            foreach ((string country, bool trad) in new (string, bool)[]
                     { ("CN", false), ("TW", true), (null, false) })
                attempts.Add((track.PrimaryArtist + " " + track.Album, "song", country, trad));
            foreach ((string country, bool trad) in new (string, bool)[]
                     { ("CN", false), ("TW", true), ("IT", false), ("JP", false), ("HK", true), (null, false) })
                attempts.Add((track.PrimaryArtist + " " + track.Album, "album", country, trad));
            foreach (string title in track.TitleCandidates.Skip(1).Take(2))
            foreach ((string country, bool trad) in new (string, bool)[]
                     { ("CN", false), ("TW", true), (null, false), ("JP", false) })
                attempts.Add((track.PrimaryArtist + " " + title, "song", country, trad));

            var seen = new HashSet<string>();
            foreach (var attempt in attempts)
            {
                string key = attempt.Entity + "|" + (attempt.Country ?? "US") + "|" + attempt.Query;
                if (!seen.Add(key)) continue;
                SearchOutcome outcome = await SearchOnceAsync(
                    track, attempt.Query, attempt.Entity, attempt.Country, attempt.Traditional)
                    .ConfigureAwait(false);
                if (outcome.Score > best.Score) best = outcome;
                if (outcome.Url == null) continue;
                dataUri = await DownloadAsync(outcome.Url, albumKey).ConfigureAwait(false);
                if (dataUri != null) break;
            }
        }
        catch (Exception ex)
        {
            _log?.Warn("artwork-lookup", "Artwork lookup failed; keeping placeholder",
                new { error = ex.Message });
        }

        lock (_gate)
        {
            if (dataUri != null) _memoryCache[albumKey] = dataUri;
            else _missUntil[albumKey] = DateTime.UtcNow.AddMinutes(15);
        }
        // Log the best rejected candidate too: a silent miss is
        // indistinguishable from "never queried" in the UI.
        _log?.Info("artwork-lookup", dataUri != null ? "Artwork found" : "No confident artwork match",
            new
            {
                artist = track.Artist, album = track.Album, found = dataUri != null,
                bestScore = best.Score, bestArtist = best.Artist,
                bestAlbum = best.Album, bestTitle = best.Title,
            });
        return dataUri;
    }

    private readonly record struct SearchOutcome(
        string Url, int Score, string Artist, string Album, string Title);

    private async Task<SearchOutcome> SearchOnceAsync(
        ArtworkTrack track, string query, string entity, string country, bool traditional)
    {
        if (traditional) query = SimplifiedTraditional.ToTraditional(query);
        string term = Uri.EscapeDataString(query);
        string url = "https://itunes.apple.com/search?term=" + term +
                     "&media=music&entity=" + entity + "&limit=25" +
                     (country == null ? "" : "&country=" + country);
        using HttpResponseMessage response = await Http.GetAsync(url).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return default;
        string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
            return default;

        SearchOutcome best = new(null, -1, null, null, null);
        foreach (JsonElement item in results.EnumerateArray())
        {
            string artist = GetString(item, "artistName");
            string album = GetString(item, "collectionName");
            string title = GetString(item, "trackName");
            double duration = item.TryGetProperty("trackTimeMillis", out JsonElement ms) &&
                              ms.ValueKind == JsonValueKind.Number
                ? ms.GetDouble() / 1000.0
                : 0;
            int score = entity == "album"
                ? ArtworkMatcher.ScoreAlbum(track, artist, album)
                : ArtworkMatcher.Score(track, artist, album, title, duration);
            if (score <= best.Score) continue;
            string artwork = ArtworkMatcher.UpsizeArtworkUrl(GetString(item, "artworkUrl100"));
            // Keep the best candidate for the log even below the accept
            // bar; only hand back a URL once the score is confident.
            // Album-entity scores top out at 80 (artist+album), so their
            // bar is 70 with ScoreAlbum's exactness rule.
            int bar = entity == "album" ? 70 : ArtworkMatcher.AcceptScore;
            best = new SearchOutcome(score >= bar ? artwork : null, score, artist, album, title);
        }
        return best;
    }

    private async Task<string> DownloadAsync(string artworkUrl, string albumKey)
    {
        using HttpResponseMessage response = await Http.GetAsync(artworkUrl).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length > 3 * 1024 * 1024) return null;
        string mime = ArtworkMatcher.ImageMimeType(bytes);
        if (mime == null) return null;
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            string file = CacheFileFor(albumKey);
            string tmp = file + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
        }
        catch
        {
            // Cache is best-effort; the cover still shows this session.
        }
        return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
    }

    private string TryReadDiskCache(string albumKey)
    {
        try
        {
            string file = CacheFileFor(albumKey);
            if (!File.Exists(file)) return null;
            byte[] bytes = File.ReadAllBytes(file);
            if (bytes.Length == 0 || bytes.Length > 3 * 1024 * 1024) return null;
            string mime = ArtworkMatcher.ImageMimeType(bytes);
            return mime == null ? null : "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
