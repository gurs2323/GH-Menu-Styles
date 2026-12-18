using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>One chart folder (song.ini) and its background video.</summary>
    sealed class Song : INotifyPropertyChanged
    {
        public string Folder;
        // properties (not fields) so the song grid can bind to them
        public string Name { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string Year { get; set; } = "";
        public string Pack { get; set; } = "";
        public string Genre = "", Playlist = "", Charter = "";
        public int LengthMs;
        public string VideoFile;      // full path, or null
        public int VideoStartMs;
        public string VideoSource;    // "youtube:<id>" written by Studio / the batch tools
        public string IniPath => Path.Combine(Folder, "song.ini");
        public string AlbumArt => new[] { "album.png", "album.jpg", "album.jpeg" }.Select(f => Path.Combine(Folder, f)).FirstOrDefault(File.Exists);

        // grid columns
        public string HasVideoText => VideoFile != null ? "✔" : "";
        public string OffsetText => VideoFile == null ? "" : (Math.Round(VideoStartMs / 1000.0, 2) + 0.0).ToString("0.00", CultureInfo.InvariantCulture) + " s";
        public string LengthText => LengthMs <= 0 ? "" : $"{LengthMs / 60000}:{LengthMs / 1000 % 60:00}";
        public string YouTubeId => VideoSource != null && VideoSource.StartsWith("youtube:") ? VideoSource[8..] : null;

        public event PropertyChangedEventHandler PropertyChanged;
        public void Changed() { foreach (var p in new[] { nameof(HasVideoText), nameof(OffsetText) }) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p)); }

        static readonly string[] VideoNames = { "video.mp4", "video.webm", "video.mkv", "video.avi", "video.vp8", "video.ogv", "video.mov" };

        public void ReadIni()
        {
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in File.ReadAllLines(IniPath, Encoding.UTF8))
            {
                var m = Regex.Match(l, @"^\s*([\w]+)\s*=\s*(.*?)\s*$");
                if (m.Success) h[m.Groups[1].Value] = m.Groups[2].Value;
            }
            string G(string k) => h.TryGetValue(k, out var v) ? Regex.Replace(v, "<[^>]+>", "") : "";
            Name = G("name"); Artist = G("artist"); Album = G("album"); Year = G("year"); Genre = G("genre"); Playlist = G("playlist"); Charter = G("charter") is { Length: > 0 } ch ? ch : G("frets");
            int.TryParse(G("song_length"), out LengthMs);
            int.TryParse(G("video_start_time"), out VideoStartMs);
            VideoSource = h.TryGetValue("video_source", out var vs) ? vs : null;
            VideoFile = VideoNames.Select(n => Path.Combine(Folder, n)).FirstOrDefault(File.Exists);
            if (string.IsNullOrEmpty(Name)) Name = Path.GetFileName(Folder);
        }

        /// <summary>Sets (or adds) key = value in song.ini; the first change keeps the original as song.ini.before-video.</summary>
        public void WriteIni(string key, string value)
        {
            var backup = IniPath + ".before-video";
            if (!File.Exists(backup)) File.Copy(IniPath, backup);
            var lines = File.ReadAllLines(IniPath, Encoding.UTF8).ToList();
            int i = lines.FindIndex(l => Regex.IsMatch(l, $@"^\s*{key}\s*=", RegexOptions.IgnoreCase));
            if (value == null) { if (i >= 0) lines.RemoveAt(i); }
            else if (i >= 0) lines[i] = $"{key} = {value}";
            else lines.Add($"{key} = {value}");
            File.WriteAllLines(IniPath, lines, new UTF8Encoding(false));
        }
    }

    sealed class SearchResult
    {
        public string Id, Title, Channel;
        public double Duration, Views;
        public int Score; public string Confidence;
        public string Url => "https://www.youtube.com/watch?v=" + Id;
        public string Thumb => $"https://i.ytimg.com/vi/{Id}/mqdefault.jpg";
        public string Info => $"{Channel} · {(int)Duration / 60}:{(int)Duration % 60:00}" + (Views > 0 ? $" · {FormatViews(Views)} views" : "");
        static string FormatViews(double v) => v >= 1e9 ? $"{v / 1e9:0.#}B" : v >= 1e6 ? $"{v / 1e6:0.#}M" : v >= 1e3 ? $"{v / 1e3:0.#}K" : $"{v:0}";
    }

    /// <summary>yt-dlp / ffmpeg work: searching YouTube, downloading a video into a song folder, and lining it up.</summary>
    static class VideoTools
    {
        public static bool ToolsPresent(out string missing)
        {
            missing = string.Join(", ", new[] { Paths.YtDlp, Paths.Ffmpeg }.Where(p => !File.Exists(p)).Select(Path.GetFileName));
            return missing.Length == 0;
        }

        public static List<Song> ScanSongs(IProgress<int> progress, CancellationToken ct)
        {
            var songs = new List<Song>();
            foreach (var root in Paths.SongRoots())
            {
                foreach (var ini in Directory.EnumerateFiles(root, "song.ini", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var dir = Path.GetDirectoryName(ini);
                    var rel = Path.GetRelativePath(root, dir).Split(Path.DirectorySeparatorChar);
                    var s = new Song { Folder = dir, Pack = rel.Length > 1 ? string.Join(" / ", rel.Take(rel.Length - 1).TakeLast(2)) : "" };
                    try { s.ReadIni(); songs.Add(s); } catch { }
                    progress?.Report(songs.Count);
                }
            }
            return songs.OrderBy(s => s.Artist, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ---- processes -----------------------------------------------------------------------------------------

        public static async Task<int> Run(string exe, IEnumerable<string> args, Action<string> line, CancellationToken ct)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) line?.Invoke(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) line?.Invoke(e.Data); };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            using (ct.Register(() => { try { p.Kill(true); } catch { } }))
                await p.WaitForExitAsync();
            ct.ThrowIfCancellationRequested();
            return p.ExitCode;
        }

        // ---- search and scoring ----------------------------------------------------------------------------------

        public static string DefaultQuery(Song s) => $"{s.Artist} {CleanName(s.Name)} official music video";

        static string CleanName(string n) => Regex.Replace(n ?? "", @"\s*\((Cover|Vocal Version|Pop Mix|Live|Remaster(ed)?|\d{4} Remaster|Master Recording|Re-?recording|Single Version|Radio Edit|Album Version)[^)]*\)", "", RegexOptions.IgnoreCase).Trim();

        public static async Task<List<SearchResult>> Search(string query, int count, Song forScoring, CancellationToken ct)
        {
            var list = new List<SearchResult>();
            await Run(Paths.YtDlp, new[] { "--flat-playlist", "--encoding", "utf-8", "--no-warnings", "--ignore-errors", "--print", "%(id)s|%(title)s|%(channel)s|%(duration)s|%(view_count)s", $"ytsearch{count}:{query}" },
                l =>
                {
                    var p = l.Split('|');
                    if (p.Length < 5 || p[0].Length != 11) return;
                    var r = new SearchResult { Id = p[0], Title = string.Join("|", p.Skip(1).Take(p.Length - 4)), Channel = p[^3] };
                    double.TryParse(p[^2], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Duration);
                    double.TryParse(p[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Views);
                    lock (list) list.Add(r);
                }, ct);
            if (forScoring != null) foreach (var r in list) Score(forScoring, r);
            return list;
        }

        static string Norm(string s)
        {
            s = (s ?? "").Normalize(NormalizationForm.FormD);
            s = new string(s.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
            s = s.Replace("&", " and ");
            s = Regex.Replace(s, "['’`]", "");
            s = Regex.Replace(s, "[^a-z0-9 ]", " ");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
        static bool Has(string hay, string needle) => needle.Length > 0 && $" {hay} ".Contains($" {needle} ");

        /// <summary>Same rules as the batch picker: official music videos close to the song's length score high;
        /// live takes, lyric videos, audio uploads, covers and game footage score low.</summary>
        public static void Score(Song s, SearchResult r)
        {
            string name = Norm(CleanName(s.Name)), artist = Norm(s.Artist), t = Norm(r.Title), ch = Norm(r.Channel);
            double len = s.LengthMs / 1000.0;
            int sc = 0;
            if (Has(t, name)) sc += 3; else if (name.Length > 0 && t.Contains(name)) sc += 2;
            if (Has(t, artist) || ch.Replace(" ", "").Contains(artist.Replace(" ", ""))) sc += 2;
            if (Regex.IsMatch(ch, "vevo$") || ch.Contains("official")) sc += 2;
            if (Regex.IsMatch(t, @"official (music )?video|music video|official hd video|\(official\)")) sc += 2;
            if (!Regex.IsMatch(name, @"\blive\b") && Regex.IsMatch(t, @"\blive\b|in concert|concert")) sc -= 3;
            if (t.Contains("lyric")) sc -= 2;
            if (Regex.IsMatch(t, @"official audio|\baudio\b|visualizer|visualiser")) sc -= 3;
            if (Regex.IsMatch(t, @"\bcover\b|karaoke|instrumental|backing track|remix|8 bit|nightcore|slowed")) sc -= 4;
            if (Regex.IsMatch(t, @"guitar hero|rock band|clone hero|\bexpert\b|\bfc\b|full combo|drum cam|playthrough|tutorial|lesson|reaction|how to play")) sc -= 6;
            if (Regex.IsMatch(ch, @"\btopic$")) sc -= 5;
            if (!(Regex.IsMatch(t, @"video|\bmv\b|\bpv\b") || Regex.IsMatch(ch, "vevo$"))) sc -= 2;
            if (r.Duration > 0 && len > 0)
            {
                double ratio = r.Duration / len;
                if (ratio < 0.6 || ratio > 2.0) sc -= 3; else if (ratio >= 0.85 && ratio <= 1.5) sc += 1;
            }
            r.Score = sc;
            r.Confidence = sc >= 7 ? "Strong" : sc >= 4 ? "Likely" : "Weak";
        }

        // ---- download ------------------------------------------------------------------------------------------

        const string VideoFormat = "bv*[height<=720][vcodec^=avc1][ext=mp4]/bv*[height<=720][ext=mp4]/bv*[height<=720]";

        /// <summary>Downloads the video (no sound, at most 720p) into the song folder as video.mp4, replacing any
        /// earlier video only once the new one is complete. YouTube now and then refuses (403), so it tries 4 times.</summary>
        public static async Task<bool> Download(Song s, string id, Action<string> log, CancellationToken ct)
        {
            var tmp = Path.Combine(s.Folder, "video.studio-download");
            foreach (var f in Directory.GetFiles(s.Folder, "video.studio-download*")) File.Delete(f);
            string got = null;
            for (int t = 0; t < 4 && got == null; t++)
            {
                if (t > 0) { log?.Invoke($"Retrying ({t + 1} of 4)…"); await Task.Delay(6000, ct); }
                await Run(Paths.YtDlp, new[] { "--no-warnings", "--no-playlist", "--newline", "--ffmpeg-location", Paths.Tools, "-f", VideoFormat, "--remux-video", "mp4", "-o", tmp + ".%(ext)s", "https://www.youtube.com/watch?v=" + id }, log, ct);
                got = Directory.GetFiles(s.Folder, "video.studio-download.mp4").FirstOrDefault();
            }
            if (got == null) return false;
            // YouTube sends fragmented (DASH) MP4s, which Windows and Clone Hero can't seek: repackage into a
            // normal MP4 (stream copy, no quality loss)
            log?.Invoke("Repackaging the video for Clone Hero…");
            var plain = Path.Combine(s.Folder, "video.studio-download-plain.mp4");
            await Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", got, "-c", "copy", "-movflags", "+faststart", plain }, log, ct);
            if (File.Exists(plain) && new FileInfo(plain).Length > 100_000) { File.Delete(got); got = plain; }
            // swap in: the old video goes to the Recycle Bin
            foreach (var old in Directory.GetFiles(s.Folder, "video.*").Where(f => !f.Contains("studio-download")))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(old, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            File.Move(got, Path.Combine(s.Folder, "video.mp4"));
            s.WriteIni("video_source", "youtube:" + id);
            s.ReadIni(); s.Changed();
            return true;
        }

        /// <summary>Uses a video file from disk (copied into the song folder as video.&lt;ext&gt;).</summary>
        public static void UseLocalFile(Song s, string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var tmp = Path.Combine(s.Folder, "video.studio-copy" + ext);
            File.Copy(file, tmp, true);
            foreach (var old in Directory.GetFiles(s.Folder, "video.*").Where(f => !f.Contains("studio-copy")))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(old, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            File.Move(tmp, Path.Combine(s.Folder, "video" + ext));
            s.WriteIni("video_source", "file:" + Path.GetFileName(file));
            s.ReadIni(); s.Changed();
        }

        public static void Remove(Song s)
        {
            foreach (var old in Directory.GetFiles(s.Folder, "video.*"))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(old, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            s.WriteIni("video_source", null);
            s.WriteIni("video_start_time", "0");
            s.ReadIni(); s.Changed();
        }

        // ---- fill the screen ------------------------------------------------------------------------------------

        /// <summary>Zooms a 4:3 or letterboxed video to fill 16:9: finds the real picture area (ignoring black bars
        /// baked into the video), crops it to 16:9 and re-encodes at 1280x720. Already full-screen 16:9 videos are
        /// left alone. The original is kept as video-original.&lt;ext&gt;.bak. Returns true if it changed the video.</summary>
        public static async Task<bool> Fill(Song s, Action<string> log, CancellationToken ct)
        {
            var v = s.VideoFile;
            if (v == null) return false;
            log?.Invoke("Checking the picture area…");
            int W = 0, H = 0;
            await Run(Path.Combine(Paths.Tools, "ffprobe.exe"), new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", v },
                l => { var p = l.Split( ); if (p.Length >= 2) { int.TryParse(p[0], out W); int.TryParse(p[1], out H); } }, ct);
            Match crop = null;
            await Run(Paths.Ffmpeg, new[] { "-hide_banner", "-i", v, "-vf", "fps=1,cropdetect=limit=24:round=2:reset=0", "-an", "-f", "null", "-" },
                l => { var m = Regex.Match(l, @"crop=(\d+):(\d+):(\d+):(\d+)"); if (m.Success) crop = m; }, ct);
            if (crop == null || W == 0) { log?.Invoke("Couldn't measure the video."); return false; }
            int CW = int.Parse(crop.Groups[1].Value), CH = int.Parse(crop.Groups[2].Value), CX = int.Parse(crop.Groups[3].Value), CY = int.Parse(crop.Groups[4].Value);
            double a = (double)CW / CH;
            bool low = H < 700;   // low-resolution source: also denoise, upscale carefully and sharpen a little
            if (CW >= 0.97 * W && CH >= 0.97 * H && a >= 1.72 && a <= 1.84 && !low) { log?.Invoke("The video already fills a 16:9 screen."); return false; }
            int cw, ch;
            if (a < 16.0 / 9) { cw = CW; ch = (int)Math.Floor(CW * 9.0 / 16 / 2) * 2; } else { ch = CH; cw = (int)Math.Floor(CH * 16.0 / 9 / 2) * 2; }
            int cx = CX + (CW - cw) / 2, cy = CY + (CH - ch) / 2;
            log?.Invoke(low ? $"Cleaning up the {W}x{H} video and upscaling it to 720p, filling the screen (this takes a little while)…" : $"Zooming the {CW}x{CH} picture to fill the screen (re-encoding, this takes a little while)…");
            var tmp = Path.Combine(s.Folder, "video.studio-fill.mp4");
            await Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", v, "-vf", (low ? "hqdn3d=2:1.5:4:4," : "") + $"crop={cw}:{ch}:{cx}:{cy},scale=1280:720:flags=lanczos," + (low ? "unsharp=5:5:0.7:5:5:0," : "") + "setsar=1", "-an",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p", "-movflags", "+faststart", tmp }, log, ct);
            if (!File.Exists(tmp) || new FileInfo(tmp).Length < 200_000) { try { File.Delete(tmp); } catch { } log?.Invoke("Re-encoding failed; the video is unchanged."); return false; }
            var bak = Path.Combine(s.Folder, "video-original" + Path.GetExtension(v) + ".bak");
            if (File.Exists(bak)) File.Delete(v); else File.Move(v, bak);
            File.Move(tmp, Path.Combine(s.Folder, "video.mp4"));
            s.ReadIni(); s.Changed();
            log?.Invoke("Done: the video now fills the screen (original kept as " + Path.GetFileName(bak) + ").");
            return true;
        }

        // ---- sync ----------------------------------------------------------------------------------------------

        static async Task<string> VideoAudio(Song s, Action<string> log, CancellationToken ct)
        {
            // a video file that still has its sound can be used directly
            if (s.VideoFile != null)
            {
                bool hasAudio = false;
                await Run(Path.Combine(Paths.Tools, "ffprobe.exe"), new[] { "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0", s.VideoFile }, l => { if (l.Trim().Length > 0) hasAudio = true; }, ct);
                if (hasAudio) return s.VideoFile;
            }
            var id = s.YouTubeId;
            if (id == null) return null;
            var dir = Path.Combine(Paths.Cache, "audio");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, id + ".m4a");
            for (int t = 0; t < 4 && !File.Exists(file); t++)
            {
                if (t > 0) await Task.Delay(5000, ct);
                log?.Invoke("Fetching the video's sound to line it up…");
                await Run(Paths.YtDlp, new[] { "--no-warnings", "--no-playlist", "-q", "--ffmpeg-location", Paths.Tools, "-f", "ba[ext=m4a]", "-o", file, "https://www.youtube.com/watch?v=" + id }, null, ct);
            }
            return File.Exists(file) ? file : null;
        }

        /// <summary>Finds where in the video the song starts and writes video_start_time. Returns null if the
        /// sound didn't match well enough (then the video starts with the song).</summary>
        public static async Task<int?> Sync(Song s, Action<string> log, CancellationToken ct)
        {
            var audio = await VideoAudio(s, log, ct);
            if (audio == null) { log?.Invoke("Couldn't get the video's sound, so it can't be lined up automatically."); return null; }
            var stems = Directory.GetFiles(s.Folder).Where(f => new[] { ".ogg", ".opus", ".mp3", ".wav" }.Contains(Path.GetExtension(f).ToLowerInvariant()) && !Path.GetFileName(f).StartsWith("preview", StringComparison.OrdinalIgnoreCase)).ToList();
            if (stems.Count == 0) { log?.Invoke("This song has no audio files to compare with."); return null; }
            log?.Invoke("Comparing the song with the video…");
            var tmp = Path.Combine(Paths.Cache, "sync-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var args = new List<string> { "-v", "error", "-y" };
                foreach (var st in stems) { args.Add("-i"); args.Add(st); }
                if (stems.Count > 1) { args.Add("-filter_complex"); args.Add($"amix=inputs={stems.Count}:normalize=0"); }
                args.AddRange(new[] { "-t", "100", "-ac", "1", "-ar", "8000", "-f", "f32le", Path.Combine(tmp, "song.f32") });
                await Run(Paths.Ffmpeg, args, null, ct);
                await Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", audio, "-t", "170", "-ac", "1", "-ar", "8000", "-f", "f32le", Path.Combine(tmp, "video.f32") }, null, ct);
                var r = await Task.Run(() => AudioSync.Align(Path.Combine(tmp, "song.f32"), Path.Combine(tmp, "video.f32"), 60, 15), ct);
                var p = r.Split('|');
                int off = int.Parse(p[0], CultureInfo.InvariantCulture), agree = int.Parse(p[2], CultureInfo.InvariantCulture);
                if (agree < 2) { log?.Invoke("The video's sound doesn't match the song closely (probably a different edit), so it starts with the song."); s.WriteIni("video_start_time", "0"); s.ReadIni(); s.Changed(); return null; }
                s.WriteIni("video_start_time", off.ToString(CultureInfo.InvariantCulture));
                s.ReadIni(); s.Changed();
                log?.Invoke($"Lined up: the song starts {off / 1000.0:0.00} s into the video ({agree} of 3 checks agree).");
                return off;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}
