using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Filter = SongSelectSearch.EnumNPrivateSealedvaSoArAlChPlGe8vSoUnique;

namespace HeroSkins
{
    /// <summary>
    /// The on-screen keyboard of the search box, for searching with only a guitar or gamepad in hand. When Search is
    /// opened from a controller (no key was pressed on a real keyboard just before), the box grows a grid of letters:
    /// the strum bar moves along it, Green picks, Red deletes, Yellow is a space, Orange jumps a row, Blue listens
    /// again. For that, Clone Hero closes its box as it does on Enter (so the song list gets its buttons back), and the
    /// box is then shown again with its own typing switched off: the list's buttons come to us instead.
    /// </summary>
    internal static partial class Voice
    {
        const string Placeholder = "Say an artist, song, album or genre";
        const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        const int Cols = 9, KeySpace = 36, KeyDelete = 37, KeyDone = 38, KeyCount = 39;

        static bool _pad, _padPending;
        static int _padStage;      // 1: asked Clone Hero to close its box, 2: it has, show the keyboard next frame
        static float _padAsked;
        static string _typed = "", _gameHint;
        static int _key;
        static float _padSince;
        static TextMeshProUGUI _grid;
        // the box as Clone Hero laid it out, to put back afterwards
        static Vector2 _bottomSize, _tipMin, _tipMax, _tipPos;
        static string _filterWas, _tabWas;
        static GameObject _back;

        static void InitPad(Harmony h)
        {
            // what the song list does for each button: up, down, green, red, yellow, orange, blue (down and up)
            (string name, string act)[] buttons =
            {
                ("Method_Public_Virtual_Void_6", "up"), ("Method_Public_Virtual_Void_10", "down"), ("Method_Public_Virtual_Void_0", "green"),
                ("Method_Public_Virtual_Void_8", "red"), ("Method_Public_Virtual_Void_3", "yellow"), ("Method_Public_Virtual_Void_1", "orange"),
                ("Method_Public_Virtual_Void_15", "blue"), ("Method_Public_Virtual_Void_11", "blue-up"),
            };
            int n = 0;
            foreach (var (name, act) in buttons)
            {
                var m = AccessTools.Method(typeof(SongSelect), name);
                if (m == null) continue;
                h.Patch(m, prefix: new HarmonyMethod(typeof(Voice), "On_" + act.Replace('-', '_')));
                n++;
            }
            if (n < buttons.Length) Plugin.L.LogWarning($"On-screen keyboard: only {n} of {buttons.Length} buttons found");
        }

        static bool On_up() => Button("up");
        static bool On_down() => Button("down");
        static bool On_green() => Button("green");
        static bool On_red() => Button("red");
        static bool On_yellow() => Button("yellow");
        static bool On_orange() => Button("orange");
        static bool On_blue() => Button("blue");
        static bool On_blue_up() => Button("blue-up");

        /// <summary>A button of the song list. False keeps Clone Hero from acting on it (the keyboard took it).</summary>
        static bool Button(string act)
        {
            if (!_pad) return true;
            try
            {
                if (act == "blue-up" || Time.unscaledTime - _padSince < 0.25f) return false;   // the press that opened the box
                if (act != "blue") StopListening();
                switch (act)
                {
                    case "down": _key = (_key + 1) % KeyCount; break;
                    case "up": _key = (_key + KeyCount - 1) % KeyCount; break;
                    case "orange":   // down a row; the last row has three wide keys
                        if (_key >= KeySpace) _key = (_key - KeySpace) * 3 + 1;
                        else if (_key + Cols < KeySpace) _key += Cols;
                        else _key = KeySpace + Math.Min(2, (_key % Cols) / 3);
                        break;
                    case "green":
                        if (_key == KeyDone) { ClosePad(); return false; }
                        if (_key == KeyDelete) Delete(); else Type(_key == KeySpace ? ' ' : Letters[_key]);
                        break;
                    case "yellow": Type(' '); break;
                    case "red": if (_typed.Length == 0) { ClosePad(); return false; } Delete(); break;
                    case "blue": _typed = ""; _tries = 0; _wantListen = true; Say(_ready ? Hint : "Voice search is getting ready..."); break;
                }
                DrawPad();
            }
            catch (Exception e) { Plugin.L.LogWarning("On-screen keyboard: " + e.Message); }
            return false;
        }

        static void StopListening() { if (_waitingId >= 0 || _wantListen) { _waitingId = -1; _wantListen = false; Unduck(); Say(""); } }

        static void Type(char c) { if (_typed.Length < 40 && !(c == ' ' && (_typed.Length == 0 || _typed.EndsWith(" ")))) { _typed += c; Find(); } }
        static void Delete() { if (_typed.Length > 0) { _typed = _typed.Substring(0, _typed.Length - 1); Find(); } }

        /// <summary>Jumps to what has been spelled so far: a song by that name, else an artist, album or genre.</summary>
        static void Find()
        {
            string q = _typed.Trim();
            if (q.Length == 0) { Say(""); return; }
            (Filter by, string label)[] ways = { (Filter.Song, "Song"), (Filter.Artist, "Artist"), (Filter.Album, "Album"), (Filter.Genre, "Genre") };
            foreach (var (by, label) in ways)
            {
                Jump(by, q);
                var s = Try2(() => _box.songSelect.currentSong);
                if (s == null) continue;
                string got = by == Filter.Song ? Try(() => s.Name_StrippedTags) : by == Filter.Artist ? Try(() => s.Artist_StrippedTags) : by == Filter.Album ? Try(() => s.Album_StrippedTags) : Try(() => s.Genre_StrippedTags);
                if (got != null && got.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) { Say(label + ": " + got.Trim()); return; }
            }
            Say("No match");
        }

        /// <summary>Whether Search was opened from a controller: Windows saw no keyboard or mouse activity just before.</summary>
        static bool FromController()
        {
            if (File.Exists(Path.Combine(BepInEx.Paths.BepInExRootPath, "HeroSkins-pad-test.txt"))) return true;   // for trying it from a keyboard
            var li = new LASTINPUTINFO { cbSize = 8 };
            return GetLastInputInfo(ref li) && unchecked((uint)Environment.TickCount - li.dwTime) > 600;
        }

        static void OpenPad()
        {
            _padStage = 0;
            if (_box == null || _pad) return;
            try
            {
                var bottom = _box.transform.Find("Image/Bottom")?.TryCast<RectTransform>();
                var tip = _box.pressEnterText;
                if (bottom == null || tip == null) { Plugin.L.LogWarning("On-screen keyboard: the search box isn't laid out as expected"); return; }
                _pad = true; _padSince = Time.unscaledTime; _typed = ""; _key = 0;
                _box.enabled = false;                  // no typing: the box is only shown
                _box.gameObject.SetActive(true);

                var tipRt = tip.rectTransform;
                _bottomSize = bottom.sizeDelta; _tipMin = tipRt.anchorMin; _tipMax = tipRt.anchorMax; _tipPos = tipRt.anchoredPosition;
                bottom.sizeDelta = new Vector2(_bottomSize.x, 318);
                // the box is see-through; behind the letters that is hard to read, so they get a solid backing
                if (_back == null)
                {
                    _back = new GameObject("HeroSkins keyboard back");
                    var img = _back.AddComponent<UnityEngine.UI.Image>();
                    img.color = new Color(0.06f, 0.06f, 0.08f, 0.98f); img.raycastTarget = false;
                    var brt = _back.GetComponent<RectTransform>();
                    brt.SetParent(bottom, false); brt.SetAsFirstSibling();
                    brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = Vector2.zero; brt.offsetMax = Vector2.zero;
                }
                _back.SetActive(true);
                tipRt.anchorMin = new Vector2(_tipMin.x, 1); tipRt.anchorMax = new Vector2(_tipMax.x, 1); tipRt.anchoredPosition = new Vector2(0, -10);
                if (_grid == null)
                {
                    var go = UnityEngine.Object.Instantiate(tip.gameObject, bottom);
                    go.name = "HeroSkins keyboard";
                    _grid = go.GetComponent<TextMeshProUGUI>();
                    var rt = _grid.rectTransform;
                    rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.offsetMin = new Vector2(8, 8); rt.offsetMax = new Vector2(-8, -46);
                    _grid.enableAutoSizing = false; _grid.fontSize = 31; _grid.enableWordWrapping = false; _grid.richText = true;
                    _grid.alignment = TextAlignmentOptions.Center; _grid.color = Color.white;
                }
                _grid.gameObject.SetActive(true);
                var filter = _box.filterText; var tab = _box.transform.Find("Image/Top/presstab")?.GetComponent<TextMeshProUGUI>();
                if (filter != null) { _filterWas = filter.text; filter.text = "Search your songs"; }
                if (tab != null) { _tabWas = tab.text; tab.text = "SAY IT, OR SPELL IT WITH THE STRUM BAR"; }
                DrawPad();
            }
            catch (Exception e) { Plugin.L.LogWarning("On-screen keyboard: " + e.Message); _pad = false; try { _box.enabled = true; } catch { } }
        }

        /// <summary>Puts the box back as Clone Hero made it and closes it.</summary>
        static void ClosePad()
        {
            if (!_pad) return;
            _pad = false;
            try
            {
                var box = _box;
                if (_grid != null) _grid.gameObject.SetActive(false);
                var bottom = box.transform.Find("Image/Bottom")?.TryCast<RectTransform>();
                if (_back != null) _back.SetActive(false);
                if (bottom != null) bottom.sizeDelta = _bottomSize;
                var tipRt = box.pressEnterText.rectTransform;
                tipRt.anchorMin = _tipMin; tipRt.anchorMax = _tipMax; tipRt.anchoredPosition = _tipPos;
                var tab = box.transform.Find("Image/Top/presstab")?.GetComponent<TextMeshProUGUI>();
                if (box.filterText != null && _filterWas != null) box.filterText.text = _filterWas;
                if (tab != null && _tabWas != null) tab.text = _tabWas;
                box.gameObject.SetActive(false);
                box.enabled = true;
            }
            catch (Exception e) { Plugin.L.LogWarning("On-screen keyboard: " + e.Message); }
            Closed();
        }

        static void DrawPad()
        {
            if (_grid == null || _box == null) return;
            var st = _box.searchText;
            if (_typed.Length == 0) { st.text = Placeholder; st.color = new Color(0.5f, 0.5f, 0.5f, 1); }
            else { st.text = _typed + "_"; st.color = Color.yellow; }

            var sb = new StringBuilder("<mspace=0.74em>");
            for (int i = 0; i < KeySpace; i++)
            {
                Cell(sb, Letters[i].ToString(), i == _key);
                if (i % Cols == Cols - 1) sb.Append('\n');
            }
            Cell(sb, " SPACE ", _key == KeySpace); Cell(sb, "DELETE ", _key == KeyDelete); Cell(sb, " DONE  ", _key == KeyDone);
            sb.Append("</mspace>\n<size=54%>\n<color=#5CD65C>GREEN</color> pick    <color=#FF5A5A>RED</color> delete    <color=#FFD21E>YELLOW</color> space    <color=#FF9A3C>ORANGE</color> next row    <color=#5AA8FF>BLUE</color> listen</size>");
            _grid.text = sb.ToString();
        }

        static void Cell(StringBuilder sb, string label, bool on)
        {
            if (on) sb.Append("<color=#FFD21E>[").Append(label).Append("]</color>");
            else sb.Append("<color=#C8C8C8> ").Append(label).Append(" </color>");
        }

        /// <summary>Each frame: the placeholder line, and the keyboard's own housekeeping.</summary>
        static void TickPad()
        {
            if (_padPending)
            {
                // Enter makes Clone Hero close its box properly; Closed() then moves on to stage 2
                _padPending = false;
                if (_box != null && GameInFront()) { _padStage = 1; _padAsked = Time.unscaledTime; keybd_event(0x0D, 0, 0, UIntPtr.Zero); keybd_event(0x0D, 0, 2, UIntPtr.Zero); }
            }
            else if (_padStage == 1 && Time.unscaledTime - _padAsked > 0.6f) _padStage = 0;   // it didn't close: leave it as a typing box
            else if (_padStage == 2) OpenPad();
            if (_box == null) return;
            if (_pad)
            {
                bool shown = false; try { shown = _box.gameObject.activeInHierarchy; } catch { }
                if (!shown) { _pad = false; _padStage = 0; try { _box.enabled = true; if (_grid != null) _grid.gameObject.SetActive(false); if (_back != null) _back.SetActive(false); } catch { } Closed(); }
                return;
            }
            // Clone Hero's "Start typing..." line, whenever the box is empty
            try { var st = _box.searchText; if (_gameHint != null && st.text == _gameHint) st.text = Placeholder; } catch { }
        }

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    }
}
