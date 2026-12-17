using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Mathf = GHMenuStyles.M;

namespace GHMenuStyles
{
    /// <summary>
    /// Our Rock Band 4 HUD (Rock Band styles), drawn over GHLarp's RB4 board with GHLarp's score and streak turned off:
    /// a white-framed score box top right with five stars under it, a thin crowd meter down the left edge, a round
    /// multiplier badge under the strike line with a streak ring, and an overdrive bar along the strike line. While
    /// overdrive is on, the highway edges crackle with the GH3-style lightning (drawn by the shared HUD).
    /// Original look-alike shapes only.
    /// </summary>
    internal sealed partial class GhlHud
    {
        // places, in the 1920x1080 reference (y up)
        static readonly Vector2 RbScorePos = new(1500, 780);      // score box bottom-left (under the lyrics bar)
        const float RbScoreW = 345, RbScoreH = 66;
        static readonly Vector2 RbCrowdPos = new(66, 345);       // crowd meter bottom-left
        const float RbCrowdW = 12, RbCrowdH = 400;
        static readonly Vector2 RbBadgePos = new(960, 58);       // multiplier badge centre
        const float RbBarY = 104;                                 // overdrive bar, along the strike line

        static readonly Color RbGold = new(1f, 0.82f, 0.25f, 1f), RbOd = new(0.55f, 0.85f, 1f, 1f);

        GameObject _rb;
        TextMeshProUGUI _rbScore, _rbMult;
        readonly Image[] _rbStar = new Image[5];
        Image _rbCrowdFill, _rbCrowdMark, _rbRing, _rbBadge, _rbBadgeGlow, _rbBarL, _rbBarR, _rbBarGlow;
        RectTransform _rbBadgeRt;
        float _rbShownCrowd = 0.5f, _rbPop = -10f; int _rbLastMult = -1, _rbLastScore = -1;

        void BuildRb(TMP_FontAsset font)
        {
            _rb = new GameObject("RbHud"); _rb.transform.SetParent(_root.transform, false);
            var rt = _rb.AddComponent<RectTransform>(); rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
            rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(RefW, RefH);
            var t = _rb.transform;
            var solid = Sprite(Tex(8, 8, (x, y) => 1f));

            // score box: black with a thin white frame, white digits right-aligned
            RbImg("ScoreFrame", t, solid, RbScorePos - new Vector2(3, 3), RbScoreW + 6, RbScoreH + 6, new Color(0.92f, 0.92f, 0.92f, 0.95f));
            RbImg("ScoreBox", t, solid, RbScorePos, RbScoreW, RbScoreH, new Color(0.02f, 0.02f, 0.02f, 0.92f));
            _rbScore = RbText(t, font, RbScorePos + new Vector2(RbScoreW - 18, RbScoreH / 2), 46, TextAlignmentOptions.Right, RbScoreW - 30, RbScoreH);
            _rbScore.rectTransform.pivot = new Vector2(1, 0.5f);

            // stars: five in dark circles under the box, filling in white (gold once all five are earned)
            var disc = Sprite(Tex(64, 64, (x, y) => { float dx = x - 32, dy = y - 32; return Mathf.Clamp01(30.5f - Mathf.Sqrt(dx * dx + dy * dy)); }));
            var star = Sprite(StarTex(64));
            for (int i = 0; i < 5; i++)
            {
                var p = new Vector2(RbScorePos.x + 22 + i * 46, RbScorePos.y - 32);
                var bg = RbImg("StarDisc", t, disc, p, 40, 40, new Color(0.04f, 0.04f, 0.05f, 0.85f), true);
                RbImg("StarDim", t, star, p, 28, 28, new Color(1f, 1f, 1f, 0.18f), true);
                _rbStar[i] = RbImg("Star", t, star, p, 28, 28, Color.white, true);
                _rbStar[i].type = Image.Type.Filled; _rbStar[i].fillMethod = Image.FillMethod.Horizontal; _rbStar[i].fillAmount = 0;
            }

            // crowd meter: thin dark track, coloured fill, a bright marker at the top of the fill
            RbImg("CrowdTrack", t, solid, RbCrowdPos - new Vector2(2, 2), RbCrowdW + 4, RbCrowdH + 4, new Color(0f, 0f, 0f, 0.65f));
            _rbCrowdFill = RbImg("CrowdFill", t, solid, RbCrowdPos, RbCrowdW, RbCrowdH, new Color(0.3f, 0.9f, 0.3f, 1f));
            _rbCrowdFill.rectTransform.pivot = Vector2.zero;
            _rbCrowdMark = RbImg("CrowdMark", t, solid, RbCrowdPos, RbCrowdW + 10, 4, Color.white);
            // round crowd icon at the top: a white disc with a dark star
            var icon = RbImg("CrowdIcon", t, disc, RbCrowdPos + new Vector2(RbCrowdW / 2, RbCrowdH + 24), 34, 34, new Color(0.95f, 0.95f, 0.95f, 0.95f), true);
            RbImg("CrowdIconStar", t, star, RbCrowdPos + new Vector2(RbCrowdW / 2, RbCrowdH + 24), 22, 22, new Color(0.08f, 0.08f, 0.08f, 1f), true);

            // overdrive bar along the strike line: fills from the middle outward
            float half = HalfWidthAt(RbBarY);
            RbImg("BarTrack", t, solid, new Vector2(960 - half, RbBarY - 3), half * 2, 6, new Color(0f, 0f, 0f, 0.55f));
            _rbBarGlow = RbImg("BarGlow", t, Sprite(SoftOrb(128)), new Vector2(960, RbBarY), half * 2 + 120, 50, new Color(1, 1, 1, 0), true);
            _rbBarL = RbImg("BarL", t, solid, new Vector2(960, RbBarY - 3), half, 6, RbGold); _rbBarL.rectTransform.pivot = new Vector2(1, 0);
            _rbBarR = RbImg("BarR", t, solid, new Vector2(960, RbBarY - 3), half, 6, RbGold); _rbBarR.rectTransform.pivot = new Vector2(0, 0);
            _rbBarL.rectTransform.anchoredPosition = new Vector2(960, RbBarY - 3); _rbBarR.rectTransform.anchoredPosition = new Vector2(960, RbBarY - 3);

            // multiplier badge: dark disc, white ring showing progress to the next multiplier, "3x" in the middle
            var bg2 = new GameObject("Badge"); bg2.transform.SetParent(t, false);
            _rbBadgeRt = bg2.AddComponent<RectTransform>(); Place(_rbBadgeRt, RbBadgePos, 0, 0);
            var bt = bg2.transform;
            _rbBadgeGlow = RbImg("BadgeGlow", bt, Sprite(SoftOrb(128)), Vector2.zero, 170, 170, new Color(1, 1, 1, 0), true);
            RbImg("BadgeRim", bt, disc, Vector2.zero, 78, 78, new Color(0.85f, 0.85f, 0.85f, 1f), true);
            _rbBadge = RbImg("BadgeDisc", bt, disc, Vector2.zero, 70, 70, new Color(0.05f, 0.06f, 0.08f, 1f), true);
            var ringTex = Ring(128, 7f, 0);
            RbImg("RingBase", bt, Sprite(ringTex), Vector2.zero, 66, 66, new Color(1, 1, 1, 0.15f), true);
            _rbRing = RbImg("Ring", bt, Sprite(ringTex), Vector2.zero, 66, 66, Color.white, true);
            _rbRing.type = Image.Type.Filled; _rbRing.fillMethod = Image.FillMethod.Radial360;
            _rbRing.fillOrigin = (int)Image.Origin360.Top; _rbRing.fillClockwise = true; _rbRing.fillAmount = 0;
            _rbMult = RbText(bt, font, new Vector2(1, 0), 30, TextAlignmentOptions.Center, 70, 50);
        }

        void UpdateRb(int streak, int score, int mult, int stars, int prev, int next, bool od)
        {
            float dt = Time.unscaledDeltaTime;

            // score
            if (score != _rbLastScore) { _rbScore.text = score.ToString("N0"); _rbLastScore = score; }

            // stars (all gold once five are earned)
            float part = next > prev ? Mathf.Clamp01((score - prev) / (float)(next - prev)) : 0f;
            var starCol = stars >= 5 ? RbGold : Color.white;
            for (int i = 0; i < 5; i++) { _rbStar[i].fillAmount = i < stars ? 1f : i == stars ? part : 0f; _rbStar[i].color = starCol; }

            // crowd meter from health: green / yellow / red, red pulses
            var hc = _player.healthContainer;
            float health = hc != null ? Mathf.Clamp01(hc.field_Private_Single_0) : 0.5f;
            _rbShownCrowd += (health - _rbShownCrowd) * Math.Min(1f, dt * 6f);
            float h = RbCrowdH * _rbShownCrowd;
            _rbCrowdFill.rectTransform.sizeDelta = new Vector2(RbCrowdW, h);
            Color cc = _rbShownCrowd > 2f / 3f ? new Color(0.3f, 0.92f, 0.3f) : _rbShownCrowd > 1f / 3f ? new Color(1f, 0.85f, 0.2f) : new Color(0.95f, 0.18f, 0.15f);
            if (_rbShownCrowd <= 1f / 3f) cc.a = 0.6f + 0.4f * MathF.Sin(Time.unscaledTime * 9f);
            _rbCrowdFill.color = cc;
            _rbCrowdMark.rectTransform.anchoredPosition = new Vector2(RbCrowdPos.x - 5, RbCrowdPos.y + h - 2);

            // multiplier badge: overdrive doubles the number; the ring shows progress to the next step (10 notes each)
            int baseMult = Math.Min(4, 1 + streak / 10);
            float ring = baseMult >= 4 ? 1f : (streak % 10) / 10f;
            _rbRing.fillAmount += (ring - _rbRing.fillAmount) * Math.Min(1f, dt * 14f);
            if (mult != _rbLastMult) { if (_rbLastMult >= 0 && mult > _rbLastMult) _rbPop = Time.time; _rbLastMult = mult; _rbMult.text = $"{mult}<size=60%>x</size>"; }
            float pt = Time.time - _rbPop, pop = pt < 0.3f ? 1f + 0.25f * (1f - pt / 0.3f) : 1f;
            _rbBadgeRt.localScale = new Vector3(pop, pop, 1f);
            _rbRing.color = od ? RbOd : baseMult >= 4 ? RbGold : Color.white;
            _rbBadgeGlow.color = od ? new Color(RbOd.r, RbOd.g, RbOd.b, 0.6f + 0.2f * MathF.Sin(Time.unscaledTime * 6f)) : new Color(1, 1, 1, 0);

            // overdrive bar: gold while filling, pulsing when ready (half or more), bright blue-white while on
            _spShown += (_spEst - _spShown) * Math.Min(1f, dt * 6f);
            float half = HalfWidthAt(RbBarY);
            _rbBarL.rectTransform.sizeDelta = _rbBarR.rectTransform.sizeDelta = new Vector2(half * Mathf.Clamp01(_spShown), 6);
            bool ready = _spEst >= 0.5f;
            var barCol = od ? RbOd : RbGold;
            _rbBarL.color = _rbBarR.color = barCol;
            float glowA = od ? 0.7f : ready ? 0.35f + 0.25f * MathF.Sin(Time.unscaledTime * 5f) : 0f;
            _rbBarGlow.color = new Color(barCol.r, barCol.g, barCol.b, glowA);

        }

        // half the highway's width at height y (reference px)
        static float HalfWidthAt(float y)
        {
            float t = Mathf.Clamp01(y / LeftTop.y);
            float l = LeftBottom.x + (LeftTop.x - LeftBottom.x) * t, r = RightBottom.x + (RightTop.x - RightBottom.x) * t;
            return (r - l) / 2f;
        }

        // pos is in screen reference px (bottom-left origin) for items placed straight on the HUD: their bottom-left
        // corner, or their centre when centred. Inside the badge, centred items are offsets from its centre.
        Image RbImg(string name, Transform parent, Sprite sp, Vector2 pos, float w, float h, Color c, bool centred = false)
        {
            bool onHud = parent == _rb.transform;
            var img = Img(name, parent, sp, centred && onHud ? pos - new Vector2(RefW / 2, RefH / 2) : pos, w, h, c, centred);
            if (!centred) img.rectTransform.pivot = Vector2.zero;
            return img;
        }

        TextMeshProUGUI RbText(Transform parent, TMP_FontAsset font, Vector2 pos, float size, TextAlignmentOptions align, float w, float h)
        {
            var go = new GameObject("Text"); go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font; t.fontSize = size; t.alignment = align; t.fontStyle = FontStyles.Bold; t.richText = true;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow; t.raycastTarget = false; t.color = Color.white;
            var rt = t.rectTransform;
            if (parent == _rb.transform) Place(rt, pos, w, h);
            else { rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(w, h); }
            return t;
        }

        static Texture2D SoftOrb(int size)
        {
            float c = size / 2f;
            return Tex(size, size, (x, y) => { float dx = (x - c) / c, dy = (y - c) / c, r = MathF.Sqrt(dx * dx + dy * dy); return r >= 1f ? 0f : MathF.Pow(1f - r, 2.2f); });
        }

        // five-pointed star, anti-aliased
        static Texture2D StarTex(int size)
        {
            var pts = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float a = MathF.PI / 2 + i * MathF.PI / 5, r = (i % 2 == 0 ? 0.48f : 0.2f) * size;
                pts[i] = new Vector2(size / 2f + MathF.Cos(a) * r, size / 2f + MathF.Sin(a) * r);
            }
            return Tex(size, size, (x, y) =>
            {
                bool inside = false;
                for (int i = 0, j = 9; i < 10; j = i++)
                    if ((pts[i].y > y) != (pts[j].y > y) && x < (pts[j].x - pts[i].x) * (y - pts[i].y) / (pts[j].y - pts[i].y) + pts[i].x) inside = !inside;
                // soften the edge: distance to the nearest segment
                float best = 9f;
                for (int i = 0, j = 9; i < 10; j = i++)
                {
                    var a = pts[j]; var b = pts[i]; var ab = b - a; var ap = new Vector2(x, y) - a;
                    float t = Mathf.Clamp01((ap.x * ab.x + ap.y * ab.y) / (ab.x * ab.x + ab.y * ab.y));
                    float dx = ap.x - ab.x * t, dy = ap.y - ab.y * t;
                    best = MathF.Min(best, MathF.Sqrt(dx * dx + dy * dy));
                }
                return inside ? Mathf.Clamp01(0.5f + best) : Mathf.Clamp01(0.5f - best);
            });
        }
    }
}
