using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Mathf = GHMenuStyles.M;   // parts of UnityEngine.Mathf are stripped from Clone Hero's build (Mathf.Exp threw)

namespace GHMenuStyles
{
    /// <summary>
    /// Our own Guitar Hero Live style gameplay HUD (original look-alike, drawn in code):
    ///   * "50 NOTE STREAK" popup above the highway every 50 notes (big number, NOTE / STREAK stacked beside it)
    ///   * the white multiplier ring left of the highway ("x4"), filling as the streak builds, cyan in Hero Power
    ///   * the score bottom-left with five cyan stars under it
    /// Values come from Clone Hero's scoring engine; their scrambled names were mapped with a temporary probe (since removed):
    ///   engine.field_Public_Int32_1 = streak, field_Public_Int32_4 = score, prop_Int32_0 = multiplier,
    ///   StarProgress.field_Private_Int32_0 = stars, field_Private_Int32_2 / _3 = this / next star's score.
    /// GHLarp keeps drawing notes, frets, highway and Hero Power; its own score and streak are switched off for GH Live.
    /// </summary>
    internal sealed partial class GhlHud
    {
        // Layout in a 1920x1080 reference screen (the canvas scales to the real one), placed around Clone Hero's
        // default highway: left edge ~x 760 halfway up, ~x 590 near the strike line.
        const float RefW = 1920, RefH = 1080;
        static readonly Vector2 RingPos = new(650, 1080 - 610), ScorePos = new(560, 1080 - 860), StreakPos = new(960, 1080 - 330);
        static readonly Color Cream = new(0.97f, 0.95f, 0.88f, 1f), Cyan = new(0.17f, 0.84f, 0.95f, 1f), White = Color.white;

        readonly Func<TMP_FontAsset> _font;
        GameObject _root; CanvasGroup _group;
        RectTransform _ringGroup; Image _glow;
        Image _ringBase, _ringFill, _tick; TextMeshProUGUI _multX, _multN, _score;
        Image[] _starBase = new Image[5], _starFill = new Image[5];
        RectTransform _streakBox; CanvasGroup _streakGroup; TextMeshProUGUI _streakNum, _streakWords;
        BasePlayer _player; ScoreManager _sm; float _nextFind;
        bool _hero; int _heroFrames; int _modeShown = -1;
        int _lastStreak, _shownStreak = -1, _lastScore = -1, _lastMult = -1; float _streakAt = -10f;

        public GhlHud(Func<TMP_FontAsset> font) { _font = font; }

        /// <summary>Call every frame. on = GH Live style is active.</summary>
        public void Tick(bool on, bool fireOnly = false, bool rock = false)
        {
            if (!on) { Hide(); return; }
            if ((_player == null || !_player) && Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 0.5f;
                _player = FindOne<BasePlayer>(); _sm = FindOne<ScoreManager>();
                _lastStreak = 0; _shownStreak = -1; _lastScore = -1; _lastMult = -1;
                _spEst = 0f; _phraseHits = 0; _phraseBroken = false;
            }
            if (_player == null || !_player || !_player.isActiveAndEnabled) { Hide(); return; }
            if (_root == null) Build();
            if (_root == null) return;
            _root.SetActive(true);
            // fire-only (other Guitar Hero styles): GHLarp draws their HUD, we only add the Hero Power fire
            // 0 = GH Live (our whole HUD), 1 = other Guitar Hero styles (lightning + rock meter over GHLarp's HUD),
            // 2 = Rock Band (our Rock Band HUD)
            int mode = rock ? 2 : fireOnly ? 1 : 0;
            if (mode != _modeShown)
            {
                _modeShown = mode;
                for (int i = 0; i < _root.transform.childCount; i++)
                {
                    var ch = _root.transform.GetChild(i).gameObject;
                    bool classic = ch.name == "HeroLightning" || ch.name == "RockNeedle", rb = ch.name == "RbHud";
                    ch.SetActive(mode == 2 ? rb || ch.name == "HeroLightning" : mode == 1 ? classic : !classic && !rb);
                }
            }
            _group.alpha = Time.timeScale <= 0.001f ? 0f : 1f;   // out of the way of the pause menu

            int streak = 0, score = 0, mult = 1, stars = 0, prev = 0, next = 0;
            try
            {
                var e = _player.engine;
                if (e != null) { streak = e.field_Public_Int32_1; score = e.field_Public_Int32_4; mult = Math.Max(1, e.prop_Int32_0); }
                var sp = _sm != null && _sm ? _sm.starProgress : null;
                if (sp != null) { stars = sp.field_Private_Int32_0; prev = sp.field_Private_Int32_2; next = sp.field_Private_Int32_3; }
            }
            catch (Exception ex) { Plugin.L.LogWarning($"GH Live HUD: can't read the score ({ex.Message})"); _player = null; _nextFind = Time.unscaledTime + 5f; return; }

            // Hero Power: Clone Hero doubles the multiplier while star power is on, so it is on whenever the multiplier
            // is twice what the streak alone gives (1 + streak/10, at most 4). Two frames in a row, to ride out a
            // frame where the streak and multiplier update apart.
            int baseMult = Math.Min(4, 1 + streak / 10);
            bool heroNow = mult >= baseMult * 2;
            _heroFrames = heroNow ? Math.Min(_heroFrames + 1, 3) : Math.Max(_heroFrames - 1, 0);
            if (_heroFrames >= 2) _hero = true; else if (_heroFrames == 0) _hero = false;

            bool hero = _hero || Plugin.PreviewHeroFire.Value;
            if (mode == 2)
            {
                if (!_noteFireBroken)
                    try { WatchHeroNotes(true, streak, _lastStreak); }
                    catch (Exception ex) { Plugin.L.LogWarning($"Star note tracking off until restart: {ex}"); _noteFireBroken = true; }
                UpdateSpEstimate();
                AnimateLightning(hero);   // overdrive: GH3-style lightning up the highway edges, with the zap
                try { UpdateRb(streak, score, mult, stars, prev, next, hero); }
                catch (Exception ex) { Plugin.L.LogWarning($"Rock Band HUD: {ex.Message}"); }
                _lastStreak = streak;
                return;
            }
            AnimateRing(streak, mult, hero);
            if (fireOnly) AnimateLightning(hero); else AnimateFire(hero);
            if (fireOnly) try { UpdateNeedle(); } catch (Exception ex) { Plugin.L.LogWarning($"Rock meter needle: {ex.Message}"); }
            if (!_noteFireBroken)
                try { WatchHeroNotes(Plugin.HeroNoteFire.Value, streak, _lastStreak); }
                catch (Exception ex) { Plugin.L.LogWarning($"Hero Power note fire off until restart: {ex}"); _noteFireBroken = true; }
            AnimateBursts();
            try { UpdateCard(); } catch (Exception ex) { Plugin.L.LogWarning($"GH Live song card: {ex.Message}"); _nextCard = Time.unscaledTime + 30f; }

            // score and stars (a star fills in as the score moves toward it)
            if (score != _lastScore) { _score.text = score.ToString("N0"); _lastScore = score; }
            float part = next > prev ? Mathf.Clamp01((score - prev) / (float)(next - prev)) : 0f;
            for (int i = 0; i < 5; i++) _starFill[i].fillAmount = i < stars ? 1f : i == stars ? part : 0f;

            // streak popup at every 50
            if (streak < _lastStreak) _shownStreak = -1;
            if (streak >= 50 && streak % 50 == 0 && streak != _shownStreak) { _shownStreak = streak; _streakAt = Time.time; _streakNum.text = streak.ToString(); }
            _lastStreak = streak;
            float t = Time.time - _streakAt;
            float a = t < 0.15f ? t / 0.15f : t < 1.8f ? 1f : t < 2.4f ? 1f - (t - 1.8f) / 0.6f : 0f;
            _streakGroup.alpha = a;
            float s = 1f + 0.12f * Mathf.Clamp01(1f - t / 0.25f);
            _streakBox.localScale = new Vector3(s, s, 1f);
        }

        // ---- Hero Power fire ------------------------------------------------------
        // While Hero Power is on, GH Live sets both sides of the highway ablaze. Each side gets two tapered flame
        // sheets along the highway edge (a wide orange body and a narrow yellow-white core), scrolling upward, plus a
        // wide warm glow at the bottom.
        // Highway edges in the 1920x1080 reference (y up), from Clone Hero's default camera.
        static readonly Vector2 LeftBottom = new(523, 0), LeftTop = new(840, 615), RightBottom = new(1399, 0), RightTop = new(1082, 615);
        const int FireRows = 28;
        RectTransform _fire; CanvasGroup _fireGroup;
        // one tapered flame sheet per side and layer, drawn as a mesh so its ends can fade and it can narrow with distance
        sealed class FlameSheet { public CanvasRenderer Cr; public Mesh Mesh; public Vector2[] Uv; public float Speed, Rep; public bool Left; public Texture2D Tex; }
        readonly System.Collections.Generic.List<FlameSheet> _sheets = new();
        Image _glowL, _glowR;
        float _fireAlpha, _fireIgnite;

        void BuildFire()
        {
            var go = new GameObject("HeroFire"); go.transform.SetParent(_root.transform, false);
            _fire = go.AddComponent<RectTransform>();
            _fire.anchorMin = Vector2.zero; _fire.anchorMax = Vector2.zero; _fire.pivot = Vector2.zero;
            _fire.anchoredPosition = Vector2.zero; _fire.sizeDelta = new Vector2(RefW, RefH);
            _fireGroup = go.AddComponent<CanvasGroup>(); _fireGroup.alpha = 0;

            var glowTex = Sprite(Glow(256));
            _glowL = Img("GlowL", go.transform, glowTex, LeftBottom + new Vector2(-150, 90), 1000, 560, new Color(1f, 0.55f, 0.12f, 0.5f));
            _glowR = Img("GlowR", go.transform, glowTex, RightBottom + new Vector2(150, 90), 1000, 560, new Color(1f, 0.55f, 0.12f, 0.5f));

            var body = FlameTex(128, 512, 1.0f, 11);
            var core = FlameTex(64, 512, 0.6f, 29);
            foreach (bool left in new[] { true, false })
            {
                Vector2 b = left ? LeftBottom : RightBottom, t = left ? LeftTop : RightTop;
                AddSheet(go.transform, body, b, t, left, 260f, -18f, new Color(1f, 0.5f, 0.08f, 0.9f), 0.45f, 1.6f);
                AddSheet(go.transform, core, b, t, left, 95f, -10f, new Color(1f, 0.92f, 0.6f, 1f), 0.7f, 2.3f);
            }
        }

        // A strip of quads along the highway edge from bottom to top. Inner side sits slightly over the rail (overlap,
        // in px; negative = over the highway), outer side reaches `width` out at the bottom and tapers to 30% at the
        // far end. Vertex alpha fades the far end and the very bottom so there are no hard cuts.
        void AddSheet(Transform parent, Texture2D tex, Vector2 bottom, Vector2 top, bool left, float width, float overlap, Color col, float speed, float rep)
        {
            float dx = top.x - bottom.x, dy = top.y - bottom.y, len = MathF.Sqrt(dx * dx + dy * dy);
            var along = new Vector2(dx / len, dy / len);
            var outward = left ? new Vector2(-along.y, along.x) : new Vector2(along.y, -along.x);   // perpendicular, away from the highway
            if (outward.y < 0) outward = -outward;
            // lean the flames upward a little, the way fire rises
            var lean = new Vector2(outward.x * 0.85f + along.x * 0.35f, outward.y * 0.85f + along.y * 0.35f);

            int n = FireRows + 1;
            var verts = new Vector3[n * 2]; var cols = new Color[n * 2]; var uv = new Vector2[n * 2];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)FireRows;
                var p = bottom + along * (t * len * 1.0f);
                float w = width * (1f - 0.7f * t);
                var inner = p + outward * overlap;
                var outer = inner + lean * w;
                verts[i * 2] = new Vector3(inner.x, inner.y, 0); verts[i * 2 + 1] = new Vector3(outer.x, outer.y, 0);
                float fade = Mathf.Clamp01((1f - t) / 0.3f) * Mathf.Clamp01(t / 0.04f + 0.35f);
                var cc = new Color(col.r, col.g, col.b, col.a * fade);
                cols[i * 2] = cc; cols[i * 2 + 1] = cc;
                uv[i * 2] = new Vector2(1f, t * rep); uv[i * 2 + 1] = new Vector2(0f, t * rep);   // u = 1 at the edge
            }
            var tris = new int[FireRows * 6];
            for (int i = 0; i < FireRows; i++)
            {
                int k = i * 2, o = i * 6;
                tris[o] = k; tris[o + 1] = k + 2; tris[o + 2] = k + 1; tris[o + 3] = k + 1; tris[o + 4] = k + 2; tris[o + 5] = k + 3;
            }
            var mesh = new Mesh();
            mesh.vertices = verts; mesh.colors = cols; mesh.uv = uv; mesh.triangles = tris;
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;

            var go = new GameObject("FlameSheet"); go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero; rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(RefW, RefH);
            var cr = go.AddComponent<CanvasRenderer>();
            cr.SetMaterial(Graphic.defaultGraphicMaterial, tex);
            cr.SetMesh(mesh);
            _sheets.Add(new FlameSheet { Cr = cr, Mesh = mesh, Uv = uv, Speed = speed, Rep = rep, Left = left, Tex = tex });
        }

        void AnimateFire(bool on)
        {
            float dt = Time.unscaledDeltaTime;
            if (on && _fireAlpha <= 0.01f) { _fireIgnite = 1f; HeroSound.Play(HeroSound.Kind.Fire); }
            _fireAlpha = Mathf.MoveTowards(_fireAlpha, on ? 1f : 0f, dt * (on ? 4f : 1.6f));
            _fireIgnite = Mathf.MoveTowards(_fireIgnite, 0f, dt * 1.5f);
            _fireGroup.alpha = _fireAlpha;
            foreach (var sh in _sheets) sh.Cr.SetAlpha(_fireAlpha * _group.alpha);
            if (_fireAlpha <= 0f) return;
            float tm = Time.time;
            foreach (var sh in _sheets)
            {
                // flames rise: slide the texture down the sheet (it repeats vertically)
                float off = -M.Repeat(tm * sh.Speed, 1f);
                for (int i = 0; i <= FireRows; i++)
                {
                    float v = i / (float)FireRows * sh.Rep + off;
                    sh.Uv[i * 2] = new Vector2(1f, v); sh.Uv[i * 2 + 1] = new Vector2(0f, v);
                }
                sh.Mesh.uv = sh.Uv;
                sh.Cr.SetMesh(sh.Mesh);
            }
            float flick = 0.85f + 0.15f * Mathf.Sin(tm * 17f) * Mathf.Sin(tm * 5.3f);
            float g = (0.42f + 0.35f * _fireIgnite) * flick;
            _glowL.color = new Color(1f, 0.55f, 0.12f, g); _glowR.color = new Color(1f, 0.55f, 0.12f, g);
            float s = 1f + 0.25f * _fireIgnite;
            _glowL.rectTransform.localScale = new Vector3(s, s, 1); _glowR.rectTransform.localScale = new Vector3(s, s, 1);
        }

        // Tileable (top to bottom) flame texture: strongest at the inner edge (u = 1) and fading outward in soft plumes
        // of varying reach, with streaks running along the flame (v). reach scales how far plumes go; seed shifts the
        // pattern so the layers don't line up.
        static Texture2D FlameTex(int w, int h, float reach, int seed)
        {
            float two = MathF.PI * 2f;
            var tex = Tex(w, h, (x, y) =>
            {
                float v = y / h, s = 1f - x / w;                           // s: 0 at the inner edge, 1 outermost
                float plume = 0.5f + 0.25f * MathF.Sin(two * (2 * v) + seed) + 0.17f * MathF.Sin(two * (5 * v) + seed * 1.7f)
                            + 0.08f * MathF.Sin(two * (9 * v + s * 0.6f) + seed * 0.3f);
                plume *= reach;
                float edge = Mathf.Clamp01((plume - s) / 0.35f);           // soft tips
                float body = MathF.Pow(1f - s, 1.4f);
                float streak = 0.8f + 0.2f * MathF.Sin(two * (4 * v) + s * 9f + seed);   // wisps running up the flame
                return edge * body * streak;
            });
            tex.wrapMode = TextureWrapMode.Repeat;
            return tex;
        }
        // ---- song card (top left): badge, title and artist, like GH Live's ------------------------------------
        static readonly Vector2 CardPos = new(118, 1080 - 58);   // clear of Clone Hero's lyrics bar (starts ~100 px down)
        TextMeshProUGUI _cardTitle, _cardArtist; GlobalVariables _gv; SongEntry _cardSong; float _nextCard;

        void BuildCard(TMP_FontAsset font)
        {
            // GH Live's badge: a white hexagon with "GH" in dark italic letters (drawn here, not taken from the game)
            Img("Badge", _root.transform, Sprite(Badge(128)), CardPos, 54, 60, White);
            var gh = Text("GH", font, CardPos + new Vector2(1, -1), 29, TextAlignmentOptions.Center, 60, 40);
            gh.color = new Color(0.06f, 0.07f, 0.08f, 1f); gh.fontStyle = FontStyles.Bold | FontStyles.Italic;
            gh.characterSpacing = -6; gh.fontWeight = FontWeight.Black; gh.rectTransform.localScale = new Vector3(0.9f, 1f, 1f);
            _cardTitle = CardText(font, CardPos + new Vector2(42, 11), 25);
            _cardArtist = CardText(font, CardPos + new Vector2(42, -15), 25);
            _cardArtist.color = new Color(0.92f, 0.92f, 0.92f, 0.95f);
        }

        TextMeshProUGUI CardText(TMP_FontAsset font, Vector2 pos, float size)
        {
            var t = Text("", font, pos, size, TextAlignmentOptions.Left, 900, 34);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.localScale = Vector3.one;
            t.fontStyle = FontStyles.Italic; t.characterSpacing = 6;
            return t;
        }

        void UpdateCard()
        {
            if (Time.unscaledTime < _nextCard) return;
            _nextCard = Time.unscaledTime + 0.5f;
            if (_gv == null || !_gv) _gv = FindOne<GlobalVariables>();
            var song = _gv != null && _gv ? _gv.currentSongEntry : null;
            if (song == null) { _cardTitle.text = _cardArtist.text = ""; _cardSong = null; return; }
            if (_cardSong != null && song.Pointer == _cardSong.Pointer) return;
            _cardSong = song;
            _cardTitle.text = song.Name_StrippedTags ?? "";
            _cardArtist.text = song.Artist_StrippedTags ?? "";
        }

        // distance from (x, y) (first quadrant) to a pointy-top hexagon of "radius" r (corner at (0, r))
        static float RoundHexDist(float x, float y, float r)
        {
            const float k = 0.8660254f;
            // vertices of the quadrant: top (0, r), upper right (k r, r/2), lower right (k r, -r/2)
            float best = float.MaxValue;
            void Seg(float ax, float ay, float bx, float by, float px, float py, ref float b)
            {
                float vx = bx - ax, vy = by - ay, t = Mathf.Clamp01(((px - ax) * vx + (py - ay) * vy) / (vx * vx + vy * vy));
                float dx = px - (ax + vx * t), dy = py - (ay + vy * t); b = MathF.Min(b, MathF.Sqrt(dx * dx + dy * dy));
            }
            Seg(0, r, k * r, r / 2, x, y, ref best);
            Seg(k * r, r / 2, k * r, -r / 2, x, y, ref best);
            return best;
        }

        static Texture2D Badge(int size)
        {
            float c = size / 2f, R = size * 0.48f;
            // bolt polygon in -1..1 units (x right, y up), centred in the hexagon
            var bolt = new (float x, float y)[] { (-0.08f, 0.62f), (0.36f, 0.62f), (0.08f, 0.12f), (0.4f, 0.12f), (-0.22f, -0.66f), (-0.04f, -0.08f), (-0.36f, -0.08f) };
            return Tex(size, size, (x, y) =>
            {
                float px = (x - c) / R, py = (y - c) / R;
                // pointy-top hexagon: inside if within all three slab pairs
                float ax = MathF.Abs(px), ay = MathF.Abs(py);
                // pointy-top hexagon with rounded corners: signed distance to a smaller hexagon, grown back by rr
                const float rr = 0.16f, k = 0.8660254f;
                float inner = 1f - rr;
                float sx = k * inner - ax, sd = k * inner - (0.5f * ax + k * ay);   // distances inside the two edges
                float dist = sx >= 0 && sd >= 0 ? -MathF.Min(sx, sd) : RoundHexDist(ax, ay, inner);
                float edge = Mathf.Clamp01((rr - dist) * R / 1.5f);
                bool inBolt = false;
                for (int i = 0, j = bolt.Length - 1; i < bolt.Length; j = i++)
                    if ((bolt[i].y > py) != (bolt[j].y > py) && px < (bolt[j].x - bolt[i].x) * (py - bolt[i].y) / (bolt[j].y - bolt[i].y) + bolt[i].x) inBolt = !inBolt;
                return edge;
            });
        }
        // ---- blue fire on Hero Power note hits ------------------------------------
        // Clone Hero draws each note with a pooled GuitarNoteContainer. We watch the containers whose head shows a
        // Hero Power picture (its sprite or texture name has "star", "phrase" or "power" in it). When one of them
        // disappears while the streak goes on, the note was hit, and a column of blue-white fire bursts from where it
        // was last seen. A missed note breaks the streak, so it gets no fire.
        sealed class Watched { public bool Star, Active; public Vector3 Screen; }
        readonly System.Collections.Generic.Dictionary<int, Watched> _watch = new();
        GuitarNoteContainer[] _containers = new GuitarNoteContainer[0]; float _nextScan;
        readonly System.Collections.Generic.HashSet<string> _seenSprites = new();
        const int BurstPool = 10;
        readonly (RectTransform rt, Image core, Image flame, CanvasGroup g)[] _bursts = new (RectTransform, Image, Image, CanvasGroup)[BurstPool];
        readonly float[] _burstAt = new float[BurstPool];
        int _nextBurst; bool _noteFireBroken;

        void BuildBursts()
        {
            var flameSp = Sprite(Tex(64, 256, (x, y) =>
            {   // tall soft flame: widest low down, tapering to the top, brightest along the middle
                float v = y / 256f, u = (x - 32f) / 32f;
                float width = 0.9f * MathF.Pow(1f - v, 0.8f) * (0.85f + 0.15f * MathF.Sin(v * 19f));
                float a = Mathf.Clamp01(1f - MathF.Abs(u) / MathF.Max(0.05f, width));
                float bottom = Mathf.Clamp01(v / 0.12f);                   // fade in from the bottom edge too
                return a * a * (1f - v) * bottom;
            }));
            // filled soft orb: white-hot in the middle, fading to nothing well before the texture edge (no box)
            var coreSp = Sprite(Tex(128, 128, (x, y) =>
            {
                float dx = (x - 64f) / 64f, dy = (y - 64f) / 64f, r2 = dx * dx + dy * dy;
                return r2 >= 1f ? 0f : MathF.Exp(-r2 * 4.5f) * (1f - r2);
            }));
            for (int i = 0; i < BurstPool; i++)
            {
                var go = new GameObject("HeroHit"); go.transform.SetParent(_root.transform, false);
                var rt = go.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = Vector2.zero; rt.sizeDelta = new Vector2(200, 300);
                var g = go.AddComponent<CanvasGroup>(); g.alpha = 0;
                var flame = Img("Flame", go.transform, flameSp, new Vector2(0, 70), 110, 190, new Color(0.4f, 0.75f, 1f, 0.85f), true);
                var core = Img("Core", go.transform, coreSp, Vector2.zero, 150, 120, new Color(0.8f, 0.95f, 1f, 1f), true);
                _bursts[i] = (rt, core, flame, g); _burstAt[i] = -10f;
            }
        }

        void WatchHeroNotes(bool on, int streak, int lastStreak)
        {
            if (streak < lastStreak && _phraseHits > 0) _phraseBroken = true;
            if (!on) { _watch.Clear(); return; }
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f;
                var arr = Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<GuitarNoteContainer>());
                var list = new System.Collections.Generic.List<GuitarNoteContainer>();
                if (arr != null) foreach (var o in arr) { var nc = o.TryCast<GuitarNoteContainer>(); if (nc != null) list.Add(nc); }
                _containers = list.ToArray();
            }
            var cam = Camera.main;
            if (cam == null) return;
            float scale = RefH / Screen.height;
            foreach (var nc in _containers)
            {
                if (nc == null || !nc) continue;
                int id = nc.GetInstanceID();
                if (!_watch.TryGetValue(id, out var w)) { w = new Watched(); _watch[id] = w; }
                var head = nc.Head;
                bool active = nc.gameObject.activeInHierarchy && head != null && head && head.enabled && head.sprite != null;
                // Clone Hero recycles a hit note's container straight away (it may stay active and jump to the far
                // end with a new note), so a hit is: last seen at the strike line, then gone or suddenly far away.
                bool wasNearLine = w.Active && w.Star && w.Screen.z > 0 && w.Screen.y > Screen.height * 0.04f && w.Screen.y < Screen.height * 0.19f;
                Vector3 now = Vector3.zero; bool star = false;
                if (active)
                {
                    var sp = head.sprite;
                    string name = sp.name ?? "";
                    var tex = sp.texture; string tname = tex != null ? tex.name ?? "" : "";
                    if (_seenSprites.Count < 40 && _seenSprites.Add(name + " | " + tname)) Plugin.L.LogInfo($"Note sprite: '{name}' texture '{tname}'");
                    string both = (name + " " + tname).ToLowerInvariant();
                    star = both.Contains("star") || both.Contains("phrase") || both.Contains("power");
                    now = cam.WorldToScreenPoint(head.transform.position);
                }
                bool gone = !active || now.y > w.Screen.y + Screen.height * 0.15f;
                if (wasNearLine && gone)
                {
                    if (streak > 0 && streak >= lastStreak) { Burst(new Vector2(w.Screen.x * scale, w.Screen.y * scale)); _phraseHits++; _lastStarHit = Time.time; }
                    else _phraseBroken = true;   // a star note went past without a hit: this phrase earns nothing
                }
                // star notes still on their way down keep the phrase open
                if (active && star && now.z > 0 && now.y < Screen.height * 0.45f) _lastStarSeen = Time.time;
                w.Star = star; w.Screen = now;                w.Active = active;
            }
        }

        void Burst(Vector2 pos)
        {
            int i = _nextBurst; _nextBurst = (_nextBurst + 1) % BurstPool;
            _bursts[i].rt.anchoredPosition = pos; _burstAt[i] = Time.time;
        }

        void AnimateBursts()
        {
            for (int i = 0; i < BurstPool; i++)
            {
                float t = Time.time - _burstAt[i];
                var b = _bursts[i];
                if (t < 0 || t > 0.6f) { if (b.g.alpha != 0) b.g.alpha = 0; continue; }
                b.g.alpha = t < 0.05f ? t / 0.05f : 1f - (t - 0.05f) / 0.55f;
                float rise = Mathf.Clamp01(t / 0.25f);
                b.flame.rectTransform.localScale = new Vector3(1f - 0.3f * t, 0.5f + 0.7f * rise, 1f);
                float s = 1.25f - 0.5f * t; b.core.rectTransform.localScale = new Vector3(s, s, 1f);
            }
        }
        // ---- rock meter needle (GH3 HUD) -----------------------------------------------
        // GHLarp draws the GH3 rock meter but its needle never shows, so we draw one over the dial, swinging with
        // Clone Hero's health (0 = far left in the red, 0.5 = straight up, 1 = far right in the green). Uses GHLarp's
        // own needle image when it's there; its lower half is hidden behind the dial's mount, so only the top half
        // is used, pivoting at the bottom.
        RectTransform _needle; Image _needleImg; float _needleAngle, _needleHealth = 0.5f;
        float _needleCfgX = -1, _needleCfgY, _needleCfgLen;

        void BuildNeedle()
        {
            var go = new GameObject("RockNeedle"); go.transform.SetParent(_root.transform, false);
            var rt = go.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
            rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(RefW, RefH);
            Sprite sp = null;
            try
            {
                var path = System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "ghlarp", "themes", "fallback", "hud", "gh3", "HUD_rock_needle.png");
                if (System.IO.File.Exists(path))
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (ImageConversion.LoadImage(tex, System.IO.File.ReadAllBytes(path), false))
                    {
                        tex.wrapMode = TextureWrapMode.Clamp; tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        sp = UnityEngine.Sprite.Create(tex, new Rect(0, tex.height / 2f, tex.width, tex.height / 2f), new Vector2(0.5f, 0f), 100f);
                        sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    }
                }
            }
            catch (Exception ex) { Plugin.L.LogWarning($"Rock meter needle image: {ex.Message}"); }
            if (sp == null)   // our own: a dark tapered needle with a light edge
                sp = Sprite(Tex(16, 64, (x, y) => { float w = 0.5f - 0.3f * (y / 64f); return MathF.Abs(x / 16f - 0.5f) < w * 0.5f ? 1f : 0f; }));
            BuildMeterLights(go.transform);
            var n = new GameObject("Needle"); n.transform.SetParent(go.transform, false);
            _needle = n.AddComponent<RectTransform>(); _needle.anchorMin = _needle.anchorMax = Vector2.zero; _needle.pivot = new Vector2(0.5f, 0f);
            _needleImg = n.AddComponent<Image>(); _needleImg.sprite = sp; _needleImg.raycastTarget = false;
            go.SetActive(false);
        }

        void UpdateNeedle()
        {
            if (_needle == null) return;
            bool show = Plugin.RockNeedle.Value;
            if (_needle.gameObject.activeSelf != show) _needle.gameObject.SetActive(show);
            if (!show) return;
            float x = Plugin.NeedleX.Value, y = Plugin.NeedleY.Value, len = Plugin.NeedleLength.Value;
            if (x != _needleCfgX || y != _needleCfgY || len != _needleCfgLen)
            {
                _needleCfgX = x; _needleCfgY = y; _needleCfgLen = len;
                _needle.anchoredPosition = new Vector2(x, y); _needle.sizeDelta = new Vector2(len * 0.16f, len);
            }
            var hc = _player.healthContainer;
            if (hc != null) _needleHealth = Mathf.Clamp01(hc.field_Private_Single_0);
            float target = (0.5f - _needleHealth) * 2f * Plugin.NeedleSwing.Value;   // + is counter-clockwise (left)
            _needleAngle += (target - _needleAngle) * Math.Min(1f, Time.unscaledDeltaTime * 8f);
            _needle.localRotation = Quaternion.Euler(0, 0, _needleAngle);
            UpdateMeterLights();
        }

        // ---- rock meter zone lights and star power tubes (GH3 HUD) ------------------------------
        // The dial's red / yellow / green section lights up for the zone the needle is in (red flashes), cut from
        // GHLarp's own HUD_rock_lights_all.png; the three tubes glow as star power fills (orange), all three
        // blue-white while star power is on. All placed relative to the meter body (MeterX/MeterY/MeterSize).
        static readonly Vector2[] TubeAt = { new(13f, 23f), new(44f, -5f), new(77f, -19f) };   // body px from its top-left
        static readonly float[] TubeTilt = { 40f, 26f, 12f };
        readonly Image[] _zone = new Image[3]; readonly Image[] _tube = new Image[3];
        readonly CanvasRenderer[] _arcCr = new CanvasRenderer[3]; readonly Mesh[] _arcMesh = new Mesh[3]; float _nextArc;
        RectTransform _meter; float _meterCfg = -1, _spShown;
        float _spEst, _lastStarHit = -10f, _lastStarSeen = -10f; int _phraseHits; bool _phraseBroken, _wasHero;

        // two or three jagged arcs running up the inside of a tube, from the base to the top, in its local frame
        void DrawTubeArcs(int k, float s, bool on)
        {
            var v = new List<Vector3>(); var col = new List<Color>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float h = 26f * s, w = 6f * s;
            int arcs = on ? 4 : 3;
            for (int a = 0; a < arcs; a++)
            {
                var pts = new List<Vector2>(); int n = 7;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n, jit = (i == 0 || i == n) ? 0.3f : 1f;
                    pts.Add(new Vector2(((float)_rnd.NextDouble() * 2f - 1f) * w * jit, -h + 2f * h * t));
                }
                Strip(pts, 16f * s, 12f * s, new Color(0.35f, 0.75f, 1f, 0.5f), v, col, uv, tri);   // glow around the arc
                Strip(pts, 8f * s, 6f * s, new Color(0.55f, 0.9f, 1f, 0.85f), v, col, uv, tri);
                Strip(pts, 3.5f * s, 2.6f * s, new Color(1f, 1f, 1f, 1f), v, col, uv, tri);           // white-hot core
            }
            var m = _arcMesh[k]; m.Clear();
            m.vertices = v.ToArray(); m.colors = col.ToArray(); m.uv = uv.ToArray(); m.triangles = tri.ToArray();
            _arcCr[k].SetMesh(m);
        }

        void UpdateSpEstimate()
        {
            if (_spEstFrame == Time.frameCount) return;
            _spEstFrame = Time.frameCount;
            // Star power, tracked the way Clone Hero earns it (its own bar is switched off under GHLarp's HUD and no
            // value we can read holds the amount): a star phrase hit with no misses adds a quarter, a full bar is
            // 1, and it drains while star power is on (about a quarter per four seconds).
            if (_phraseHits > 0 && Time.time - _lastStarHit > 0.8f && Time.time - _lastStarSeen > 0.4f)
            {
                if (!_phraseBroken) { _spEst = MathF.Min(1f, _spEst + 0.25f); }
                _phraseHits = 0; _phraseBroken = false;
            }
            else if (_phraseHits == 0 && _phraseBroken && Time.time - _lastStarSeen > 0.8f) _phraseBroken = false;
            if (_hero) _spEst = MathF.Max(0f, _spEst - Time.deltaTime * 0.25f / 4f);
            if (_wasHero && !_hero) _spEst = 0f;   // star power ran out
            _wasHero = _hero;
        }
        int _spEstFrame = -1;

        static Texture2D LoadGhlarp(string file)
        {
            var path = System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "ghlarp", "themes", "fallback", "hud", "gh3", file);
            if (!System.IO.File.Exists(path)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, System.IO.File.ReadAllBytes(path), false)) return null;
            tex.wrapMode = TextureWrapMode.Clamp; tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }

        void BuildMeterLights(Transform parent)
        {
            var go = new GameObject("MeterLights"); go.transform.SetParent(parent, false);
            _meter = go.AddComponent<RectTransform>(); _meter.anchorMin = _meter.anchorMax = Vector2.zero; _meter.pivot = new Vector2(0, 1);
            try
            {
                // GHLarp's lit sections: 128x128 glows that sit at x 0 / 64 / 128 of the body's top half
                string[] names = { "HUD_rock_lights_red.png", "HUD_rock_lights_yellow.png", "HUD_rock_lights_green.png" };
                for (int k = 0; k < 3; k++)
                {
                    var lt = LoadGhlarp(names[k]); if (lt == null) continue;
                    var z = new GameObject("Zone" + k); z.transform.SetParent(go.transform, false);
                    var rt = z.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
                    rt.anchoredPosition = new Vector2(64f * k / 256f, 0); rt.sizeDelta = new Vector2(0.5f, 0.5f);   // scaled in UpdateMeterLights
                    _zone[k] = z.AddComponent<Image>(); _zone[k].sprite = Sprite(lt); _zone[k].raycastTarget = false; _zone[k].color = new Color(1, 1, 1, 0);
                }
                // our own white glow (GHLarp's tube glow is orange, which a blue tint turns yellow): a soft capsule
                var gsp = Sprite(Tex(32, 64, (x, y) => { float dx = (x - 15.5f) / 16f, dy = MathF.Max(0, MathF.Abs(y - 31.5f) - 14f) / 18f; float r = MathF.Sqrt(dx * dx + dy * dy); return MathF.Pow(MathF.Max(0, 1 - r), 1.5f); }));
                for (int k = 0; k < 3; k++)
                {
                    var t = new GameObject("Tube" + k); t.transform.SetParent(go.transform, false);
                    var rt = t.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.localRotation = Quaternion.Euler(0, 0, TubeTilt[k]);
                    _tube[k] = t.AddComponent<Image>(); _tube[k].sprite = gsp; _tube[k].raycastTarget = false; _tube[k].color = new Color(1, 1, 1, 0);
                    // electric arcs inside the glass, in the tube's own (tilted) frame
                    var a = new GameObject("Arcs"); a.transform.SetParent(t.transform, false);
                    var art = a.AddComponent<RectTransform>(); art.anchorMin = art.anchorMax = new Vector2(0.5f, 0.5f); art.sizeDelta = Vector2.zero;
                    _arcCr[k] = a.AddComponent<CanvasRenderer>(); _arcCr[k].SetMaterial(Graphic.defaultGraphicMaterial, _lineTex);
                    _arcMesh[k] = new Mesh(); _arcMesh[k].hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
            }
            catch (Exception ex) { Plugin.L.LogWarning($"Rock meter lights: {ex.Message}"); }
        }

        void UpdateMeterLights()
        {
            if (_meter == null) return;
            float size = Plugin.MeterSize.Value, s = size / 256f;
            float cfg = Plugin.MeterX.Value * 7919f + Plugin.MeterY.Value * 31f + size;
            if (cfg != _meterCfg)
            {
                _meterCfg = cfg;
                _meter.anchoredPosition = new Vector2(Plugin.MeterX.Value, Plugin.MeterY.Value + size);   // top-left of the body
                _meter.sizeDelta = new Vector2(size, size);
                for (int k = 0; k < 3; k++)
                {
                    if (_zone[k] != null)
                    {
                        var rt = _zone[k].rectTransform; float x0 = rt.anchoredPosition.x < 1.01f ? rt.anchoredPosition.x * 256f : rt.anchoredPosition.x / s;
                        float w = rt.sizeDelta.x < 1.01f ? rt.sizeDelta.x * 256f : rt.sizeDelta.x / s;
                        rt.anchoredPosition = new Vector2(x0 * s, 0); rt.sizeDelta = new Vector2(w * s, 128 * s);
                    }
                    if (_tube[k] != null)
                    {
                        var rt = _tube[k].rectTransform;
                        rt.anchoredPosition = new Vector2(TubeAt[k].x * s, -TubeAt[k].y * s); rt.sizeDelta = new Vector2(44 * s, 84 * s);
                    }
                }
            }

            // zone lights
            int zone = _needleHealth < 1f / 3f ? 0 : _needleHealth < 2f / 3f ? 1 : 2;
            float flash = zone == 0 ? 0.55f + 0.45f * MathF.Sin(Time.unscaledTime * 9f) : 1f;
            for (int k = 0; k < 3; k++)
                if (_zone[k] != null)
                {
                    var c = _zone[k].color; float want = k == zone ? flash : 0f;
                    c.a += (want - c.a) * Math.Min(1f, Time.unscaledDeltaTime * 12f); _zone[k].color = c;
                }

            // star power tubes
            UpdateSpEstimate();
            float sp = _spEst;            _spShown += (sp - _spShown) * Math.Min(1f, Time.unscaledDeltaTime * 6f);
            bool on = _hero || Plugin.PreviewHeroFire.Value;
            bool redraw = Time.unscaledTime >= _nextArc;
            if (redraw) _nextArc = Time.unscaledTime + 0.06f + (float)_rnd.NextDouble() * 0.05f;
            float s2 = Plugin.MeterSize.Value / 256f;
            for (int k = 0; k < 3; k++)
            {
                if (_tube[k] == null) continue;
                // each tube is a third of the bar; full tubes crackle, a filling one flickers faintly
                float lit = on ? 1f : Mathf.Clamp01(_spShown * 3f - k);
                float flick = 0.75f + 0.25f * (float)_rnd.NextDouble();
                _tube[k].color = new Color(0.6f, 0.9f, 1f, lit * flick);   // cool blue haze in the glass
                if (_arcCr[k] == null) continue;
                _arcCr[k].SetAlpha(lit * _group.alpha);
                if (redraw && lit > 0.01f) DrawTubeArcs(k, s2, on);
            }
        }
        // ---- GH3 star power lightning ------------------------------------------------
        // The other Guitar Hero styles get GH3's look instead of fire: electric blue-white bolts crackling up both
        // highway edges, re-drawn several times a second, each with a soft cyan glow and a few short branches
        // forking outward. One mesh per side, built from strips of a soft-edged line texture.
        sealed class Bolts { public CanvasRenderer Cr; public Mesh Mesh; public bool Left; }
        readonly List<Bolts> _bolts = new();
        CanvasGroup _boltGroup; Texture2D _lineTex; float _boltAlpha, _nextBolt, _boltFlash;
        readonly System.Random _rnd = new System.Random(3);

        void BuildLightning()
        {
            var go = new GameObject("HeroLightning"); go.transform.SetParent(_root.transform, false);
            var rt = go.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
            rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(RefW, RefH);
            _boltGroup = go.AddComponent<CanvasGroup>(); _boltGroup.alpha = 0;
            _lineTex = Tex(32, 4, (x, y) => { float u = MathF.Abs(x / 16f - 1f); return MathF.Pow(1f - u, 1.6f); });   // soft across the line
            foreach (bool left in new[] { true, false })
            {
                var b = new GameObject(left ? "BoltsL" : "BoltsR"); b.transform.SetParent(go.transform, false);
                var brt = b.AddComponent<RectTransform>(); brt.anchorMin = brt.anchorMax = Vector2.zero; brt.pivot = Vector2.zero;
                brt.anchoredPosition = Vector2.zero; brt.sizeDelta = new Vector2(RefW, RefH);
                var cr = b.AddComponent<CanvasRenderer>(); cr.SetMaterial(Graphic.defaultGraphicMaterial, _lineTex);
                var mesh = new Mesh(); mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                _bolts.Add(new Bolts { Cr = cr, Mesh = mesh, Left = left });
            }
            go.SetActive(false);
        }

        void AnimateLightning(bool on)
        {
            float dt = Time.unscaledDeltaTime;
            if (on && _boltAlpha <= 0.01f) { _boltFlash = 1f; HeroSound.Play(HeroSound.Kind.Zap); }
            _boltAlpha = Mathf.MoveTowards(_boltAlpha, on ? 1f : 0f, dt * (on ? 6f : 1.8f));
            _boltFlash = Mathf.MoveTowards(_boltFlash, 0f, dt * 2f);
            _boltGroup.alpha = _boltAlpha;
            foreach (var b in _bolts) b.Cr.SetAlpha(_boltAlpha * _group.alpha);
            if (_boltAlpha <= 0f || Time.unscaledTime < _nextBolt) return;
            _nextBolt = Time.unscaledTime + 0.055f + (float)_rnd.NextDouble() * 0.04f;
            foreach (var b in _bolts) DrawBolts(b);
        }

        void DrawBolts(Bolts b)
        {
            Vector2 bottom = b.Left ? LeftBottom : RightBottom, top = b.Left ? LeftTop : RightTop;
            float dx = top.x - bottom.x, dy = top.y - bottom.y, len = MathF.Sqrt(dx * dx + dy * dy);
            var along = new Vector2(dx / len, dy / len);
            var outward = b.Left ? new Vector2(-along.y, along.x) : new Vector2(along.y, -along.x);
            if (outward.y < 0) outward = -outward;
            var v = new List<Vector3>(); var col = new List<Color>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float R() => (float)_rnd.NextDouble() * 2f - 1f;
            float flash = 1f + 0.6f * _boltFlash;

            // two main bolts per side, hugging the edge with jagged sideways jumps
            for (int k = 0; k < 2; k++)
            {
                var pts = new List<Vector2>(); int n = 16;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n, amp = 22f * (1f - 0.6f * t);
                    pts.Add(bottom + along * (t * len) + outward * (6f + amp * (0.4f + 0.9f * R())));
                }
                Strip(pts, 90f * flash, 30f, new Color(0.25f, 0.6f, 1f, 0.22f), v, col, uv, tri);  // wide blue haze
                Strip(pts, 40f * flash, 12f, new Color(0.4f, 0.85f, 1f, 0.6f), v, col, uv, tri);   // cyan glow
                Strip(pts, 9f, 3f, new Color(0.95f, 0.99f, 1f, 1f), v, col, uv, tri);              // white-hot core
                // branches: short forks flying outward and up
                for (int j = 0; j < 3; j++)
                {
                    int s = 1 + _rnd.Next(n - 3); var p = pts[s]; var br = new List<Vector2> { p };
                    var dir = (outward * (0.8f + 0.4f * (float)_rnd.NextDouble()) + along * (0.5f + 0.6f * (float)_rnd.NextDouble()));
                    float segLen = (30f + 40f * (float)_rnd.NextDouble()) * (1f - 0.5f * s / n);
                    for (int i = 0; i < 4; i++) { p += dir * segLen * 0.3f + new Vector2(R(), R()) * 10f; br.Add(p); }
                    Strip(br, 22f, 5f, new Color(0.4f, 0.85f, 1f, 0.5f), v, col, uv, tri);
                    Strip(br, 5f, 1.5f, new Color(0.9f, 0.98f, 1f, 1f), v, col, uv, tri);
                }
            }
            b.Mesh.Clear();
            b.Mesh.vertices = v.ToArray(); b.Mesh.colors = col.ToArray(); b.Mesh.uv = uv.ToArray(); b.Mesh.triangles = tri.ToArray();
            b.Cr.SetMesh(b.Mesh);
        }

        // a soft line through pts: width w0 at the start tapering to w1 at the end; u runs across the line
        static void Strip(List<Vector2> pts, float w0, float w1, Color c, List<Vector3> v, List<Color> col, List<Vector2> uv, List<int> tri)
        {
            int start = v.Count;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[Math.Max(0, i - 1)]; var b = pts[Math.Min(pts.Count - 1, i + 1)];
                float tx = b.x - a.x, ty = b.y - a.y, l = MathF.Sqrt(tx * tx + ty * ty); if (l < 0.001f) l = 1f;
                var nrm = new Vector2(-ty / l, tx / l);
                float t = i / (float)(pts.Count - 1), w = (w0 + (w1 - w0) * t) * 0.5f;
                var p = pts[i];
                v.Add(new Vector3(p.x - nrm.x * w, p.y - nrm.y * w, 0)); v.Add(new Vector3(p.x + nrm.x * w, p.y + nrm.y * w, 0));
                var cc = new Color(c.r, c.g, c.b, c.a * (1f - 0.35f * t));
                col.Add(cc); col.Add(cc); uv.Add(new Vector2(0, 0.5f)); uv.Add(new Vector2(1, 0.5f));
                if (i > 0) { int k = start + (i - 1) * 2; tri.Add(k); tri.Add(k + 2); tri.Add(k + 1); tri.Add(k + 1); tri.Add(k + 2); tri.Add(k + 3); }
            }
        }
        // ---- multiplier ring animation ------------------------------------------
        // Ten segments light up one per note toward the next multiplier. Each note gives the ring a small kick and a
        // glow blip; reaching a new multiplier pops the ring and the number and flashes the glow, then the segments
        // drain for the next ten. At the top multiplier the ring stays full and breathes. A broken streak drains it
        // fast with a short shake. Cyan while Hero Power doubles the multiplier.
        float _kick, _pop, _flash, _shake, _numPop, _holdFull;
        int _ringStreak = -1;
        void AnimateRing(int streak, int mult, bool hero)
        {
            float dt = Time.unscaledDeltaTime;
            bool max = (hero ? mult / 2 : mult) >= 4;
            if (_ringStreak < 0) _ringStreak = streak;
            if (streak > _ringStreak) { _kick = 1f; _flash = Mathf.Max(_flash, 0.35f); }
            else if (streak < _ringStreak && _ringStreak >= 2) { _shake = 1f; _holdFull = 0; }
            _ringStreak = streak;
            if (_lastMult > 0 && mult > _lastMult) { _pop = 1f; _numPop = 1f; _flash = 1f; _holdFull = 0.35f; _ringFill.fillAmount = 1f; }
            if (mult != _lastMult) { _multN.text = mult.ToString(); _lastMult = mult; }

            float target = max ? 1f : (streak % 10) / 10f;
            if (_holdFull > 0) { _holdFull -= dt; target = 1f; }
            float speed = target < _ringFill.fillAmount ? (streak == 0 ? 4f : 2.5f) : 1.6f;   // one segment sweeps in ~0.06s
            _ringFill.fillAmount = Mathf.MoveTowards(_ringFill.fillAmount, target, dt * speed);

            _kick = Mathf.MoveTowards(_kick, 0, dt * 7f); _pop = Mathf.MoveTowards(_pop, 0, dt * 2.6f);
            _flash = Mathf.MoveTowards(_flash, 0, dt * 1.8f); _shake = Mathf.MoveTowards(_shake, 0, dt * 3.5f);
            _numPop = Mathf.MoveTowards(_numPop, 0, dt * 3.2f);
            float pop = Mathf.Sin(_pop * Mathf.PI) * 0.22f * _pop + _pop * _pop * 0.05f;   // overshoot, then settle
            float breathe = max ? Mathf.Sin(Time.unscaledTime * 3.4f) * 0.012f : 0f;
            float sc = 1f + _kick * 0.045f + pop + breathe;
            _ringGroup.localScale = new Vector3(sc, sc, 1f);
            _ringGroup.anchoredPosition = RingPos + (_shake > 0 ? new Vector2(Mathf.Sin(Time.unscaledTime * 70f) * 9f * _shake, 0) : Vector2.zero);
            float ns = 1f + _numPop * _numPop * 0.6f;
            _multN.rectTransform.localScale = new Vector3(0.74f * ns, ns, 1f);

            var col = hero ? Cyan : White;
            _ringFill.color = col; _tick.color = col; _multX.color = col; _multN.color = col;
            float glow = Mathf.Max(_flash, max ? 0.22f + breathe * 8f : 0f);
            _glow.color = new Color(hero ? Cyan.r : 0.75f, hero ? Cyan.g : 0.95f, hero ? Cyan.b : 1f, Mathf.Clamp01(glow) * 0.85f);
        }

        void Hide() { if (_root != null && _root.activeSelf) _root.SetActive(false); }

        static T FindOne<T>() where T : Object
        {
            var arr = Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<T>());
            return arr != null && arr.Length > 0 ? arr[0].TryCast<T>() : null;
        }

        // ---- building --------------------------------------------------------
        void Build()
        {
            var font = _font();
            if (font == null) return;
            _root = new GameObject("GHMS GH Live HUD");
            Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefW, RefH);
            scaler.matchWidthOrHeight = 1f;
            _group = _root.AddComponent<CanvasGroup>(); _group.blocksRaycasts = false; _group.interactable = false;

            BuildFire();
            BuildLightning();
            BuildNeedle();
            BuildBursts();
            BuildCard(font);
            BuildRb(font);

            // multiplier ring (all parts in one group so it can pop and shake as one)
            var rg = new GameObject("RingGroup"); rg.transform.SetParent(_root.transform, false);
            _ringGroup = rg.AddComponent<RectTransform>(); Place(_ringGroup, RingPos, 220, 220);
            var g = rg.transform;
            _glow = Img("Glow", g, Sprite(Glow(256)), Vector2.zero, 230, 230, new Color(1, 1, 1, 0), true);
            var segTex = Ring(256, 10f, 10);
            _ringBase = Img("Ring", g, Sprite(segTex), Vector2.zero, 150, 150, new Color(1, 1, 1, 0.26f), true);
            _ringFill = Img("RingFill", g, Sprite(segTex), Vector2.zero, 150, 150, White, true);
            _ringFill.type = Image.Type.Filled; _ringFill.fillMethod = Image.FillMethod.Radial360;
            _ringFill.fillOrigin = (int)Image.Origin360.Top; _ringFill.fillClockwise = true; _ringFill.fillAmount = 0;
            _tick = Img("Tick", g, Sprite(Solid(8, 24)), new Vector2(0, 75), 7, 22, White, true);
            _multX = Text("x", font, new Vector2(-26, -12), 34, TextAlignmentOptions.Center, 40, 40, g);
            _multN = Text("1", font, new Vector2(12, 2), 92, TextAlignmentOptions.Center, 80, 110, g);

            // score + stars
            _score = Text("0", font, ScorePos, 64, TextAlignmentOptions.Right, 420, 80);
            _score.rectTransform.pivot = new Vector2(1, 0.5f);
            var starTex = Sprite(Star(64));
            for (int i = 0; i < 5; i++)
            {
                var p = ScorePos + new Vector2(-30 - (4 - i) * 38, -58);
                _starBase[i] = Img("Star", _root.transform, starTex, p, 34, 34, new Color(0.1f, 0.13f, 0.16f, 0.55f));
                _starFill[i] = Img("StarFill", _root.transform, starTex, p, 34, 34, Cyan);
                _starFill[i].type = Image.Type.Filled; _starFill[i].fillMethod = Image.FillMethod.Horizontal; _starFill[i].fillAmount = 0;
            }

            // streak popup: big number right-aligned to the centre line, NOTE / STREAK stacked to its right
            var box = new GameObject("Streak"); box.transform.SetParent(_root.transform, false);
            _streakBox = box.AddComponent<RectTransform>(); Place(_streakBox, StreakPos, 600, 200);
            _streakGroup = box.AddComponent<CanvasGroup>(); _streakGroup.alpha = 0;
            _streakNum = Text("50", font, Vector2.zero, 190, TextAlignmentOptions.Right, 300, 200, box.transform);
            _streakNum.rectTransform.anchoredPosition = new Vector2(-150 + 20, 0); _streakNum.color = Cream;
            _streakWords = Text("NOTE\nSTREAK", font, Vector2.zero, 74, TextAlignmentOptions.Left, 300, 200, box.transform);
            _streakWords.rectTransform.anchoredPosition = new Vector2(150 + 28, 0); _streakWords.color = Cream;
            _streakWords.lineSpacing = -38;
            Plugin.L.LogInfo("GH Live HUD built.");
        }

        Image Img(string name, Transform parent, Sprite sp, Vector2 pos, float w, float h, Color c, bool centred = false)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>(); img.sprite = sp; img.color = c; img.raycastTarget = false;
            if (centred) { var rt = img.rectTransform; rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(w, h); }
            else Place(img.rectTransform, pos, w, h);
            return img;
        }

        TextMeshProUGUI Text(string s, TMP_FontAsset font, Vector2 pos, float size, TextAlignmentOptions align, float w, float h, Transform parent = null)
        {
            var go = new GameObject("Text"); go.transform.SetParent(parent ?? _root.transform, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font; t.text = s; t.fontSize = size; t.alignment = align; t.fontStyle = FontStyles.Bold;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow; t.raycastTarget = false; t.color = White;
            if (parent == null) Place(t.rectTransform, pos, w, h);
            else { var rt = t.rectTransform; rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.sizeDelta = new Vector2(w, h); rt.anchoredPosition = pos; }
            // GH Live's type is tall and narrow: squeeze sideways.
            t.rectTransform.localScale = new Vector3(0.74f, 1f, 1f);
            return t;
        }

        static void Place(RectTransform rt, Vector2 pos, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = Vector2.zero;   // bottom-left of the 1920x1080 reference
            rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(w, h);
        }

        // ---- drawn textures --------------------------------------------------
        static Sprite Sprite(Texture2D t)
        {
            var s = UnityEngine.Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }

        static Texture2D Tex(int w, int h, Func<float, float, float> alpha)
        {
            var bytes = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float a = Mathf.Clamp01(alpha(x + 0.5f, y + 0.5f));
                    int o = (y * w + x) * 4;
                    bytes[o] = bytes[o + 1] = bytes[o + 2] = 255; bytes[o + 3] = (byte)(a * 255);
                }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.LoadRawTextureData(bytes); tex.Apply(false, false);
            tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }

        // white ring of the given stroke width (in texture pixels), anti-aliased; segments > 0 cuts it into that many
        // arcs with small gaps (the first gap sits at the top, under the tick)
        static Texture2D Ring(int size, float stroke, int segments)
        {
            float c = size / 2f, r = c - stroke / 2f - 2f;
            return Tex(size, size, (x, y) =>
            {
                float dx = x - c, dy = y - c, d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - r);
                float a = stroke / 2f - d + 0.5f;
                if (segments > 0)
                {
                    float ang = Mathf.Atan2(dx, dy);                       // 0 at the top, clockwise
                    float seg = Mathf.PI * 2f / segments, along = Mathf.Repeat(ang, seg);
                    float edge = Mathf.Min(along, seg - along) * r;        // distance from the nearest gap, in pixels
                    a = Mathf.Min(a, edge - 3f);                           // ~6px gaps
                }
                return a;
            });
        }

        // soft halo just outside the ring
        static Texture2D Glow(int size)
        {
            float c = size / 2f, r = size * 0.33f;
            return Tex(size, size, (x, y) => { float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) - r; return Mathf.Exp(-(d * d) / (2f * 18f * 18f)); });
        }

        static Texture2D Solid(int w, int h) => Tex(w, h, (x, y) => 1f);

        // five-pointed star, anti-aliased by 4x4 supersampling
        static Texture2D Star(int size)
        {
            var pts = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float ang = Mathf.PI / 2f + i * Mathf.PI / 5f, rad = (i % 2 == 0 ? 0.48f : 0.2f) * size;
                pts[i] = new Vector2(size / 2f + Mathf.Cos(ang) * rad, size / 2f + Mathf.Sin(ang) * rad - size * 0.03f);
            }
            return Tex(size, size, (x, y) =>
            {
                int hits = 0;
                for (int sy = 0; sy < 4; sy++) for (int sx = 0; sx < 4; sx++)
                        if (Inside(pts, x - 0.5f + (sx + 0.5f) / 4f, y - 0.5f + (sy + 0.5f) / 4f)) hits++;
                return hits / 16f;
            });
        }

        static bool Inside(Vector2[] p, float x, float y)
        {
            bool c = false;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
                if ((p[i].y > y) != (p[j].y > y) && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x) c = !c;
            return c;
        }
    }

    /// <summary>The few Mathf functions the HUD needs, on plain .NET math.</summary>
    internal static class M
    {
        public const float PI = MathF.PI;
        public static float Sqrt(float v) => MathF.Sqrt(v);
        public static float Abs(float v) => MathF.Abs(v);
        public static float Sin(float v) => MathF.Sin(v);
        public static float Cos(float v) => MathF.Cos(v);
        public static float Exp(float v) => MathF.Exp(v);
        public static float Atan2(float y, float x) => MathF.Atan2(y, x);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        public static float Repeat(float t, float len) => t - MathF.Floor(t / len) * len;
        public static float MoveTowards(float cur, float target, float maxDelta) =>
            MathF.Abs(target - cur) <= maxDelta ? target : cur + MathF.Sign(target - cur) * maxDelta;
    }
}