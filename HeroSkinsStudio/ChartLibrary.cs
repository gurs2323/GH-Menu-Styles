using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>One chart from Chorus Encore (the chart library Bridge uses).</summary>
    sealed class EncoreChart
    {
        public string Md5, AlbumArtMd5;
        public bool HasVideo;
        public int LengthMs;
        public Dictionary<string, int> Diffs = new();
        // properties so the results grid can bind to them
        public string Name { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string Genre { get; set; } = "";
        public string Year { get; set; } = "";
        public string Charter { get; set; } = "";
        /// <summary>Songs in the library that are the same song (any chart of it), and whether one is this very chart (same charter).</summary>
        public List<Song> Copies = new();
        public bool SameChart;
        public bool InLibrary => Copies.Count > 0;
        public string LengthText => LengthMs <= 0 ? "" : $"{LengthMs / 60000}:{LengthMs / 1000 % 60:00}";
        public string VideoText => HasVideo ? "✔" : "";
        /// <summary>✔ = you have this chart; ≈ = you have the song, charted by someone else.</summary>
        public string InLibraryText => !InLibrary ? "" : SameChart ? "✔" : "≈";
        public string AlbumArtUrl => string.IsNullOrEmpty(AlbumArtMd5) ? null : $"https://files.enchor.us/{AlbumArtMd5}.jpg";

        static readonly (string Key, string Label)[] Parts = {
            ("diff_guitar", "Guitar"), ("diff_bass", "Bass"), ("diff_rhythm", "Rhythm"), ("diff_drums", "Drums"),
            ("diff_keys", "Keys"), ("diff_vocals", "Vocals"), ("diff_guitarghl", "GH Live guitar"), ("diff_bassghl", "GH Live bass") };

        /// <summary>"Guitar 4 · Bass 3 · Drums 5": the parts the chart has, with their difficulty (0-6).</summary>
        public string PartsText => string.Join("  ·  ", Parts.Where(p => Diffs.TryGetValue(p.Key, out var d) && d >= 0).Select(p => $"{p.Label} {Diffs[p.Key]}"));
    }

    /// <summary>Searches Chorus Encore and downloads charts from it, the way Bridge (github.com/Geomitron/Bridge)
    /// does: POST https://api.enchor.us/v1/search, then https://files.enchor.us/&lt;md5&gt;.sng. A .sng file is
    /// unpacked into a normal song folder (song.ini + chart + audio + art + video) so videos and tags can be added.</summary>
    static class ChartLibrary
    {
        public const int PerPage = 25;
        static readonly HttpClient Http = MakeClient();

        static HttpClient MakeClient()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("HeroSkinsStudio/1.0");
            return h;
        }

        public static string Clean(string s) => Regex.Replace(s ?? "", "<[^>]+>", "").Trim();

        // ---- search -----------------------------------------------------------------------------------------------

        /// <summary>General search (the same request Bridge sends). Returns the charts on that page and how many were
        /// found in all. A 503 (the API is busy) or a dropped connection is retried up to 4 times, waiting longer each time.</summary>
        public static async Task<(List<EncoreChart> Charts, int Found)> Search(string text, int page, CancellationToken ct)
        {
            var body = new JsonObject
            {
                ["search"] = string.IsNullOrWhiteSpace(text) ? "*" : text.Trim(),
                ["per_page"] = PerPage, ["page"] = page,
                ["instrument"] = null, ["difficulty"] = null, ["drumType"] = null, ["drumsReviewed"] = false,
                ["sort"] = null, ["source"] = "bridge",
            }.ToJsonString();
            int delay = 1000;
            for (int attempt = 0; ; attempt++)
            {
                HttpResponseMessage r = null;
                try { r = await Http.PostAsync("https://api.enchor.us/v1/search", new StringContent(body, Encoding.UTF8, "application/json"), ct); }
                catch (HttpRequestException) when (attempt < 4) { }
                if (r != null && r.IsSuccessStatusCode)
                {
                    var json = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
                    var list = new List<EncoreChart>();
                    var seen = new HashSet<string>();
                    foreach (var d in json?["data"] as JsonArray ?? new JsonArray())
                    {
                        var c = Parse(d);
                        if (c.Md5 != null && seen.Add(c.Md5)) list.Add(c);
                    }
                    return (list, (int?)json?["found"] ?? list.Count);
                }
                if (r != null && r.StatusCode != HttpStatusCode.ServiceUnavailable) throw new Exception($"Chorus Encore answered {(int)r.StatusCode} {r.ReasonPhrase}");
                if (attempt >= 4) throw new Exception("Chorus Encore is busy or can't be reached. Try again in a moment.");
                if (r?.Headers.TryGetValues("X-Search-Backoff-Ms", out var v) == true && int.TryParse(v.FirstOrDefault(), out var ms)) delay = Math.Max(delay, ms);
                if (delay > 30000) throw new Exception("Chorus Encore asked to wait a while. Try again later.");
                await Task.Delay(delay, ct);
                delay *= 2;
            }
        }

        static EncoreChart Parse(JsonNode d)
        {
            string S(string k) { var n = d?[k]; return n == null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString().Trim('"'); }
            int I(string k) { var n = d?[k]; if (n is JsonValue v) { if (v.TryGetValue<int>(out var i)) return i; if (v.TryGetValue<double>(out var x)) return (int)x; if (v.TryGetValue<string>(out var s) && int.TryParse(s, out i)) return i; } return -1; }
            var c = new EncoreChart
            {
                Md5 = S("md5") is { Length: 32 } m ? m : null,
                AlbumArtMd5 = S("albumArtMd5"),
                Name = Clean(S("name")), Artist = Clean(S("artist")), Album = Clean(S("album")), Genre = Clean(S("genre")),
                Year = Clean(S("year")), Charter = Clean(S("charter")),
                LengthMs = I("song_length"),
                HasVideo = d?["hasVideoBackground"] is JsonValue hv && hv.TryGetValue<bool>(out var b) && b,
            };
            foreach (var k in new[] { "diff_guitar", "diff_bass", "diff_rhythm", "diff_drums", "diff_keys", "diff_vocals", "diff_guitarghl", "diff_bassghl" })
                c.Diffs[k] = I(k);
            return c;
        }

        // ---- download and unpack ------------------------------------------------------------------------------------

        /// <summary>Downloads the chart's .sng and unpacks it into a new folder inside <paramref name="parent"/>,
        /// named "Artist - Song" (with the charter added if that name is taken). withVideo = false asks for the
        /// version without the chart's own background video. Returns the new song folder.</summary>
        public static async Task<string> Download(EncoreChart c, string parent, bool withVideo, Action<string> log, CancellationToken ct)
        {
            Directory.CreateDirectory(parent);
            var baseName = SafeName($"{c.Artist} - {c.Name}");
            var dest = Path.Combine(parent, baseName);
            if (Directory.Exists(dest)) dest = Path.Combine(parent, SafeName($"{c.Artist} - {c.Name} ({c.Charter})"));
            if (Directory.Exists(dest)) throw new Exception("A folder for this chart already exists: " + dest);

            var url = $"https://files.enchor.us/{c.Md5}{(c.HasVideo && !withVideo ? "_novideo" : "")}.sng";
            var tmpDir = Path.Combine(Paths.Cache, "downloads");
            Directory.CreateDirectory(tmpDir);
            var sng = Path.Combine(tmpDir, c.Md5 + ".sng");
            try
            {
                log?.Invoke($"Downloading the chart ({url})…");
                using (var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    if (!r.IsSuccessStatusCode) throw new Exception($"The chart download failed: {(int)r.StatusCode} {r.ReasonPhrase}");
                    long total = r.Content.Headers.ContentLength ?? 0, got = 0; int lastPct = -1;
                    await using var src = await r.Content.ReadAsStreamAsync(ct);
                    await using var dst = File.Create(sng);
                    var buf = new byte[1 << 16]; int n;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        got += n;
                        int pct = total > 0 ? (int)(got * 100 / total) : -1;
                        if (pct >= 0 && pct / 10 != lastPct / 10) { lastPct = pct; log?.Invoke($"[download] {pct}% of {total / 1048576.0:0.0} MB"); }
                    }
                }
                log?.Invoke("Unpacking…");
                var part = dest + ".part";
                if (Directory.Exists(part)) Directory.Delete(part, true);
                var files = Unpack(sng, part);
                Directory.Move(part, dest);
                log?.Invoke($"Added {Path.GetFileName(dest)}: {string.Join(", ", files)}");
                return dest;
            }
            finally { try { File.Delete(sng); } catch { } }
        }

        static string SafeName(string s)
        {
            s = Clean(s);
            s = Regex.Replace(s, @"[\\/:*?""<>|⧵\u0000-\u001F]+", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim().TrimEnd('.');
            return s.Length > 120 ? s[..120].Trim() : s;
        }

        /// <summary>Unpacks a .sng file (Chorus Encore's one-file chart package): the metadata becomes song.ini, every
        /// file inside is written to <paramref name="outDir"/>. Format: "SNGPKG", version, 16-byte XOR mask, metadata
        /// (key/value pairs), a file index (name, length, offset), then the file data, each byte XORed with
        /// mask[i % 16] ^ (i &amp; 0xFF) where i counts from the start of that file.</summary>
        public static List<string> Unpack(string sngPath, string outDir)
        {
            using var fs = File.OpenRead(sngPath);
            using var br = new BinaryReader(fs);
            if (Encoding.ASCII.GetString(br.ReadBytes(6)) != "SNGPKG") throw new Exception("Not a .sng chart file.");
            br.ReadUInt32();                         // version
            var mask = br.ReadBytes(16);
            Directory.CreateDirectory(outDir);

            br.ReadUInt64();                         // metadata length
            var count = br.ReadUInt64();
            var ini = new StringBuilder("[song]\n");
            for (ulong i = 0; i < count; i++)
            {
                var k = Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
                var v = Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
                ini.Append(k).Append(" = ").Append(v.Replace("\r", " ").Replace("\n", " ")).Append('\n');
            }
            File.WriteAllText(Path.Combine(outDir, "song.ini"), ini.ToString(), new UTF8Encoding(false));

            br.ReadUInt64();                         // file index length
            var fileCount = br.ReadUInt64();
            var index = new List<(string Name, long Len, long Off)>();
            for (ulong i = 0; i < fileCount; i++)
            {
                var name = Encoding.UTF8.GetString(br.ReadBytes(br.ReadByte()));
                index.Add((name, (long)br.ReadUInt64(), (long)br.ReadUInt64()));
            }
            var written = new List<string> { "song.ini" };
            var buf = new byte[1 << 20];
            foreach (var (name, len, off) in index)
            {
                var safe = Path.GetFileName(name);   // never write outside the song folder
                if (string.IsNullOrWhiteSpace(safe) || safe.Equals("song.ini", StringComparison.OrdinalIgnoreCase)) continue;
                fs.Position = off;
                using var o = File.Create(Path.Combine(outDir, safe));
                long done = 0;
                while (done < len)
                {
                    int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, len - done));
                    if (n <= 0) throw new Exception("The chart file is cut short.");
                    for (int j = 0; j < n; j++) { long p = done + j; buf[j] ^= (byte)(mask[p & 15] ^ (byte)(p & 0xFF)); }
                    o.Write(buf, 0, n);
                    done += n;
                }
                written.Add(safe);
            }
            return written;
        }

        /// <summary>Charts kept as .sng files in the song folders (Clone Hero plays those too): reads just their
        /// metadata (name, artist, charter).</summary>
        public static List<Song> ScanSngFiles()
        {
            var list = new List<Song>();
            foreach (var root in Paths.SongRoots())
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(root, "*.sng", SearchOption.AllDirectories).ToList(); } catch { continue; }
                foreach (var f in files)
                {
                    try
                    {
                        using var fs = File.OpenRead(f);
                        using var br = new BinaryReader(fs);
                        if (Encoding.ASCII.GetString(br.ReadBytes(6)) != "SNGPKG") continue;
                        br.ReadUInt32(); br.ReadBytes(16); br.ReadUInt64();
                        var count = br.ReadUInt64();
                        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        for (ulong i = 0; i < count && i < 500; i++)
                        {
                            var k = Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
                            h[k] = Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
                        }
                        var rel = Path.GetRelativePath(root, Path.GetDirectoryName(f));
                        list.Add(new Song { Folder = f, Name = Clean(h.GetValueOrDefault("name") ?? Path.GetFileNameWithoutExtension(f)), Artist = Clean(h.GetValueOrDefault("artist") ?? ""),
                            Charter = Clean(h.GetValueOrDefault("charter") ?? h.GetValueOrDefault("frets") ?? ""), Pack = rel == "." ? "" : rel.Replace(Path.DirectorySeparatorChar.ToString(), " / ") });
                    }
                    catch { }
                }
            }
            return list;
        }

        /// <summary>Sets genre and playlist in a fresh song folder's song.ini (used for groups like "Bachata").</summary>
        public static void Tag(string folder, string group)
        {
            var ini = Path.Combine(folder, "song.ini");
            var lines = File.ReadAllLines(ini, Encoding.UTF8).Where(l => !Regex.IsMatch(l, @"^\s*(genre|playlist)\s*=", RegexOptions.IgnoreCase)).ToList();
            lines.Add("genre = " + group);
            lines.Add("playlist = " + group);
            File.WriteAllLines(ini, lines, new UTF8Encoding(false));
        }

        /// <summary>A loose identity for "the same song": lower case, no accents, no bracketed extras ("(feat. X)",
        /// "[Remastered]", "(Live)"), no " - 2011 Remaster" tails, and only the main artist (before feat./ft./with/,/&amp;/x).
        /// So "Aventura - Ella Y Yo (feat. Don Omar)" and "Aventura Ft. Don Omar - Ella Y Yo" match.</summary>
        public static string Key(string artist, string name) => MainArtist(artist) + "|" + CoreTitle(name);

        static string Fold(string s)
        {
            s = Clean(s).ToLowerInvariant().Normalize(NormalizationForm.FormD);
            s = new string(s.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
            return s.Replace("&", " and ");
        }

        public static string CoreTitle(string name)
        {
            var s = Fold(name);
            s = Regex.Replace(s, @"^\s*\(([^)]*)\)", "$1 ");                                   // "(Don't Fear) The Reaper": a leading bracket is part of the title
            s = Regex.Replace(s, @"\([^)]*\)|\[[^\]]*\]|\{[^}]*\}", " ");
            s = Regex.Replace(s, @"\s[-–—]\s.*\b(remaster(ed)?|version|edit|mix|live|mono|stereo|acoustic|demo|single)\b.*$", " ");
            s = Regex.Replace(s, @"\b(feat|ft|featuring)\b.*$", " ");
            return Regex.Replace(s, @"[^\p{L}\p{N}]+", "");
        }

        public static string MainArtist(string artist)
        {
            var s = Fold(artist);
            s = Regex.Replace(s, @"\([^)]*\)|\[[^\]]*\]|''.*?''|""[^""]*""", " ");         // nicknames like ''El Torito'' or "El Torito"
            s = Regex.Split(s, @"\s+(feat\.?|ft\.?|featuring|with|x|vs\.?)\s+|\\\\|,|\s+and\s+|/")[0];
            s = Regex.Replace(s, @"^the\s+", "");
            return Regex.Replace(s, @"[^\p{L}\p{N}]+", "");
        }
    }
}
