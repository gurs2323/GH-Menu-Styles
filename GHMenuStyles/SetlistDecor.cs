using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GHMenuStyles
{
    /// <summary>
    /// The "notebook sheet" setlist (List.Page = "torn"): the song list on a torn sheet of ruled paper lying on
    /// a wooden desk, a blackletter "Setlist" heading with paper tabs above it, a taped note with the song count
    /// and speed, the button tips in a bar along the bottom, and the album art as a framed photo with a paperclip.
    /// Everything is drawn in code (an original look-alike, no game art). Clone Hero's own objects are only
    /// re-ordered (the tips bar moves to the bottom) or hidden (the song count, which the note shows instead),
    /// and are put back when another look is chosen.
    /// </summary>
    internal sealed class SetlistDecor
    {
        readonly Func<List<string>, TMP_FontAsset> _font;
        public SetlistDecor(Func<List<string>, TMP_FontAsset> font) { _font = font; }

        static readonly List<string> TitleFont = new() { "Old English Text MT", "Blackadder ITC" };
        static readonly List<string> HandFont = new() { "Berlin Sans FB Demi Bold", "Berlin Sans FB Bold", "Segoe Print Bold" };
        static readonly List<string> NoteFont = new() { "Berlin Sans FB Demi Bold", "Berlin Sans FB", "Arial Black" };

        IntPtr _menuPtr; int _builtFor = -1;
        GameObject _wood, _sheet, _title, _frame;
        Transform _header; int _headerIndex = -1;
        GameObject _speed; TextMeshProUGUI _srcSongs, _srcSpeed, _note;
        RectTransform _art, _frameRt;
        string _lastNote;
        TextMeshProUGUI _titleText; bool _outlined; GameObject _stats, _bg;
        static readonly Dictionary<string, Texture2D> _bgCache = new();

        Texture2D LoadBg()
        {
            if (string.IsNullOrEmpty(Folder)) return null;
            foreach (var name in new[] { "setlist-bg.jpg", "setlist-bg.png" })
            {
                var path = System.IO.Path.Combine(Folder, name);
                if (!System.IO.File.Exists(path)) continue;
                var stamp = path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
                if (_bgCache.TryGetValue(stamp, out var c) && c != null) return c;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, System.IO.File.ReadAllBytes(path), false)) continue;
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset; tex.filterMode = FilterMode.Bilinear; tex.wrapMode = TextureWrapMode.Clamp;
                _bgCache[stamp] = tex;
                Plugin.L.LogInfo($"Setlist background {path}");
                return tex;
            }
            return null;
        }
        Transform _info; Vector3 _infoScale = Vector3.one; const float InfoScale = 0.86f; RectTransform _titleRt, _left;

        /// <summary>Call every frame while the song select menu exists. on = the active style uses the sheet.</summary>
        public string Folder;   // the active style's folder (for setlist-bg.jpg / .png)
        public void Tick(string mode, Transform menu, int version)
        {
            if (menu == null) { Forget(); return; }
            if (menu.Pointer != _menuPtr) { Forget(); _menuPtr = menu.Pointer; }
            if (mode == null) { Remove(); return; }
            if (_builtFor != version || _wood == null || mode != _mode)
            {
                Remove(); _mode = mode;
                if (mode == "live") BuildLive(menu); else if (mode == "rb") BuildRb(menu); else Build(menu);
                _builtFor = version;
            }
            Follow();
        }
        string _mode;

        // ---- GH Live: sepia-toned crowd behind the menu, QUICKPLAY title, a dark stats bar ----------------
        static readonly List<string> LiveFont = new() { "Agency FB Bold", "Agency FB", "Bahnschrift" };
        static readonly List<string> LiveThin = new() { "Agency FB", "Agency FB Bold", "Bahnschrift" };

        void BuildLive(Transform menu)
        {
            var left = menu.Find("Left Layout Parent");
            if (left == null) return;

            // the style's own setlist picture (setlist-bg.jpg/.png), covering the screen, under the wash
            var bgTex = LoadBg();
            if (bgTex != null)
            {
                _bg = Make("GHMS SetlistBg", menu, 0);
                var bgr = _bg.GetComponent<RectTransform>(); Stretch(bgr);
                var bgi = _bg.AddComponent<RawImage>(); bgi.texture = bgTex; bgi.raycastTarget = false;
                var fit = _bg.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent; fit.aspectRatio = bgTex.width / (float)bgTex.height;
            }
            // the background shows through a warm sepia wash, darker at the edges (lighter over a picture)
            _wood = Make("GHMS Sepia", menu, bgTex != null ? 1 : 0);
            var wr = _wood.GetComponent<RectTransform>();
            wr.anchorMin = wr.anchorMax = new Vector2(0.5f, 0.5f); wr.sizeDelta = new Vector2(4000, 2400);
            var wi = _wood.AddComponent<RawImage>(); wi.texture = Tex("sepia", Sepia); wi.raycastTarget = false;
            if (bgTex != null) wi.color = new Color(1, 1, 1, 0.55f);

            // heading row: QUICKPLAY on the left, the stats bar on the right
            _title = Make("GHMS Heading", left, 1);
            var le = _title.AddComponent<LayoutElement>(); le.minHeight = 120; le.preferredHeight = 120; le.flexibleHeight = 0;
            _titleRt = _title.GetComponent<RectTransform>(); _left = left as RectTransform;
            var q = Text("GHMS Title", _title.transform, "QUICKPLAY", LiveThin, 78, new Color(0.93f, 0.91f, 0.86f), TextAlignmentOptions.Left);
            var qr = q.rectTransform; qr.anchorMin = new Vector2(0, 0); qr.anchorMax = new Vector2(0, 1); qr.pivot = new Vector2(0, 0.5f);
            qr.sizeDelta = new Vector2(600, 0); qr.anchoredPosition = new Vector2(90, 0);

            // on the column itself (the heading row isn't full width), top-right, level with QUICKPLAY
            var bar = Make("GHMS Stats", left, -1);
            bar.AddComponent<LayoutElement>().ignoreLayout = true;
            _stats = bar;
            var br = bar.GetComponent<RectTransform>();
            br.anchorMin = br.anchorMax = new Vector2(1, 1); br.pivot = new Vector2(1, 1);
            br.sizeDelta = new Vector2(560, 72); br.anchoredPosition = new Vector2(0, -76);   // below the tips bar, level with QUICKPLAY
            var bi = bar.AddComponent<Image>(); bi.color = new Color(0.10f, 0.085f, 0.07f, 0.82f); bi.raycastTarget = false;
            _note = Text("GHMS StatsText", bar.transform, "", LiveThin, 52, new Color(0.93f, 0.91f, 0.86f), TextAlignmentOptions.Center);
            Stretch(_note.rectTransform);
            _note.enableAutoSizing = true; _note.fontSizeMin = 20; _note.fontSizeMax = 52;

            var header = left.Find("header");
            _header = header; if (header != null) _headerIndex = header.GetSiblingIndex();
            _speed = header?.Find("Tips/Speed Container")?.gameObject;
            _srcSongs = _speed?.transform.Find("Songs")?.GetComponent<TextMeshProUGUI>();
            _srcSpeed = _speed?.transform.Find("Speed")?.GetComponent<TextMeshProUGUI>();
            if (_speed != null) _speed.SetActive(false);
            Plugin.L.LogInfo("Setlist: GH Live look built");
        }

        // ---- Rock Band: MUSIC LIBRARY title, a blue bar with the speed and song count, dark navy backdrop ----
        static readonly List<string> RbFont = new() { "Gill Sans MT", "Segoe UI Light", "Segoe UI" };
        TextMeshProUGUI _note2; RectTransform _barRt, _rbTitle;
        static readonly Vector3[] _corners = new Vector3[4];

        void BuildRb(Transform menu)
        {
            var left = menu.Find("Left Layout Parent");
            if (left == null) return;

            _wood = Make("GHMS Navy", menu, 0);
            var wr = _wood.GetComponent<RectTransform>();
            wr.anchorMin = wr.anchorMax = new Vector2(0.5f, 0.5f); wr.sizeDelta = new Vector2(4000, 2400);
            var wi = _wood.AddComponent<RawImage>(); wi.texture = Tex("navy", Navy); wi.raycastTarget = false;

            _title = Make("GHMS Heading", left, 1);
            var le = _title.AddComponent<LayoutElement>(); le.minHeight = 160; le.preferredHeight = 160; le.flexibleHeight = 0;
            _titleRt = _title.GetComponent<RectTransform>(); _left = left as RectTransform;
            var q = Text("GHMS Title", _title.transform, "MUSIC LIBRARY", RbFont, 96, Color.white, TextAlignmentOptions.BottomLeft);
            var qr = q.rectTransform; qr.anchorMin = qr.anchorMax = new Vector2(0, 1); qr.pivot = new Vector2(0, 1);
            qr.sizeDelta = new Vector2(900, 104); qr.anchoredPosition = new Vector2(40, -8);

            // the blue bar spans the whole song column; Follow keeps it just under the title text
            _rbTitle = qr;
            var bar = Make("GHMS SortBar", left, -1);
            bar.AddComponent<LayoutElement>().ignoreLayout = true;
            _stats = bar; _barRt = bar.GetComponent<RectTransform>();
            _barRt.anchorMin = new Vector2(0, 1); _barRt.anchorMax = new Vector2(1, 1); _barRt.pivot = new Vector2(0.5f, 1);
            _barRt.sizeDelta = new Vector2(0, 60); _barRt.anchoredPosition = new Vector2(0, -170);
            var bi = bar.AddComponent<RawImage>(); bi.texture = Tex("rbbar", RbBar); bi.raycastTarget = false;
            _note2 = Text("GHMS BarLeft", bar.transform, "", RbFont, 32, new Color(0.80f, 0.89f, 0.97f), TextAlignmentOptions.MidlineLeft);
            var l2 = _note2.rectTransform; Stretch(l2); l2.offsetMin = new Vector2(40, 0); l2.offsetMax = new Vector2(-20, 0);
            _note = Text("GHMS BarRight", bar.transform, "", RbFont, 32, new Color(0.80f, 0.89f, 0.97f), TextAlignmentOptions.MidlineRight);
            var r2 = _note.rectTransform; Stretch(r2); r2.offsetMin = new Vector2(20, 0); r2.offsetMax = new Vector2(-50, 0);

            var header = left.Find("header");
            _header = header; if (header != null) _headerIndex = header.GetSiblingIndex();
            _speed = header?.Find("Tips/Speed Container")?.gameObject;
            _srcSongs = _speed?.transform.Find("Songs")?.GetComponent<TextMeshProUGUI>();
            _srcSpeed = _speed?.transform.Find("Speed")?.GetComponent<TextMeshProUGUI>();
            if (_speed != null) _speed.SetActive(false);
            Flatten(menu);
            Plugin.L.LogInfo("Setlist: Rock Band look built");
        }

        // ---- Rock Band: a flat list. Clone Hero angles parts of the song screen; straighten them while this look is on ----
        readonly List<(Transform t, Quaternion q)> _tilted = new();

        static bool Rotated(Quaternion q) => Math.Abs(q.x) + Math.Abs(q.y) + Math.Abs(q.z) > 0.0005f;

        void Flatten(Transform menu)
        {
            for (var p = menu; p != null; p = p.parent)
                if (Rotated(p.localRotation)) Plugin.L.LogInfo($"Setlist: \"{p.name}\" (menu or above) is rotated {p.localEulerAngles}");
            Walk(menu, 0);
            Plugin.L.LogInfo($"Setlist: straightened {_tilted.Count} tilted part(s) for the flat Rock Band list");
        }

        void Walk(Transform t, int depth)
        {
            if (t.name.StartsWith("GHMS")) return;
            if (Rotated(t.localRotation))
            {
                Plugin.L.LogInfo($"  straighten \"{t.name}\" {t.localEulerAngles}");
                _tilted.Add((t, t.localRotation));
                t.localRotation = Quaternion.identity;
            }
            if (depth < 8) for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1);
        }

        /// <summary>Navy wash: dark blue, see-through in the middle, nearly opaque at the top and bottom.</summary>
        static Texture2D Navy()
        {
            const int W = 64, H = 256; var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1) * 2 - 1;
                float a = 0.55f + 0.38f * (float)Math.Pow(Math.Abs(v), 2.2);
                for (int x = 0; x < W; x++) Put(px, W, x, y, 0.01f, 0.03f, 0.09f, a);
            }
            return Upload(px, W, H, false);
        }

        /// <summary>The sort bar: deep blue, lighter toward the left, thin pale lines top and bottom.</summary>
        static Texture2D RbBar()
        {
            const int W = 512, H = 48; var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)(W - 1), v = y / (float)(H - 1);
                    float r = 0.10f + 0.06f * (1 - u), g = 0.24f + 0.10f * (1 - u), b = 0.45f + 0.12f * (1 - u);
                    float k = 0.85f + 0.25f * v;   // a touch lighter at the top
                    float a = 1f;   // solid: it sits over Clone Hero's pinned "All Songs" row and stands in for it
                    if (y <= 1 || y >= H - 2) { r = 0.45f; g = 0.62f; b = 0.85f; k = 1; }
                    Put(px, W, x, y, r * k, g * k, b * k, a);
                }
            return Upload(px, W, H, false);
        }

        /// <summary>Sepia wash: brown, semi-transparent, heavier toward the edges (vignette).</summary>
        static Texture2D Sepia()
        {
            const int W = 256, H = 160; var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)(W - 1) * 2 - 1, v = y / (float)(H - 1) * 2 - 1;
                    float d = (float)Math.Sqrt(u * u * 0.8f + v * v);
                    float a = 0.42f + 0.45f * Math.Clamp((d - 0.45f) / 0.9f, 0, 1);
                    Put(px, W, x, y, 0.20f, 0.14f, 0.08f, a);
                }
            return Upload(px, W, H, false);
        }

        // The menu was destroyed with its scene: our objects went with it, Clone Hero's don't need restoring.
        void Forget()
        {
            _wood = _sheet = _title = _frame = null; _header = null; _speed = null; _headerIndex = -1; _titleText = null; _outlined = false;
            _builtFor = -1; _menuPtr = IntPtr.Zero; _mode = null; _info = null; _art = null; _frameRt = null; _note = null; _lastNote = null;
        }

        void Remove()
        {
            foreach (var g in new[] { _wood, _sheet, _title, _frame, _stats, _bg }) if (g != null) Object.Destroy(g);
            _bg = null;
            _stats = null; _note2 = null; _barRt = null; _rbTitle = null;
            foreach (var (tr, q) in _tilted) if (tr != null) tr.localRotation = q;
            _tilted.Clear();
            if (_info != null) _info.localScale = _infoScale;
            _info = null;
            _wood = _sheet = _title = _frame = null;
            if (_header != null && _headerIndex >= 0) _header.SetSiblingIndex(_headerIndex);
            if (_speed != null) _speed.SetActive(true);
            _header = null; _speed = null; _headerIndex = -1; _builtFor = -1; _art = null; _titleText = null; _outlined = false; _frameRt = null; _note = null; _lastNote = null;
        }

        void Build(Transform menu)
        {
            var left = menu.Find("Left Layout Parent");
            if (left == null) return;

            // desk: wood planks over the whole screen, behind everything in the menu
            _wood = Make("GHMS Desk", menu, 0);
            var wr = _wood.GetComponent<RectTransform>();
            wr.anchorMin = new Vector2(0.5f, 0.5f); wr.anchorMax = new Vector2(0.5f, 0.5f);
            wr.sizeDelta = new Vector2(4000, 2400);   // past the edges at any aspect ratio
            var wi = _wood.AddComponent<RawImage>(); wi.texture = Tex("wood", Wood); wi.raycastTarget = false;
            wi.uvRect = new Rect(0, 0, 2.2f, 2.2f);

            // the sheet behind the list column, its torn top edge above the heading
            _sheet = Make("GHMS Sheet", left, 0);
            _sheet.AddComponent<LayoutElement>().ignoreLayout = true;
            var sr = _sheet.GetComponent<RectTransform>();
            Stretch(sr); sr.offsetMin = new Vector2(-70, -40); sr.offsetMax = new Vector2(60, 40);
            var si = _sheet.AddComponent<RawImage>(); si.texture = Tex("sheet", Sheet); si.raycastTarget = false;
            var shadow = _sheet.AddComponent<Shadow>(); shadow.effectColor = new Color(0, 0, 0, 0.45f); shadow.effectDistance = new Vector2(10, -10);
            for (int i = 0; i < 2; i++)   // red margin (a strong line and a faint one)
            {
                var m = Make("GHMS Margin", _sheet.transform, -1);
                var mr = m.GetComponent<RectTransform>();
                mr.anchorMin = new Vector2(0, 0); mr.anchorMax = new Vector2(0, 1); mr.pivot = new Vector2(0, 0.5f);
                mr.offsetMin = new Vector2(96 + i * 7, 30); mr.offsetMax = new Vector2(96 + i * 7 + (i == 0 ? 3 : 2), -60);
                var mi = m.AddComponent<Image>(); mi.color = new Color(0.82f, 0.30f, 0.27f, i == 0 ? 0.75f : 0.35f); mi.raycastTarget = false;
            }

            // heading block at the top of the column: tabs, "Setlist", the taped note
            _title = Make("GHMS Heading", left, 1);
            _titleRt = _title.GetComponent<RectTransform>(); _left = left.GetComponent<RectTransform>();
            var le = _title.AddComponent<LayoutElement>(); le.minHeight = 290; le.preferredHeight = 290; le.flexibleHeight = 0;
            try { BuildHeading(_title.transform); } catch (Exception e) { Plugin.L.LogWarning($"Setlist heading: {e.Message}"); }

            // button tips to the bottom (the reference keeps them in a bar under the list)
            _header = left.Find("header");
            if (_header != null) _headerIndex = _header.GetSiblingIndex();
            _speed = _header?.Find("Tips/Speed Container")?.gameObject;
            _srcSongs = _speed?.transform.Find("Songs")?.GetComponent<TextMeshProUGUI>();
            _srcSpeed = _speed?.transform.Find("Speed")?.GetComponent<TextMeshProUGUI>();
            if (_speed != null) _speed.SetActive(false);
            try { BuildPhoto(menu); } catch (Exception e) { Plugin.L.LogWarning($"Setlist photo frame: {e.Message}"); }
            Plugin.L.LogInfo("Setlist: notebook sheet look built");
        }

        void BuildPhoto(Transform menu)
        {

            // album art: a photo with a white border, pinned on with a paperclip
            var info = menu.Find("regular_song_info");
            _info = info; if (info != null) _infoScale = info.localScale;
            _art = info?.Find("albumArtAndLeaderboard")?.GetComponent<RectTransform>();
            if (_art != null)
            {
                _frame = Make("GHMS Photo", info, 0);
                _frame.AddComponent<LayoutElement>().ignoreLayout = true;
                _frameRt = _frame.GetComponent<RectTransform>();
                var fi = _frame.AddComponent<RawImage>(); fi.texture = Tex("photo", Photo); fi.raycastTarget = false;
                var fs = _frame.AddComponent<Shadow>(); fs.effectColor = new Color(0, 0, 0, 0.5f); fs.effectDistance = new Vector2(8, -8);
                var clip = Make("GHMS Clip", _frame.transform, -1);
                var cr = clip.GetComponent<RectTransform>();
                cr.anchorMin = cr.anchorMax = new Vector2(0, 1); cr.pivot = new Vector2(0.5f, 0.5f);
                cr.sizeDelta = new Vector2(70, 190); cr.anchoredPosition = new Vector2(30, -70); cr.localEulerAngles = new Vector3(0, 0, 28);
                var ci = clip.AddComponent<RawImage>(); ci.texture = Tex("clip", Clip); ci.raycastTarget = false;
            }
        }

        void BuildHeading(Transform t)
        {
            // a tab at the top of the sheet with a fret-button cap
            string[] words = { "setlist", "bonus", "downloads" };
            Color[] caps = { new(0.70f, 0.74f, 0.16f), new(0.42f, 0.46f, 0.86f), new(0.90f, 0.47f, 0.20f) };
            float[] xs = { 110, 520, 860 }; float[] ys = { -10, -14, -26 }; float[] rot = { 0.5f, 1.2f, -1.5f };
            for (int i = 0; i < 0; i++)   // no tabs: just the title (kept for a future option)
            {
                var tab = Make("GHMS Tab", t, -1);
                var r = tab.GetComponent<RectTransform>();
                r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1);
                r.sizeDelta = new Vector2(i == 0 ? 300 : 330, 84); r.anchoredPosition = new Vector2(xs[i], ys[i]); r.localEulerAngles = new Vector3(0, 0, rot[i]);
                if (i > 0)   // the other tabs are separate scraps of paper (blue-grey, then cream)
                {
                    var bg = tab.AddComponent<RawImage>(); bg.texture = Tex(i == 1 ? "tabblue" : "tabcream", i == 1 ? (Func<Texture2D>)TabBlue : TabCream); bg.raycastTarget = false;
                }
                var cap = Make("GHMS Cap", tab.transform, -1);
                var cr = cap.GetComponent<RectTransform>();
                cr.anchorMin = cr.anchorMax = new Vector2(0, 0.5f); cr.pivot = new Vector2(0, 0.5f);
                cr.sizeDelta = new Vector2(34, 52); cr.anchoredPosition = new Vector2(26, -4);
                var ci = cap.AddComponent<RawImage>(); ci.texture = Tex("cap", Cap); ci.color = caps[i]; ci.raycastTarget = false;
                var txt = Text("GHMS TabText", tab.transform, words[i], HandFont, 54, new Color(0.10f, 0.08f, 0.06f), TextAlignmentOptions.Left);
                var tr = txt.rectTransform; Stretch(tr); tr.offsetMin = new Vector2(70, 0); tr.offsetMax = new Vector2(0, 0);
            }

            // "Setlist" in blackletter, dark ink with a light edge, like a stencil on the paper
            var title = Text("GHMS Title", t, "Setlist", TitleFont, 112, new Color(0.17f, 0.12f, 0.09f), TextAlignmentOptions.BottomLeft);
            var ttr = title.rectTransform;
            ttr.anchorMin = new Vector2(0, 0); ttr.anchorMax = new Vector2(0, 0); ttr.pivot = new Vector2(0, 0);
            ttr.sizeDelta = new Vector2(700, 170); ttr.anchoredPosition = new Vector2(150, 2);   // bottom-aligned: the swashes stay on screen
            _titleText = title;   // its light edge is added once TextMeshPro has made its material (Follow)

            // taped note on the right: SONGS / SONG SPEED
            var note = Make("GHMS Note", _sheet != null ? _sheet.transform : t, -1);   // on the sheet: the heading row isn't full width
            var nr = note.GetComponent<RectTransform>();
            nr.anchorMin = nr.anchorMax = new Vector2(1, 1); nr.pivot = new Vector2(1, 1);
            nr.sizeDelta = new Vector2(340, 130); nr.anchoredPosition = new Vector2(-70, -40); nr.localEulerAngles = new Vector3(0, 0, -4);
            var ni = note.AddComponent<RawImage>(); ni.texture = Tex("note", Note); ni.raycastTarget = false;
            var ns = note.AddComponent<Shadow>(); ns.effectColor = new Color(0, 0, 0, 0.35f); ns.effectDistance = new Vector2(5, -5);
            _note = Text("GHMS NoteText", note.transform, "", NoteFont, 46, new Color(0.50f, 0.10f, 0.06f), TextAlignmentOptions.Left);
            var ntr = _note.rectTransform; Stretch(ntr); ntr.offsetMin = new Vector2(34, 14); ntr.offsetMax = new Vector2(-16, -30);
            _note.lineSpacing = -12;
            _note.enableAutoSizing = true; _note.fontSizeMin = 18; _note.fontSizeMax = 38;   // always fits the card
        }

        // per frame: keep the photo frame around the album art, and the note text current
        void Follow()
        {
            // the tips bar belongs at the bottom; Clone Hero may re-order the column when the menu opens
            if (_titleRt != null && _left != null)
            {
                var want = new Vector2(_left.rect.width, 175);
                if ((_titleRt.sizeDelta - want).sqrMagnitude > 1) _titleRt.sizeDelta = want;
            }
            if (_titleText != null && !_outlined)
                try { if (_titleText.fontSharedMaterial != null) { _titleText.outlineWidth = 0.12f; _titleText.outlineColor = new Color32(240, 228, 200, 255); _outlined = true; } }
                catch { }
            if (_frameRt != null && _info != null)
            {
                var sc = new Vector3(InfoScale, InfoScale, 1);
                if (_info.localScale != sc) _info.localScale = sc;
                if (_frameRt.anchorMin != Vector2.zero || _frameRt.anchorMax != Vector2.one)
                {
                    _frameRt.anchorMin = Vector2.zero; _frameRt.anchorMax = Vector2.one; _frameRt.pivot = new Vector2(0.5f, 0.5f);
                    _frameRt.offsetMin = new Vector2(-20, -24); _frameRt.offsetMax = new Vector2(20, 20);
                    _frameRt.localEulerAngles = new Vector3(0, 0, 1.2f);
                }
            }
            else if (_frameRt != null && _art != null)
            {
                _frameRt.anchorMin = _art.anchorMin; _frameRt.anchorMax = _art.anchorMax; _frameRt.pivot = _art.pivot;
                var size = _art.rect.size;
                _frameRt.sizeDelta = new Vector2(size.x + 36, size.y + 80);
                // 18 px border on the sides and top, 62 px at the bottom (same pivot as the art)
                _frameRt.anchoredPosition = _art.anchoredPosition + new Vector2((_art.pivot.x - 0.5f) * 36, -22 + (_art.pivot.y - 0.5f) * 80);
                if (_frameRt.localEulerAngles.z == 0) _frameRt.localEulerAngles = new Vector3(0, 0, 1.5f);
            }
            if (_mode == "rb" && _barRt != null && _rbTitle != null)
            {
                var col = _barRt.parent.GetComponent<RectTransform>();
                // bottom-left corner of the title text, in the column's space
                var p = col.InverseTransformPoint(_rbTitle.TransformPoint(new Vector3(_rbTitle.rect.xMin, _rbTitle.rect.yMin, 0)));
                var y = p.y - col.rect.yMax + 8;   // reach up over the top edge of the pinned row
                if (Math.Abs(_barRt.anchoredPosition.y - y) > 0.5f) _barRt.anchoredPosition = new Vector2(0, y);
            }
            if (_mode == "rb")
                foreach (var (tr, _) in _tilted) if (tr != null && Rotated(tr.localRotation)) tr.localRotation = Quaternion.identity;
            if (_mode == "rb" && _note != null)
            {
                var songs = _srcSongs != null ? _srcSongs.text : "";
                var digits = new string(Array.FindAll(songs.ToCharArray(), char.IsDigit));
                var right = digits.Length > 0 ? digits + " Songs" : songs;
                var leftText = _srcSpeed != null ? _srcSpeed.text : "";
                if (_note.text != right) _note.text = right;
                if (_note2 != null && _note2.text != leftText) _note2.text = leftText;
            }
            else if (_note != null)
            {
                var a = _srcSongs != null ? _srcSongs.text : "";
                var b = _srcSpeed != null ? _srcSpeed.text : "";
                var s = (_mode == "live" ? a + "     |     " + b : a + "\n" + b).ToUpperInvariant();
                if (s != _lastNote) { _note.text = s; _lastNote = s; }
            }
        }

        // ---- helpers -----------------------------------------------------------------------------------
        static GameObject Make(string name, Transform parent, int index)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.AddComponent<RectTransform>();
            if (index >= 0) g.transform.SetSiblingIndex(index);
            return g;
        }

        TextMeshProUGUI Text(string name, Transform parent, string text, List<string> fonts, float size, Color color, TextAlignmentOptions align)
        {
            var g = Make(name, parent, -1);
            var t = g.AddComponent<TextMeshProUGUI>();
            var fa = _font(fonts); if (fa != null) t.font = fa;
            t.text = text; t.fontSize = size; t.color = color; t.alignment = align;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow; t.raycastTarget = false;
            return t;
        }

        static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero; }

        static readonly Dictionary<string, Texture2D> _tex = new();
        static Texture2D Tex(string key, Func<Texture2D> make)
        {
            if (_tex.TryGetValue(key, out var t) && t != null) return t;
            t = make(); t.name = "GHMS " + key; t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _tex[key] = t; return t;
        }

        static Texture2D Upload(byte[] px, int w, int h, bool repeat)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.LoadRawTextureData(px); t.Apply(false, true);
            t.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; t.filterMode = FilterMode.Bilinear;
            return t;
        }

        static void Put(byte[] px, int w, int x, int y, float r, float g, float b, float a)
        {
            int o = (y * w + x) * 4;
            px[o] = (byte)Math.Clamp(r * 255f, 0, 255); px[o + 1] = (byte)Math.Clamp(g * 255f, 0, 255);
            px[o + 2] = (byte)Math.Clamp(b * 255f, 0, 255); px[o + 3] = (byte)Math.Clamp(a * 255f, 0, 255);
        }

        /// <summary>Smooth 1D/2D value noise from a seeded lattice.</summary>
        sealed class Noise
        {
            readonly float[] _v; readonly int _n;
            public Noise(int seed, int n = 256) { _n = n; _v = new float[n * n]; var r = new System.Random(seed); for (int i = 0; i < _v.Length; i++) _v[i] = (float)r.NextDouble(); }
            float L(int x, int y) => _v[((y % _n + _n) % _n) * _n + ((x % _n + _n) % _n)];
            public float At(float x, float y)
            {
                int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); float tx = x - x0, ty = y - y0;
                tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
                float a = L(x0, y0) + (L(x0 + 1, y0) - L(x0, y0)) * tx, b = L(x0, y0 + 1) + (L(x0 + 1, y0 + 1) - L(x0, y0 + 1)) * tx;
                return a + (b - a) * ty;
            }
            public float Fbm(float x, float y, int oct) { float s = 0, amp = 0.5f, f = 1; for (int i = 0; i < oct; i++) { s += amp * At(x * f, y * f); amp *= 0.5f; f *= 2; } return s; }
        }

        // ---- textures (all procedural) ----------------------------------------------------------------
        /// <summary>Dark stained desk planks running left to right, with grain, seams and the odd knot. Tiles.</summary>
        static Texture2D Wood()
        {
            const int W = 1024, H = 512; var px = new byte[W * H * 4]; var n = new Noise(7);
            const int plank = 128;
            for (int y = 0; y < H; y++)
            {
                int p = y / plank; float py = (y % plank) / (float)plank;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W;
                    float warp = n.Fbm(u * 3 + p * 5.3f, y / 60f, 3) * 6f;
                    float grain = (float)Math.Sin((y / 3.1f + warp * 4f + p * 17) ) * 0.5f + 0.5f;
                    float streak = n.Fbm(u * 18f + p * 3.1f, y / 9f, 4);
                    float shade = 0.55f + 0.25f * streak + 0.10f * grain;
                    shade *= 0.85f + 0.3f * n.At(u * 4 + p * 11, p * 2.7f);              // plank-to-plank tone
                    float seam = Math.Min(py, 1 - py) * plank;
                    if (seam < 3) shade *= 0.25f + 0.25f * seam;                          // dark gap between planks
                    else if (seam < 8) shade *= 0.85f + 0.02f * seam;
                    float r = 0.36f * shade, g = 0.22f * shade, b = 0.12f * shade;
                    Put(px, W, x, y, r, g, b, 1f);
                }
            }
            return Upload(px, W, H, true);
        }

        /// <summary>Cream ruled-paper sheet with a torn, ragged top edge, slight curling shade and fibre grain.</summary>
        static Texture2D Sheet()
        {
            const int W = 1024, H = 1024; var px = new byte[W * H * 4]; var n = new Noise(21);
            var crumple = Crumple(W, H);
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W;
                // the torn top: a jagged line ~5% down, with deeper bites now and then, and a lighter fibrous fringe
                float tear = 0.035f + 0.02f * n.Fbm(u * 9, 1.3f, 4) + 0.03f * Math.Max(0, n.At(u * 5, 7.7f) - 0.6f) * 3f;
                float sideL = 0.006f + 0.006f * n.Fbm(3.1f, u * 30, 2);
                for (int y = 0; y < H; y++)
                {
                    float v = 1f - y / (float)H;                 // 0 at the top
                    int o = (y * W + x) * 4;
                    if (v < tear || u < sideL || u > 1 - sideL || v > 1 - 0.004f) { px[o + 3] = 0; continue; }
                    float fringe = v - tear;
                    float shade = 0.97f + 0.05f * (n.Fbm(u * 40, v * 40, 3) - 0.5f) + ((float)Math.Sin(u * 3.1f) - 0.6f) * 0.05f;
                    shade -= 0.06f * Math.Max(0, 1 - v * 6) * (1 - n.At(u * 12, 3));    // grubby near the tear
                    shade *= crumple[y * W + x];                                           // creases and folds
                    if (fringe < 0.006f) shade = 1.04f;                                    // torn fibres are whiter
                    float r = 0.93f * shade, g = 0.89f * shade, b = 0.76f * shade;
                    // faint printed rules every ~3.1% (the rows draw their own lines too; these fill the heading area)
                    float rule = (v * 32f) % 1f;
                    if (v > 0.07f && v < 0.26f && rule < 0.03f) { r *= 0.86f; g *= 0.92f; b *= 1.02f; }
                    Put(px, W, x, y, r, g, b, 1f);
                }
            }
            return Upload(px, W, H, false);
        }

        /// <summary>Lighting for crumpled paper: the sheet is broken into flat facets (Voronoi cells around scattered
        /// points), each tilted its own way and lit from the top left, with sharp darker creases where facets meet
        /// and a few long fold lines across the whole sheet. Values around 1 (multiply the paper colour by it);
        /// kept within about +-9% so the song names stay easy to read.</summary>
        static float[] Crumple(int W, int H)
        {
            var rnd = new System.Random(77);
            const int N = 260;
            var px = new float[N]; var py = new float[N]; var lit = new float[N];
            for (int i = 0; i < N; i++)
            {
                px[i] = (float)rnd.NextDouble() * W; py[i] = (float)rnd.NextDouble() * H;
                float nx = (float)(rnd.NextDouble() * 2 - 1), ny = (float)(rnd.NextDouble() * 2 - 1);
                lit[i] = (-nx * 0.6f + ny * 0.8f) * 0.085f;                       // light from the top left
            }
            // long folds: lines across the sheet, each a soft valley with a bright ridge beside it
            var folds = new (float a, float b, float c)[5];
            for (int k = 0; k < folds.Length; k++)
            {
                double ang = rnd.NextDouble() * Math.PI; float cx = (float)rnd.NextDouble() * W, cy = (float)rnd.NextDouble() * H;
                float a = (float)Math.Sin(ang), b = -(float)Math.Cos(ang);
                folds[k] = (a, b, -(a * cx + b * cy));
            }
            var o = new float[W * H]; var crease = new float[W * H]; var bumps = new Noise(91);
            const int cell = 64;   // grid buckets so each pixel only checks nearby points
            int gw = W / cell + 1, gh = H / cell + 1;
            var buckets = new List<int>[gw * gh];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<int>();
            for (int i = 0; i < N; i++) buckets[Math.Min(gh - 1, (int)(py[i] / cell)) * gw + Math.Min(gw - 1, (int)(px[i] / cell))].Add(i);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float d1 = 1e9f, d2 = 1e9f; int best = 0;
                    int bx = x / cell, by = y / cell;
                    for (int r = 2; r <= 4 && d2 > 1e8f; r++)
                    {
                        d1 = d2 = 1e9f;
                        for (int j = Math.Max(0, by - r); j <= Math.Min(gh - 1, by + r); j++)
                            for (int i2 = Math.Max(0, bx - r); i2 <= Math.Min(gw - 1, bx + r); i2++)
                                foreach (var k in buckets[j * gw + i2])
                                {
                                    float dx = x - px[k], dy = y - py[k], d = dx * dx + dy * dy;
                                    if (d < d1) { d2 = d1; d1 = d; best = k; } else if (d < d2) d2 = d;
                                }
                    }
                    float edge = (float)(Math.Sqrt(d2) - Math.Sqrt(d1));           // distance to the nearest crease
                    float v = lit[best];
                    float c = 0;
                    if (edge < 2f) c -= 0.055f * (1 - edge / 2f);                      // thin crease line
                    else if (edge < 5f) c += 0.02f * (1 - (edge - 2) / 3f);           // its lit lip
                    foreach (var f in folds)
                    {
                        float d = f.a * x + f.b * y + f.c;
                        if (d > -10 && d < 0) c -= 0.04f * (1 + d / 10f);              // shadow side of the fold
                        else if (d >= 0 && d < 14) c += 0.025f * (1 - d / 14f);        // lit side
                    }
                    o[y * W + x] = v; crease[y * W + x] = c;
                }
            // blur the facet shading so the sheet reads as soft crumples rather than flat tiles; creases stay sharp
            Blur(o, W, H, 7); Blur(o, W, H, 7);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    float b = (bumps.Fbm(x / 180f, y / 180f, 3) - 0.5f) * 0.06f;
                    o[i] = Math.Clamp(1f + o[i] + crease[i] + b, 0.84f, 1.10f);
                }
            return o;
        }

        static void Blur(float[] a, int W, int H, int r)
        {
            var tmp = new float[a.Length];
            for (int y = 0; y < H; y++)
            {
                float s = 0; int row = y * W;
                for (int x = -r; x <= r; x++) s += a[row + Math.Clamp(x, 0, W - 1)];
                for (int x = 0; x < W; x++)
                {
                    tmp[row + x] = s / (2 * r + 1);
                    s += a[row + Math.Min(W - 1, x + r + 1)] - a[row + Math.Max(0, x - r)];
                }
            }
            for (int x = 0; x < W; x++)
            {
                float s = 0;
                for (int y = -r; y <= r; y++) s += tmp[Math.Clamp(y, 0, H - 1) * W + x];
                for (int y = 0; y < H; y++)
                {
                    a[y * W + x] = s / (2 * r + 1);
                    s += tmp[Math.Min(H - 1, y + r + 1) * W + x] - tmp[Math.Max(0, y - r) * W + x];
                }
            }
        }

        /// <summary>Little torn scrap for a tab.</summary>
        static Texture2D Scrap(int seed, float r0, float g0, float b0)
        {
            const int W = 360, H = 92; var px = new byte[W * H * 4]; var n = new Noise(seed, 64);
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W;
                float top = 0.10f + 0.10f * n.Fbm(u * 12, 0.5f, 3), right = 0.95f - 0.04f * n.Fbm(2.5f, u * 8, 2);
                for (int y = 0; y < H; y++)
                {
                    float v = 1f - y / (float)H;
                    if (v < top || u > right || u < 0.01f) continue;
                    float s = 0.95f + 0.07f * (n.Fbm(u * 20, v * 6, 3) - 0.5f);
                    Put(px, W, x, y, r0 * s, g0 * s, b0 * s, 1f);
                }
            }
            return Upload(px, W, H, false);
        }
        static Texture2D TabBlue() => Scrap(31, 0.70f, 0.80f, 0.84f);
        static Texture2D TabCream() => Scrap(32, 0.92f, 0.89f, 0.80f);

        /// <summary>A fret-button cap: rounded top, square-ish bottom, shaded with a highlight. Tinted per tab.</summary>
        static Texture2D Cap()
        {
            const int W = 64, H = 96; var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float cx = (x + 0.5f) - W / 2f, cy = (y + 0.5f);
                    float rad = W / 2f - 3;
                    // body: a capsule, round at the top (higher y) and slightly rounded at the bottom
                    float topC = H - rad - 3;
                    float d = cy > topC ? (float)Math.Sqrt(cx * cx + (cy - topC) * (cy - topC)) - rad : Math.Max(Math.Abs(cx) - rad, 8 - cy);
                    float a = Math.Clamp(0.5f - d, 0, 1);
                    if (a <= 0) continue;
                    float lx = cx / rad;
                    float shade = 0.75f + 0.35f * (float)Math.Cos(lx * 1.3f) - 0.25f * (1 - cy / H);
                    if (lx < -0.15f && lx > -0.55f && cy > 20) shade += 0.35f;                 // glossy stripe
                    if (d > -3) shade *= 0.45f;                                                    // dark rim
                    Put(px, W, x, y, shade, shade, shade, a);
                }
            return Upload(px, W, H, false);
        }

        /// <summary>Old tan note card with stains and a strip of tape across the top.</summary>
        static Texture2D Note()
        {
            const int W = 400, H = 150; var px = new byte[W * H * 4]; var n = new Noise(44, 64);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W, v = 1f - y / (float)H;
                    if (v < 0.12f) continue;
                    float edge = Math.Min(Math.Min(u, 1 - u) * 8, Math.Min(v - 0.12f, 1 - v) * 10);
                    float s = 0.92f - 0.25f * n.Fbm(u * 6, v * 3, 4) - 0.18f * Math.Max(0, 1 - edge);
                    float r = 0.90f * s, g = 0.80f * s, b = 0.60f * s, a = 1f;
                    if (u > 0.30f && u < 0.62f && v < 0.30f) { r = r * 0.5f + 0.42f; g = g * 0.5f + 0.42f; b = b * 0.5f + 0.40f; }   // tape
                    Put(px, W, x, y, r, g, b, a);
                }
            // tape overhanging the top of the card
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W, v = 1f - y / (float)H;
                    if (v < 0.12f && v > 0.0f && u > 0.30f && u < 0.62f) Put(px, W, x, y, 0.86f, 0.86f, 0.82f, 0.75f);
                }
            return Upload(px, W, H, false);
        }

        /// <summary>White photo border (thicker at the bottom, like an instant photo), slightly aged.</summary>
        static Texture2D Photo()
        {
            const int W = 256, H = 296; var px = new byte[W * H * 4]; var n = new Noise(55, 64);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W, v = y / (float)H;
                    float s = 0.96f - 0.06f * n.Fbm(u * 5, v * 5, 3);
                    Put(px, W, x, y, 0.98f * s, 0.96f * s, 0.90f * s, 1f);
                }
            return Upload(px, W, H, false);
        }

        /// <summary>Steel paperclip: two nested wire loops (rounded), seen from above.</summary>
        static Texture2D Clip()
        {
            const int W = 70, H = 190; var px = new byte[W * H * 4];
            float Box(float x, float y, float cx, float cy, float hw, float hh, float r)
            {
                float qx = Math.Abs(x - cx) - (hw - r), qy = Math.Abs(y - cy) - (hh - r);
                float ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
                return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float outer = Math.Abs(Box(fx, fy, 35, 95, 30, 90, 28));
                    float inner = Math.Abs(Box(fx, fy, 35, 110, 19, 66, 18));
                    if (fy < 40 && fx > 35) inner = 99;                       // the inner loop's open end
                    float mid = Math.Abs(Box(fx, fy, 35, 85, 10, 58, 9));
                    if (fy > 130) mid = 99;
                    float d = Math.Min(outer, Math.Min(inner, mid)) - 2.6f;
                    float a = Math.Clamp(0.5f - d, 0, 1);
                    if (a <= 0) continue;
                    float hl = 0.55f + 0.4f * (float)Math.Cos((fx + fy) * 0.15f);
                    Put(px, W, x, y, 0.62f * hl + 0.25f, 0.64f * hl + 0.25f, 0.68f * hl + 0.27f, a);
                }
            return Upload(px, W, H, false);
        }
    }
}
