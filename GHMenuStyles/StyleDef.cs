using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GHMenuStyles
{
    /// <summary>Procedural background recipe. Every layer is optional (0 = off).</summary>
    public class BackgroundDef
    {
        public string Top = "#000000";
        public string Bottom = "#000000";

        public string GlowColor = "#00000000";
        public float GlowX = 0.5f, GlowY = 0.5f, GlowRadius = 0.6f;

        public int Rays = 0;                 // sunburst ray count
        public string RayColor = "#FFFFFF20";
        public float RayX = 0.5f, RayY = 0.5f, RaySpin = 0f;

        public int Beams = 0;                // stage spotlight cones from the top
        public string BeamColor = "#FFFFFF30";

        public float Flames = 0f;            // 0..1 height of a flame band at the bottom
        public string FlameA = "#FF3000";
        public string FlameB = "#FFD040";

        public float Halftone = 0f;          // 0..1 strength of a diagonal halftone dot field
        public string HalftoneColor = "#FFFFFF";

        public int Stars = 0;                // sparkles / bokeh discs
        public float StarSize = 2f;
        public string StarColor = "#FFFFFF";

        public float Smoke = 0f;             // 0..1 fbm haze
        public string SmokeColor = "#FFFFFF";

        public float Grain = 0.04f;          // film grain
        public float Vignette = 0.6f;        // edge darkening
        public float Scanlines = 0f;         // 0..1
        public int Seed = 1;
    }

    public class TextDef
    {
        public string Color = "#FFFFFF";
        public string Highlight = "#FFD000";
        public bool Uppercase = true;
        public bool Bold = false;
        public bool Italic = false;
        public float Spacing = 0f;           // TMP character spacing
        public float OutlineWidth = 0f;      // 0..0.5
        public string OutlineColor = "#000000";
        public string ShadowColor = "#00000000"; // alpha 0 = no drop shadow
        /// <summary>Windows font family names, first installed one wins. Empty = keep the Clone Hero font.</summary>
        public List<string> Fonts = new();
        /// <summary>Font for long lists like the setlist (narrower fonts fit song names). Empty = Fonts.</summary>
        public List<string> ListFonts = new();
    }

    /// <summary>Setlist (Song Select) colours. Empty = derived from the style's Panel / Accent / Text colours.</summary>
    public class ListDef
    {
        public string Row = "";           // normal song row background
        public string Header = "";        // section header rows ("4 SONGS", "A", ...)
        public string Selected = "";      // highlighted row
        public string Text = "";          // song / artist text
        public string HeaderText = "";
        public string SelectedText = "";
        /// <summary>Backing drawn behind the setlist: "notebook" (ruled paper), "legal" (yellow legal pad),
        /// "parchment" (aged paper), or "" for none. Missing (null) = the built-in look for this style.</summary>
        public string Page;
        public string PageColor = "";       // paper colour
        public string LineColor = "";       // rule line under each row (alpha 0 = no lines)
        public string MarginColor = "";     // vertical margin line(s) on the left
        public string ArtistText = "";      // artist column; empty = Text
        public string SelectedArtistText = "";
        public string ScoreText = "";       // score % / star count; empty = Text
        /// <summary>Setlist fonts for this look (e.g. a handwriting font on notebook paper). Empty = Text.ListFonts.</summary>
        public List<string> Fonts = new();
        /// <summary>Font for the artist line and section titles, when it differs from the song titles. Empty = Fonts.</summary>
        public List<string> ArtistFonts = new();

        /// <summary>The notebook sheet on a wooden desk (SetlistDecor): brown song titles, slate-blue artists,
        /// orange-red section titles, faint blue rules and a red margin.</summary>
        public static ListDef Notebook() => new ListDef
        {
            Page = "torn", PageColor = "#EEE3C6", LineColor = "#8FA9C48C", MarginColor = "#00000000",
            Row = "#00000000", Header = "#00000000", Selected = "#FFFFFF73",
            Text = "#7A4614", ArtistText = "#3D5574", ScoreText = "#4A3018",
            HeaderText = "#C4471C", SelectedText = "#5A2E06", SelectedArtistText = "#2E4466",
            Fonts = new() { "Berlin Sans FB Demi Bold", "Segoe Print Bold" },
            ArtistFonts = new() { "Berlin Sans FB Demi Bold", "Bahnschrift" },
        };
        static readonly HashSet<string> NotebookIds = new() { "gh1", "gh2", "gh80s", "gh3", "ghaero", "gharcade", "ghwt", "ghmet", "ghsmash", "gh5", "bh", "ghwor" };
        public static bool UsesNotebook(string id) => id != null && NotebookIds.Contains(id);

        /// <summary>Setlist looks recreated from each game's song list. Colours only; no game art.</summary>
        /// <summary>GH Live: dark smoky rows with thin rules, title over artist in a tall condensed face, white selection.</summary>
        public static ListDef Live() => new ListDef
        {
            Page = "live", PageColor = "#00000000", LineColor = "#C8B89A45", MarginColor = "#00000000",
            Row = "#16120ECC", Header = "#221C16D9", Selected = "#F4F0E8FF",
            Text = "#EEE8DD", ArtistText = "#A0978A", ScoreText = "#D9D0C0",
            HeaderText = "#D9C7A6", SelectedText = "#16120E", SelectedArtistText = "#5E564B",
            Fonts = new() { "Agency FB Bold", "Agency FB", "Bahnschrift" },
            ArtistFonts = new() { "Agency FB", "Agency FB Bold", "Bahnschrift" },
        };
        /// <summary>Rock Band "Music Library": black rows with faint rules, white titles, light-blue italic artists, blue selection.</summary>
        public static ListDef Rb() => new ListDef
        {
            Page = "rb", PageColor = "#00000000", LineColor = "#FFFFFF26", MarginColor = "#00000000",
            Row = "#00000066", Header = "#0B1E3ACC", Selected = "#2A62A8F2",
            Text = "#E8EEF5", ArtistText = "#7DB3E8", ScoreText = "#E8EEF5",
            HeaderText = "#9CC3EE", SelectedText = "#FFFFFF", SelectedArtistText = "#E6F0FF",
            Fonts = new() { "Gill Sans MT", "Segoe UI Light", "Segoe UI" },
            ArtistFonts = new() { "Gill Sans MT", "Segoe UI" },
        };
        public static ListDef BuiltInLook(string id) => id == "ghlive" ? Live() : id != null && id.StartsWith("rb") ? Rb() : UsesNotebook(id) ? Notebook() : OldLook(id);
        /// <summary>The per-game looks used before the notebook sheet (kept for custom styles).</summary>
        public static ListDef OldLook(string id) => id switch
        {
            // GH1 / GH2 / Encore: ruled notebook paper, marker-red section titles, black handwriting,
            // the current song picked out in blue ink. No bar behind the selection.
            "gh1" or "gh2" or "gh80s" => new ListDef
            {
                Page = "notebook", PageColor = "#E9ECEE", LineColor = "#7FA3D0B0", MarginColor = "#D8474CC0",
                Row = "#00000000", Header = "#00000000", Selected = "#2F5BD51A",
                Text = "#161616", ArtistText = "#161616", ScoreText = "#161616",
                HeaderText = "#C8262A", SelectedText = "#1E3FD8", SelectedArtistText = "#1E3FD8",
                Fonts = new() { "Ink Free", "Segoe Print", "Comic Sans MS Bold" },
            },
            // GH3 / Aerosmith / Arcade: cream legal pad, faint blue rules, double red margin,
            // dark brown titles over a lighter artist line, rust-red tier names, a pale band for the selection.
            "gh3" or "ghaero" or "gharcade" => new ListDef
            {
                Page = "legal", PageColor = "#F1E5C3", LineColor = "#9FB3CC90", MarginColor = "#C8584EB0",
                Row = "#00000000", Header = "#00000000", Selected = "#FFFFFFA0",
                Text = "#2A1708", ArtistText = "#5E4B36", ScoreText = "#3A2A1A",
                HeaderText = "#A8361A", SelectedText = "#000000", SelectedArtistText = "#3A2A1A",
                Fonts = new() { "Rockwell Bold", "Georgia Bold", "Times New Roman Bold" },
            },
            // World Tour: light grey strips, red song titles with black artists, a dark red banner for the selection.
            "ghwt" => new ListDef
            {
                Page = "", Row = "#C9C9C9EE", Header = "#5A0B0BF0", Selected = "#8E1414",
                Text = "#8C1010", ArtistText = "#151515", ScoreText = "#151515",
                HeaderText = "#FFFFFF", SelectedText = "#FFFFFF", SelectedArtistText = "#F0E0E0",
                Fonts = new() { "Times New Roman Bold", "Georgia Bold" },
            },
            // Metallica: dirty parchment, red-ink headers, a red brush-stroke band for the selection.
            "ghmet" => new ListDef
            {
                Page = "parchment", PageColor = "#D9CDB2", LineColor = "#00000000", MarginColor = "#00000000",
                Row = "#00000000", Header = "#00000000", Selected = "#D2463AE0",
                Text = "#24180E", ArtistText = "#24180E", ScoreText = "#24180E",
                HeaderText = "#B01E1E", SelectedText = "#000000", SelectedArtistText = "#000000",
                Fonts = new() { "Rockwell Bold", "Courier New Bold", "Georgia Bold" },
            },
            // Smash Hits: tan parchment in a dark frame, dark venue strips, a dark band with white text for the selection.
            "ghsmash" => new ListDef
            {
                Page = "parchment", PageColor = "#CDB78C", LineColor = "#00000000", MarginColor = "#00000000",
                Row = "#00000000", Header = "#2A1C12D0", Selected = "#2A1C12E8",
                Text = "#2A1A0C", ArtistText = "#4A3824", ScoreText = "#2A1A0C",
                HeaderText = "#F4EAD4", SelectedText = "#FFFFFF", SelectedArtistText = "#E8D8B8",
                Fonts = new() { "Arial Narrow Bold", "Bahnschrift", "Segoe UI Semibold" },
            },
            // GH5: dark slate list, white titles over blue-grey artists, a lighter slate row for the selection.
            "gh5" => new ListDef
            {
                Page = "", Row = "#1C252CE8", Header = "#2E3A44F0", Selected = "#46545F",
                Text = "#F0F0F0", ArtistText = "#7E96A4", ScoreText = "#D8E0E4",
                HeaderText = "#E8E8E8", SelectedText = "#FFFFFF", SelectedArtistText = "#C4D4DE",
            },
            // Band Hero: blue-violet rows, cyan artists, a white tab for the selection.
            "bh" => new ListDef
            {
                Page = "", Row = "#2C2C9CE0", Header = "#3A1A7AF0", Selected = "#F0F0FF",
                Text = "#FFFFFF", ArtistText = "#5CE6F2", ScoreText = "#FFFFFF",
                HeaderText = "#FFFFFF", SelectedText = "#0A0A3A", SelectedArtistText = "#2A2A8A",
            },
            // Warriors of Rock: dark brown rows, red artists, a red bar for the selection.
            "ghwor" => new ListDef
            {
                Page = "", Row = "#2E1C16E8", Header = "#4A140EF0", Selected = "#C0242A",
                Text = "#F2F2F2", ArtistText = "#E2583E", ScoreText = "#F2E4D8",
                HeaderText = "#F0E0D0", SelectedText = "#FFFFFF", SelectedArtistText = "#FFE0D0",
            },
            // Live: dark translucent rows, thin white text with grey artists, a white bar for the selection.
            "ghlive" => new ListDef
            {
                Page = "", Row = "#0A0A0A99", Header = "#00000000", Selected = "#F2F2F2",
                Text = "#FFFFFF", ArtistText = "#A8A8A8", ScoreText = "#FFFFFF",
                HeaderText = "#FFFFFF", SelectedText = "#000000", SelectedArtistText = "#3A3A3A",
                Fonts = new() { "Segoe UI", "Segoe UI Semilight" },   // Bahnschrift's letters collide at list sizes
            },
            // Rock Band 3: navy-black list, bold white titles with italic off-white artists, medium-blue
            // header strips, a gold bar with black text on the selection.
            "rb3" => new ListDef
            {
                Page = "", Row = "#060A14C8", Header = "#3D7DB0EC", Selected = "#F2C81E",
                Text = "#FFFFFF", ArtistText = "#E8E4D0", ScoreText = "#FFFFFF",
                HeaderText = "#FFFFFF", SelectedText = "#000000", SelectedArtistText = "#3A2A00",
                Fonts = new() { "Arial Narrow Bold", "Segoe UI Semibold" },
            },
            // Rock Band 4 (launch): dark teal rows, cyan header text, a bright teal band on the selection.
            "rb4" => new ListDef
            {
                Page = "", Row = "#0B2E30C8", Header = "#0F3F44E8", Selected = "#237C86",
                Text = "#F2F2F2", ArtistText = "#C8D4D6", ScoreText = "#F2F2F2",
                HeaderText = "#5CCFD8", SelectedText = "#FFFFFF", SelectedArtistText = "#E8F6F8",
                Fonts = new() { "Segoe UI Semibold", "Bahnschrift" },
            },
            _ => null,
        };

        [JsonIgnore] public bool ColoursUnset =>
            string.IsNullOrEmpty(Row) && string.IsNullOrEmpty(Header) && string.IsNullOrEmpty(Selected) &&
            string.IsNullOrEmpty(Text) && string.IsNullOrEmpty(HeaderText) && string.IsNullOrEmpty(SelectedText);
    }

    /// <summary>
    /// Replaces the Clone Hero logo on the main menu. If the style folder has logo.png that image is used;
    /// otherwise an original typographic wordmark is drawn from these settings (TMP rich text allowed).
    /// </summary>
    public class LogoDef
    {
        public string Text = "";
        public List<string> Fonts = new();     // empty = the style's Text.Fonts
        public string Top = "#FFFFFF";          // vertical colour gradient
        public string Bottom = "#CCCCCC";
        public float OutlineWidth = 0.2f;
        public string OutlineColor = "#000000";
        public string GlowColor = "#00000000";  // soft underlay glow; alpha 0 = off
        public float Tilt = 0f;                 // degrees, positive = counter-clockwise
        public float Spacing = 0f;
        public bool Italic = false;
        public float LineSpacing = -20f;
        /// <summary>Draw the text above instead of the placeholder card (a logo image still wins).</summary>
        public bool UseText = false;
    }

    /// <summary>GHLarp HUD parts (the "hud" switches in ghlarp/config.json). null = leave that switch alone.</summary>
    public class HudDef
    {
        public bool? RockMeter;
        public bool? Score;
        public bool? StarPower;
        public bool? Streak;
        public bool? ExtraReadouts;
        /// <summary>GHLarp's streak message ("{streak}" = the count). null = leave it.</summary>
        public string StreakText;
    }

    public class StyleDef
    {
        /// <summary>The "... LOGO" card shown for a built-in style until someone adds their own logo image. null = none.</summary>
        public static byte[] PlaceholderLogo(string id)
        {
            using var st = typeof(StyleDef).Assembly.GetManifestResourceStream($"logo.{id}.png");
            if (st == null) return null;
            using var ms = new System.IO.MemoryStream(); st.CopyTo(ms); return ms.ToArray();
        }

        public string Id = "";
        public string Name = "";
        public string Era = "";
        public BackgroundDef Background = new();
        public TextDef Text = new();
        /// <summary>Tint for menu panel/background images (alpha multiplies the original alpha).</summary>
        public string Panel = "#FFFFFFFF";
        /// <summary>Tint for the selection bar / cursor images.</summary>
        public string Accent = "#FFFFFF";
        public LogoDef Logo = new();
        public ListDef List = new();
        /// <summary>GHLarp theme folder (ghlarp/themes/&lt;name&gt;) to use with this style. Empty = leave GHLarp as it is.</summary>
        public string GHLarpTheme;
        /// <summary>Set by GH Menu Styles Studio when the user picks a theme: keep GHLarpTheme exactly as written
        /// (otherwise older per-game theme names in built-in styles are moved to the family theme).</summary>
        public bool GHLarpThemeLocked;
        /// <summary>Which GHLarp HUD parts this style shows (written into ghlarp/config.json "hud" with the theme).
        /// A part left out (null) is left as the user set it in GHLarp's F10 menu.</summary>
        public HudDef GHLarpHud;

        [JsonIgnore] public string Folder;

        // ---------------------------------------------------------------------
        static readonly JsonSerializerOptions Json = new()
        {
            IncludeFields = true,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>Writes built-in styles that don't exist yet, then loads every Styles/*/style.json.</summary>
        public static List<StyleDef> LoadAll(string stylesDir, Action<string> log)
        {
            Directory.CreateDirectory(stylesDir);
            foreach (var s in BuiltIn())
            {
                var dir = Path.Combine(stylesDir, s.Id);
                var file = Path.Combine(dir, "style.json");
                if (File.Exists(file)) continue;
                Directory.CreateDirectory(dir);
                File.WriteAllText(file, JsonSerializer.Serialize(s, Json));
            }

            var list = new List<StyleDef>();
            foreach (var dir in Directory.GetDirectories(stylesDir).OrderBy(d => d))
            {
                var file = Path.Combine(dir, "style.json");
                if (!File.Exists(file)) continue;
                try
                {
                    var s = JsonSerializer.Deserialize<StyleDef>(File.ReadAllText(file), Json);
                    if (string.IsNullOrWhiteSpace(s.Id)) s.Id = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(s.Name)) s.Name = s.Id;
                    s.Folder = dir;
                    // Older/edited files without a logo section get the built-in wordmark.
                    if (s.Logo == null || string.IsNullOrWhiteSpace(s.Logo.Text))
                        s.Logo = BuiltIn().FirstOrDefault(b => b.Id == s.Id)?.Logo ?? new LogoDef { Text = s.Name.ToUpperInvariant() };
                    s.List ??= new ListDef();
                    // No "Page" in the file: written before setlist looks existed. Use the built-in look when the
                    // colours were never edited; otherwise keep the user's colours and only add the page.
                    if (s.List.Page == null)
                    {
                        var look = ListDef.BuiltInLook(s.Id);
                        if (look != null && s.List.ColoursUnset) s.List = look;
                        else
                        {
                            s.List.Page = look?.Page ?? "";
                            if (look != null)
                            {
                                s.List.PageColor = look.PageColor; s.List.LineColor = look.LineColor; s.List.MarginColor = look.MarginColor;
                                if (s.List.Fonts == null || s.List.Fonts.Count == 0) s.List.Fonts = look.Fonts;
                            }
                        }
                    }
                    s.List.Fonts ??= new List<string>();
                    // Files written before GHLarp sync existed have no GHLarpTheme (null): use the built-in mapping.
                    // An explicit "" in the file means "leave GHLarp alone".
                    var builtIn = BuiltIn().FirstOrDefault(b => b.Id == s.Id);
                    if (s.GHLarpTheme == null || (!s.GHLarpThemeLocked && builtIn != null && OldFamilyThemes.Contains(s.GHLarpTheme)))
                        s.GHLarpTheme = builtIn?.GHLarpTheme ?? s.GHLarpTheme ?? "";
                    // Same for the HUD parts: no "GHLarpHud" in the file = the built-in choice for this style.
                    s.GHLarpHud ??= BuiltIn().FirstOrDefault(b => b.Id == s.Id)?.GHLarpHud;
                    s.Text ??= new TextDef();
                    if (s.Text.ListFonts == null || s.Text.ListFonts.Count == 0)
                        s.Text.ListFonts = BuiltIn().FirstOrDefault(b => b.Id == s.Id)?.Text.ListFonts ?? new List<string>();
                    list.Add(s);
                }
                catch (Exception e) { log($"Could not read {file}: {e.Message}"); }
            }

            // Guitar Hero styles, then Rock Band ones; each in release order (the year Era starts with),
            // built-ins before user-added styles of the same year, then by name.
            var order = BuiltIn().Select(b => b.Id).ToList();
            static int Year(StyleDef s) =>
                s.Era != null && s.Era.Length >= 4 && int.TryParse(s.Era.Substring(0, 4), out int y) ? y : 9999;
            return list.OrderBy(s => s.Id.StartsWith("rb", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                       .ThenBy(Year)
                       .ThenBy(s => { int i = order.IndexOf(s.Id); return i < 0 ? 1000 : i; })
                       .ThenBy(s => s.Name).ToList();
        }

        // ---------------------------------------------------------------------
        // Built-in styles. Original art direction only: palettes and moods that
        // evoke each era. No logos, artwork, or fonts from any Guitar Hero / Rock Band game.
        // ---------------------------------------------------------------------
        // Per-game GHLarp themes earlier versions saved into style.json; built-in styles now use one theme per family.
        internal static readonly HashSet<string> OldFamilyThemes = new(StringComparer.OrdinalIgnoreCase) { "GH2", "GH3", "GHWT", "GHWoR", "RB3 Lite", "RB4 Style", "GHL Style" };

        public static IEnumerable<StyleDef> BuiltIn()
        {
            foreach (var s in BuiltInCore())
            {
                s.Logo = DefaultLogo(s.Id) ?? s.Logo;
                s.List = ListDef.BuiltInLook(s.Id) ?? new ListDef { Page = "" };
                s.Text.ListFonts = s.Id switch
                {
                    "gh1" or "gh2" or "rb1" or "rb2" => new() { "Impact", "Arial Narrow Bold", "Segoe UI Semibold" },
                    "gh3" or "ghwor" => new() { "Times New Roman Bold", "Georgia Bold" },
                    "ghwt" or "gh5" or "rb3" => new() { "Segoe UI Semibold", "Segoe UI Bold" },
                    "ghlive" or "rb4" => new() { "Bahnschrift", "Segoe UI" },
                    _ => new(),
                };
                // Three gameplay themes, one per family: GH Live gets its own ("GHL Style"), every other Guitar Hero
                // game shares GHLarp's GH3 theme, and every Rock Band game shares "RB4 Style" (drawn by
                // themes\make-themes.ps1). A theme that isn't installed shows "no matching theme".
                s.GHLarpTheme = s.Id switch
                {
                    "ghlive" => "GHL Style",
                    _ when s.Id.StartsWith("rb") => "RB4 Style",
                    _ => "GH3",
                };                // HUD parts per game. Guitar Hero Live had no rock meter, only Hero Power, the multiplier ring and
                // the streak. Rock Band had no needle meter either (its crowd meter is a different thing).
                // The Guitar Hero games show everything.
                s.GHLarpHud = s.Id switch
                {
                    // GH Live: our own HUD (GhlHud) draws the score, ring and streak; GHLarp keeps Hero Power.
                    "ghlive" => new HudDef { RockMeter = false, Score = false, StarPower = true, Streak = false, ExtraReadouts = false, StreakText = "{streak} Note Streak" },
                    "rb1" or "rb2" or "rb3" or "rb4" => new HudDef { RockMeter = false, Score = false, StarPower = true, Streak = false, ExtraReadouts = false },   // our Rock Band HUD draws score, streak and overdrive
                    _ => new HudDef { RockMeter = true, Score = true, StarPower = true, Streak = true },
                };
                yield return s;
            }
        }

        static LogoDef DefaultLogo(string id) => id switch
        {
            "gh1" => new LogoDef { Text = "GUITAR\nHERO", Top = "#FFE7A8", Bottom = "#FF6A10", OutlineColor = "#2A0A00", OutlineWidth = 0.25f, GlowColor = "#FF500090", Tilt = 4f, Fonts = new() { "Impact" } },
            "gh2" => new LogoDef { Text = "GUITAR HERO\n<size=150%>II</size>", Top = "#FFFFFF", Bottom = "#FF3B8A", OutlineColor = "#2A0020", OutlineWidth = 0.25f, GlowColor = "#B010A0A0", Tilt = 4f, Italic = true },
            "gh3" => new LogoDef { Text = "GUITAR HERO\n<size=140%>III</size>", Top = "#FFF4D0", Bottom = "#D8A030", OutlineColor = "#3A0004", OutlineWidth = 0.3f, GlowColor = "#C0101890", Spacing = 4f },
            "ghwt" => new LogoDef { Text = "GUITAR HERO\n<size=55%>WORLD TOUR</size>", Top = "#FFFFFF", Bottom = "#7CC8FF", OutlineColor = "#02101E", OutlineWidth = 0.25f, GlowColor = "#2080FF80", Spacing = 2f },
            "gh5" => new LogoDef { Text = "GUITAR HERO\n<size=160%>5</size>", Top = "#F4FFB0", Bottom = "#C6FF3A", OutlineColor = "#30004A", OutlineWidth = 0.3f, GlowColor = "#FF40C0A0", Tilt = 3f, Italic = true },
            "ghwor" => new LogoDef { Text = "GUITAR HERO\n<size=50%>WARRIORS OF ROCK</size>", Top = "#FFE2B0", Bottom = "#FF6A00", OutlineColor = "#140400", OutlineWidth = 0.3f, GlowColor = "#FF4000A0", Spacing = 3f },
            "ghlive" => new LogoDef { Text = "GUITAR HERO\n<size=50%>LIVE</size>", Top = "#FFFFFF", Bottom = "#B8D8DE", OutlineWidth = 0f, GlowColor = "#3AA0B050", Spacing = 12f },
            "rb1" => new LogoDef { Text = "ROCK\nBAND", Top = "#FFFFFF", Bottom = "#E0E0E0", OutlineColor = "#000000", OutlineWidth = 0.3f, GlowColor = "#FF2A6A70", Spacing = 6f },
            "rb2" => new LogoDef { Text = "ROCK BAND\n<size=150%>2</size>", Top = "#FFFFFF", Bottom = "#9EC4FF", OutlineColor = "#000814", OutlineWidth = 0.3f, GlowColor = "#3070FF80", Spacing = 4f },
            "rb3" => new LogoDef { Text = "ROCK BAND\n<size=150%>3</size>", Top = "#FFFFFF", Bottom = "#40F0D0", OutlineColor = "#14002A", OutlineWidth = 0.3f, GlowColor = "#B040FFA0", Spacing = 4f },
            "rb4" => new LogoDef { Text = "ROCK BAND\n<size=150%>4</size>", Top = "#FFF0C8", Bottom = "#E0B050", OutlineColor = "#200000", OutlineWidth = 0.3f, GlowColor = "#B0101090", Spacing = 4f },
            _ => null,
        };

        static IEnumerable<StyleDef> BuiltInCore()
        {
            yield return new StyleDef
            {
                Id = "gh1", Name = "Guitar Hero", Era = "2005 / scorched amber",
                Panel = "#3A1A08E0", Accent = "#FF7A1A",
                Background = new BackgroundDef
                {
                    Top = "#120604", Bottom = "#3B1206",
                    GlowColor = "#FF5A1060", GlowX = 0.5f, GlowY = 0.95f, GlowRadius = 0.75f,
                    Flames = 0.38f, FlameA = "#B81E05", FlameB = "#FFB43A",
                    Smoke = 0.35f, SmokeColor = "#5A2A14",
                    Grain = 0.09f, Vignette = 0.85f, Seed = 105,
                },
                Text = new TextDef
                {
                    Color = "#F3E2C0", Highlight = "#FF8A1E", Uppercase = true, Bold = true,
                    Spacing = 2f, OutlineWidth = 0.18f, OutlineColor = "#1A0802", ShadowColor = "#000000B0",
                    Fonts = new() { "Impact", "Haettenschweiler", "Arial Black" },
                },
            };
            yield return new StyleDef
            {
                Id = "gh2", Name = "Guitar Hero II", Era = "2006 / arena violet",
                Panel = "#2A0A30E0", Accent = "#FF2E63",
                Background = new BackgroundDef
                {
                    Top = "#0B0214", Bottom = "#3A0628",
                    GlowColor = "#B0108080", GlowX = 0.5f, GlowY = 1.05f, GlowRadius = 0.9f,
                    Beams = 5, BeamColor = "#FFD6F040",
                    Smoke = 0.45f, SmokeColor = "#6A1450",
                    Stars = 60, StarSize = 1.5f, StarColor = "#FFC0E8",
                    Grain = 0.06f, Vignette = 0.8f, Seed = 206,
                },
                Text = new TextDef
                {
                    Color = "#FFFFFF", Highlight = "#FF3B6B", Uppercase = true, Bold = true, Italic = true,
                    Spacing = 1f, OutlineWidth = 0.15f, OutlineColor = "#2A0018", ShadowColor = "#00000090",
                    Fonts = new() { "Arial Black", "Franklin Gothic Heavy", "Impact" },
                },
            };
            yield return new StyleDef
            {
                Id = "gh3", Name = "Guitar Hero III", Era = "2007 / blood red & gold",
                Panel = "#1A0204E8", Accent = "#E8B040",
                Background = new BackgroundDef
                {
                    Top = "#050101", Bottom = "#2A0204",
                    GlowColor = "#C0101870", GlowX = 0.5f, GlowY = 0.55f, GlowRadius = 0.55f,
                    Rays = 18, RayColor = "#FF402018", RayX = 0.5f, RayY = 0.55f, RaySpin = 0.1f,
                    Smoke = 0.3f, SmokeColor = "#40060A",
                    Grain = 0.07f, Vignette = 0.95f, Seed = 307,
                },
                Text = new TextDef
                {
                    Color = "#EFE6D6", Highlight = "#F2C04A", Uppercase = true, Bold = true,
                    Spacing = 3f, OutlineWidth = 0.2f, OutlineColor = "#200002", ShadowColor = "#000000C0",
                    Fonts = new() { "Times New Roman Bold", "Georgia Bold", "Times New Roman" },
                },
            };
            yield return new StyleDef
            {
                Id = "ghwt", Name = "Guitar Hero World Tour", Era = "2008 / ink blue",
                Panel = "#06142AE0", Accent = "#3FB8FF",
                Background = new BackgroundDef
                {
                    Top = "#02050C", Bottom = "#0B2448",
                    GlowColor = "#2070D070", GlowX = 0.3f, GlowY = 0.35f, GlowRadius = 0.7f,
                    Halftone = 0.5f, HalftoneColor = "#5AA8FF",
                    Stars = 140, StarSize = 1.2f, StarColor = "#CFE6FF",
                    Grain = 0.05f, Vignette = 0.75f, Seed = 408,
                },
                Text = new TextDef
                {
                    Color = "#E6EEF8", Highlight = "#47C2FF", Uppercase = true, Bold = true,
                    Spacing = 1.5f, OutlineWidth = 0.12f, OutlineColor = "#02101E", ShadowColor = "#00000080",
                    Fonts = new() { "Segoe UI Black", "Arial Black", "Bahnschrift" },
                },
            };
            yield return new StyleDef
            {
                Id = "gh5", Name = "Guitar Hero 5", Era = "2009 / neon magenta",
                Panel = "#200A38E0", Accent = "#C6FF3A",
                Background = new BackgroundDef
                {
                    Top = "#14042A", Bottom = "#5A0E6E",
                    GlowColor = "#FF40C090", GlowX = 0.5f, GlowY = 0.6f, GlowRadius = 0.6f,
                    Rays = 24, RayColor = "#FFFFFF16", RayX = 0.5f, RayY = 0.6f, RaySpin = 0.3f,
                    Stars = 40, StarSize = 6f, StarColor = "#FF9CF0",
                    Grain = 0.03f, Vignette = 0.6f, Seed = 509,
                },
                Text = new TextDef
                {
                    Color = "#FFFFFF", Highlight = "#C6FF3A", Uppercase = true, Bold = true, Italic = true,
                    Spacing = 0.5f, OutlineWidth = 0.14f, OutlineColor = "#30004A", ShadowColor = "#3A0060A0",
                    Fonts = new() { "Segoe UI Black", "Arial Rounded MT Bold", "Arial Black" },
                },
            };
            yield return new StyleDef
            {
                Id = "ghwor", Name = "Guitar Hero: Warriors of Rock", Era = "2010 / embers",
                Panel = "#1A0A04E8", Accent = "#FF6A00",
                Background = new BackgroundDef
                {
                    Top = "#060506", Bottom = "#2A0E04",
                    GlowColor = "#FF500070", GlowX = 0.5f, GlowY = 1.0f, GlowRadius = 0.7f,
                    Flames = 0.22f, FlameA = "#6A0E00", FlameB = "#FF8A10",
                    Stars = 220, StarSize = 1.3f, StarColor = "#FFA040",
                    Smoke = 0.5f, SmokeColor = "#3A2A26",
                    Grain = 0.08f, Vignette = 0.9f, Seed = 610,
                },
                Text = new TextDef
                {
                    Color = "#E8E2DA", Highlight = "#FF7A1A", Uppercase = true, Bold = true,
                    Spacing = 4f, OutlineWidth = 0.22f, OutlineColor = "#120400", ShadowColor = "#000000C0",
                    Fonts = new() { "Copperplate Gothic Bold", "Times New Roman Bold" },
                },
            };
            yield return new StyleDef
            {
                Id = "ghlive", Name = "Guitar Hero Live", Era = "2015 / cinematic teal",
                Panel = "#0A1216D0", Accent = "#FFFFFF",
                Background = new BackgroundDef
                {
                    Top = "#05080A", Bottom = "#0E1C22",
                    GlowColor = "#3AA0B040", GlowX = 0.75f, GlowY = 0.3f, GlowRadius = 0.6f,
                    Stars = 26, StarSize = 26f, StarColor = "#7FD4E022",
                    Grain = 0.025f, Vignette = 0.7f, Scanlines = 0.0f, Seed = 715,
                },
                Text = new TextDef
                {
                    Color = "#C9D6DA", Highlight = "#FFFFFF", Uppercase = true, Bold = false,
                    Spacing = 6f, OutlineWidth = 0f, ShadowColor = "#00000060",
                    Fonts = new() { "Bahnschrift", "Segoe UI Light", "Segoe UI" },
                },
            };

            yield return new StyleDef
            {
                Id = "rb1", Name = "Rock Band", Era = "2007 / stencil black & hot pink",
                Panel = "#101010E8", Accent = "#FF2A6A",
                Background = new BackgroundDef
                {
                    Top = "#050505", Bottom = "#1A1A1A",
                    GlowColor = "#FF2A6A40", GlowX = 0.5f, GlowY = 0.5f, GlowRadius = 0.7f,
                    Halftone = 0.35f, HalftoneColor = "#FFFFFF",
                    Grain = 0.1f, Vignette = 0.9f, Scanlines = 0.3f, Seed = 801,
                },
                Text = new TextDef
                {
                    Color = "#F2F2F2", Highlight = "#FF2A6A", Uppercase = true, Bold = true,
                    Spacing = 3f, OutlineWidth = 0.15f, OutlineColor = "#000000", ShadowColor = "#000000C0",
                    Fonts = new() { "Stencil", "Impact", "Arial Black" },
                },
            };
            yield return new StyleDef
            {
                Id = "rb2", Name = "Rock Band 2", Era = "2008 / smoky blue stage",
                Panel = "#06101EE8", Accent = "#4A9CFF",
                Background = new BackgroundDef
                {
                    Top = "#020408", Bottom = "#0A1A34",
                    Beams = 4, BeamColor = "#9EC4FF30",
                    Smoke = 0.55f, SmokeColor = "#1C2C48",
                    Stars = 50, StarSize = 1.4f, StarColor = "#CFE0FF",
                    Grain = 0.06f, Vignette = 0.85f, Seed = 802,
                },
                Text = new TextDef
                {
                    Color = "#E8F0FF", Highlight = "#6AB0FF", Uppercase = true, Bold = true,
                    Spacing = 2f, OutlineWidth = 0.15f, OutlineColor = "#000814", ShadowColor = "#000000B0",
                    Fonts = new() { "Stencil", "Impact", "Arial Black" },
                },
            };
            yield return new StyleDef
            {
                Id = "rb3", Name = "Rock Band 3", Era = "2010 / keytar neon",
                Panel = "#140A24E0", Accent = "#40F0D0",
                Background = new BackgroundDef
                {
                    Top = "#0A0414", Bottom = "#1E0A3A",
                    GlowColor = "#40F0D050", GlowX = 0.2f, GlowY = 0.8f, GlowRadius = 0.6f,
                    Rays = 12, RayColor = "#B040FF18", RayX = 0.8f, RayY = 0.2f, RaySpin = 0.2f,
                    Stars = 30, StarSize = 18f, StarColor = "#B040FF30",
                    Grain = 0.04f, Vignette = 0.7f, Seed = 803,
                },
                Text = new TextDef
                {
                    Color = "#FFFFFF", Highlight = "#40F0D0", Uppercase = true, Bold = true,
                    Spacing = 2f, OutlineWidth = 0.14f, OutlineColor = "#14002A", ShadowColor = "#30006090",
                    Fonts = new() { "Segoe UI Black", "Arial Black" },
                },
            };
            yield return new StyleDef
            {
                Id = "rb4", Name = "Rock Band 4", Era = "2015 / crimson & brass",
                Panel = "#1A0606E0", Accent = "#E0B050",
                Background = new BackgroundDef
                {
                    Top = "#080202", Bottom = "#2E0808",
                    GlowColor = "#E0B05040", GlowX = 0.5f, GlowY = 0.35f, GlowRadius = 0.6f,
                    Smoke = 0.35f, SmokeColor = "#3A1010",
                    Stars = 20, StarSize = 22f, StarColor = "#E0B05022",
                    Grain = 0.05f, Vignette = 0.8f, Seed = 804,
                },
                Text = new TextDef
                {
                    Color = "#F4E8D8", Highlight = "#E8B850", Uppercase = true, Bold = true,
                    Spacing = 3f, OutlineWidth = 0.12f, OutlineColor = "#200000", ShadowColor = "#000000A0",
                    Fonts = new() { "Bahnschrift", "Segoe UI Black", "Arial Black" },
                },
            };
        }

        // ---------------------------------------------------------------------
#if !STUDIO   // GH Menu Styles Studio compiles this file too, without Unity
        public static UnityEngine.Color ParseColor(string hex, UnityEngine.Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            hex = hex.Trim().TrimStart('#');
            if (hex.Length != 6 && hex.Length != 8) return fallback;
            if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return fallback;
            if (hex.Length == 6) v = (v << 8) | 0xFF;
            return new UnityEngine.Color(((v >> 24) & 0xFF) / 255f, ((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f);
        }
#endif
    }
}
