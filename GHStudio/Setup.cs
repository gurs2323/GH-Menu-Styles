using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GHStudio
{
    /// <summary>Gets a PC ready: the mod loader (BepInEx) and the mod in the game folder, and the download tools
    /// (yt-dlp, ffmpeg). Everything comes from its official page; the mod itself is inside this app.</summary>
    static class Setup
    {
        // the BepInEx build the mod is made and tested with
        const string BepInExUrl = "https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip";
        public const string GhlarpPage = "https://github.com/arceuss/GHLarp";
        public const string GamePage = "https://clonehero.net";

        /// <summary>Something was installed or the game folder changed (pages reload).</summary>
        public static event Action Changed;
        public static void RaiseChanged() => Changed?.Invoke();

        // ---- what is there ---------------------------------------------------------------------------------------

        public static bool GameFound => Paths.IsGame(Paths.Game);
        public static bool LoaderInstalled => File.Exists(Path.Combine(Paths.Game, "winhttp.dll")) && File.Exists(Path.Combine(Paths.Game, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll"));
        static string ModDll => Path.Combine(Paths.Plugin, "GHMenuStyles.dll");
        public static bool ModInstalled => File.Exists(ModDll);
        /// <summary>The installed mod differs from the one inside this app.</summary>
        public static bool ModOutdated
        {
            get
            {
                var mine = EmbeddedMod();
                try { return mine != null && ModInstalled && !SHA256.HashData(File.ReadAllBytes(ModDll)).SequenceEqual(SHA256.HashData(mine)); } catch { return false; }
            }
        }
        public static bool ToolsInstalled => File.Exists(Paths.YtDlp) && File.Exists(Paths.Ffmpeg) && File.Exists(Path.Combine(Paths.Tools, "ffprobe.exe"));
        /// <summary>The game has been started with the mod at least once (the mod writes its settings file then).</summary>
        public static bool StartedOnce => File.Exists(Paths.ModConfig);
        public static bool GhlarpInstalled => Directory.Exists(Path.Combine(Paths.Game, "ghlarp"));
        public static bool Ready => GameFound && LoaderInstalled && ModInstalled && ToolsInstalled;

        public static bool GameRunning
        {
            get
            {
                var all = Process.GetProcessesByName("Clone Hero");
                try { return all.Length > 0; } finally { foreach (var p in all) p.Dispose(); }
            }
        }

        static byte[] EmbeddedMod()
        {
            using var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("GHMenuStyles.dll");
            if (st == null) return null;
            using var ms = new MemoryStream(); st.CopyTo(ms); return ms.ToArray();
        }

        // ---- installing --------------------------------------------------------------------------------------------

        /// <summary>Installs whatever is missing. Safe to run again: finished parts are skipped.</summary>
        public static async Task InstallMissing(Action<string> log, CancellationToken ct)
        {
            if (!GameFound) throw new Exception("Pick your Clone Hero folder first.");
            if (!LoaderInstalled || !ModInstalled || ModOutdated)
            {
                if (GameRunning) throw new Exception("Close Clone Hero first, then try again.");
                CheckWritable();
                if (!LoaderInstalled) await InstallLoader(log, ct);
                InstallMod(log);
            }
            if (!ToolsInstalled) await InstallTools(log, ct);
            // a place for songs, when the game has none yet (Clone Hero's own default folder)
            if (Paths.SongRoots().Count == 0) Directory.CreateDirectory(Path.Combine(Paths.Data, "Songs"));
            RaiseChanged();
        }

        static void CheckWritable()
        {
            var probe = Path.Combine(Paths.Game, "ghstudio-" + Guid.NewGuid().ToString("N") + ".tmp");
            try { File.WriteAllText(probe, ""); File.Delete(probe); }
            catch (UnauthorizedAccessException) { throw new Exception("Windows won't let Studio change that folder. Move Clone Hero out of Program Files (your Documents folder works well), then pick it again."); }
        }

        static async Task InstallLoader(Action<string> log, CancellationToken ct)
        {
            log("Getting BepInEx, the mod loader (33 MB)…");
            var zip = await Download(BepInExUrl, null, log, ct);
            try { log("Adding the mod loader to the game…"); await Task.Run(() => UnpackInto(zip, Paths.Game), ct); }
            finally { TryDelete(zip); }
            if (!LoaderInstalled) throw new Exception("The mod loader didn't unpack as expected.");
            // asks the mod to hide the loader's text window after the first start
            var cfg = Path.Combine(Paths.Game, "BepInEx", "config");
            if (!File.Exists(Path.Combine(cfg, "BepInEx.cfg"))) { Directory.CreateDirectory(cfg); File.WriteAllText(Path.Combine(cfg, "ghstudio-hide-console"), ""); }
        }

        /// <summary>Unpacks a zip over a folder. A file that is already there is kept as a .before-ghstudio copy.</summary>
        internal static void UnpackInto(string zip, string folder)
        {
            var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            using var z = ZipFile.OpenRead(zip);
            foreach (var e in z.Entries)
            {
                var to = Path.GetFullPath(Path.Combine(root, e.FullName));
                if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("The download isn't what was expected.");
                if (e.Name.Length == 0) { Directory.CreateDirectory(to); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                if (File.Exists(to) && !File.Exists(to + ".before-ghstudio")) File.Copy(to, to + ".before-ghstudio");
                e.ExtractToFile(to, true);
            }
        }

        static void InstallMod(Action<string> log)
        {
            var mod = EmbeddedMod() ?? throw new Exception("This copy of Studio was built without the mod inside it.");
            log(ModInstalled ? "Updating the mod…" : "Adding the mod…");
            Directory.CreateDirectory(Paths.Plugin);
            File.WriteAllBytes(ModDll, mod);
            GHMenuStyles.StyleDef.LoadAll(Paths.Styles, _ => { });   // the built-in styles, so they can be edited before the first start
        }

        public static async Task InstallTools(Action<string> log, CancellationToken ct)
        {
            Directory.CreateDirectory(Paths.Tools);
            if (!File.Exists(Paths.YtDlp)) await UpdateYtDlp(log, ct);
            if (!File.Exists(Paths.Ffmpeg) || !File.Exists(Path.Combine(Paths.Tools, "ffprobe.exe")))
            {
                log("Getting ffmpeg, which converts music and video (about 115 MB)…");
                var a = await Asset("GyanD/codexffmpeg", n => n.EndsWith("essentials_build.zip"), ct);
                var zip = await Download(a.Url, a.Sha, log, ct);
                try
                {
                    await Task.Run(() =>
                    {
                        using var z = ZipFile.OpenRead(zip);
                        foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe" })
                        {
                            var to = Path.Combine(Paths.Tools, name);
                            if (!File.Exists(to)) (z.Entries.FirstOrDefault(e => e.Name == name) ?? throw new Exception($"{name} wasn't in the ffmpeg download.")).ExtractToFile(to);
                        }
                    }, ct);
                }
                finally { TryDelete(zip); }
            }
        }

        /// <summary>Gets the newest yt-dlp. YouTube changes often, so an old one stops working after a while.</summary>
        public static async Task UpdateYtDlp(Action<string> log, CancellationToken ct)
        {
            log("Getting yt-dlp, which finds music and videos on YouTube (about 23 MB)…");
            Directory.CreateDirectory(Paths.Tools);
            var a = await Asset("yt-dlp/yt-dlp", n => n == "yt-dlp.exe", ct);
            var f = await Download(a.Url, a.Sha, log, ct);
            File.Move(f, Paths.YtDlp, true);
        }

        // ---- downloads ---------------------------------------------------------------------------------------------

        static readonly HttpClient Http = MakeClient();
        static HttpClient MakeClient()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("GHMenuStylesStudio/1.0");
            return h;
        }

        static async Task<(string Url, string Sha)> Asset(string repo, Func<string, bool> pick, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct));
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                if (pick(a.GetProperty("name").GetString()))
                    return (a.GetProperty("browser_download_url").GetString(), a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null);
            throw new Exception($"Couldn't find the download on github.com/{repo}.");
        }

        /// <summary>Downloads to a temporary file and checks it against the publisher's SHA-256 when there is one.</summary>
        static async Task<string> Download(string url, string sha, Action<string> log, CancellationToken ct)
        {
            var dir = Path.Combine(Paths.Cache, "downloads"); Directory.CreateDirectory(dir);
            var part = Path.Combine(dir, "setup-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                long size = resp.Content.Headers.ContentLength ?? 0, got = 0; int last = -1;
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var dst = File.Create(part))
                    {
                        var buf = new byte[81920]; int n;
                        while ((n = await src.ReadAsync(buf, ct)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, n), ct); hash.AppendData(buf, 0, n); got += n;
                            int pct = size > 0 ? (int)(got * 100 / size) : 0;
                            if (pct != last) { last = pct; log($"[download] {pct}%"); }
                        }
                    }
                    if (size > 0 && got != size) throw new Exception("The download was cut short. Try again.");
                    if (sha != null && sha.StartsWith("sha256:") && !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), sha[7..], StringComparison.OrdinalIgnoreCase))
                        throw new Exception("The download was damaged on the way. Try again.");
                }
                return part;
            }
            catch { TryDelete(part); throw; }
        }

        static void TryDelete(string f) { try { File.Delete(f); } catch { } }

        public static void StartGame() =>
            Process.Start(new ProcessStartInfo(Path.Combine(Paths.Game, "Clone Hero.exe")) { UseShellExecute = true, WorkingDirectory = Paths.Game })?.Dispose();
    }
}