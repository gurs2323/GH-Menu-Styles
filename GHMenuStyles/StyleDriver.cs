using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GHMenuStyles
{
    /// <summary>
    /// Hidden, persistent MonoBehaviour that restyles Clone Hero's menus.
    /// It only touches readable fields (BaseMenu.defaultColor, textObjects, MenuBackground.backgroundImage, ...)
    /// and never patches the game's obfuscated methods, so it survives game updates.
    /// </summary>
    public class StyleDriver : MonoBehaviour
    {
        public StyleDriver(IntPtr ptr) : base(ptr) { }

        // ---- state ---------------------------------------------------------
        List<StyleDef> _styles = new();
        StyleDef _active;            // null = off
        int _version = 1;            // bumps on every style change
        float _nextScan;
        int _sceneHandle = int.MinValue;
        bool _prevDown, _nextDown, _restartDown;

        readonly Dictionary<string, Texture2D> _bgCache = new();
        readonly Dictionary<string, TMP_FontAsset> _fontCache = new();
        HashSet<string> _osFonts;

        readonly List<MenuBackground> _backgrounds = new();
        readonly Dictionary<IntPtr, int> _applied = new();     // object -> style version applied
        readonly Dictionary<IntPtr, MenuOrig> _menuOrig = new();
        readonly Dictionary<IntPtr, TextOrig> _textOrig = new();
        readonly Dictionary<IntPtr, Color> _imageOrig = new();
        readonly Dictionary<IntPtr, BgOrig> _bgOrig = new();
        class FontTarget { public TextMeshProUGUI Text; public TMP_FontAsset Font, Orig; public bool UseOrig; public string LastText; }
        readonly Dictionary<IntPtr, FontTarget> _fontTargets = new();
        readonly Dictionary<IntPtr, HashSet<char>> _fontChars = new();   // font asset -> glyphs it can draw

        struct MenuOrig { public Color Def, High; public bool Upper; }
        struct TextOrig { public TMP_FontAsset Font; public Material Mat; public FontStyles Style; public float Spacing; public Color Color; }
        struct BgOrig { public Texture Tex; public Material Mat; public Color Color; public Rect Uv; }

        // picker overlay
        GameObject _overlay;
        TextMeshProUGUI _overlayText;
        CanvasGroup _overlayGroup;
        float _overlayUntil;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        static readonly uint _myPid = (uint)Environment.ProcessId;
        static bool GameHasFocus() { GetWindowThreadProcessId(GetForegroundWindow(), out uint pid); return pid == _myPid; }

        // ---- lifecycle -----------------------------------------------------
        void Start()
        {
            ReloadStyles();
            Select(Plugin.Style.Value, announce: false);
        }

        [HideFromIl2Cpp]void ReloadStyles()
        {
            _logoTex.Clear(); _pickLogos.Clear();   // a logo may have been added or changed
            try { _styles = StyleDef.LoadAll(Plugin.StylesDir, Plugin.L.LogWarning); }
            catch (Exception e) { Plugin.L.LogError($"Loading styles failed: {e}"); _styles = new(); }
            // only the styles we support, in the order given (ShownStyles in the cfg)
            var shown = (Plugin.ShownStyles.Value ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (shown.Length > 0)
            {
                var all = _styles;
                _styles = shown.Select(id => all.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))).Where(s => s != null).ToList();
                if (_styles.Count == 0) _styles = all;
            }
            Plugin.L.LogInfo($"Styles: {string.Join(", ", _styles.Select(s => s.Id))}");
        }

        void Update()
        {
            HandleKeys();
            SongSections.Enforce();

            int scene = SceneManager.GetActiveScene().handle;
            if (scene != _sceneHandle)
            {
                _sceneHandle = scene;
                _applied.Clear(); _menuOrig.Clear(); _textOrig.Clear(); _imageOrig.Clear(); _bgOrig.Clear(); _fontTargets.Clear(); _textVersion.Clear(); _rows.Clear(); _stackOrig.Clear(); _page = null; _pageFor = null; _pauseRows.Clear(); _pause = null; _pauseTextsVersion = -1; _btns.Clear();
                _backgrounds.Clear();
                _nextScan = 0;
            }

            WatchConfig();

            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.35f;
                try { Scan(); } catch (Exception e) { Plugin.L.LogError($"Scan failed: {e}"); _nextScan = Time.unscaledTime + 5f; }
            }

            UpdateOverlay();
            try
            {
                _ghlHud ??= new GhlHud(() => GetFont(new List<string> { "Bahnschrift" }, null));
                if (!_ghlHudBroken)
                {
                    // GH Live: our whole HUD. Other Guitar Hero styles: just the Hero Power fire and whoosh.
                    string id = _active?.Id ?? "";
                    // Rock Band styles: our Rock Band HUD
                    bool live = id == "ghlive", gh = !live && (id.StartsWith("gh") || id == "bh"), rb = id.StartsWith("rb");
                    _ghlHud.Tick(_active != null && ((live && Plugin.OwnHud.Value) || (gh && Plugin.HeroFireAllGH.Value) || (rb && Plugin.OwnHud.Value)), fireOnly: gh, rock: rb);
                }
            }
            catch (Exception e) { Plugin.L.LogError($"GH Live HUD failed (off until restart): {e}"); _ghlHudBroken = true; }
        }

        void LateUpdate()
        {
            // The game may reassign its background every frame (animated/video backgrounds), so re-assert ours.
            ReassertFonts();
            HideStockLogo();
            try { ApplyNews(); } catch (Exception e) { Plugin.L.LogWarning($"News panel: {e.Message}"); _news = null; }
            try { ApplyProfileText(); } catch (Exception e) { Plugin.L.LogWarning($"Player menu text: {e.Message}"); _profileMenus = null; }
            try { UpdateNowPlaying(); } catch (Exception e) { Plugin.L.LogWarning($"Now-playing card: {e.Message}"); _card = null; }
            try { UpdateSongList(); } catch (Exception e) { Plugin.L.LogWarning($"Setlist styling failed: {e.Message}"); _songList = null; }
            if (!_decorBroken)
                try
                {
                    _decor ??= new SetlistDecor(n => GetFont(n, null));
                    var sm = _songMenu != null && _songMenu ? _songMenu.transform : null;
                    var pg = _active?.List?.Page;
                    _decor.Folder = _active?.Folder;
                    _decor.Tick(sm != null && _active != null && Plugin.DoPanels.Value && (pg == "torn" || pg == "live" || pg == "rb") ? pg : null, sm, _version);
                }
                catch (Exception e) { Plugin.L.LogError($"Notebook setlist failed (off until restart): {e}"); _decorBroken = true; }
            try { UpdateButtons(); } catch (Exception e) { Plugin.L.LogWarning($"Button styling failed: {e.Message}"); _btns.Clear(); }
            try { UpdatePause(); } catch (Exception e) { Plugin.L.LogWarning($"Pause menu styling failed: {e.Message}"); _pause = null; }
            if (_active == null || !Plugin.DoBackground.Value) return;
            for (int i = _backgrounds.Count - 1; i >= 0; i--)
            {
                var mb = _backgrounds[i];
                if (mb == null) { _backgrounds.RemoveAt(i); continue; }
                ApplyBackground(mb);
            }
        }

        // ---- live config reload ---------------------------------------------
        float _nextConfigCheck;
        DateTime _configStamp;

        /// <summary>Editing and saving the .cfg (or a style.json) while the game runs applies the change immediately.</summary>
        [HideFromIl2Cpp]
        void WatchConfig()
        {
            if (Time.unscaledTime < _nextConfigCheck) return;
            _nextConfigCheck = Time.unscaledTime + 1f;
            try
            {
                // Debug: creating BepInEx/GHMenuStyles-dump-now writes everything visible on screen to a file.
                var trigger = Path.Combine(BepInEx.Paths.BepInExRootPath, "GHMenuStyles-dump-now");
                if (File.Exists(trigger)) { File.Delete(trigger); DumpScreen(); }

                var path = Plugin.ConfigPath;
                DateTime Newest()
                {
                    var at = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
                    foreach (var f in Directory.EnumerateFiles(Plugin.StylesDir, "style.json", SearchOption.AllDirectories))
                    {
                        var t = File.GetLastWriteTimeUtc(f);
                        if (t > at) at = t;
                    }
                    return at;
                }
                var stamp = Newest();
                if (_configStamp == default) { _configStamp = stamp; return; }
                if (stamp == _configStamp) return;
                _configStamp = stamp;

                Plugin.ReloadConfig();
                ReloadStyles();
                _bgCache.Clear();
                Select(Plugin.Style.Value, announce: true);
                _configStamp = Newest(); // Select() may re-save the cfg; a style file can be newer than it
            }
            catch (Exception e) { Plugin.L.LogWarning($"Config reload failed: {e.Message}"); }
        }

        /// <summary>
        /// Keeps each label on the style font, unless its text has characters that font can't draw
        /// (e.g. Japanese song titles): those labels go back to Clone Hero's own font until the text changes.
        /// </summary>
        [HideFromIl2Cpp]
        void ReassertFonts()
        {
            if (_fontTargets.Count == 0) return;
            List<IntPtr> dead = null;
            foreach (var kv in _fontTargets)
            {
                var ft = kv.Value;
                var t = ft.Text;
                if (t == null) { (dead ??= new()).Add(kv.Key); continue; }
                if (!t.isActiveAndEnabled) continue;
                var txt = t.text;
                if (!ReferenceEquals(txt, ft.LastText) && txt != ft.LastText)
                {
                    ft.LastText = txt;
                    ft.UseOrig = !CanDraw(ft.Font, txt);
                }
                var want = ft.UseOrig && ft.Orig != null ? ft.Orig : ft.Font;
                var cur = t.font;
                if (cur == null || cur.Pointer != want.Pointer)
                {
                    t.font = want;
                    // Scrolling labels (setlist rows) measure their width once; make them re-measure with the new font.
                    var sc = t.GetComponent<ScrollingText>();
                    if (sc != null && sc.enabled) { t.ForceMeshUpdate(); sc.enabled = false; sc.enabled = true; }
                }
            }
            if (dead != null) foreach (var k in dead) _fontTargets.Remove(k);
        }

        [HideFromIl2Cpp]
        bool CanDraw(TMP_FontAsset fa, string text)
        {
            if (string.IsNullOrEmpty(text) || !_fontChars.TryGetValue(fa.Pointer, out var set)) return true;
            bool inTag = false;
            foreach (var ch in text)
            {
                if (ch == '<') { inTag = true; continue; }
                if (inTag) { if (ch == '>') inTag = false; continue; }
                if (ch < ' ' || ch == '\u200B' || ch == '\u00A0') continue;   // control chars, zero-width / nbsp
                if (!set.Contains(ch)) return false;
            }
            return true;
        }
        // ---- input -----------------------------------------------------------
        bool _keysPrimed;
        [HideFromIl2Cpp]void HandleKeys()
        {
            // read the keys every frame, even unfocused, so a press made elsewhere (or before the game
            // started) is used up here and never shows up later as a phantom style change
            bool p = IsDown(Plugin.PrevKey.Value), n = IsDown(Plugin.NextKey.Value);
            if (!_keysPrimed || !GameHasFocus()) { _keysPrimed = true; _prevDown = p; _nextDown = n; _restartDown = IsDown(Plugin.RestartKey.Value); return; }
            if ((p && !_prevDown) || (n && !_nextDown)) Plugin.L.LogInfo("Style hotkey pressed");
            if (p && !_prevDown) Cycle(-1);
            if (n && !_nextDown) Cycle(+1);
            _prevDown = p; _nextDown = n;
            bool r = IsDown(Plugin.RestartKey.Value);
            if (r && !_restartDown && !string.Equals(SceneManager.GetActiveScene().name, "Gameplay", StringComparison.OrdinalIgnoreCase)) RestartGame();   // not mid-song
            _restartDown = r;
        }

        [HideFromIl2Cpp]static bool IsDown(string key)
        {
            int vk = VirtualKey(key);
            return vk != 0 && (GetAsyncKeyState(vk) & 0x8001) != 0;   // held now, or tapped since the last check (quick taps during a slow frame)
        }

        [HideFromIl2Cpp]static int VirtualKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return 0;
            key = key.Trim().ToUpperInvariant();
            if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.Substring(1), out int f) && f >= 1 && f <= 12) return 0x70 + f - 1;
            if (key.Length == 1 && ((key[0] >= 'A' && key[0] <= 'Z') || (key[0] >= '0' && key[0] <= '9'))) return key[0];
            return 0;
        }

        [HideFromIl2Cpp]void Cycle(int dir)
        {
            ReloadStyles();   // pick up edits to style.json / new folders without restarting
            int count = _styles.Count;
            if (count == 0) return;
            int cur = _active == null ? (dir > 0 ? -1 : 0) : _styles.FindIndex(s => s.Id == _active.Id);
            if (cur < 0 && _active != null) cur = dir > 0 ? -1 : 0;
            int next = ((cur + dir) % count + count) % count;
            Select(_styles[next].Id, announce: true);
        }

        [HideFromIl2Cpp]void Select(string id, bool announce)
        {
            var s = _styles.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (s == null && !string.Equals(id, "off", StringComparison.OrdinalIgnoreCase))
                Plugin.L.LogWarning($"Style '{id}' not found; using stock Clone Hero menus.");
            _active = s;
            Plugin.Style.Value = s?.Id ?? "off";
            _configStamp = default;   // our own save shouldn't trigger a second reload
            _bgCache.Remove(s?.Id ?? "");   // regenerate in case style.json was edited
            _version++;
            _nextScan = 0;
            Plugin.L.LogInfo($"Menu style: {(s == null ? "off" : s.Name)}");
            SyncGHLarp(s);
            if (announce) ShowOverlay();
        }

        // ---- GHLarp theme sync -------------------------------------------------------
        // GHLarp (version.dll + ghlarp/ in the game folder) keeps its theme in ghlarp/config.json ("theme": folder name
        // under ghlarp/themes) and reads it when the game starts. We set that field and leave every other setting alone.
        string _ghlarpLoaded;     // theme GHLarp started with this session (null = not checked / not installed)
        string _ghlarpLoadedSig;  // theme + HUD switches GHLarp started with (it never re-reads them)
        bool _ghlarpRestartNeeded;
        string _ghlarpStatus;     // shown in the overlay
        GhlHud _ghlHud;           // our own GH Live gameplay HUD
        SetlistDecor _decor;      // the notebook-sheet setlist (List.Page "torn")
        bool _decorBroken;
        bool _ghlHudBroken;       // set after an error so one bad frame doesn't spam the log   // HUD switches written this session; GHLarp reads them at the next start

        [HideFromIl2Cpp]
        void SyncGHLarp(StyleDef s)
        {
            _ghlarpStatus = null;
            try
            {
                var dir = Path.Combine(BepInEx.Paths.GameRootPath, "ghlarp");
                var cfg = Path.Combine(dir, "config.json");
                if (!File.Exists(cfg)) return;
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cfg)) as System.Text.Json.Nodes.JsonObject;
                if (node == null) { Plugin.L.LogWarning("GHLarp config.json isn't a JSON object; not touching it."); return; }
                var current = node["theme"]?.GetValue<string>() ?? "";
                _ghlarpLoaded ??= current;
                _ghlarpLoadedSig ??= GHLarpSig(node);

                var want = s?.GHLarpTheme;
                if (!Plugin.SyncGHLarp.Value) { _ghlarpStatus = $"GHLarp sync is off  <alpha=#99>(theme stays {current})"; return; }
                if (string.IsNullOrWhiteSpace(want))
                {
                    _ghlarpStatus = $"GHLarp: no matching theme for this style  <alpha=#99>(staying on {current})";
                    return;
                }
                if (!Directory.Exists(Path.Combine(dir, "themes", want)))
                {
                    Plugin.L.LogWarning($"GHLarp theme '{want}' for {s.Name} isn't in ghlarp/themes; leaving GHLarp on '{current}'.");
                    _ghlarpStatus = $"GHLarp theme '{want}' not found  <alpha=#99>(staying on {current})";
                    return;
                }
                bool changed = false;
                if (!string.Equals(current, want, StringComparison.Ordinal))
                {
                    node["theme"] = want;
                    changed = true;
                    Plugin.L.LogInfo($"GHLarp theme set to '{want}' (was '{current}').");
                }
                // HUD parts for this style. Only the five on/off switches; positions and texts stay the user's.
                var hudChanged = false;
                if (s.GHLarpHud != null)
                {
                    if (node["hud"] is not System.Text.Json.Nodes.JsonObject hud) { hud = new System.Text.Json.Nodes.JsonObject(); node["hud"] = hud; }
                    void Part(string key, bool? on)
                    {
                        if (on == null) return;
                        bool? now = null;
                        try { now = hud[key]?.GetValue<bool>(); } catch { }
                        if (now == on) return;
                        hud[key] = on.Value;
                        hudChanged = true;
                    }
                    Part("rockMeter", s.GHLarpHud.RockMeter);
                    Part("score", s.GHLarpHud.Score);
                    Part("starPower", s.GHLarpHud.StarPower);
                    Part("streak", s.GHLarpHud.Streak);
                    Part("extraReadouts", s.GHLarpHud.ExtraReadouts);
                    if (s.GHLarpHud.StreakText != null && hud["noteStreakText"]?.ToString() != s.GHLarpHud.StreakText)
                    { hud["noteStreakText"] = s.GHLarpHud.StreakText; hudChanged = true; }
                    if (hudChanged) Plugin.L.LogInfo($"GHLarp HUD parts set for {s.Name}.");
                }
                if (changed || hudChanged)
                {
                    var tmp = cfg + ".ghms.tmp";
                    File.WriteAllText(tmp, node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    File.Move(tmp, cfg, overwrite: true);
                }
                _ghlarpRestartNeeded = GHLarpSig(node) != _ghlarpLoadedSig;
                Status(want);
            }
            catch (Exception e) { Plugin.L.LogWarning($"GHLarp sync failed: {e.Message}"); }

            void Status(string theme) =>
                _ghlarpStatus = !_ghlarpRestartNeeded
                    ? $"GHLarp theme: {theme}  <alpha=#99>(active)"
                    : $"GHLarp theme and HUD set to {theme}\nPress {Plugin.RestartKey.Value} to restart Clone Hero and use them";
        }

        // GHLarp's view of the settings we control: theme, the five HUD switches and the streak text.
        [HideFromIl2Cpp]
        static string GHLarpSig(System.Text.Json.Nodes.JsonObject node)
        {
            var hud = node["hud"] as System.Text.Json.Nodes.JsonObject;
            string B(string k) { try { return hud?[k]?.GetValue<bool>().ToString() ?? "-"; } catch { return "?"; } }
            return string.Join("|", node["theme"]?.ToString() ?? "", B("rockMeter"), B("score"), B("starPower"), B("streak"), B("extraReadouts"), hud?["noteStreakText"]?.ToString() ?? "");
        }

        // GHLarp reads its settings only when the game starts, so restarting is the only way to apply them.
        // A small hidden helper waits for this process to exit and then starts the game again.
        [HideFromIl2Cpp]
        void RestartGame()
        {
            try
            {
                var me = System.Diagnostics.Process.GetCurrentProcess();
                var exe = me.MainModule.FileName;
                var dir = Path.GetDirectoryName(exe);
                string Q(string s) => "'" + s.Replace("'", "''") + "'";
                var cmd = $"Wait-Process -Id {me.Id} -Timeout 60 -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 500; Start-Process -FilePath {Q(exe)} -WorkingDirectory {Q(dir)}";
                var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -WindowStyle Hidden -Command \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true };
                // BepInEx's loader (Doorstop) marks this process's environment as "already loaded"; a game started with
                // those variables skips BepInEx entirely, so the helper (and the game it starts) must not inherit them.
                foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("DOORSTOP", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(k);
                System.Diagnostics.Process.Start(psi);
                Plugin.L.LogInfo("Restarting Clone Hero to apply the GHLarp theme and HUD.");
                if (_overlayText != null) { _overlayText.text = "<color=#FFE066>Restarting Clone Hero…</color>"; _overlay.SetActive(true); }
                Application.Quit();
            }
            catch (Exception e) { Plugin.L.LogWarning($"Restart failed: {e.Message}"); }
        }

        // ---- scanning --------------------------------------------------------
        [HideFromIl2Cpp]void Scan()
        {
            foreach (var mb in FindAll<MenuBackground>())
            {
                if (!_backgrounds.Any(b => b.Pointer == mb.Pointer)) _backgrounds.Add(mb);
                if (_active == null || !Plugin.DoBackground.Value) RestoreBackground(mb);
            }

            ApplySocials();
            try { ApplyLogo(); } catch (Exception e) { Plugin.L.LogWarning($"Logo failed: {e.Message}"); _logoRoot = null; }

            bool refresh = Time.unscaledTime >= _nextRefresh;
            if (refresh) _nextRefresh = Time.unscaledTime + 1f;
            foreach (var menu in FindAll<BaseMenu>())
            {
                try
                {
                    if (_songList == null && menu.TryCast<SongSelect>() != null) FindSongList(menu);
                    if (_pause == null) { var pm = menu.TryCast<PauseMenu>(); if (pm != null) { _pause = pm; _pauseRows.Clear(); } }
                    // Some menus (settings pages) leave the component disabled while shown, so go by the GameObject.
                    bool shown = menu.gameObject.activeInHierarchy;
                    if (_applied.TryGetValue(menu.Pointer, out int v) && v == _version)
                    {
                        // Lists like the setlist create/recycle rows while open: style any new labels.
                        if (refresh && shown) RefreshMenu(menu);
                        continue;
                    }
                    _applied[menu.Pointer] = _version;
                    ApplyMenu(menu);
                    if (shown) { DumpOnce(menu); CollectButtons(menu); }
                }
                catch (Exception e) { Plugin.L.LogWarning($"Styling {menu.name} failed: {e.Message}"); }
            }
        }

        float _nextRefresh;
        [HideFromIl2Cpp] static string Hex(Color c) => $"{(int)(c.r * 255):X2}{(int)(c.g * 255):X2}{(int)(c.b * 255):X2}{(int)(c.a * 255):X2}";
        readonly Dictionary<IntPtr, int> _textVersion = new();

        [HideFromIl2Cpp]
        void RefreshMenu(BaseMenu menu)
        {
            DumpOnce(menu);
            CollectButtons(menu);
            var texts = menu.GetComponentsInChildren<TextMeshProUGUI>(false);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null || (_textVersion.TryGetValue(t.Pointer, out int v) && v == _version)) continue;
                if (_logoOurs != null && t.transform.IsChildOf(_logoOurs.transform)) continue;
                ApplyText(t, recolor: true);
            }
            ApplyListImages(menu);
        }

        /// <summary>Every visible UI graphic (path, type, colour, sprite, text) to BepInEx/GHMenuStyles-screen.txt.</summary>
        [HideFromIl2Cpp]
        void DumpScreen()
        {
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (var g in FindAll<Graphic>())
            {
                if (g == null || !g.isActiveAndEnabled || g.canvasRenderer.cull) continue;
                sb.Append(PathOf(g.transform)).Append(" | ").Append(g.GetIl2CppType().Name)
                  .Append(" col=").Append(Hex(g.color)).Append(" eff=").Append(Hex(EffectiveColor(g)));
                var img = g.TryCast<Image>(); if (img != null) sb.Append(" sprite=").Append(img.sprite?.name).Append(" size=").Append(img.rectTransform.rect.size);
                var tmp = g.TryCast<TextMeshProUGUI>();
                if (tmp != null) { var s = tmp.text ?? ""; sb.Append(" font=").Append(tmp.font?.name).Append(" text='").Append(s.Substring(0, Math.Min(40, s.Length)).Replace("\n", " ")).Append('\''); }
                sb.AppendLine(); n++;
            }
            var path = Path.Combine(BepInEx.Paths.BepInExRootPath, "GHMenuStyles-screen.txt");
            File.WriteAllText(path, sb.ToString());
            Plugin.L.LogInfo($"Dumped {n} visible graphics to {path}");
        }

        /// <summary>Colour after CanvasGroup alphas above it.</summary>
        [HideFromIl2Cpp]
        static Color EffectiveColor(Graphic g)
        {
            var c = g.color;
            for (var t = g.transform; t != null; t = t.parent) { var cg = t.GetComponent<CanvasGroup>(); if (cg != null) c.a *= cg.alpha; }
            return c;
        }

        // ---- structure dump (for styling new screens) ----------------------------
        readonly HashSet<string> _dumped = new();
        // only for working on the mod: make an empty file BepInEx/GHMenuStyles-dump-menus to turn it on
        static readonly bool DumpMenus = File.Exists(Path.Combine(BepInEx.Paths.BepInExRootPath, "GHMenuStyles-dump-menus"));

        /// <summary>Writes BepInEx/GHMenuStyles-dump-&lt;menu&gt;.txt the first time each menu is seen open.</summary>
        [HideFromIl2Cpp]
        void DumpOnce(BaseMenu menu)
        {
            if (!DumpMenus) return;
            var key = menu.GetIl2CppType().Name + "-" + menu.name;
            if (!_dumped.Add(key)) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                int lines = 0;
                void Walk(Transform t, int depth)
                {
                    if (lines++ > 4000) return;
                    sb.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeInHierarchy ? "" : " [off]");
                    foreach (var c in t.GetComponents<Component>())
                    {
                        var tn = c.GetIl2CppType().Name;
                        if (tn == "RectTransform" || tn == "Transform" || tn == "CanvasRenderer") continue;
                        sb.Append(" | ").Append(tn);
                        var img = c.TryCast<Image>();
                        if (img != null) sb.Append($"(col={Hex(img.color)} sprite={img.sprite?.name} type={img.type} size={img.rectTransform.rect.size})");
                        var raw = c.TryCast<RawImage>();
                        if (raw != null) sb.Append($"(col={Hex(raw.color)} tex={raw.texture?.name})");
                        var tmp = c.TryCast<TextMeshProUGUI>();
                        if (tmp != null) { var s = tmp.text ?? ""; sb.Append($"(font={tmp.font?.name} col={Hex(tmp.color)} text='{s.Substring(0, Math.Min(30, s.Length)).Replace("\n", " ")}')"); }
                    }
                    sb.AppendLine();
                    for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1);
                }
                Walk(menu.transform, 0);
                var path = Path.Combine(BepInEx.Paths.BepInExRootPath, $"GHMenuStyles-dump-{key}.txt");
                File.WriteAllText(path, sb.ToString());
                Plugin.L.LogInfo($"Dumped {key} ({lines} objects) to {path}");
            }
            catch (Exception e) { Plugin.L.LogWarning($"Dump of {key} failed: {e.Message}"); }
        }

        // ---- setlist (Song Select) ------------------------------------------------
        // Structure (from the dump): Song Select Menu/Left Layout Parent/{header, SongListParent/{scrollbar, song_list}}.
        // Each song_list/ListItem(Clone) has Image (row bg), Right/songSelect_Text, Left/songArtist_Text,
        // scorepanel/{percent, starCount, Star}. The game repaints rows when the selection moves:
        // normal = 1B1B1B80, section header = gradientBox 1B1B1BC8, selected = D0D4D6 with 1B1B1B text.
        Transform _songList;
        BaseMenu _songMenu;

        enum RowKind { Row, Header, Selected }
        class Paint { public Graphic G; public Color Stock, Written; public bool HasWritten; public string FitText; public int FitVer = -1; public float OrigSize; public int Role; }

        /// <summary>
        /// Song/artist names sit in fixed-width masked columns. Style fonts are often wider than Lato,
        /// so shrink a name (down to 78%) until it fits; anything longer still scrolls as in stock.
        /// </summary>
        [HideFromIl2Cpp]
        void FitName(Paint p)
        {
            var tmp = p.G.TryCast<TextMeshProUGUI>();
            if (tmp == null) return;
            var text = tmp.text;
            if (p.FitVer == _version && text == p.FitText) return;
            if (p.FitVer < 0) p.OrigSize = tmp.fontSize;
            p.FitVer = _version; p.FitText = text;
            tmp.enableAutoSizing = false;
            float size = p.OrigSize;
            tmp.fontSize = size;
            var col = tmp.transform.parent?.TryCast<RectTransform>();
            if (_active != null && Plugin.DoFonts.Value && col != null && !string.IsNullOrEmpty(text))
            {
                float w = col.rect.width, pref = tmp.GetPreferredValues(text).x;
                if (w > 1 && pref > w) tmp.fontSize = size * Math.Max(0.78f, w / pref * 0.98f);
            }
            if (tmp.fontSize != size)
            {
                var sc = tmp.GetComponent<ScrollingText>();
                if (sc != null && sc.enabled) { tmp.ForceMeshUpdate(); sc.enabled = false; sc.enabled = true; }
            }
        }
        // GH Live rows: the song title on top, the artist under it, both left-aligned after a dash and a divider.
        bool _stackBroken;
        readonly Dictionary<IntPtr, (Vector2 a0, Vector2 a1, Vector2 o0, Vector2 o1, TextAlignmentOptions al)> _stackOrig = new();

        [HideFromIl2Cpp]
        void StackRow(Transform item, RowCache rc, string mode)
        {
            StackPart(item.Find("Right")?.TryCast<RectTransform>(), rc, mode, true);
            StackPart(item.Find("Left")?.TryCast<RectTransform>(), rc, mode, false);
            bool on = mode == "live";   // the dash + divider are GH Live only
            var dash = item.Find("GHMS Dash");
            if (on && dash == null)
            {
                var g = new GameObject("GHMS Dash"); g.transform.SetParent(item, false);
                var r = g.AddComponent<RectTransform>();
                r.anchorMin = new Vector2(0, 0); r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 0.5f);
                r.sizeDelta = new Vector2(2, -10); r.anchoredPosition = new Vector2(78, 0);
                var line = g.AddComponent<Image>(); line.color = new Color(0.55f, 0.50f, 0.42f, 0.55f); line.raycastTarget = false;
                var dg = new GameObject("GHMS DashMark"); dg.transform.SetParent(g.transform, false);
                var dr = dg.AddComponent<RectTransform>(); dr.anchorMin = dr.anchorMax = new Vector2(0, 0.5f); dr.pivot = new Vector2(0.5f, 0.5f);
                dr.sizeDelta = new Vector2(18, 3); dr.anchoredPosition = new Vector2(-38, -2);
                var mark = dg.AddComponent<Image>(); mark.color = new Color(0.80f, 0.76f, 0.70f, 0.9f); mark.raycastTarget = false;
                dash = g.transform;
            }
            if (dash != null && dash.gameObject.activeSelf != on) dash.gameObject.SetActive(on);
            if (on && dash != null)   // the dash goes dark on the white selected row
            {
                var mark = dash.Find("GHMS DashMark")?.GetComponent<Image>();
                var want = rc.Kind == RowKind.Selected ? new Color(0.15f, 0.12f, 0.10f, 0.9f) : new Color(0.80f, 0.76f, 0.70f, 0.9f);
                if (mark != null && !Same(mark.color, want)) mark.color = want;
            }
        }

        [HideFromIl2Cpp]
        void StackPart(RectTransform r, RowCache rc, string mode, bool title)
        {
            bool on = mode != null, rb = mode == "rb";
            if (r == null) return;
            var key = r.Pointer;
            if (!on && !_stackOrig.ContainsKey(key)) return;   // nothing of ours to undo
            // the row's text under this column (from the row cache; GetComponentInChildren is stripped in this build)
            TextMeshProUGUI tmp = null; Paint p = null;
            foreach (var x in rc.Texts)
            {
                var par = x.G.transform.parent;
                if (par != null && par.Pointer == key) { tmp = x.G.TryCast<TextMeshProUGUI>(); p = x; break; }
            }
            if (on)
            {
                if (!_stackOrig.ContainsKey(key)) _stackOrig[key] = (r.anchorMin, r.anchorMax, r.offsetMin, r.offsetMax, tmp != null ? tmp.alignment : TextAlignmentOptions.Left);
                // GH Live: title above artist. Rock Band: title, then the artist in a column to its right.
                var a0 = rb ? new Vector2(title ? 0f : 0.43f, 0) : new Vector2(0, title ? 0.42f : 0f);
                var a1 = rb ? new Vector2(title ? 0.42f : 0.76f, 1) : new Vector2(1, title ? 1f : 0.46f);
                var o0 = rb ? new Vector2(title ? 90 : 0, 0) : new Vector2(100, title ? 0 : 3);
                var o1 = rb ? Vector2.zero : new Vector2(-150, title ? -2 : 0);
                if (r.anchorMin != a0 || r.anchorMax != a1 || r.offsetMin != o0 || r.offsetMax != o1) { r.anchorMin = a0; r.anchorMax = a1; r.offsetMin = o0; r.offsetMax = o1; }
                if (tmp != null)
                {
                    var al = rb ? TextAlignmentOptions.MidlineLeft : title ? TextAlignmentOptions.BottomLeft : TextAlignmentOptions.TopLeft;
                    if (tmp.alignment != al) tmp.alignment = al;
                    float k = rb ? (title ? 1.0f : 0.66f) : (title ? 0.78f : 0.56f);
                    if (p != null && p.OrigSize > 0) { float fs = p.OrigSize * k; if (Math.Abs(tmp.fontSize - fs) > 0.1f) tmp.fontSize = fs; }
                    if (rb)
                    {
                        // Rock Band shows names in their own case (Clone Hero wraps artists in <uppercase>), artists in italics
                        var txt = tmp.text;
                        if (txt != null && txt.Contains("<uppercase>")) tmp.text = txt.Replace("<uppercase>", "").Replace("</uppercase>", "");
                        var want = (tmp.fontStyle & ~(FontStyles.UpperCase | FontStyles.Bold)) | (title ? 0 : FontStyles.Italic);
                        if (tmp.fontStyle != want) tmp.fontStyle = want;
                    }
                }
            }
            else if (_stackOrig.TryGetValue(key, out var o))
            {
                r.anchorMin = o.a0; r.anchorMax = o.a1; r.offsetMin = o.o0; r.offsetMax = o.o1;
                if (tmp != null) { tmp.alignment = o.al; tmp.fontStyle &= ~FontStyles.Italic; if (p != null && p.OrigSize > 0) { tmp.fontSize = p.OrigSize; p.FitVer = -1; } }
                _stackOrig.Remove(key);
            }
        }

        class RowCache { public Paint Bg; public RowKind Kind; public List<Paint> Texts = new(); public Image Rule; }
        readonly Dictionary<IntPtr, RowCache> _rows = new();

        Color _cRow, _cHeader, _cSel, _cText, _cHeaderText, _cSelText, _cArtist, _cSelArtist, _cScore, _cRule;
        int _listColorsVersion = -1;

        [HideFromIl2Cpp]
        void FindSongList(BaseMenu menu)
        {
            var list = menu.transform.Find("Left Layout Parent/SongListParent/song_list");
            if (list == null) return;
            _songList = list; _songMenu = menu; _rows.Clear();
            Plugin.L.LogInfo("Setlist found");
        }

        /// <summary>Static setlist chrome: top tip bar, filter box, scrollbar.</summary>
        [HideFromIl2Cpp]
        void ApplyListImages(BaseMenu menu)
        {
            if (_songMenu == null || menu.Pointer != _songMenu.Pointer) return;
            var s = _active;
            bool on = Plugin.DoPanels.Value;
            var root = menu.transform.Find("Left Layout Parent");
            if (root == null) return;
            TintImage(root.Find("header")?.GetComponent<Image>(), s?.Panel, on);
            TintImage(root.Find("header/Filter Info/Filterbox")?.GetComponent<Image>(), s?.Panel, on);
            TintImage(root.Find("SongListParent/scrollbar/Background")?.GetComponent<Image>(), s?.Panel, on);
            TintImage(root.Find("SongListParent/scrollbar/Handle Slide Area/Handle")?.GetComponent<Image>(), s?.Accent, on);
        }

        [HideFromIl2Cpp]
        void ComputeListColors(StyleDef s)
        {
            _listColorsVersion = _version;
            var panel = StyleDef.ParseColor(s.Panel, Color.black);
            var accent = StyleDef.ParseColor(s.Accent, Color.white);
            var text = StyleDef.ParseColor(s.Text.Color, Color.white);
            var hl = StyleDef.ParseColor(s.Text.Highlight, accent);
            var ld = s.List ?? new ListDef();
            _cRow = StyleDef.ParseColor(ld.Row, new Color(panel.r, panel.g, panel.b, 0.6f));
            _cHeader = StyleDef.ParseColor(ld.Header, new Color(Mix(panel.r, accent.r, 0.3f), Mix(panel.g, accent.g, 0.3f), Mix(panel.b, accent.b, 0.3f), 0.88f));
            _cSel = StyleDef.ParseColor(ld.Selected, new Color(accent.r, accent.g, accent.b, 1f));
            _cText = StyleDef.ParseColor(ld.Text, text);
            _cHeaderText = StyleDef.ParseColor(ld.HeaderText, hl);
            float lum = 0.2126f * _cSel.r + 0.7152f * _cSel.g + 0.0722f * _cSel.b;
            _cSelText = StyleDef.ParseColor(ld.SelectedText, lum > 0.5f ? new Color(panel.r * 0.4f, panel.g * 0.4f, panel.b * 0.4f, 1f) : Color.white);
            _cArtist = StyleDef.ParseColor(ld.ArtistText, _cText);
            _cSelArtist = StyleDef.ParseColor(ld.SelectedArtistText, _cSelText);
            _cScore = StyleDef.ParseColor(ld.ScoreText, _cText);
            _cRule = StyleDef.ParseColor(ld.LineColor, Color.clear);

            // Readability: each text against its row colour laid over whatever is behind the list
            // (the paper page, or a dark background).
            var under = HasPage(s) ? StyleDef.ParseColor(ld.PageColor, Color.white) : Color.black; under.a = 1f;
            Color Over(Color c) => new Color(Mix(under.r, c.r, c.a), Mix(under.g, c.g, c.a), Mix(under.b, c.b, c.a), 1f);
            var selBg = Over(_cSel); var rowBg = Over(_cRow); var hdrBg = Over(_cHeader);
            _cSelText = Readable(_cSelText, selBg, s);
            _cSelArtist = Readable(_cSelArtist, selBg, s);
            _cText = Readable(_cText, rowBg, s);
            _cArtist = Readable(_cArtist, rowBg, s);
            _cScore = Readable(_cScore, rowBg, s);
            _cHeaderText = Readable(_cHeaderText, hdrBg, s, 3f);   // big bold section titles: large-text contrast

            // Menu buttons, popups and the pause menu reuse the row colour but sit over the dark background,
            // not the setlist's paper: their text is the style's own text colour checked against that (on GH3 the
            // list's dark ink would be brown on black).
            float ma = Math.Max(_cRow.a, 0.85f);
            var menuRow = new Color(_cRow.r * ma, _cRow.g * ma, _cRow.b * ma, 1f);
            var styleText = text; styleText.a = 1f;
            _cMenuText = Readable(styleText, menuRow, s);
        }
        Color _cMenuText = Color.white;

        [HideFromIl2Cpp] static float Mix(float a, float b, float t) => a + (b - a) * t;
        [HideFromIl2Cpp] static bool Same(Color a, Color b) => Math.Abs(a.r - b.r) < 0.004f && Math.Abs(a.g - b.g) < 0.004f && Math.Abs(a.b - b.b) < 0.004f && Math.Abs(a.a - b.a) < 0.004f;

        [HideFromIl2Cpp]
        RowCache GetRow(Transform item)
        {
            if (_rows.TryGetValue(item.Pointer, out var rc)) return rc;
            rc = new RowCache();
            var bg = item.Find("Image")?.GetComponent<Image>();
            if (bg != null) rc.Bg = new Paint { G = bg };
            var parts = new[] { "Right/songSelect_Text", "Left/songArtist_Text", "scorepanel/percent", "scorepanel/starCount", "scorepanel/Star" };
            for (int i = 0; i < parts.Length; i++)
            {
                var g = item.Find(parts[i])?.GetComponent<Graphic>();
                if (g != null) rc.Texts.Add(new Paint { G = g, Role = i });   // 0 song, 1 artist, 2-3 score, 4 star icon
            }
            _rows[item.Pointer] = rc;
            return rc;
        }

        // ---- setlist page (paper backing) -------------------------------------------
        GameObject _page;
        string _pageFor;
        readonly Dictionary<string, Texture2D> _pageTex = new();

        [HideFromIl2Cpp] static bool HasPage(StyleDef s) => s != null && !string.IsNullOrEmpty(s.List?.Page);

        /// <summary>Puts the style's paper behind the setlist (under SongListParent, behind the rows).</summary>
        [HideFromIl2Cpp]
        void EnsurePage(StyleDef s)
        {
            string key = HasPage(s) && s.List.Page != "torn" && s.List.Page != "live" && s.List.Page != "rb" ? s.Id + "|" + _version : "";   // "torn": SetlistDecor draws the sheet
            if (_pageFor == key && (_page != null || key == "")) return;
            if (_page != null) { Object.Destroy(_page); _page = null; }
            _pageFor = key;
            if (key == "" || _songList == null) return;
            var parent = _songList.parent;
            if (parent == null) return;

            var ld = s.List;
            _page = new GameObject("GHMS Page");
            _page.transform.SetParent(parent, false);
            _page.transform.SetSiblingIndex(0);
            var rt = _page.AddComponent<RectTransform>();
            Stretch(rt);
            rt.offsetMin = new Vector2(-8, -6); rt.offsetMax = new Vector2(8, 6);   // a little paper beyond the rows
            _page.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = _page.AddComponent<RawImage>();
            img.raycastTarget = false;
            img.texture = PageTexture(s.Id, ld.Page, StyleDef.ParseColor(ld.PageColor, new Color(0.93f, 0.93f, 0.93f)));

            // Margin: one red line on notebook paper, two on a legal pad.
            var margin = StyleDef.ParseColor(ld.MarginColor, Color.clear);
            if (margin.a > 0)
            {
                int lines = ld.Page == "legal" ? 2 : 1;
                for (int i = 0; i < lines; i++)
                {
                    var m = new GameObject("Margin");
                    m.transform.SetParent(_page.transform, false);
                    var mr = m.AddComponent<RectTransform>();
                    mr.anchorMin = new Vector2(0, 0); mr.anchorMax = new Vector2(0, 1); mr.pivot = new Vector2(0, 0.5f);
                    mr.sizeDelta = new Vector2(2.5f, 0); mr.anchoredPosition = new Vector2(14 + i * 6, 0);
                    var mi = m.AddComponent<Image>(); mi.color = margin; mi.raycastTarget = false;
                }
            }
            Plugin.L.LogInfo($"Setlist page: {ld.Page}");
        }

        /// <summary>Thin rule under each row (notebook / legal pad lines), scrolling with the rows.</summary>
        [HideFromIl2Cpp]
        void SetRule(Transform item, RowCache rc, Color c)
        {
            if (rc.Rule == null)
            {
                if (c.a <= 0) return;
                var go = new GameObject("GHMS Rule");
                go.transform.SetParent(item, false);
                go.transform.SetSiblingIndex(1);   // over the row background, under the text
                var r = go.AddComponent<RectTransform>();
                r.anchorMin = new Vector2(0, 0); r.anchorMax = new Vector2(1, 0); r.pivot = new Vector2(0.5f, 0);
                r.sizeDelta = new Vector2(0, 2f); r.anchoredPosition = Vector2.zero;
                rc.Rule = go.AddComponent<Image>();
                rc.Rule.raycastTarget = false;
            }
            bool on = c.a > 0;
            if (rc.Rule.gameObject.activeSelf != on) rc.Rule.gameObject.SetActive(on);
            if (on && !Same(rc.Rule.color, c)) rc.Rule.color = c;
        }

        /// <summary>Procedural paper: base colour, fibre noise, soft blotches and darker edges (strong for parchment).</summary>
        [HideFromIl2Cpp]
        Texture2D PageTexture(string id, string kind, Color baseCol)
        {
            string key = id + "|" + kind + "|" + baseCol;
            if (_pageTex.TryGetValue(key, out var cached) && cached != null) return cached;
            const int W = 512, H = 512;
            var bytes = new byte[W * H * 4];
            var rnd = new System.Random(id.GetHashCode());
            bool parch = kind == "parchment";
            float edge = parch ? 0.45f : kind == "legal" ? 0.12f : 0.06f;
            float blot = parch ? 0.10f : 0.025f;

            // Low-frequency value noise for blotches/stains.
            const int G = 9;
            var grid = new float[G * G];
            for (int i = 0; i < grid.Length; i++) grid[i] = (float)rnd.NextDouble();
            float Smooth(float x, float y)
            {
                float gx = x * (G - 1), gy = y * (G - 1);
                int x0 = Math.Min((int)gx, G - 2), y0 = Math.Min((int)gy, G - 2);
                float tx = gx - x0, ty = gy - y0;
                tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
                float a = Mix(grid[y0 * G + x0], grid[y0 * G + x0 + 1], tx);
                float b = Mix(grid[(y0 + 1) * G + x0], grid[(y0 + 1) * G + x0 + 1], tx);
                return Mix(a, b, ty);
            }

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)(W - 1);
                    float dx = Math.Min(u, 1 - u), dy = Math.Min(v, 1 - v);
                    float e = Math.Min(dx, dy);
                    float shade = 1f - edge * (float)Math.Pow(Math.Max(0, 1 - e / 0.18f), 2);
                    shade -= blot * (Smooth(u, v) - 0.5f) * 2f;
                    shade += ((float)rnd.NextDouble() - 0.5f) * (parch ? 0.07f : 0.035f);   // fibre grain
                    int o = (y * W + x) * 4;
                    bytes[o] = (byte)Math.Clamp(baseCol.r * shade * 255f, 0, 255);
                    bytes[o + 1] = (byte)Math.Clamp(baseCol.g * shade * 255f, 0, 255);
                    bytes[o + 2] = (byte)Math.Clamp(baseCol.b * (parch ? shade * shade : shade) * 255f, 0, 255);
                    bytes[o + 3] = 255;
                }
            }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.LoadRawTextureData(bytes);
            tex.Apply(false, true);
            tex.name = "GHMS Page " + id;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _pageTex[key] = tex;
            return tex;
        }

        /// <summary>Per frame: restyle setlist rows whenever the game repaints them.</summary>
        // ---- menu buttons (Settings and similar) ---------------------------------------
        // Settings tabs are Button images ("rounded_box") the game paints with the menu's highlightColor
        // (normal) or defaultColor (selected), with the label beside them in the opposite colour. Once styled,
        // those are both text colours, so the buttons became e.g. cream-on-gold. Repaint them per frame.
        class Btn { public bool Plain; public BaseMenu Menu; public Paint Bg; public RowKind Kind = RowKind.Row; public bool Known; public List<Paint> Labels = new(); }
        readonly Dictionary<IntPtr, Btn> _btns = new();
        readonly Dictionary<IntPtr, int> _btnMenusVersion = new();

        [HideFromIl2Cpp]
        void CollectButtons(BaseMenu menu)
        {
            if (menu.TryCast<PauseMenu>() != null || menu.TryCast<SongSelect>() != null) return;
            foreach (var b in menu.GetComponentsInChildren<Button>(true))
            {
                var img = b.GetComponent<Image>();
                if (img == null || _btns.ContainsKey(img.Pointer)) continue;
                var btn = new Btn { Menu = menu, Bg = new Paint { G = img } };
                var parent = img.transform.parent;
                if (parent != null)
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var l = parent.GetChild(i).GetComponent<TextMeshProUGUI>();
                        if (l != null) btn.Labels.Add(new Paint { G = l });
                    }
                foreach (var l in img.GetComponentsInChildren<TextMeshProUGUI>(true)) btn.Labels.Add(new Paint { G = l });
                _btns[img.Pointer] = btn;
            }
            // Plain box images (no Button) painted the same way, e.g. the profile picker's rows ("backImage_n")
            // and its list panel. Only plain/whiteBox sprites, so icons are never touched; UpdateButtons
            // still only repaints the ones the game colours with the menu's own two colours.
            // Labels are the image's direct TMP children, so a panel never repaints the rows inside it.
            foreach (var img in menu.GetComponentsInChildren<Image>(true))
            {
                if (_btns.ContainsKey(img.Pointer) || img.GetComponent<Button>() != null) continue;
                if (img.GetComponent<Mask>() != null) continue;   // e.g. the now-playing card's text mask
                if (menu.selectionTransform != null && img.transform.IsChildOf(menu.selectionTransform)) continue;
                var sp = img.sprite;
                if (sp != null && !sp.name.StartsWith("whiteBox")) continue;
                var btn = new Btn { Plain = true, Menu = menu, Bg = new Paint { G = img } };
                var t = img.transform;
                for (int i = 0; i < t.childCount; i++)
                {
                    var l = t.GetChild(i).GetComponent<TextMeshProUGUI>();
                    if (l != null) btn.Labels.Add(new Paint { G = l });
                }
                _btns[img.Pointer] = btn;
            }
        }

        [HideFromIl2Cpp]
        void UpdateButtons()
        {
            if (_btns.Count == 0) return;
            var s = _active;
            if (s != null && _listColorsVersion != _version) ComputeListColors(s);
            bool panels = s != null && Plugin.DoPanels.Value, texts = s != null && Plugin.DoText.Value;
            List<IntPtr> dead = null;
            foreach (var kv in _btns)
            {
                var b = kv.Value;
                if (b.Menu == null || b.Bg.G == null) { (dead ??= new()).Add(kv.Key); continue; }
                if (!b.Bg.G.gameObject.activeInHierarchy) continue;
                var p = b.Bg; var cur = p.G.color;
                if (!p.HasWritten || !Same(cur, p.Written))
                {
                    p.Stock = cur;
                    // Only buttons the game paints with the menu's own colours are "menu items" we own.
                    // A plain pure-white image is an ordinary graphic, not a row the game painted.
                    if (b.Plain && cur.r > 0.995f && cur.g > 0.995f && cur.b > 0.995f) b.Known = false;
                    else if (Same(cur, b.Menu.defaultColor)) { b.Kind = RowKind.Selected; b.Known = true; }
                    else if (Same(cur, b.Menu.highlightColor)) { b.Kind = RowKind.Row; b.Known = true; }
                    else b.Known = false;
                }
                if (!b.Known) { p.HasWritten = false; continue; }
                var want = !panels ? p.Stock : b.Kind == RowKind.Selected ? _cSel : new Color(_cRow.r, _cRow.g, _cRow.b, Math.Max(_cRow.a, 0.85f));
                if (!Same(cur, want)) p.G.color = want;
                p.Written = want; p.HasWritten = true;

                foreach (var l in b.Labels)
                {
                    if (l.G == null) continue;
                    var lc = l.G.color;
                    if (!l.HasWritten || !Same(lc, l.Written)) l.Stock = lc;
                    var lw = !texts ? l.Stock : b.Kind == RowKind.Selected ? _cSelText : _cMenuText;
                    lw.a = l.Stock.a;
                    if (!Same(lc, lw)) l.G.color = lw;
                    l.Written = lw; l.HasWritten = true;
                }
            }
            if (dead != null) foreach (var k in dead) _btns.Remove(k);
        }

        // ---- in-song pause menu -----------------------------------------------------
        // PauseMenu/PauseMenuElement (n) each have an Image and pauseMenu_Text. The game paints them from the
        // menu's defaultColor/highlightColor, swapping them for the selected entry (bg = defaultColor).
        // Those are our text colours once styled, which made e.g. gold-on-cream buttons, so repaint per frame.
        PauseMenu _pause;
        readonly Dictionary<IntPtr, RowCache> _pauseRows = new();
        int _pauseTextsVersion = -1;

        [HideFromIl2Cpp]
        void UpdatePause()
        {
            if (_pause == null || !_pause.gameObject.activeInHierarchy) return;
            var s = _active;
            if (s != null && _listColorsVersion != _version) ComputeListColors(s);

            // Labels the menu owns but that live outside its hierarchy: "PAUSED", section name, song details.
            if (_pauseTextsVersion != _version)
            {
                _pauseTextsVersion = _version;
                foreach (var t in new[] { _pause.pausedText, _pause.currentSectionName, _pause.currentSectionTitle, _pause.scoreWarning, _pause.APosText, _pause.BPosText })
                    if (t != null) ApplyText(t, recolor: true);
                var sd = _pause.songDetails;
                if (sd != null) foreach (var t in sd.GetComponentsInChildren<TextMeshProUGUI>(true)) ApplyText(t, recolor: true);
            }

            bool panels = s != null && Plugin.DoPanels.Value, texts = s != null && Plugin.DoText.Value;
            var selBgStock = _pause.defaultColor;
            var root = _pause.transform;
            for (int i = 0; i < root.childCount; i++)
            {
                var item = root.GetChild(i);
                if (!item.gameObject.activeSelf || !item.name.StartsWith("PauseMenuElement")) continue;
                if (!_pauseRows.TryGetValue(item.Pointer, out var rc))
                {
                    rc = new RowCache();
                    var img = item.GetComponent<Image>();
                    if (img != null) rc.Bg = new Paint { G = img };
                    var tx = item.Find("pauseMenu_Text")?.GetComponent<Graphic>();
                    if (tx != null) rc.Texts.Add(new Paint { G = tx });
                    _pauseRows[item.Pointer] = rc;
                }
                if (rc.Bg != null)
                {
                    var p = rc.Bg; var cur = p.G.color;
                    if (!p.HasWritten || !Same(cur, p.Written))
                    {
                        p.Stock = cur;
                        rc.Kind = Same(cur, selBgStock) ? RowKind.Selected : RowKind.Row;
                    }
                    var want = !panels ? p.Stock : rc.Kind == RowKind.Selected ? _cSel : new Color(_cRow.r, _cRow.g, _cRow.b, Math.Max(_cRow.a, 0.85f));
                    if (!Same(cur, want)) p.G.color = want;
                    p.Written = want; p.HasWritten = true;
                }
                foreach (var p in rc.Texts)
                {
                    var cur = p.G.color;
                    if (!p.HasWritten || !Same(cur, p.Written)) p.Stock = cur;
                    var want = !texts ? p.Stock : rc.Kind == RowKind.Selected ? _cSelText : _cMenuText;
                    if (!Same(cur, want)) p.G.color = want;
                    p.Written = want; p.HasWritten = true;
                }
            }
        }

        [HideFromIl2Cpp]
        void UpdateSongList()
        {
            if (_songList == null || !_songList.gameObject.activeInHierarchy) return;
            var s = _active;
            bool panels = s != null && Plugin.DoPanels.Value, texts = s != null && Plugin.DoText.Value;
            if (s != null && _listColorsVersion != _version) ComputeListColors(s);
            EnsurePage(panels ? s : null);
            var rule = panels && HasPage(s) ? _cRule : Color.clear;

            for (int i = 0; i < _songList.childCount; i++)
            {
                var item = _songList.GetChild(i);
                if (!item.gameObject.activeSelf) continue;
                var rc = GetRow(item);
                SetRule(item, rc, rule);

                if (rc.Bg != null)
                {
                    var p = rc.Bg;
                    var cur = p.G.color;
                    if (!p.HasWritten || !Same(cur, p.Written))
                    {
                        // The game repainted this row: read its state from the stock colour.
                        p.Stock = cur;
                        float max = Math.Max(cur.r, Math.Max(cur.g, cur.b));
                        var sprite = p.G.TryCast<Image>()?.sprite;
                        rc.Kind = max > 0.6f ? RowKind.Selected
                                : sprite != null && sprite.name.StartsWith("gradient") ? RowKind.Header : RowKind.Row;
                    }
                    var want = !panels ? p.Stock : rc.Kind switch { RowKind.Selected => _cSel, RowKind.Header => _cHeader, _ => _cRow };
                    if (!Same(cur, want)) p.G.color = want;
                    p.Written = want; p.HasWritten = true;
                }

                for (int k = 0; k < rc.Texts.Count && k < 2; k++)
                {
                    var tg = rc.Texts[k].G.TryCast<TextMeshProUGUI>();
                    if (tg != null && (tg.name == "songSelect_Text" || tg.name == "songArtist_Text")) FitName(rc.Texts[k]);
                }
                if (!_stackBroken)
                    try { StackRow(item, rc, panels && (s.List?.Page == "live" || s.List?.Page == "rb") ? s.List.Page : null); }
                    catch (Exception e) { Plugin.L.LogWarning($"GH Live rows: {e.Message}"); _stackBroken = true; }

                foreach (var p in rc.Texts)
                {
                    var cur = p.G.color;
                    if (!p.HasWritten || !Same(cur, p.Written)) p.Stock = cur;
                    // The game's "selected row" text is exactly #1B1B1B; our own dark inks must not count.
                    bool dark = Math.Abs(p.Stock.r - 0.106f) < 0.012f && Math.Abs(p.Stock.g - 0.106f) < 0.012f && Math.Abs(p.Stock.b - 0.106f) < 0.012f;
                    bool isIcon = p.Role == 4 || p.G.TryCast<TMP_Text>() == null;
                    bool sel = dark || rc.Kind == RowKind.Selected;
                    Color want;
                    if (!texts) want = p.Stock;
                    else if (isIcon) want = dark ? _cSelText : p.Stock;   // keep star icons as drawn
                    else if (rc.Kind == RowKind.Header) want = _cHeaderText;
                    else if (sel) want = p.Role == 1 ? _cSelArtist : _cSelText;
                    else want = p.Role == 1 ? _cArtist : p.Role >= 2 ? _cScore : _cText;
                    if (!isIcon || dark) want.a = p.Stock.a;
                    if (!Same(cur, want)) p.G.color = want;
                    p.Written = want; p.HasWritten = true;
                }
            }
        }

        [HideFromIl2Cpp]
        static IEnumerable<T> FindAll<T>() where T : Object
        {
            var result = new List<T>();
            try
            {
                var arr = Object.FindObjectsOfType(Il2CppType.Of<T>(), true);
                for (int i = 0; arr != null && i < arr.Length; i++) { var t = arr[i]?.TryCast<T>(); if (t != null) result.Add(t); }
            }
            catch
            {
                // Fallback if the non-generic overload was stripped from the game build.
                var arr = Resources.FindObjectsOfTypeAll<T>();
                for (int i = 0; arr != null && i < arr.Length; i++)
                {
                    var t = arr[i];
                    var c = t?.TryCast<Component>();
                    if (c != null && c.gameObject.scene.IsValid()) result.Add(t);   // skip prefabs/assets
                }
            }
            return result;
        }

        // ---- logo --------------------------------------------------------------
        GameObject _logoRoot;
        float _nextLogoSearch;
        readonly List<Renderer> _logoHidden = new();
        SpriteRenderer _logoSprite;      // the main "CLONE HERO" sprite we sit on
        GameObject _logoOurs;
        TextMeshProUGUI _logoText;
        RawImage _logoImage;
        AspectRatioFitter _logoFit;
        int _logoVersion;
        bool _logoWant;
        readonly Dictionary<string, Texture2D> _logoTex = new();

        /// <summary>
        /// Swaps the Clone Hero logo for the style's logo.png, or an original wordmark.
        /// The stock logo is a set of SpriteRenderers (logo, crowns, note burst) animated by a NoteBomber component;
        /// we hide those and parent our UI to the logo sprite's transform so it inherits the beat pulse.
        /// </summary>
        [HideFromIl2Cpp]
        void ApplyLogo()
        {
            if (_logoRoot == null)
            {
                _logoHidden.Clear(); _logoOurs = null; _logoSprite = null; _logoVersion = 0;
                if (Time.unscaledTime < _nextLogoSearch) return;
                _nextLogoSearch = Time.unscaledTime + 2f;
                var root = GameObject.Find("Main Canvas/Main Menu/CloneHero Logo");
                if (root == null)
                    foreach (var r in FindAll<RectTransform>())
                        if (r.name == "CloneHero Logo") { root = r.gameObject; break; }
                if (root == null) return;

                foreach (var sr in root.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    _logoHidden.Add(sr);
                    if (sr.name == "Logo") _logoSprite = sr;
                }
                if (_logoSprite == null && _logoHidden.Count > 0) _logoSprite = _logoHidden[0].TryCast<SpriteRenderer>();
                if (_logoSprite == null || _logoSprite.sprite == null) { _logoHidden.Clear(); return; }
                _logoRoot = root;
                Plugin.L.LogInfo($"Logo found: {PathOf(_logoSprite.transform)} ({_logoHidden.Count} sprites)");
            }

            _logoWant = _active != null && Plugin.DoLogo.Value;
            HideStockLogo();
            if (!_logoWant) { if (_logoOurs != null) _logoOurs.SetActive(false); return; }

            if (_logoOurs == null) BuildLogo();
            if (_logoOurs == null) return;
            if (!_logoOurs.activeSelf) _logoOurs.SetActive(true);
            if (_logoVersion != _version) { _logoVersion = _version; ConfigureLogo(_active); }
        }

        /// <summary>Runs every frame too: the logo animator toggles its sprites on its own.</summary>
        [HideFromIl2Cpp]
        void HideStockLogo()
        {
            if (_logoRoot == null) return;
            foreach (var r in _logoHidden) if (r != null && r.enabled == _logoWant) r.enabled = !_logoWant;
        }

        [HideFromIl2Cpp]
        void BuildLogo()
        {
            _logoOurs = new GameObject("GHMS Logo");
            var rt = _logoOurs.AddComponent<RectTransform>();
            rt.SetParent(_logoSprite.transform, false);
            // Size our UI to the sprite's local bounds. Work at 100x and scale down so TMP font sizes stay sane.
            const float k = 100f;
            var b = _logoSprite.sprite.bounds;
            rt.localPosition = b.center;
            rt.localRotation = Quaternion.identity;
            rt.sizeDelta = new Vector2(b.size.x * k, b.size.y * k);
            rt.localScale = new Vector3(1f / k, 1f / k, 1f / k);
            Plugin.L.LogInfo($"Logo area {b.size.x:0.##} x {b.size.y:0.##} units");
            var tgo = new GameObject("Wordmark");
            tgo.transform.SetParent(rt, false);
            _logoText = tgo.AddComponent<TextMeshProUGUI>();
            Stretch(_logoText.rectTransform);
            _logoText.raycastTarget = false;

            var igo = new GameObject("Image");
            igo.transform.SetParent(rt, false);
            _logoImage = igo.AddComponent<RawImage>();
            _logoImage.raycastTarget = false;
            Stretch(_logoImage.rectTransform);
            _logoFit = igo.AddComponent<AspectRatioFitter>();
            _logoFit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        }

        [HideFromIl2Cpp]
        static Texture2D Placeholder(StyleDef s)
        {
            if (s.Logo?.UseText == true) return null;
            var png = StyleDef.PlaceholderLogo(s.Id);
            if (png == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, png, false)) return null;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }

        [HideFromIl2Cpp]
        void ConfigureLogo(StyleDef s)
        {
            var ld = s.Logo ?? new LogoDef { Text = s.Name };

            // 1) user-supplied logo image
            if (!_logoTex.TryGetValue(s.Id, out var tex))
            {
                tex = null;
                foreach (var file in new[] { "logo.png", "logo.jpg" })
                {
                    var path = Path.Combine(s.Folder ?? "", file);
                    if (!File.Exists(path)) continue;
                    try
                    {
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false)) { tex = null; continue; }
                        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        tex.filterMode = FilterMode.Trilinear;
                        Plugin.L.LogInfo($"Using logo {path}");
                        break;
                    }
                    catch (Exception e) { Plugin.L.LogWarning($"Couldn't load {path}: {e.Message}"); tex = null; }
                }
                if (tex == null) tex = Placeholder(s);
                _logoTex[s.Id] = tex;
            }
            _logoImage.gameObject.SetActive(tex != null);
            _logoText.gameObject.SetActive(tex == null);
            _logoOurs.transform.localEulerAngles = new Vector3(0, 0, tex == null ? ld.Tilt : 0);
            if (tex != null)
            {
                _logoImage.texture = tex;
                _logoFit.aspectRatio = (float)tex.width / Math.Max(1, tex.height);
                return;
            }

            // 2) original typographic wordmark
            var t = _logoText;
            var font = GetFont(ld.Fonts != null && ld.Fonts.Count > 0 ? ld.Fonts : s.Text.Fonts, null);
            if (font == null)
                foreach (var g in _logoRoot.GetComponentsInChildren<TextMeshProUGUI>(true)) { if (g != t && g.font != null) { font = g.font; break; } }
            if (font != null) t.font = font;
            t.text = ld.Text;
            t.richText = true;
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            t.enableAutoSizing = true; t.fontSizeMin = 8; t.fontSizeMax = 3000;
            t.margin = new Vector4(0, 0, 0, 0);
            t.fontStyle = FontStyles.Bold | (ld.Italic ? FontStyles.Italic : 0);
            t.characterSpacing = ld.Spacing;
            t.lineSpacing = ld.LineSpacing;
            t.color = Color.white;
            var top = StyleDef.ParseColor(ld.Top, Color.white);
            var bottom = StyleDef.ParseColor(ld.Bottom, top);
            t.enableVertexGradient = true;
            t.colorGradient = new VertexGradient(top, top, bottom, bottom);

            var m = t.fontMaterial;
            if (ld.OutlineWidth > 0)
            {
                t.outlineWidth = ld.OutlineWidth;
                t.outlineColor = (Color32)StyleDef.ParseColor(ld.OutlineColor, Color.black);
            }
            else t.outlineWidth = 0;
            var glow = StyleDef.ParseColor(ld.GlowColor, Color.clear);
            if (m != null && m.HasProperty("_UnderlayColor"))
            {
                if (glow.a > 0)
                {
                    m.EnableKeyword("UNDERLAY_ON");
                    m.SetColor("_UnderlayColor", glow);
                    m.SetFloat("_UnderlayOffsetX", 0f); m.SetFloat("_UnderlayOffsetY", 0f);
                    m.SetFloat("_UnderlayDilate", 0.6f); m.SetFloat("_UnderlaySoftness", 0.8f);
                }
                else m.DisableKeyword("UNDERLAY_ON");
            }
        }

        [HideFromIl2Cpp]
        static void CopyRect(RectTransform from, RectTransform to)
        {
            to.anchorMin = from.anchorMin; to.anchorMax = from.anchorMax; to.pivot = from.pivot;
            to.anchoredPosition = from.anchoredPosition; to.sizeDelta = from.sizeDelta; to.localScale = from.localScale;
        }

        [HideFromIl2Cpp]
        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }

        // ---- social links ------------------------------------------------------
        GameObject _socials;
        float _nextSocialSearch;

        /// <summary>Hides the Discord/Twitter/website block (one label with inline icons) on the main menu.</summary>
        [HideFromIl2Cpp]
        void ApplySocials()
        {
            if (_socials == null)
            {
                if (!Plugin.HideSocials.Value || Time.unscaledTime < _nextSocialSearch) return;
                _nextSocialSearch = Time.unscaledTime + 3f;   // full text search is costly; only until found
                foreach (var t in FindAll<TextMeshProUGUI>())
                {
                    var s = t.text;
                    if (s == null || s.IndexOf("discord.gg", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    _socials = t.gameObject;
                    Plugin.L.LogInfo($"Social links found at {PathOf(t.transform)}");
                    break;
                }
                if (_socials == null) return;
            }
            bool show = !Plugin.HideSocials.Value;
            if (_socials.activeSelf != show) _socials.SetActive(show);
        }

        // Main menu's now-playing card: Main Canvas/Main Menu/Scrolling Song Preview (MenuMusicProgress), with
        // Text Objects/{Name, Artist, Year}, "Text (TMP)" (press-to-play hint) and Progress/Fill Area/Fill.
        // Its stock backing is 50% grey-black over our backgrounds, so give it a solid style panel and
        // text that always contrasts with it.
        Transform _card;
        float _nextCardSearch;
        readonly List<Paint> _cardPaints = new();
        int _cardVersion = -1;
        Color _cardBg, _cardText, _cardFill;

        [HideFromIl2Cpp]
        static float Lum(Color c)
        {
            static float L(float v) => v <= 0.03928f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * L(c.r) + 0.7152f * L(c.g) + 0.0722f * L(c.b);
        }
        [HideFromIl2Cpp]
        static float Contrast(Color a, Color b) { float la = Lum(a), lb = Lum(b); return (Math.Max(la, lb) + 0.05f) / (Math.Min(la, lb) + 0.05f); }

        [HideFromIl2Cpp]
        void UpdateNowPlaying()
        {
            if (_card == null)
            {
                if (Time.unscaledTime < _nextCardSearch) return;
                _nextCardSearch = Time.unscaledTime + 2f;
                _card = GameObject.Find("Main Canvas/Main Menu/Scrolling Song Preview")?.transform;
                if (_card == null) return;
                _cardPaints.Clear();
                foreach (var p in new[] { "", "Text Objects/Name", "Text Objects/Artist", "Text Objects/Year", "Text (TMP)", "Progress/Fill Area/Fill" })
                {
                    var g = (p == "" ? _card : _card.Find(p))?.GetComponent<Graphic>();
                    _cardPaints.Add(g == null ? null : new Paint { G = g });
                }
                Plugin.L.LogInfo("Now-playing card found");
            }
            if (!_card.gameObject.activeInHierarchy) return;
            var s = _active;
            if (_cardVersion != _version)
            {
                _cardVersion = _version;
                if (s != null)
                {
                    var panel = StyleDef.ParseColor(s.Panel, new Color(0.1f, 0.1f, 0.1f));
                    _cardBg = new Color(panel.r, panel.g, panel.b, 0.88f);
                    var over = new Color(panel.r * 0.88f, panel.g * 0.88f, panel.b * 0.88f, 1f);   // backing over a dark bg
                    var text = StyleDef.ParseColor(s.Text.Color, Color.white); text.a = 1f;
                    _cardText = Contrast(text, over) >= 4.5f ? text : (Lum(over) > 0.4f ? new Color(0.05f, 0.05f, 0.05f) : Color.white);
                    _cardFill = StyleDef.ParseColor(s.Accent, Color.white); _cardFill.a = 1f;
                }
            }
            for (int i = 0; i < _cardPaints.Count; i++)
            {
                var p = _cardPaints[i];
                if (p == null || p.G == null) continue;
                var cur = p.G.color;
                if (!p.HasWritten || !Same(cur, p.Written)) p.Stock = cur;
                Color want = s == null || !Plugin.DoPanels.Value ? p.Stock : i switch { 0 => _cardBg, 5 => _cardFill, _ => _cardText };
                if (i != 0 && i != 5) want.a = p.Stock.a;
                if (!Same(cur, want)) p.G.color = want;
                p.Written = want; p.HasWritten = true;
            }
        }

        // Main menu's right-hand news feed: Main Canvas/Main Menu/News Scroll View (News component).
        GameObject _news;
        float _nextNewsSearch;

        // ---- player settings popup (Gamepad Mode / Highway / Bot / ...) -------------------------------------
        // Clone Hero colours the unselected options dark, for its light grey boxes. Our styles tint those boxes
        // with the dark panel colour, so dark text would vanish: while a style is on, unselected options use the
        // style's text colour. The selected row (white bar) keeps the game's own dark text.
        // Contrast guard for every menu: Clone Hero draws unselected options in dark text, made for its light grey
        // boxes and buttons. Our styles tint those dark, so each frame any label that is dark while the box right
        // behind it is dark too gets the style's text colour. Labels on a light box (the selected white bar, the
        // setlist's paper rows) are left alone.
        List<(TextMeshProUGUI t, Image back)> _profileTexts; float _nextProfileScan;
        object _profileMenus { set { _profileTexts = null; } }   // reset hook used by the LateUpdate catch
        [HideFromIl2Cpp]
        void ApplyProfileText()
        {
            if (_active == null || !Plugin.DoText.Value || !Plugin.DoPanels.Value) return;
            if (_profileTexts == null || Time.unscaledTime >= _nextProfileScan)
            {
                _nextProfileScan = Time.unscaledTime + 0.75f;
                _profileTexts = new List<(TextMeshProUGUI, Image)>();
                foreach (var t in FindAll<TextMeshProUGUI>())
                {
                    if (t == null || !t.isActiveAndEnabled || t.font == null || !t.font.name.StartsWith("GHMS")) continue;
                    // the nearest box behind the label: its parent's or grandparent's Image
                    Image back = null;
                    for (var p = t.transform.parent; p != null && back == null && p != t.transform.parent?.parent?.parent; p = p.parent)
                    { var im = p.GetComponent<Image>(); if (im != null && im.enabled) back = im; }
                    if (back != null) _profileTexts.Add((t, back));
                }
            }
            var text = StyleDef.ParseColor(_active.Text.Color, Color.white); text.a = 1f;
            foreach (var (t, back) in _profileTexts)
            {
                if (t == null || !t || !t.isActiveAndEnabled || back == null || !back) continue;
                var b = back.color;
                float backLum = (0.3f * b.r + 0.59f * b.g + 0.11f * b.b) * b.a;   // a faint box shows what's behind it
                if (backLum > 0.4f) continue;                                    // light box: dark text is right
                var c = t.color;
                float lum = 0.3f * c.r + 0.59f * c.g + 0.11f * c.b;
                if (lum < 0.45f) t.color = new Color(text.r, text.g, text.b, MathF.Max(c.a, 0.9f));
            }
        }
        /// <summary>Per frame (LateUpdate), so the panel never flashes when the menu re-shows it.</summary>
        [HideFromIl2Cpp]
        void ApplyNews()
        {
            if (_news == null)
            {
                if (!Plugin.HideNews.Value || Time.unscaledTime < _nextNewsSearch) return;
                _nextNewsSearch = Time.unscaledTime + 2f;
                var go = GameObject.Find("Main Canvas/Main Menu/News Scroll View");
                if (go == null)
                    foreach (var n in FindAll<News>()) { go = n.gameObject; break; }
                if (go == null) return;
                _news = go;
                Plugin.L.LogInfo($"News panel found at {PathOf(go.transform)}");
            }
            bool show = !Plugin.HideNews.Value;
            if (_news.activeSelf != show) _news.SetActive(show);
        }

        [HideFromIl2Cpp]
        static string PathOf(Transform t) { var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }

        // ---- menus & text ------------------------------------------------------
        [HideFromIl2Cpp]void ApplyMenu(BaseMenu menu)
        {
            var s = _active;
            if (!_menuOrig.ContainsKey(menu.Pointer))
                _menuOrig[menu.Pointer] = new MenuOrig { Def = menu.defaultColor, High = menu.highlightColor, Upper = menu.useUppercase };
            var orig = _menuOrig[menu.Pointer];

            bool text = s != null && Plugin.DoText.Value;
            menu.defaultColor = text ? StyleDef.ParseColor(s.Text.Color, orig.Def) : orig.Def;
            menu.highlightColor = text ? HighlightFor(menu, s, orig) : orig.High;
            menu.useUppercase = text ? s.Text.Uppercase : orig.Upper;

            // Menu item labels: color is driven by the game from default/highlight, we do font + effects.
            var items = menu.textObjects;
            var itemSet = new HashSet<IntPtr>();
            if (items != null)
                for (int i = 0; i < items.Length; i++)
                    if (items[i] != null) { itemSet.Add(items[i].Pointer); ApplyText(items[i], recolor: false); }

            // Every other label under this menu: font + effects, recolor only neutral (white/grey) text.
            var all = menu.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && !itemSet.Contains(all[i].Pointer) && (_logoOurs == null || !all[i].transform.IsChildOf(_logoOurs.transform)))
                    ApplyText(all[i], recolor: true);

            // Panels and selection bar
            var bgs = menu.backgroundObjects;
            if (bgs != null)
                for (int i = 0; i < bgs.Length; i++) TintImage(bgs[i], s?.Panel, Plugin.DoPanels.Value);
            if (menu.selectionTransform != null)
            {
                var imgs = menu.selectionTransform.GetComponentsInChildren<Image>(true);
                if (_version <= 2) foreach (var im in imgs) Plugin.L.LogInfo($"[diag] {menu.name} selection image {im.name} size={im.rectTransform.rect.size} color={im.color}");
                for (int i = 0; i < imgs.Length; i++) TintImage(imgs[i], s?.Accent, Plugin.DoPanels.Value);
            }
            ApplyListImages(menu);
        }

        /// <summary>
        /// Clone Hero draws the selected item's label in highlightColor ON a selection bar (stock: dark text on a
        /// light grey bar). Styles pick a bright highlight that's often the same hue as their accent bar, so
        /// gold-on-gold or white-on-grey. Keep the style's highlight only where it reads against the bar
        /// actually behind it; otherwise use the most on-style colour that does.
        /// </summary>
        [HideFromIl2Cpp]
        Color HighlightFor(BaseMenu menu, StyleDef s, MenuOrig orig)
        {
            var want = StyleDef.ParseColor(s.Text.Highlight, orig.High);
            Color? bar = null;
            if (menu.selectionTransform != null)
            {
                if (Plugin.DoPanels.Value) bar = StyleDef.ParseColor(s.Accent, Color.white);
                else
                {
                    var im = menu.selectionTransform.GetComponentInChildren<Image>(true);
                    if (im != null) bar = _imageOrig.TryGetValue(im.Pointer, out var oc) ? oc : im.color;
                }
            }
            else if (Lum(orig.High) < 0.2f)
                bar = new Color(0.816f, 0.831f, 0.839f);   // the game draws its own light grey bar (#D0D4D6) under dark highlight text
            if (bar == null) return want;
            var b = bar.Value; b.a = 1f;
            return Readable(want, b, s);
        }

        /// <summary>The preferred colour if it has 4.5:1 contrast on bg, else the first on-style fallback that does.</summary>
        [HideFromIl2Cpp]
        static Color Readable(Color preferred, Color bg, StyleDef s, float min = 4.5f)
        {
            preferred.a = 1f;
            if (Contrast(preferred, bg) >= min) return preferred;
            var panel = StyleDef.ParseColor(s.Panel, Color.black);
            var text = StyleDef.ParseColor(s.Text.Color, Color.white); text.a = 1f;
            var options = new[] { new Color(panel.r * 0.6f, panel.g * 0.6f, panel.b * 0.6f, 1f), text, new Color(0.06f, 0.06f, 0.06f, 1f), Color.white };
            Color best = options[0]; float bestC = 0;
            foreach (var o in options) { float c = Contrast(o, bg); if (c >= 4.5f) return o; if (c > bestC) { bestC = c; best = o; } }
            return best;
        }

        [HideFromIl2Cpp]void ApplyText(TextMeshProUGUI t, bool recolor)
        {
            if (t.name.StartsWith("GHMS")) return;   // our own texts (notebook setlist heading etc.) keep their fonts
            if (!_textOrig.TryGetValue(t.Pointer, out var o))
            {
                o = new TextOrig { Font = t.font, Mat = t.fontSharedMaterial, Style = t.fontStyle, Spacing = t.characterSpacing, Color = t.color };
                _textOrig[t.Pointer] = o;
            }

            var s = _active;
            // Always start from the original so switching styles never stacks effects.
            _fontTargets.Remove(t.Pointer);
            if (t.font != o.Font && o.Font != null) t.font = o.Font;
            if (o.Mat != null) t.fontSharedMaterial = o.Mat;
            t.fontStyle = o.Style;
            t.characterSpacing = o.Spacing;
            bool isList = _songList != null && t.transform.IsChildOf(_songList);
            if (recolor && !isList) t.color = o.Color;   // list rows are coloured per frame; o.Color may be our own ink
            if (s == null || !Plugin.DoText.Value) return;

            var td = s.Text;
            if (isList) recolor = false;   // list rows are recoloured every frame (UpdateSongList)
            if (Plugin.DoFonts.Value)
            {
                var lf = s.List?.Fonts != null && s.List.Fonts.Count > 0 ? s.List.Fonts : td.ListFonts;
                var af = s.List?.ArtistFonts;
                if (isList && af != null && af.Count > 0 && t.name == "songArtist_Text") lf = af;   // artist + section titles
                var fa = GetFont(isList && lf != null && lf.Count > 0 ? lf : td.Fonts, o.Font);
                if (fa != null) { _fontTargets[t.Pointer] = new FontTarget { Text = t, Font = fa, Orig = o.Font }; ReassertFonts(); }
            }

            var st = o.Style & ~(FontStyles.Bold | FontStyles.Italic | FontStyles.UpperCase | FontStyles.LowerCase);
            if (!isList)
            {
                if (td.Bold) st |= FontStyles.Bold;
                if (td.Italic) st |= FontStyles.Italic;
            }
            else st |= o.Style & FontStyles.Bold;
            bool ownCase = isList && ((s.List?.Page == "torn" && t.name == "songSelect_Text") || s.List?.Page == "rb");
            if (td.Uppercase && !ownCase) st |= FontStyles.UpperCase;   // notebook titles and Rock Band names keep their own case   // notebook: titles in their own case
            t.fontStyle = st;
            t.characterSpacing = o.Spacing + (isList ? 0 : td.Spacing);

            if (recolor && IsNeutral(o.Color))
            {
                var c = StyleDef.ParseColor(td.Color, o.Color);
                c.a = o.Color.a;
                t.color = c;
            }

            var shadow = StyleDef.ParseColor(td.ShadowColor, Color.clear);
            if (isList && HasPage(s)) { }   // ink on paper: no outline or drop shadow
            else if (td.OutlineWidth > 0 || shadow.a > 0)
            {
                var m = t.fontMaterial; // per-text material instance
                if (td.OutlineWidth > 0)
                {
                    t.outlineWidth = isList ? td.OutlineWidth * 0.5f : td.OutlineWidth;
                    t.outlineColor = (Color32)StyleDef.ParseColor(td.OutlineColor, Color.black);
                }
                if (shadow.a > 0 && m != null && m.HasProperty("_UnderlayColor"))
                {
                    m.EnableKeyword("UNDERLAY_ON");
                    m.SetColor("_UnderlayColor", shadow);
                    m.SetFloat("_UnderlayOffsetX", 0.6f);
                    m.SetFloat("_UnderlayOffsetY", -0.6f);
                    m.SetFloat("_UnderlaySoftness", 0.35f);
                }
            }
        }

        [HideFromIl2Cpp]static bool IsNeutral(Color c)
        {
            float max = Math.Max(c.r, Math.Max(c.g, c.b)), min = Math.Min(c.r, Math.Min(c.g, c.b));
            return max - min < 0.12f && max > 0.5f;
        }

        [HideFromIl2Cpp]void TintImage(Image img, string hex, bool enabled)
        {
            if (img == null) return;
            if (!_imageOrig.TryGetValue(img.Pointer, out var orig)) { orig = img.color; _imageOrig[img.Pointer] = orig; }
            if (_active == null || !enabled || string.IsNullOrEmpty(hex)) { img.color = orig; return; }
            var c = StyleDef.ParseColor(hex, orig);
            c.a *= orig.a;
            img.color = c;
        }

        [HideFromIl2Cpp]TMP_FontAsset GetFont(List<string> names, TMP_FontAsset fallback)
        {
            if (names == null || names.Count == 0) return null;
            if (_osFonts == null)
            {
                _osFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var n in Font.GetOSInstalledFontNames()) _osFonts.Add(n); }
                catch (Exception e) { Plugin.L.LogWarning($"Can't list Windows fonts: {e.Message}"); }
            }

            foreach (var name in names)
            {
                if (_fontCache.TryGetValue(name, out var cached)) { if (cached != null) return cached; continue; }
                TMP_FontAsset fa = null;
                var path = ResolveFontFile(name);
                if (path != null || _osFonts.Contains(name))
                {
                    try
                    {
                        // Font.CreateDynamicFontFromOSFont is stripped from Clone Hero's build, so load the file directly.
                        if (path != null)
                            fa = TMP_FontAsset.CreateFontAsset(path, 0, 64, 6, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024);
                        if (fa == null)
                            fa = TMP_FontAsset.CreateFontAsset(name, "Regular", 90);
                        if (fa != null)
                        {
                            fa.name = "GHMS " + name;
                            fa.hideFlags = HideFlags.DontUnloadUnusedAsset;
                            // TMP adds glyphs lazily, but by then the font file is no longer the loaded face and
                            // every glyph silently falls back. So bake the whole Latin set now and freeze the atlas.
                            var chars = new System.Text.StringBuilder();
                            for (char ch = ' '; ch <= '~'; ch++) chars.Append(ch);
                            for (char ch = '\u00A1'; ch <= '\u00FF'; ch++) chars.Append(ch);
                            chars.Append("\u2013\u2014\u2018\u2019\u201C\u201D\u2022\u2026\u20AC\u2122");
                            bool allAdded = false;
                            try { allAdded = fa.TryAddCharacters(chars.ToString(), false); }
                            catch (Exception e) { Plugin.L.LogWarning($"[diag] TryAddCharacters threw: {e.Message}"); }
                            int glyphs = fa.characterTable?.Count ?? 0;
                            var set = new HashSet<char>();
                            foreach (var ch in chars.ToString()) if (fa.HasCharacter(ch, false, false)) set.Add(ch);
                            _fontChars[fa.Pointer] = set;
                            // No per-font fallback: when one is attached, TMP renders everything from it.
                            // Labels with unsupported characters are switched back to the stock font instead (ReassertFonts).
                            fa.atlasPopulationMode = AtlasPopulationMode.Static;
                            Plugin.L.LogInfo($"Loaded font '{name}' from {path ?? "family lookup"}: {glyphs} glyphs baked (all: {allAdded})");
                            if (glyphs < 60) { Plugin.L.LogWarning($"Font '{name}' couldn't be rasterized here; keeping the stock font."); fa = null; }
                        }
                    }
                    catch (Exception e) { Plugin.L.LogWarning($"Font '{name}' failed: {e.Message}"); fa = null; }
                }
                _fontCache[name] = fa;
                if (fa != null) return fa;
            }
            return null;
        }

        /// <summary>
        /// Turns a font entry into a file path. Accepts a file name ("impact.ttf"), a full path,
        /// a font file in the style folder, or a Windows family name looked up in the registry.
        /// </summary>
        [HideFromIl2Cpp]
        string ResolveFontFile(string name)
        {
            var winFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
            var userFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".ttf" || ext == ".otf" || ext == ".ttc")
            {
                foreach (var dir in new[] { _active?.Folder, winFonts, userFonts })
                {
                    if (dir == null) continue;
                    var p = Path.IsPathRooted(name) ? name : Path.Combine(dir, name);
                    if (File.Exists(p)) return p;
                }
                return null;
            }

            foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            {
                try
                {
                    using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
                    if (key == null) continue;
                    foreach (var valueName in key.GetValueNames())
                    {
                        // Value names look like "Arial Black (TrueType)" or "Cambria & Cambria Math (TrueType)"
                        var family = valueName.Split(" (")[0];
                        if (!family.Split(" & ").Any(f => string.Equals(f.Trim(), name, StringComparison.OrdinalIgnoreCase))) continue;
                        var file = key.GetValue(valueName) as string;
                        if (string.IsNullOrEmpty(file)) continue;
                        var p = Path.IsPathRooted(file) ? file : Path.Combine(root == Microsoft.Win32.Registry.CurrentUser ? userFonts : winFonts, file);
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
            }
            return null;
        }

        // ---- background --------------------------------------------------------
        [HideFromIl2Cpp]void ApplyBackground(MenuBackground mb)
        {
            var raw = mb.backgroundImage;
            if (raw == null) return;
            var tex = GetBackground(_active);
            if (tex == null) return;
            if (!_bgOrig.ContainsKey(raw.Pointer))
                _bgOrig[raw.Pointer] = new BgOrig { Tex = raw.texture, Mat = raw.material, Color = raw.color, Uv = raw.uvRect };
            if (raw.texture == null || raw.texture.Pointer != tex.Pointer)
            {
                raw.texture = tex;
                raw.material = null;          // drop the animated "surfer" shader
                raw.color = Color.white;
                raw.uvRect = new Rect(0, 0, 1, 1);
            }
        }

        [HideFromIl2Cpp]void RestoreBackground(MenuBackground mb)
        {
            var raw = mb.backgroundImage;
            if (raw == null || !_bgOrig.TryGetValue(raw.Pointer, out var o)) return;
            raw.texture = o.Tex; raw.material = o.Mat; raw.color = o.Color; raw.uvRect = o.Uv;
            _bgOrig.Remove(raw.Pointer);
        }

        [HideFromIl2Cpp]Texture2D GetBackground(StyleDef s)
        {
            if (s == null) return null;
            if (_bgCache.TryGetValue(s.Id, out var cached) && cached != null) return cached;

            Texture2D tex = null;
            // 1) user override image in the style folder
            foreach (var file in new[] { "background.png", "background.jpg", "background.jpeg" })
            {
                var path = Path.Combine(s.Folder ?? "", file);
                if (!File.Exists(path)) continue;
                try
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path), true)) { Plugin.L.LogInfo($"Using {path}"); break; }
                    tex = null;
                }
                catch (Exception e) { Plugin.L.LogWarning($"Couldn't load {path}: {e.Message}"); tex = null; }
            }

            // 2) procedural original art
            if (tex == null)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var bytes = BackgroundGen.Render(s.Background);
                tex = new Texture2D(BackgroundGen.W, BackgroundGen.H, TextureFormat.RGBA32, false);
                tex.LoadRawTextureData(bytes);
                tex.Apply(false, true);
                Plugin.L.LogInfo($"Generated '{s.Id}' background in {sw.ElapsedMilliseconds} ms");
            }

            tex.name = "GHMS " + s.Id;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _bgCache[s.Id] = tex;
            return tex;
        }

        // ---- picker overlay: the styles' logos left to right, the current one lit and framed ----------
        RectTransform _overlayRow;
        readonly Dictionary<string, Texture2D> _pickLogos = new();

        [HideFromIl2Cpp]Texture2D OverlayLogo(StyleDef st)
        {
            if (st?.Folder == null) return null;
            if (_pickLogos.TryGetValue(st.Id, out var t) && t != null) return t;
            foreach (var file in new[] { "logo.png", "logo.jpg" })
            {
                var path = Path.Combine(st.Folder, file);
                if (!File.Exists(path)) continue;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false)) continue;
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                _pickLogos[st.Id] = tex;
                return tex;
            }
            var card = Placeholder(st);
            if (card != null) _pickLogos[st.Id] = card;
            return card;
        }

        [HideFromIl2Cpp]void ShowOverlay()
        {
            try
            {
                if (_overlay == null) BuildOverlay();
                if (_overlayRow == null) return;
                for (int i = _overlayRow.childCount - 1; i >= 0; i--) Object.Destroy(_overlayRow.GetChild(i).gameObject);

                int n = Math.Max(1, _styles.Count);
                for (int i = 0; i < _styles.Count; i++)
                {
                    var st = _styles[i]; bool on = st == _active;
                    var cell = new GameObject("Cell " + st.Id, Il2CppType.Of<RectTransform>());
                    var cr = cell.GetComponent<RectTransform>(); cr.SetParent(_overlayRow, false);
                    cr.anchorMin = new Vector2(i / (float)n, 0); cr.anchorMax = new Vector2((i + 1) / (float)n, 1);
                    cr.offsetMin = new Vector2(14, 0); cr.offsetMax = new Vector2(-14, 0);
                    var frame = cell.AddComponent<Image>();
                    frame.color = on ? new Color(1, 1, 1, 0.07f) : new Color(1, 1, 1, 0.02f);
                    frame.raycastTarget = false;
                    if (on) { var ol = cell.AddComponent<Outline>(); ol.effectColor = StyleDef.ParseColor(st.Accent, Color.white); ol.effectDistance = new Vector2(4, -4); }

                    var tex = OverlayLogo(st);
                    if (tex != null)
                    {
                        var lg = new GameObject("Logo", Il2CppType.Of<RectTransform>());
                        var lr = lg.GetComponent<RectTransform>(); lr.SetParent(cr, false);
                        lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one; lr.offsetMin = new Vector2(16, 16); lr.offsetMax = new Vector2(-16, -16);
                        var holder = new GameObject("Img", Il2CppType.Of<RectTransform>());
                        var hr = holder.GetComponent<RectTransform>(); hr.SetParent(lr, false);
                        hr.anchorMin = Vector2.zero; hr.anchorMax = Vector2.one; hr.offsetMin = hr.offsetMax = Vector2.zero;
                        var ri = holder.AddComponent<RawImage>(); ri.texture = tex; ri.raycastTarget = false;
                        ri.color = on ? Color.white : new Color(1, 1, 1, 0.38f);
                        var fit = holder.AddComponent<AspectRatioFitter>();
                        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent; fit.aspectRatio = tex.width / (float)Math.Max(1, tex.height);
                    }
                    else
                    {
                        var tg = new GameObject("Name", Il2CppType.Of<RectTransform>());
                        var tr = tg.GetComponent<RectTransform>(); tr.SetParent(cr, false);
                        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = new Vector2(12, 12); tr.offsetMax = new Vector2(-12, -12);
                        var tx = tg.AddComponent<TextMeshProUGUI>(); tx.font = _overlayText.font; tx.text = st.Name;
                        tx.enableAutoSizing = true; tx.fontSizeMin = 14; tx.fontSizeMax = 44; tx.alignment = TextAlignmentOptions.Center;
                        tx.color = on ? Color.white : new Color(1, 1, 1, 0.4f); tx.raycastTarget = false;
                    }
                }
                // GHLarp note (needs a restart etc.) under the logos
                _overlayText.text = _ghlarpStatus != null ? $"<color=#FFE066>{_ghlarpStatus.Replace("\n", "  ")}</color>" : "";
                _overlay.SetActive(true);
                _overlayUntil = Time.unscaledTime + (_ghlarpRestartNeeded ? 10f : _ghlarpStatus != null ? 5f : 3f);
            }
            catch (Exception e) { Plugin.L.LogWarning($"Overlay failed: {e.Message}"); }
        }

        [HideFromIl2Cpp]void BuildOverlay()
        {
            TMP_FontAsset font = null;
            foreach (var t in FindAll<TextMeshProUGUI>())
            {
                var fn = t.font?.name ?? "";
                if (fn.Length == 0 || fn.StartsWith("GHMS")) continue;
                if (font == null) font = t.font;
                if (fn.Contains("Lato") && !fn.Contains("Italic")) { font = t.font; break; }   // Clone Hero's UI font
            }
            if (font == null) return;

            _overlay = new GameObject("GHMenuStyles Overlay");
            Object.DontDestroyOnLoad(_overlay);
            var canvas = _overlay.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = _overlay.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 0.5f;
            _overlayGroup = _overlay.AddComponent<CanvasGroup>();
            _overlayGroup.blocksRaycasts = false; _overlayGroup.interactable = false;

            var panel = new GameObject("Panel");
            panel.transform.SetParent(_overlay.transform, false);
            var img = panel.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 1f); img.raycastTarget = false;
            var prt = panel.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(1200, 330); prt.anchoredPosition = new Vector2(0, 60);

            var row = new GameObject("Logos", Il2CppType.Of<RectTransform>());
            _overlayRow = row.GetComponent<RectTransform>(); _overlayRow.SetParent(panel.transform, false);
            _overlayRow.anchorMin = Vector2.zero; _overlayRow.anchorMax = Vector2.one;
            _overlayRow.offsetMin = new Vector2(24, 60); _overlayRow.offsetMax = new Vector2(-24, -28);

            var go = new GameObject("Text");
            go.transform.SetParent(panel.transform, false);
            _overlayText = go.AddComponent<TextMeshProUGUI>();
            _overlayText.font = font;
            _overlayText.enableAutoSizing = true; _overlayText.fontSizeMin = 12; _overlayText.fontSizeMax = 26;
            _overlayText.alignment = TextAlignmentOptions.Center;
            _overlayText.richText = true; _overlayText.raycastTarget = false;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = new Vector2(1, 0);
            rt.pivot = new Vector2(0.5f, 0); rt.sizeDelta = new Vector2(-40, 52); rt.anchoredPosition = new Vector2(0, 6);
        }
        [HideFromIl2Cpp]void UpdateOverlay()
        {
            if (_overlay == null || !_overlay.activeSelf) return;
            float left = _overlayUntil - Time.unscaledTime;
            if (left <= 0) { _overlay.SetActive(false); return; }
            if (_overlayGroup != null) _overlayGroup.alpha = Math.Min(1f, left / 0.4f);
        }
    }
}
