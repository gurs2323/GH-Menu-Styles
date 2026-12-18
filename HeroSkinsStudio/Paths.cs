using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HeroSkinsStudio
{
    /// <summary>Where the game, the mod, GHLarp, the song library and the download tools live.</summary>
    static class Paths
    {
        /// <summary>For tests: a stand-in for a new PC (its own Documents and settings), so nothing real is touched.</summary>
        static readonly string TestHome = Environment.GetEnvironmentVariable("HEROSKINS_TEST_HOME");
        /// <summary>The game's process name (tests use a stand-in, so a real game that is open isn't mistaken for it).</summary>
        public static string GameProcess => (TestHome != null ? Environment.GetEnvironmentVariable("HEROSKINS_TEST_GAME") : null) ?? "Clone Hero";
        static string Docs => TestHome != null ? Path.Combine(TestHome, "Documents") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        /// <summary>The folder with "Clone Hero.exe": the one the user picked, else found on this PC.</summary>
        public static string Game => _game ??= FindGame();
        static string _game;
        public static bool IsGame(string folder) => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "Clone Hero.exe"));
        public static void SetGame(string folder) { _game = folder; Library.SavePref("game", folder); }
        public static string Plugin => Path.Combine(Game, "BepInEx", "plugins", "HeroSkins");
        public static string Styles => Path.Combine(Plugin, "Styles");
        public static string ModConfig => Path.Combine(Game, "BepInEx", "config", "community.clonehero.heroskins.cfg");
        public static string GhlarpThemes => Path.Combine(Game, "ghlarp", "themes");
        public static string GhlarpConfig => Path.Combine(Game, "ghlarp", "config.json");

        /// <summary>Clone Hero's own data folder (settings.ini, Custom backgrounds, tools).</summary>
        public static string Data => Path.Combine(Docs, "Clone Hero");
        public static string Tools => Path.Combine(Data, "tools");
        public static string YtDlp => Path.Combine(Tools, "yt-dlp.exe");
        public static string Ffmpeg => Path.Combine(Tools, "ffmpeg.exe");
        public static string VideoBackgrounds => Path.Combine(Data, "Custom", "Video Backgrounds");

        /// <summary>Studio's own cache (video audio used to line videos up with songs).</summary>
        public static string Cache
        {
            get
            {
                var d = TestHome != null ? Path.Combine(TestHome, "Studio settings") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hero Skins Studio");
                // the app was called "GH Menu Styles Studio" before: carry its settings over
                if (TestHome == null && !Directory.Exists(d))
                    try { var old = Path.Combine(Path.GetDirectoryName(d), "GH Menu " + "Styles Studio"); if (Directory.Exists(old)) Directory.Move(old, d); } catch { }
                Directory.CreateDirectory(d);
                return d;
            }
        }

        static string FindGame()
        {
            var here = AppContext.BaseDirectory.TrimEnd('\\');
            var parent = Path.GetDirectoryName(here);
            if (IsGame(parent)) return parent;
            if (IsGame(here)) return here;
            var picked = Library.Prefs().GetValueOrDefault("game");
            if (IsGame(picked)) return picked;
            // folders named like the game in the usual places, or one level inside them
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var places = TestHome != null ? new List<string> { Docs } : new List<string> { Docs, Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), home,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            if (TestHome == null)
                try { foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)) { places.Add(d.RootDirectory.FullName); places.Add(Path.Combine(d.RootDirectory.FullName, "Games")); } } catch { }
            var found = new List<string>();
            foreach (var p in places)
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(p, "*Clone*Hero*"))
                    {
                        if (IsGame(d)) found.Add(d);
                        else try { found.AddRange(Directory.EnumerateDirectories(d).Where(IsGame)); } catch { }
                    }
                }
                catch { }
            // with several copies, one that already has the mod loader wins, then the newest
            return found.OrderByDescending(d => Directory.Exists(Path.Combine(d, "BepInEx"))).ThenByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "Clone Hero.exe"))).FirstOrDefault()
                ?? Path.Combine(Docs, "Clone Hero");
        }

        /// <summary>Song folders from Clone Hero's settings.ini (path0, path1, ...).</summary>
        public static List<string> SongRoots()
        {
            var ini = Path.Combine(Data, "settings.ini");
            var roots = new List<string>();
            foreach (var line in File.Exists(ini) ? File.ReadAllLines(ini) : Array.Empty<string>())
            {
                var m = System.Text.RegularExpressions.Regex.Match(line, @"^\s*path\d+\s*=\s*(.+?)\s*$");
                if (m.Success && Directory.Exists(m.Groups[1].Value)) roots.Add(m.Groups[1].Value);
            }
            // no folder added in the game's settings: the Songs folder Clone Hero makes for itself
            var own = Path.Combine(Data, "Songs");
            if (roots.Count == 0 && Directory.Exists(own)) roots.Add(own);
            return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Tells the running mod to reload: it watches the settings file's time stamp.</summary>
        public static void PokeMod()
        {
            try { if (File.Exists(ModConfig)) File.SetLastWriteTimeUtc(ModConfig, DateTime.UtcNow); } catch { }
        }
    }
}
