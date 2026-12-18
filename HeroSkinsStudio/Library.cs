using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>What is already in the game and where new songs go, shared by the Get songs page and the phone
    /// companion: the songs in Clone Hero's folders (for duplicate checks), the folders songs can be saved in, the
    /// groups (pack folders and playlist tags), group suggestions, and the add-a-chart pipeline.</summary>
    static class Library
    {
        static readonly object Gate = new();
        static Dictionary<string, List<Song>> _map = new();
        static Task _loading;

        public static List<(string Path, string Label)> Folders { get; private set; } = new();
        public static string PacksRoot { get; private set; }
        public static List<string> Groups { get; private set; } = new();
        public static bool Loaded { get; private set; }
        /// <summary>Raised (on any thread) when the library or its groups change.</summary>
        public static event Action Changed;

        /// <summary>One song is added at a time, whether it comes from Studio or a phone.</summary>
        public static readonly SemaphoreSlim AddOne = new(1, 1);

        // ---- loading ---------------------------------------------------------------------------------------------

        public static Task EnsureLoaded() { lock (Gate) return _loading ??= Load(); }
        public static Task Reload() { lock (Gate) return _loading = Load(); }

        static async Task Load()
        {
            var songs = await Task.Run(() => VideoTools.ScanSongs(null, CancellationToken.None));
            var packed = await Task.Run(() => ChartLibrary.ScanSngFiles());   // charts kept as .sng files, which Clone Hero also plays
            var map = songs.Concat(packed).GroupBy(s => ChartLibrary.Key(s.Artist, s.Name)).ToDictionary(g => g.Key, g => g.ToList());

            var roots = Paths.SongRoots();
            var parents = songs.Select(s => Path.GetDirectoryName(s.Folder)).Concat(roots).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string RootOf(string p) => roots.FirstOrDefault(x => p.StartsWith(x, StringComparison.OrdinalIgnoreCase));
            string Label(string p) { var r = RootOf(p); if (r == null) return p; var rel = Path.GetRelativePath(r, p); return rel == "." ? Path.GetFileName(r) + " (top folder)" : rel; }
            int Depth(string p) { var r = RootOf(p); if (r == null) return 99; var rel = Path.GetRelativePath(r, p); return rel == "." ? 0 : rel.Split(Path.DirectorySeparatorChar).Length; }
            // pack-like folders only (not every artist or album folder inside the packs)
            var folders = parents.Where(p => Depth(p) <= 3).Select(p => (p, Label(p))).OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).ToList();
            var packsRoot = parents.Select(p => FindUp(p, "Song Packs")).FirstOrDefault(p => p != null);
            var groups = (packsRoot != null && Directory.Exists(packsRoot) ? Directory.GetDirectories(packsRoot).Select(Path.GetFileName) : Enumerable.Empty<string>())
                .Concat(songs.Select(s => s.Playlist).Where(p => !string.IsNullOrWhiteSpace(p)))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            lock (Gate) { _map = map; Folders = folders; PacksRoot = packsRoot; Groups = groups; Loaded = true; }
            Changed?.Invoke();
        }

        static string FindUp(string p, string name)
        {
            for (var d = p; d != null; d = Path.GetDirectoryName(d))
                if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase)) return d;
            try { foreach (var sub in Directory.GetDirectories(p)) if (string.Equals(Path.GetFileName(sub), name, StringComparison.OrdinalIgnoreCase)) return sub; } catch { }
            return null;
        }

        // ---- duplicates ------------------------------------------------------------------------------------------

        public static void MarkCopies(EncoreChart c)
        {
            lock (Gate) c.Copies = _map.TryGetValue(ChartLibrary.Key(c.Artist, c.Name), out var l) ? l.ToList() : new List<Song>();
            c.SameChart = c.Copies.Any(s => s.Charter.Length > 0 && string.Equals(ChartLibrary.Clean(s.Charter), c.Charter, StringComparison.OrdinalIgnoreCase));
        }

        public static void Register(Song s, string group)
        {
            lock (Gate)
            {
                var key = ChartLibrary.Key(s.Artist, s.Name);
                if (!_map.TryGetValue(key, out var l)) _map[key] = l = new List<Song>();
                l.Add(s);
                if (group.Length > 0 && !Groups.Contains(group, StringComparer.OrdinalIgnoreCase))
                    Groups = Groups.Append(group).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            }
            Changed?.Invoke();
        }

        // ---- groups ----------------------------------------------------------------------------------------------

        // genre words that belong to a group even though the group's name isn't in the genre
        static readonly Dictionary<string, string[]> GroupWords = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Hip Hop"] = new[] { "hip hop", "hiphop", "hip-hop", "rap", "trap", "drill", "grime", "r&b", "rnb" },
            ["Bachata"] = new[] { "bachata" },
            ["Reggaeton"] = new[] { "reggaeton", "reggaetón", "urbano", "dembow", "latin trap" },
            ["Latin"] = new[] { "latin", "latino", "salsa", "merengue", "cumbia", "tropical" },
            ["Country"] = new[] { "country", "americana", "bluegrass" },
            ["Metal"] = new[] { "metal", "metalcore", "deathcore", "djent" },
        };

        static string NormG(string s) => Regex.Replace(SmallCaps(s ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD), @"[^a-z0-9&]+", " ").Trim();
        // charts sometimes spell genres in small capitals (ʀᴇɢᴜᴇᴛᴏɴ)
        static string SmallCaps(string s)
        {
            const string from = "ᴀʙᴄᴅᴇꜰɢʜɪᴊᴋʟᴍɴᴏᴘǫʀꜱᴛᴜᴠᴡxʏᴢ", to = "abcdefghijklmnopqrstuvwxyz";
            var a = s.ToCharArray();
            for (int i = 0; i < a.Length; i++) { int k = from.IndexOf(a[i]); if (k >= 0) a[i] = to[k]; }
            return new string(a);
        }

        /// <summary>The existing group a chart fits, from its genre: a group whose name is in the genre
        /// ("Hip Hop/Rap" → Hip Hop), or whose genre words match ("Trap" → Hip Hop). Null when none fits.</summary>
        public static string SuggestGroup(EncoreChart c)
        {
            var g = " " + NormG(c.Genre) + " ";
            List<string> groups; lock (Gate) groups = Groups;
            if (g.Trim().Length > 0)
                foreach (var grp in groups)
                {
                    var n = NormG(grp);
                    if (n.Length > 0 && g.Contains(" " + n + " ")) return grp;
                    if (GroupWords.TryGetValue(grp, out var words) && words.Any(w => g.Contains(" " + NormG(w) + " "))) return grp;
                }
            // music services use broad genres (bachata is just "Latin"): go by where the artist's other songs are.
            // Only style groups count, not game packs like Guitar Hero.
            var artist = NormG((c.Artist ?? "").Split(',')[0]);
            if (artist.Length == 0) return null;
            lock (Gate)
                return _map.Values.SelectMany(l => l).Where(s => NormG(s.Artist) == artist)
                    .SelectMany(s => groups.Where(x => GroupWords.ContainsKey(x) && (string.Equals(x, s.Playlist, StringComparison.OrdinalIgnoreCase) || string.Equals(x, Path.GetFileName(Path.GetDirectoryName(s.Folder) ?? ""), StringComparison.OrdinalIgnoreCase))))
                    .GroupBy(x => x).OrderByDescending(x => x.Count()).FirstOrDefault()?.Key;
        }
        public static bool ValidGroup(string group) => group.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && group.Trim('.', ' ').Length == group.Length;

        // ---- preferences (shared with the phone: where songs go, whether to fetch videos) ------------------------

        static string PrefsFile => Path.Combine(Paths.Cache, "getsongs.txt");

        public static Dictionary<string, string> Prefs()
        {
            var d = new Dictionary<string, string>();
            try { foreach (var l in File.ReadAllLines(PrefsFile)) { var i = l.IndexOf('='); if (i > 0) d[l[..i]] = l[(i + 1)..]; } } catch { }
            return d;
        }

        public static void SavePref(string key, string value)
        {
            var d = Prefs(); d[key] = value;
            try { File.WriteAllLines(PrefsFile, d.Select(kv => kv.Key + "=" + kv.Value)); } catch { }
        }

        /// <summary>The folder new songs go in: the remembered choice, else a folder named "Songs", else the first.</summary>
        public static string DefaultSaveTo()
        {
            var want = Prefs().GetValueOrDefault("saveTo");
            List<(string Path, string Label)> f; lock (Gate) f = Folders;
            if (want != null && f.Any(x => string.Equals(x.Path, want, StringComparison.OrdinalIgnoreCase))) return want;
            return f.FirstOrDefault(x => string.Equals(Path.GetFileName(x.Path), "Songs", StringComparison.OrdinalIgnoreCase)).Path ?? f.FirstOrDefault().Path;
        }

        public static bool FindVideoDefault => Prefs().GetValueOrDefault("video") != "0";

        public static string ParentFor(string saveTo, string group) => group.Length > 0 ? Path.Combine(PacksRoot ?? saveTo, group) : saveTo;

        // ---- adding a chart --------------------------------------------------------------------------------------

        /// <summary>Downloads and unpacks the chart into <paramref name="parent"/>, tags it with the group, and (when
        /// asked and the chart has none) finds, downloads, zooms and lines up a YouTube music video. Returns the new
        /// song folder and whether it ended with a video. Throws if the chart itself couldn't be added.</summary>
        public static async Task<(string Folder, bool Video)> AddChart(EncoreChart c, string parent, string group, bool findVideo, bool keepChartVideo, Action<string> log, CancellationToken ct)
        {
            await AddOne.WaitAsync(ct);
            try
            {
                var folder = await ChartLibrary.Download(c, parent, keepChartVideo, log, ct);
                if (group.Length > 0) { ChartLibrary.Tag(folder, group); log?.Invoke($"Tagged with genre and playlist \"{group}\"."); }
                Register(new Song { Folder = folder, Artist = c.Artist, Name = c.Name, Charter = c.Charter, Pack = group.Length > 0 ? group : Path.GetFileName(parent) }, group);

                var song = new Song { Folder = folder };
                try { song.ReadIni(); } catch { }
                if (song.VideoFile != null) { log?.Invoke("It has its own background video."); return (folder, true); }
                if (!findVideo) return (folder, false);
                return (folder, await FindVideo(folder, log, ct));
            }
            finally { AddOne.Release(); }
        }

        /// <summary>Finds the song's music video on YouTube, downloads it, zooms it to fill the screen and lines it
        /// up with the song. False when there is no good match or a step failed (the reason goes to the log).</summary>
        public static async Task<bool> FindVideo(string folder, Action<string> log, CancellationToken ct)
        {
            if (!VideoTools.ToolsPresent(out var missing)) { log?.Invoke($"Music video skipped: {missing} is missing. Open the Setup page to get it."); return false; }
            var song = new Song { Folder = folder };
            try { song.ReadIni(); } catch { }
            try
            {
                log?.Invoke("Looking for a music video on YouTube…");
                var res = await VideoTools.Search(VideoTools.DefaultQuery(song), 6, song, ct);
                var best = res.OrderByDescending(r => r.Score).FirstOrDefault();
                if (best == null || best.Confidence == "Weak") { log?.Invoke("No good music video match; it will use the random backgrounds. You can pick one on the Song videos page."); return false; }
                log?.Invoke($"Using \"{best.Title}\" ({best.Channel}, {best.Confidence.ToLowerInvariant()} match).");
                if (!await VideoTools.Download(song, best.Id, log, ct)) { log?.Invoke("The video download failed. You can try again on the Song videos page."); return false; }
                await VideoTools.Fill(song, log, ct);
                await VideoTools.Sync(song, log, ct);
                return true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { log?.Invoke("Video step failed: " + e.Message); return false; }
        }
    }
}
