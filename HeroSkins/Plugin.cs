using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace HeroSkins
{
    [BepInPlugin(Guid, "Hero Skins", Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "community.clonehero.heroskins";
        public const string Version = "0.1.0";

        internal static ManualLogSource L;
        internal static ConfigEntry<string> Style;
        internal static ConfigEntry<string> NextKey, PrevKey, RestartKey;
        internal static ConfigEntry<bool> DoBackground, DoText, DoFonts, DoPanels, HideSocials, HideNews, DoLogo, SyncGHLarp, OwnHud, PreviewHeroFire, HeroPowerSound, HeroNoteFire, HeroFireAllGH, RockNeedle;
        public static ConfigEntry<float> NeedleX, NeedleY, NeedleLength, NeedleSwing, MeterX, MeterY, MeterSize;
        internal static ConfigEntry<float> HeroPowerVolume;
        internal static ConfigEntry<bool> FlatList;
        internal static ConfigEntry<string> SearchWith;
        internal const string SearchVoice = "Voice", SearchKeyboard = "On-screen keyboard", SearchTyping = "Typing only";
        internal static ConfigEntry<bool> OneSection;
        internal static ConfigEntry<string> ShownStyles;
        internal static string StylesDir;
        internal static string ConfigPath;
        static ConfigFile _cfg;
        internal static void ReloadConfig() => _cfg.Reload();

        public override void Load()
        {
            L = Log;
            _cfg = Config;
            ConfigPath = Config.ConfigFilePath;
            // Studio leaves this note when it installs the mod loader: the loader's text window is only useful
            // on the long first start (it shows the progress), so it is turned off for the next ones.
            try
            {
                var note = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "heroskins-hide-console");
                if (System.IO.File.Exists(note)) { ConsoleManager.ConfigConsoleEnabled.Value = false; System.IO.File.Delete(note); }
            }
            catch (System.Exception e) { L.LogWarning($"Couldn't turn the text window off: {e.Message}"); }
            // Studio leaves this note when "Open Studio when Clone Hero starts" is on: the path to Studio
            try
            {
                var studio = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "heroskins-studio.txt");
                var exe = System.IO.File.Exists(studio) ? System.IO.File.ReadAllText(studio).Trim() : "";
                if (exe.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(exe)
                    && System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(exe)).Length == 0)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--background")
                        { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe), WindowStyle = System.Diagnostics.ProcessWindowStyle.Minimized });
            }
            catch (System.Exception e) { L.LogWarning($"Couldn't open Studio: {e.Message}"); }
            Style = Config.Bind("General", "Style", "gh3",
                "Active menu style id (a folder name under BepInEx/plugins/HeroSkins/Styles), or 'off' for stock Clone Hero. " +
                "Built-in: gh1, gh2, gh3, ghwt, gh5, ghwor, ghlive, rb1, rb2, rb3, rb4. You can also cycle in-game with the hotkeys below.");
            ShownStyles = Config.Bind("General", "ShownStyles", "gh3, ghlive, rb4",
                "Styles the F6/F7 hotkeys cycle through, left to right (style folder names, comma separated). Leave empty to show every style folder.");
            PrevKey = Config.Bind("Hotkeys", "PreviousStyle", "F6", "Key that switches to the previous style (F1-F12, A-Z, 0-9).");
            NextKey = Config.Bind("Hotkeys", "NextStyle", "F7", "Key that switches to the next style (F1-F12, A-Z, 0-9).");
            RestartKey = Config.Bind("Hotkeys", "RestartToApply", "F9", "After a style change that needs a different GHLarp theme or HUD (GHLarp only reads them at startup), this key restarts Clone Hero so they take effect. Works any time.");
            DoBackground = Config.Bind("Parts", "Background", true, "Replace the menu background.");
            DoText = Config.Bind("Parts", "TextColors", true, "Recolor menu text and the selection highlight.");
            DoFonts = Config.Bind("Parts", "Fonts", true, "Swap menu fonts to the style's Windows font (falls back to the stock font).");
            DoPanels = Config.Bind("Parts", "Panels", true, "Tint menu panels and the selection bar.");
            DoLogo = Config.Bind("Parts", "Logo", true, "Replace the Clone Hero logo with the style's logo.png, or its original wordmark.");
            SyncGHLarp = Config.Bind("GHLarp", "SyncTheme", true, "When GHLarp is installed, set its gameplay theme to match the menu style (each style's GHLarpTheme in style.json). GHLarp reads it when the game starts.");
            OwnHud = Config.Bind("Gameplay", "OwnHud", true, "Draw our own gameplay HUD for styles that have one (Guitar Hero Live: streak popup, multiplier ring, score and stars). GHLarp's matching HUD parts are switched off for those styles.");
            HeroPowerSound = Config.Bind("Gameplay", "HeroPowerSound", true, "Play a fire whoosh when Hero Power sets the Guitar Hero Live highway on fire. Put your own hero-ignite.wav in plugins/HeroSkins/Sounds to replace it.");
            HeroPowerVolume = Config.Bind("Gameplay", "HeroPowerVolume", 0.7f, "Volume of the Hero Power whoosh, 0 to 1.");
            HeroNoteFire = Config.Bind("Gameplay", "HeroNoteFire", true, "Guitar Hero Live style: blue fire bursts from the strike line when you hit a Hero Power (star power) note.");
            RockNeedle = Config.Bind("Gameplay", "RockNeedle", true, "Draw the rock meter needle over GHLarp's GH3 meter (GHLarp's own needle doesn't show).");
            NeedleX = Config.Bind("Gameplay", "NeedleX", 1432f, "Needle pivot, x on a 1920x1080 screen.");
            NeedleY = Config.Bind("Gameplay", "NeedleY", 177f, "Needle pivot, y up from the bottom of a 1920x1080 screen.");
            NeedleLength = Config.Bind("Gameplay", "NeedleLength", 78f, "Needle length on a 1920x1080 screen.");
            NeedleSwing = Config.Bind("Gameplay", "NeedleSwing", 55f, "Degrees the needle swings either side of straight up.");
            MeterX = Config.Bind("Gameplay", "MeterX", 1327f, "GH3 rock meter body: left edge on a 1920x1080 screen (places the zone lights and tube glows).");
            MeterY = Config.Bind("Gameplay", "MeterY", 92f, "GH3 rock meter body: bottom edge, up from the bottom of a 1920x1080 screen.");
            MeterSize = Config.Bind("Gameplay", "MeterSize", 261f, "GH3 rock meter body: width/height on a 1920x1080 screen.");
            HeroFireAllGH = Config.Bind("Gameplay", "HeroFireAllGH", true, "Also set the highway on fire (with the whoosh) during star power in the other Guitar Hero styles, not only Guitar Hero Live.");
            PreviewHeroFire = Config.Bind("Gameplay", "PreviewHeroFire", false, "Show the Guitar Hero Live Hero Power fire all the time, to check how it looks (normally it only burns while star power is on).");
            HideNews = Config.Bind("Parts", "HideNews", true, "Hide the News feed panel on the right of the main menu (the NEWS button still opens it).");
            HideSocials = Config.Bind("Parts", "HideSocialLinks", true, "Hide the Discord / Twitter / website links in the top-left of the main menu (applies with any style, including 'off').");

            SearchWith = Config.Bind("SongList", "SearchWith", SearchKeyboard, new ConfigDescription("What the Search button in the song list gives you. On-screen keyboard: letters to pick with the strum bar (Green picks, Red deletes, Yellow is a space, Orange jumps a row, Blue changes what is searched). Voice: the microphone listens for a few seconds; say an artist, song, album or genre from your library, or \"sort by artist\". Typing only: Clone Hero's own box, for a real keyboard.", new AcceptableValueList<string>(SearchKeyboard, SearchVoice, SearchTyping)));

            // the two switches this replaced: take them out of the settings file so Studio doesn't show dead ones

            try { var old = (System.Collections.Generic.Dictionary<ConfigDefinition, string>)HarmonyLib.AccessTools.Property(typeof(ConfigFile), "OrphanedEntries").GetValue(Config); bool had = old.Remove(new ConfigDefinition("SongList", "VoiceSearch")); had |= old.Remove(new ConfigDefinition("SongList", "OnScreenKeyboard")); if (had) Config.Save(); } catch { }
            FlatList = Config.Bind("SongList", "FlatSongList", true, "Keep every song-list section (by letter, artist, genre, playlist...) open: sections keep their headings but can't be collapsed. Takes effect the next time the list is sorted or the game starts.");
            OneSection = Config.Bind("SongList", "OneSection", false, "With FlatSongList on, also merge all sections into one \"All Songs\" section (no section headings).");

            StylesDir = Path.Combine(Paths.PluginPath, "HeroSkins", "Styles");
            var harmony = new HarmonyLib.Harmony(Guid);
            SongSections.Init(harmony);
            Voice.Init(harmony);

            AddComponent<StyleDriver>();
            L.LogInfo($"Hero Skins {Version} loaded. Styles folder: {StylesDir}");
        }
    }
}
