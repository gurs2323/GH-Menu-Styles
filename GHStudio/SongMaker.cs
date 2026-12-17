using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace GHStudio
{
    /// <summary>What the "Make songs" page needs to start a song: artist, title, where the music comes from, and
    /// where the song goes.</summary>
    sealed class NewSong
    {
        public string Artist = "", Title = "", Album = "", Year = "", Genre = "", Charter = "", Group = "";
        public string AudioFile;      // a file on this PC, or
        public string YouTubeId;      // a YouTube video to take the audio from
        public string ArtFile;        // optional cover image, or
        public string ArtUrl;         // a cover from a music service
        public double Bpm = 120;
        public string Parent;         // the folder the song folder goes in
    }

    /// <summary>A song being made, as listed on the page.</summary>
    sealed class SongProject
    {
        public string Folder { get; set; }
        public string Title { get; set; }
        public string Status { get; set; }
        public override string ToString() => Title;
    }

    /// <summary>Makes new songs with Moonscraper Chart Editor: finds or installs Moonscraper, sets up a song folder
    /// (the music as song.ogg, cover art, song.ini and a starter notes.chart with the tempo), opens it in
    /// Moonscraper for charting, and reports how far the chart has got.</summary>
    static class SongMaker
    {
        static string ListFile => Path.Combine(Paths.Cache, "makesongs.txt");
        const string Repo = "FireFox2000000/Moonscraper-Chart-Editor";

        // ---- Moonscraper ------------------------------------------------------------------------------------------

        /// <summary>Moonscraper's exe: the one picked before, else an installed copy (from the uninstall entries in
        /// the registry, or the usual folders). Null when it isn't installed.</summary>
        public static string MoonscraperExe()
        {
            var saved = Library.Prefs().GetValueOrDefault("moonscraper");
            if (saved != null && File.Exists(saved)) return saved;
            var dirs = new List<string>();
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using var b = RegistryKey.OpenBaseKey(hive == Registry.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view);
                        using var u = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                        if (u == null) continue;
                        foreach (var n in u.GetSubKeyNames())
                        {
                            using var k = u.OpenSubKey(n);
                            if (!((k?.GetValue("DisplayName") as string) ?? "").Contains("Moonscraper", StringComparison.OrdinalIgnoreCase)) continue;
                            if (k.GetValue("InstallLocation") is string loc && loc.Length > 0) dirs.Add(loc.Trim('"'));
                            if (k.GetValue("DisplayIcon") is string icon && icon.Length > 0) dirs.Add(Path.GetDirectoryName(icon.Split(',')[0].Trim('"')));
                            if (k.GetValue("UninstallString") is string un && un.Length > 0) dirs.Add(Path.GetDirectoryName(un.Trim('"').Split('"')[0]));
                        }
                    }
                    catch { }
                }
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
            {
                var r = Environment.GetFolderPath(root);
                if (r.Length == 0) continue;
                dirs.Add(Path.Combine(r, "Moonscraper Chart Editor"));
                dirs.Add(Path.Combine(r, "Programs", "Moonscraper Chart Editor"));
            }
            foreach (var d in dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var exe = FindExe(d);
                if (exe != null) return exe;
            }
            return null;
        }

        static string FindExe(string dir)
        {
            try
            {
                return Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories)
                    .Where(f => Path.GetFileName(f).Contains("Moonscraper", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(Path.GetFileName(f), "unins|install|crash|setup", RegexOptions.IgnoreCase))
                    .OrderBy(f => f.Length).FirstOrDefault();
            }
            catch { return null; }
        }

        /// <summary>Remembers a Moonscraper exe the user picked by hand.</summary>
        public static void SetMoonscraperExe(string exe) => Library.SavePref("moonscraper", exe);

        /// <summary>Downloads the newest Windows installer from Moonscraper's GitHub releases and runs it (the user
        /// clicks through it). Returns the installed exe, or null if it couldn't be found afterwards.</summary>
        public static async Task<string> InstallMoonscraper(Action<string> log, CancellationToken ct)
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GHMenuStylesStudio/1.0");
            log("Checking Moonscraper's newest release…");
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct));
            var tag = doc.RootElement.GetProperty("tag_name").GetString();
            var asset = doc.RootElement.GetProperty("assets").EnumerateArray()
                .Select(a => (Name: a.GetProperty("name").GetString(), Url: a.GetProperty("browser_download_url").GetString(), Size: a.GetProperty("size").GetInt64()))
                .FirstOrDefault(a => a.Name.EndsWith(Environment.Is64BitOperatingSystem ? "Win64.exe" : "Win32.exe", StringComparison.OrdinalIgnoreCase));
            if (asset.Url == null) throw new Exception($"Release {tag} has no Windows installer.");
            var dir = Path.Combine(Paths.Cache, "downloads"); Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, asset.Name);
            if (!File.Exists(file) || new FileInfo(file).Length != asset.Size)
            {
                log($"Downloading {asset.Name} ({asset.Size / 1048576.0:0.#} MB)…");
                using var resp = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                var part = file + ".part";
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(part))
                {
                    var buf = new byte[81920]; long got = 0; int n, lastPct = -1;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct); got += n;
                        int pct = (int)(got * 100 / Math.Max(1, asset.Size));
                        if (pct / 10 != lastPct / 10) { lastPct = pct; log($"[download] {pct}%"); }
                    }
                }
                File.Move(part, file, true);
            }
            log($"Running the Moonscraper {tag} installer: click through it, then come back here.");
            using (var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }))
                await p.WaitForExitAsync(ct);
            var exe = MoonscraperExe();
            log(exe != null ? "Moonscraper is installed." : "Couldn't find Moonscraper after installing. Use \"Find it\" to pick Moonscraper's .exe.");
            return exe;
        }

        public static void Open(string folder)
        {
            var exe = MoonscraperExe() ?? throw new Exception("Moonscraper isn't installed yet.");
            var chart = Path.Combine(folder, "notes.chart");
            if (!File.Exists(chart)) chart = Path.Combine(folder, "notes.mid");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
            if (File.Exists(chart)) psi.ArgumentList.Add(chart);
            Process.Start(psi)?.Dispose();
        }

        // ---- finding the music on YouTube -------------------------------------------------------------------------

        /// <summary>YouTube uploads of the song's studio recording, best first: "Topic" channels (the label's own
        /// upload of the record) and "official audio" rank high; live takes, covers, remixes and sped-up edits low.</summary>
        public static async Task<List<SearchResult>> FindAudio(string artist, string title, CancellationToken ct, double lengthSec = 0)
        {
            var res = await VideoTools.Search($"{artist} {title} audio", 8, null, ct);
            string Norm(string s)
            {
                var plain = new string((s ?? "").Normalize(System.Text.NormalizationForm.FormD).Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
                return Regex.Replace(Regex.Replace(plain.ToLowerInvariant().Replace("'", "").Replace("\u2019", ""), @"[^\p{L}\p{Nd} ]", " "), @"\s+", " ").Trim();
            }
            string a = Norm(artist), a1 = Norm(artist.Split(',')[0]);
            // services write "Song (feat. X)" and "Song - 2011 Remaster"
            string t = Norm(Regex.Replace(Regex.Replace(title, @"\(.*?\)|\[.*?\]", ""), @"\s+-\s+.*(remaster|version|edit|mono|stereo|mix|live).*$", "", RegexOptions.IgnoreCase));
            if (t.Length == 0) t = Norm(title);
            // is this upload's title the song's title, and not a longer one that contains it ("Díganle que vuelva")?
            bool Named(string raw) => Regex.Split(raw ?? "", @"\s[-\u2013\u2014|\u2022/]+\s|[\(\)\[\]|""]|\bf(?:ea)?t\.?\s", RegexOptions.IgnoreCase).Append(raw).Any(part =>
            {
                var w = " " + Norm(part) + " ";
                foreach (var who in new[] { a, a1 }) if (who.Length > 0 && who != t) w = w.Replace(" " + who + " ", " ");
                w = Regex.Replace(w, @"\b(official|oficial|music|video|audio|lyrics?|letra|hd|hq|4k|remaster(ed)?|visuali[sz]er|album|full|song|cancion|\d{4})\b", " ");
                return Regex.Replace(w, @"\s+", " ").Trim() == Regex.Replace(Regex.Replace(t, @"\b(official|oficial|music|video|audio|lyrics?|letra|hd|hq|4k|remaster(ed)?|visuali[sz]er|album|full|song|cancion|\d{4})\b", " "), @"\s+", " ").Trim();
            });
            foreach (var r in res)
            {
                string rt = Norm(r.Title), ch = Norm(r.Channel);
                int sc = 0;
                if (Named(r.Title)) sc += 3; else sc -= 3;
                if (a1.Length > 0 && (rt.Contains(a1) || ch.Replace(" ", "").Contains(a1.Replace(" ", "")))) sc += 2; else sc -= 2;
                if (ch.EndsWith(" topic")) sc += 4;
                if (rt.Contains("official audio")) sc += 3;
                if (Regex.IsMatch(rt, @"official (music )?video")) sc += 1;
                if (Regex.IsMatch(rt, @"\blive\b|concert") && !t.Contains("live")) sc -= 4;
                if (Regex.IsMatch(rt, @"\bcover\b|karaoke|instrumental|remix|sped up|slowed|nightcore|8d|reverb|lyrics? video|guitar hero|clone hero|rock band|tutorial|reaction")) sc -= 4;
                // other versions of the song, unless that is what was asked for
                if (Regex.Matches(rt, @"\b(piano|pianoforte|acoustic|acustico|unplugged|demo|mix|taylors version|mtv|session|orchestral|8 bit|radio edit|extended)\b").Any(m => !(" " + Norm(title) + " ").Contains(" " + m.Value + " "))) sc -= 4;
                if (a1.Length > 0 && ch.Replace(" ", "").StartsWith(a1.Replace(" ", ""))) sc += 1;   // the artist's own channel
                if (r.Duration > 900) sc -= 5;
                // the recording's length tells the right version from re-recordings, edits and music videos
                if (lengthSec > 0 && r.Duration > 0)
                {
                    double off = Math.Abs(r.Duration - lengthSec);
                    sc += off <= 3 ? 4 : off <= 8 ? 2 : off <= 20 ? -1 : off <= 60 ? -4 : -7;
                }
                r.Score = sc;
                r.Confidence = sc >= 7 ? "Strong" : sc >= 4 ? "Likely" : "Weak";
            }
            return res.OrderByDescending(r => r.Score).ToList();
        }

        public static string ParseYouTubeId(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            if (Regex.IsMatch(s, @"^[\w-]{11}$")) return s;
            var m = Regex.Match(s, @"(?:youtube\.com/(?:watch\?(?:.*&)?v=|shorts/|embed/|live/)|youtu\.be/|music\.youtube\.com/watch\?(?:.*&)?v=)([\w-]{11})");
            return m.Success ? m.Groups[1].Value : null;
        }

        // ---- creating the song folder -----------------------------------------------------------------------------

        static string Safe(string s) => string.Join("_", (s ?? "").Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');

        /// <summary>Makes the song folder: the music as song.ogg (converted with ffmpeg; from YouTube it is
        /// downloaded first), cover art as album.jpg/png (the YouTube thumbnail, cropped square, when none is
        /// given), song.ini, and a notes.chart with the song's details and tempo, ready to chart in Moonscraper.</summary>
        public static async Task<string> Create(NewSong n, Action<string> log, CancellationToken ct)
        {
            if (!VideoTools.ToolsPresent(out var missing)) throw new Exception($"{missing} is missing. Open the Setup page to get it.");
            Directory.CreateDirectory(n.Parent);
            var baseName = Safe($"{n.Artist} - {n.Title}");
            var folder = Path.Combine(n.Parent, baseName);
            for (int i = 2; Directory.Exists(folder); i++) folder = Path.Combine(n.Parent, $"{baseName} ({i})");
            var work = folder + ".part";
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            try
            {
                // 1. the music
                string source = n.AudioFile;
                if (n.YouTubeId != null)
                {
                    log("Downloading the music from YouTube…");
                    for (int t = 0; t < 3 && source == null; t++)
                    {
                        if (t > 0) { log($"Retrying ({t + 1} of 3)…"); await Task.Delay(5000, ct); }
                        await VideoTools.Run(Paths.YtDlp, new[] { "--no-warnings", "--no-playlist", "--newline", "--ffmpeg-location", Paths.Tools, "-f", "bestaudio",
                            "--write-thumbnail", "--convert-thumbnails", "jpg", "-o", Path.Combine(work, "source.%(ext)s"), "https://www.youtube.com/watch?v=" + n.YouTubeId }, log, ct);
                        source = Directory.GetFiles(work, "source.*").FirstOrDefault(f => !f.EndsWith(".jpg") && !f.EndsWith(".part") && !f.EndsWith(".ytdl"));
                    }
                    if (source == null) throw new Exception("YouTube didn't give the audio. Try again, or use a file on this PC.");
                }
                log("Converting the music for Clone Hero…");
                int lengthMs = 0;
                var code = await VideoTools.Run(Paths.Ffmpeg, new[] { "-v", "info", "-hide_banner", "-y", "-i", source, "-vn", "-map", "0:a:0", "-c:a", "libvorbis", "-q:a", "6", "-ar", "44100", Path.Combine(work, "song.ogg") },
                    l =>
                    {
                        var m = Regex.Match(l, @"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)");
                        if (m.Success && lengthMs == 0) lengthMs = (int)((int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)) * 1000);
                        if (l.Contains("Error", StringComparison.OrdinalIgnoreCase)) log(l);
                    }, ct);
                if (code != 0 || !File.Exists(Path.Combine(work, "song.ogg"))) throw new Exception("ffmpeg couldn't convert the music file.");

                // 2. cover art
                if (n.ArtFile == null && n.ArtUrl != null && await MusicLink.Cover(n.ArtUrl, ct) is { Length: > 0 } cover)
                {
                    var img = Path.Combine(work, "cover.download");
                    await File.WriteAllBytesAsync(img, cover, ct);
                    await VideoTools.Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", img, "-vf", "scale=512:512:force_original_aspect_ratio=increase,crop=512:512", "-frames:v", "1", "-q:v", "3", Path.Combine(work, "album.jpg") }, null, ct);
                    File.Delete(img);
                }
                if (File.Exists(Path.Combine(work, "album.jpg"))) { }
                else if (n.ArtFile != null && File.Exists(n.ArtFile))
                {
                    var ext = Path.GetExtension(n.ArtFile).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg") File.Copy(n.ArtFile, Path.Combine(work, ext == ".png" ? "album.png" : "album.jpg"));
                    else await VideoTools.Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", n.ArtFile, "-vf", "scale=512:512:force_original_aspect_ratio=increase,crop=512:512", Path.Combine(work, "album.png") }, null, ct);
                }
                else if (File.Exists(Path.Combine(work, "source.jpg")))
                    await VideoTools.Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", Path.Combine(work, "source.jpg"), "-vf", "crop=min(iw\\,ih):min(iw\\,ih),scale=512:512", "-q:v", "3", Path.Combine(work, "album.jpg") }, null, ct);
                foreach (var f in Directory.GetFiles(work, "source.*")) File.Delete(f);

                // 3. song.ini and the starter chart
                var ini = new StringBuilder("[song]\r\n");
                void Kv(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) ini.Append($"{k} = {v.Trim()}\r\n"); }
                Kv("name", n.Title); Kv("artist", n.Artist); Kv("album", n.Album); Kv("genre", n.Genre.Length > 0 ? n.Genre : n.Group); Kv("year", n.Year);
                Kv("charter", n.Charter); Kv("playlist", n.Group);
                if (lengthMs > 0) Kv("song_length", lengthMs.ToString(CultureInfo.InvariantCulture));
                Kv("preview_start_time", lengthMs > 60000 ? (lengthMs / 3).ToString(CultureInfo.InvariantCulture) : "0");
                Kv("delay", "0"); Kv("loading_phrase", "Made with GH Menu Styles Studio and Moonscraper");
                File.WriteAllText(Path.Combine(work, "song.ini"), ini.ToString(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(work, "notes.chart"), StarterChart(n), new UTF8Encoding(false));

                Directory.Move(work, folder);
            }
            catch { try { Directory.Delete(work, true); } catch { } throw; }

            if (n.Group.Length > 0) ChartLibrary.Tag(folder, n.Group);
            Remember(folder);
            log($"Song folder ready: {folder}");
            return folder;
        }

        /// <summary>Makes a whole song without anyone watching (a phone asked for it): finds the music, sets up the
        /// folder, writes the draft chart, and looks for a music video. Returns the folder and the chart's summary.</summary>
        public static async Task<(string Folder, string Summary, bool Video)> MakeFrom(SongInfo s, string parent, string group, bool findVideo, Action<string> log, CancellationToken ct)
        {
            await Library.AddOne.WaitAsync(ct);
            try
            {
                var id = s.YouTubeId;
                if (id == null)
                {
                    log("Finding the music on YouTube…");
                    var best = (await FindAudio(s.Artist, s.Title, ct, s.LengthSec)).FirstOrDefault();
                    if (best == null || best.Confidence == "Weak") throw new Exception("No good match for this recording on YouTube. Paste a YouTube link to the song instead.");
                    log($"Using \"{best.Title}\" ({best.Channel}).");
                    id = best.Id;
                }
                var charter = Library.Prefs().GetValueOrDefault("charter");
                var folder = await Create(new NewSong
                {
                    Artist = s.Artist, Title = s.Title, Album = s.Album, Year = s.Year, Genre = s.Genre, Group = group, ArtUrl = s.ArtUrl,
                    Charter = string.IsNullOrWhiteSpace(charter) ? "Auto-chart" : charter, YouTubeId = id, Parent = parent,
                }, log, ct);
                string summary;
                try
                {
                    log("Writing the chart…");
                    summary = (await AutoCharter.Run(folder, new AutoCharter.Options(), log, ct)).Summary;
                }
                catch
                {
                    // without notes the song can't be played: don't leave an empty one in the game
                    Forget(folder); try { Directory.Delete(folder, true); } catch { }
                    throw;
                }
                Library.Register(new Song { Folder = folder, Artist = s.Artist, Name = s.Title, Charter = charter ?? "", Pack = group.Length > 0 ? group : Path.GetFileName(parent) }, group);
                return (folder, summary, findVideo && await Library.FindVideo(folder, log, ct));
            }
            finally { Library.AddOne.Release(); }
        }

        static string Q(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";

        static string StarterChart(NewSong n)
        {
            var bpm = (long)Math.Round(Math.Clamp(n.Bpm, 20, 400) * 1000);
            return "[Song]\r\n{\r\n" +
                $"  Name = {Q(n.Title)}\r\n  Artist = {Q(n.Artist)}\r\n  Charter = {Q(n.Charter)}\r\n  Album = {Q(n.Album)}\r\n  Year = {Q(n.Year.Length > 0 ? ", " + n.Year : "")}\r\n" +
                "  Offset = 0\r\n  Resolution = 192\r\n  Player2 = bass\r\n  Difficulty = 0\r\n  PreviewStart = 0\r\n  PreviewEnd = 0\r\n" +
                $"  Genre = {Q(n.Genre)}\r\n  MediaType = \"cd\"\r\n  MusicStream = \"song.ogg\"\r\n}}\r\n" +
                $"[SyncTrack]\r\n{{\r\n  0 = TS 4\r\n  0 = B {bpm}\r\n}}\r\n" +
                "[Events]\r\n{\r\n}\r\n";
        }

        // ---- the list of songs being made -------------------------------------------------------------------------

        static void Remember(string folder)
        {
            var l = Remembered(); l.Remove(folder); l.Insert(0, folder);
            try { File.WriteAllLines(ListFile, l); } catch { }
        }

        public static void Forget(string folder)
        {
            var l = Remembered(); l.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
            try { File.WriteAllLines(ListFile, l); } catch { }
        }

        static List<string> Remembered()
        {
            try { return File.ReadAllLines(ListFile).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); } catch { return new List<string>(); }
        }

        public static List<SongProject> Projects() =>
            Remembered().Where(Directory.Exists).Select(f =>
            {
                var s = new Song { Folder = f };
                try { s.ReadIni(); } catch { }
                return new SongProject { Folder = f, Title = s.Artist.Length > 0 ? $"{s.Artist} - {s.Name}" : Path.GetFileName(f), Status = Progress(f) };
            }).ToList();

        static readonly Dictionary<string, string> Parts = new()
        {
            ["Single"] = "guitar", ["DoubleBass"] = "bass", ["DoubleRhythm"] = "rhythm", ["Drums"] = "drums", ["Keyboard"] = "keys",
            ["GHLSingle"] = "6-fret guitar", ["GHLBass"] = "6-fret bass", ["DoubleGuitar"] = "co-op guitar",
        };

        /// <summary>How far the chart has got: notes per part and difficulty in notes.chart, e.g.
        /// "guitar: Expert 512, Hard 380 · drums: Expert 440".</summary>
        public static string Progress(string folder)
        {
            var chart = Path.Combine(folder, "notes.chart");
            if (!File.Exists(chart)) return File.Exists(Path.Combine(folder, "notes.mid")) ? "Charted (MIDI)" : "No chart file";
            var counts = new Dictionary<string, Dictionary<string, int>>();
            string section = null;
            try
            {
                foreach (var raw in File.ReadLines(chart))
                {
                    var l = raw.Trim();
                    if (l.StartsWith("[")) { section = l.Trim('[', ']'); continue; }
                    if (section == null) continue;
                    var m = Regex.Match(section, "^(Expert|Hard|Medium|Easy)(.+)$");
                    if (!m.Success || !Regex.IsMatch(l, @"^\d+\s*=\s*N\s+\d+")) continue;
                    var part = Parts.GetValueOrDefault(m.Groups[2].Value, m.Groups[2].Value);
                    if (!counts.TryGetValue(part, out var d)) counts[part] = d = new Dictionary<string, int>();
                    d[m.Groups[1].Value] = d.GetValueOrDefault(m.Groups[1].Value) + 1;
                }
            }
            catch (IOException) { return "Open in Moonscraper"; }
            if (counts.Count == 0) return "Not charted yet";
            var order = new[] { "Expert", "Hard", "Medium", "Easy" };
            return string.Join(" · ", counts.Select(p => p.Key + ": " + string.Join(", ", order.Where(p.Value.ContainsKey).Select(o => $"{o} {p.Value[o]}"))));
        }
    }
}
