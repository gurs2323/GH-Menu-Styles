using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>A song's details, as a music service lists them.</summary>
    sealed class SongInfo
    {
        public string Id = Guid.NewGuid().ToString("N"), Source = "";
        public string Artist = "", Title = "", Album = "", Year = "", Genre = "", ArtUrl;
        public double LengthSec;
        public string YouTubeId;   // set when the link itself was a YouTube video
    }

    /// <summary>Reads song details from Spotify, Apple Music and YouTube links, and searches Apple's song catalogue by
    /// text. Details only: Spotify and Apple Music audio is copy-protected, so the music is found on YouTube
    /// (by artist, title and length).</summary>
    static class MusicLink
    {
        static readonly HttpClient Http = Client(true), NoRedirect = Client(false);
        static HttpClient Client(bool redirect)
        {
            var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirect, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
            return h;
        }

        /// <summary>The first web link in the text (phones share "Listen to … https://…"), or null.</summary>
        public static Uri FindLink(string text)
        {
            var m = Regex.Match(text ?? "", @"(?:https?://)?(?:[\w-]+\.)*(?:spotify\.com|spotify\.link|spotify\.app\.link|apple\.com|youtube\.com|youtu\.be)/\S+", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var s = m.Value.TrimEnd('.', ',', ')', '"', '\'');
            return Uri.TryCreate(s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : "https://" + s, UriKind.Absolute, out var u) ? u : null;
        }

        /// <summary>Songs for a link (one) or for typed words (up to 15).</summary>
        public static async Task<List<SongInfo>> Find(string text, CancellationToken ct)
        {
            text = (text ?? "").Trim();
            var link = FindLink(text);
            if (link != null) return new List<SongInfo> { await FromLink(link, ct) };
            if (Regex.IsMatch(text, @"^https?://", RegexOptions.IgnoreCase)) throw new Exception("That link isn't supported. Use a song link from Spotify, Apple Music or YouTube.");
            return text.Length < 2 ? new List<SongInfo>() : await SearchApple(text, 15, ct);
        }

        static async Task<SongInfo> FromLink(Uri u, CancellationToken ct)
        {
            var host = u.Host.ToLowerInvariant();
            if (host is "spotify.link" or "spotify.app.link" || host.EndsWith(".spotify.link"))
            {
                // short share links: follow them by hand, only as far as a Spotify address
                for (int i = 0; i < 4 && u.Host != "open.spotify.com"; i++)
                {
                    using var r = await NoRedirect.GetAsync(u, ct);
                    var next = r.Headers.Location;
                    if (next == null) { var m = Regex.Match(await r.Content.ReadAsStringAsync(ct), @"https://open\.spotify\.com/(?:intl-[\w-]+/)?track/[A-Za-z0-9]{22}"); next = m.Success ? new Uri(m.Value) : null; }
                    if (next == null) break;
                    u = next.IsAbsoluteUri ? next : new Uri(u, next);
                    if (!(u.Host.EndsWith("spotify.com") || u.Host.EndsWith("spotify.link") || u.Host.EndsWith("spotify.app.link"))) break;
                }
                host = u.Host.ToLowerInvariant();
            }
            if (host.EndsWith("spotify.com")) return await Spotify(u, ct);
            if (host.EndsWith("apple.com")) return await Apple(u, ct);
            return await YouTube(u, ct);
        }

        // ---- Spotify ------------------------------------------------------------------------------------------------

        static async Task<SongInfo> Spotify(Uri u, CancellationToken ct)
        {
            var m = Regex.Match(u.AbsolutePath, @"/track/([A-Za-z0-9]{22})");
            if (!m.Success) throw new Exception("That Spotify link isn't a single song. Open the song, then Share → Copy link.");
            var html = await Http.GetStringAsync("https://open.spotify.com/embed/track/" + m.Groups[1].Value, ct);
            var j = Regex.Match(html, @"<script id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
            if (!j.Success) throw new Exception("Spotify didn't give the song's details. Type the artist and title instead.");
            using var doc = JsonDocument.Parse(j.Groups[1].Value);
            JsonElement e = doc.RootElement;
            foreach (var p in new[] { "props", "pageProps", "state", "data", "entity" })
                if (!e.TryGetProperty(p, out e)) throw new Exception("Spotify doesn't know that song (or it isn't available).");
            var s = new SongInfo { Source = "Spotify", Title = Str(e, "name") };
            if (e.TryGetProperty("artists", out var ar)) s.Artist = string.Join(", ", ar.EnumerateArray().Select(a => Str(a, "name")));
            if (e.TryGetProperty("duration", out var d)) s.LengthSec = d.GetDouble() / 1000;
            if (e.TryGetProperty("releaseDate", out var rd) && rd.ValueKind == JsonValueKind.Object) s.Year = YearOf(Str(rd, "isoString"));
            if (e.TryGetProperty("visualIdentity", out var vi) && vi.TryGetProperty("image", out var im) && im.ValueKind == JsonValueKind.Array)
                s.ArtUrl = im.EnumerateArray().OrderByDescending(x => x.TryGetProperty("maxHeight", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : 0).Select(x => Str(x, "url")).FirstOrDefault(x => x.Length > 0);
            if (s.Title.Length == 0 || s.Artist.Length == 0) throw new Exception("Spotify didn't give the song's details. Type the artist and title instead.");
            // album and genre come from Apple's listing of the same recording
            try
            {
                var key = ChartLibrary.Key(s.Artist, s.Title);
                var same = (await SearchApple(s.Artist.Split(',')[0] + " " + s.Title, 15, ct)).Where(a => ChartLibrary.Key(a.Artist, a.Title) == key)
                    .OrderBy(a => Math.Abs(a.LengthSec - s.LengthSec)).FirstOrDefault();
                if (same != null)
                {
                    s.Genre = same.Genre; s.ArtUrl ??= same.ArtUrl;
                    if (Math.Abs(same.LengthSec - s.LengthSec) < 4) s.Album = same.Album;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            return s;
        }

        // ---- Apple ---------------------------------------------------------------------------------------------------

        static async Task<SongInfo> Apple(Uri u, CancellationToken ct)
        {
            var id = Regex.Match(u.Query, @"[?&]i=(\d+)");
            if (!id.Success) id = Regex.Match(u.AbsolutePath, @"/song/(?:[^/]+/)?(\d+)");
            if (!id.Success) throw new Exception("That Apple Music link isn't a single song. Open the song, then Share → Copy Link.");
            var cc = Regex.Match(u.AbsolutePath, @"^/([a-z]{2})/");
            var res = await Itunes($"lookup?id={id.Groups[1].Value}&country={(cc.Success ? cc.Groups[1].Value : "us")}", ct);
            return res.FirstOrDefault() ?? throw new Exception("Apple Music doesn't list that song.");
        }

        static Task<List<SongInfo>> SearchApple(string text, int limit, CancellationToken ct) =>
            Itunes($"search?entity=song&limit={limit}&term={Uri.EscapeDataString(text)}", ct);

        static async Task<List<SongInfo>> Itunes(string query, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://itunes.apple.com/" + query, ct));
            return doc.RootElement.GetProperty("results").EnumerateArray().Where(r => Str(r, "kind") == "song").Select(r => new SongInfo
            {
                Source = "Apple Music", Artist = Str(r, "artistName"), Title = Str(r, "trackName"), Album = Str(r, "collectionName"),
                Genre = Str(r, "primaryGenreName"), Year = YearOf(Str(r, "releaseDate")),
                LengthSec = r.TryGetProperty("trackTimeMillis", out var t) ? t.GetDouble() / 1000 : 0,
                ArtUrl = Str(r, "artworkUrl100") is { Length: > 0 } a ? a.Replace("100x100bb", "600x600bb") : null,
            }).ToList();
        }

        // ---- YouTube -------------------------------------------------------------------------------------------------

        static async Task<SongInfo> YouTube(Uri u, CancellationToken ct)
        {
            var id = SongMaker.ParseYouTubeId(u.ToString()) ?? throw new Exception("That YouTube link isn't a single video.");
            if (!VideoTools.ToolsPresent(out var missing)) throw new Exception($"{missing} is missing on the PC.");
            string[] p = null;
            await VideoTools.Run(Paths.YtDlp, new[] { "--no-warnings", "--no-playlist", "--skip-download", "--encoding", "utf-8", "--print", "GH\t%(artist)s\t%(track)s\t%(title)s\t%(channel)s\t%(duration)s\t%(album)s\t%(release_year)s", "https://www.youtube.com/watch?v=" + id },
                l => { if (l.StartsWith("GH\t")) p = l.Split('\t'); }, ct);
            if (p == null || p.Length < 8) throw new Exception("YouTube didn't give that video's details.");
            string V(int i) => p[i] == "NA" ? "" : p[i].Trim();
            var s = new SongInfo { Source = "YouTube", YouTubeId = id, Artist = V(1), Title = V(2), Album = V(6), Year = V(7), ArtUrl = null };
            double.TryParse(V(5), NumberStyles.Float, CultureInfo.InvariantCulture, out s.LengthSec);
            if (s.Artist.Length == 0 || s.Title.Length == 0)
            {
                // "Artist - Title (Official Video)"
                var t = Regex.Replace(V(3), @"\s*[\(\[][^)\]]*(official|video|audio|lyric|letra|visuali[sz]er|\bhd\b|\b4k\b|remaster)[^)\]]*[\)\]]", "", RegexOptions.IgnoreCase).Trim();
                var parts = Regex.Split(t, @"\s+[-–—|]\s+");
                if (parts.Length >= 2) { s.Artist = parts[0].Trim(); s.Title = parts[1].Trim(); }
                else { s.Artist = Regex.Replace(V(4), @"\s*-\s*Topic$|VEVO$", ""); s.Title = t; }
            }
            return s;
        }

        static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        static string YearOf(string iso) => iso.Length >= 4 ? iso[..4] : "";

        /// <summary>Downloads a cover image (at most 10 MB). Null when it can't be had.</summary>
        public static async Task<byte[]> Cover(string url, CancellationToken ct)
        {
            try
            {
                using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > 10_000_000) return null;
                return await r.Content.ReadAsByteArrayAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }
    }
}
