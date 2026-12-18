using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HarmonyLib;
using Filter = SongSelectSearch.EnumNPrivateSealedvaSoArAlChPlGe8vSoUnique;
using SongLists = ObjectPublicAbstractSealedLi1SoDi2ObInLi1SoUnique;

namespace HeroSkins
{
    /// <summary>
    /// Voice search for the song list. When Clone Hero's own search box opens, the microphone listens for a few
    /// seconds: "sort by artist", or the name of an artist, song, album or genre from the library. Typing still
    /// works as before. The listening is done by Windows' own speech recognition in a small hidden helper
    /// (voice-listen.ps1), which only knows the names in the song library and only opens the microphone when asked.
    /// </summary>
    internal static partial class Voice
    {
        const string Hint = "Listening...  you can also say \"sort by artist\"";

        static SongSelectSearch _box;            // the open search box, or null
        static string _boxHint;                  // the box's own "Press ENTER to search" line
        static Process _helper;
        static bool _ready, _failed;
        static string _why = "";
        static readonly ConcurrentQueue<string> _lines = new();
        static readonly List<string> _keys = new();   // what each phrase stands for (the helper answers with an index)
        static readonly Dictionary<string, string> _songOf = new(StringComparer.OrdinalIgnoreCase);   // "album|Name" -> one of its songs
        static readonly List<string> _someSongs = new();   // a few song names, for Nudge
        static int _songCount = -1, _listenId, _waitingId = -1;
        static bool _wantListen;
        static int _tries;                       // listens since the box opened: one retry, then it is left to typing
        static string _textAtListen;             // what the box showed when listening began (its "Start typing..." line)
        static float _nextCheck, _closeAt = -1;

        public static void Init(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(SongSelectSearch), "OnEnable"), postfix: new HarmonyMethod(typeof(Voice), nameof(Opened)));
                h.Patch(AccessTools.Method(typeof(SongSelectSearch), "OnDisable"), postfix: new HarmonyMethod(typeof(Voice), nameof(Closed)));
                InitPad(h);
                Plugin.L.LogInfo("Voice search: hooked");
                Unduck();   // in case the game was closed mid-listen last time
            }
            catch (Exception e) { Plugin.L.LogWarning($"Voice search: could not hook - {e.Message}"); }
        }

        static void Opened(SongSelectSearch __instance)
        {
            try
            {
                if (_pad || _padStage != 0) return;
                _box = __instance; _closeAt = -1; _waitingId = -1; _tries = 0;
                // the box opens empty, showing Clone Hero's own "Start typing..." line
                try { var st = _box.searchText; if (Math.Abs(st.color.r - 0.5f) < 0.05f && Math.Abs(st.color.g - 0.5f) < 0.05f && st.text != Placeholder) _gameHint = st.text; } catch { }
                if (Plugin.SearchWith.Value == Plugin.SearchKeyboard) { _padPending = true; return; }   // the keyboard takes over; no microphone
                var line = _box.pressEnterText;
                if (line != null && _boxHint == null) _boxHint = line.text;
                if (Plugin.SearchWith.Value != Plugin.SearchVoice) { if (line != null && _boxHint != null) line.text = _boxHint; return; }
                if (_failed) { Say("Voice search isn't available (" + _why + ")."); return; }
                EnsureHelper();
                _wantListen = true;
                Say(_ready ? Hint : "Voice search is getting ready...  you can type meanwhile");
            }
            catch (Exception e) { Plugin.L.LogWarning("Voice search: " + e.Message); }
        }

        static void Closed() { if (_pad) return; if (_padStage == 1 && _box != null) { _padStage = 2; return; } _padPending = false; _padStage = 0; Unduck(); _box = null; _wantListen = false; _waitingId = -1; _closeAt = -1; }

        static void Say(string text) { try { var t = _box != null ? _box.pressEnterText : null; if (t != null) t.text = text; } catch { } }

        /// <summary>Called every frame from the mod's driver.</summary>
        public static void Tick()
        {
            try
            {
                while (_lines.TryDequeue(out var line)) Handle(line);
                TickPad();
                float now = UnityEngine.Time.unscaledTime;
                if (_box != null && _wantListen && _ready)
                {
                    _wantListen = false;
                    _waitingId = ++_listenId; _tries++;
                    Send("listen " + _waitingId);
                    Duck();
                    try { _textAtListen = _box.searchText.text; } catch { _textAtListen = null; }
                    if (_tries == 1) Say(Hint);
                }
                if (_closeAt > 0 && now >= _closeAt)
                {
                    _closeAt = -1;
                    if (_pad) ClosePad();
                    else if (_box != null && GameInFront()) { keybd_event(0x0D, 0, 0, UIntPtr.Zero); keybd_event(0x0D, 0, 2, UIntPtr.Zero); }   // Enter closes the box, as it does when typing
                }
                if (now < _nextCheck) return;
                _nextCheck = now + 1f;
                // for trying it without a microphone: a file with "artist|Metallica" or "sort|Genre"
                var test = Path.Combine(BepInEx.Paths.BepInExRootPath, "HeroSkins-voice-test.txt");
                if (_box != null && File.Exists(test)) { var p = File.ReadAllText(test).Trim().Split('|'); File.Delete(test); if (p.Length == 2) Apply(p[0], p[1]); }
            }
            catch (Exception e) { Plugin.L.LogWarning("Voice search: " + e.Message); }
        }

        static void Handle(string line)
        {
            var p = line.Split('|');
            if (p[0] == "ready") { _ready = true; Plugin.L.LogInfo($"Voice search: ready, {(p.Length > 1 ? p[1] : "?")} names"); }
            else if (p[0] == "error") { _why = p.Length > 1 ? p[1] : "error"; Plugin.L.LogWarning("Voice search: " + _why); if (!_ready) { _failed = true; Say("Voice search isn't available (" + _why + "). Type instead."); } }
            else if (p[0] == "gone") { _helper = null; _ready = false; Unduck(); }
            else if ((p[0] == "R" || p[0] == "N") && p.Length > 1 && int.TryParse(p[1], out int id) && id == _waitingId && _box != null)
            {
                _waitingId = -1;
                Unduck();
                bool typed = false; try { typed = !_pad && _box.searchText.text != _textAtListen; } catch { }
                if (typed) { Say(_boxHint ?? ""); return; }   // they started typing: leave them to it
                float conf = p.Length > 2 && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? c : 0;
                Plugin.L.LogInfo("Voice search: " + line);
                // a short name is easy to mistake a noise for: it has to be heard clearly
                bool shortName = p.Length >= 5 && p[3] != "sort" && int.TryParse(p[4], out int si) && si >= 0 && si < _keys.Count && _keys[si].Length < 6;
                if (p[0] == "N" && p.Length > 2 && int.TryParse(p[2], out int loud) && (loud <= 2 || (p.Length > 3 && p[3] == "NoSignal")))
                {
                    // not a word problem: Windows got no sound at all
                    Say("No sound from the microphone. Is it muted or turned down in Windows?");
                    return;
                }
                if (p[0] == "N" || p.Length < 5 || conf < (shortName ? 0.93f : 0.75f))
                {
                    if (_tries < 2) { _wantListen = true; Say("Didn't catch that.  Listening again..."); }
                    else Say("Didn't catch that. You can type it instead.");
                    return;
                }
                string key = p[4];
                if (p[3] != "sort") { if (!int.TryParse(key, out int i) || i < 0 || i >= _keys.Count) return; key = _keys[i]; }
                Plugin.L.LogInfo($"Voice search: heard {p[3]} '{key}' ({conf:0.00})");
                Apply(p[3], key);
            }
        }

        /// <summary>Does what was said: sorts the list, and for a name jumps to it with Clone Hero's own search.</summary>
        static void Apply(string kind, string text)
        {
            if (_box == null) return;
            Plugin.L.LogInfo($"Voice search: apply {kind} '{text}' (sort now '{Try(() => SongLists.prop_String_0)}' / '{Try(() => SongLists.prop_String_1)}')");
            if (kind == "sort")
            {
                // the list is only drawn again when the selection moves, so move away and back to the selected song
                string here = Try(() => _box.songSelect.currentSong.Name_StrippedTags);
                if (!Sort(text)) { Say("Clone Hero has no \"" + text + "\" sort"); return; }
                Nudge(here);
                if (!string.IsNullOrEmpty(here)) Jump(Filter.Song, here);
                Say("Sorted by " + text);
                _closeAt = UnityEngine.Time.unscaledTime + 0.6f;
                return;
            }
            Filter f;
            switch (kind)
            {
                case "artist": Sort("Artist"); f = Filter.Artist; break;
                case "album": Sort("Album"); f = Filter.Album; break;
                case "genre": Sort("Genre"); f = Filter.Genre; break;
                case "song": f = Filter.Song; break;
                default: return;
            }
            Nudge(Try(() => _box.songSelect.currentSong.Name_StrippedTags));
            Jump(f, text);
            // Clone Hero's own search doesn't find every album or genre: then go to one of its songs instead
            if (kind != "song" && !Landed(kind, text) && _songOf.TryGetValue(kind + "|" + text, out var song)) { Jump(Filter.Song, song); Plugin.L.LogInfo($"Voice search: went by the song '{song}'"); }
            Say("Heard: " + text);
            _closeAt = UnityEngine.Time.unscaledTime + 0.9f;
        }

        /// <summary>Clone Hero's "jump to the first match", the same as after a typed letter. It also draws the list again.</summary>
        static void Jump(Filter by, string text)
        {
            SongSelectSearch.field_Private_Static_EnumNPrivateSealedvaSoArAlChPlGe8vSoUnique_0 = by;
            _box.searchText.text = text;
            _box.Method_Private_Void_1();
            if (_pad) DrawPad();
        }

        /// <summary>Selects some other song, so that the jump that follows always moves the selection (and so draws the list).</summary>
        static void Nudge(string current)
        {
            foreach (var s in _someSongs)
                if (!string.Equals(s, current, StringComparison.OrdinalIgnoreCase)) { Jump(Filter.Song, s); return; }
        }

        /// <summary>Whether the selected song now belongs to what was asked for.</summary>
        static bool Landed(string kind, string text)
        {
            var s = Try2(() => _box.songSelect.currentSong);
            if (s == null) return false;
            string got = kind == "artist" ? Try(() => s.Artist_StrippedTags) : kind == "album" ? Try(() => s.Album_StrippedTags) : Try(() => s.Genre_StrippedTags);
            return string.Equals(got?.Trim(), text, StringComparison.OrdinalIgnoreCase);
        }
        static SongEntry Try2(Func<SongEntry> f) { try { return f(); } catch { return null; } }

        static bool Sort(string name)
        {
            var names = SongLists.field_Public_Static_Il2CppStringArray_0;
            bool known = false;
            if (names != null) for (int i = 0; i < names.Length; i++) if (names[i] == name) { known = true; break; }
            if (!known) { Plugin.L.LogWarning($"Voice search: Clone Hero has no sort called '{name}'"); return false; }
            SongLists.Method_Public_Static_Void_String_0(name);
            string now = Try(() => SongLists.prop_String_0);
                        return now == null || now == name;
        }

        // ---- the helper ----------------------------------------------------------------------------------------------

        static string Dir => Path.Combine(BepInEx.Paths.PluginPath, "HeroSkins");
        static string PhraseFile => Path.Combine(Dir, "voice-phrases.txt");

        static void EnsureHelper()
        {
            bool fresh = WritePhrases();
            if (_helper != null && !_helper.HasExited) { if (fresh) { _ready = false; Send("load"); } return; }
            try
            {
                var script = Path.Combine(Dir, "voice-listen.ps1");
                using (var st = typeof(Voice).Assembly.GetManifestResourceStream("voice-listen.ps1"))
                {
                    if (st == null) throw new Exception("the listener is missing from the mod");
                    using var ms = new MemoryStream(); st.CopyTo(ms);
                    var bytes = ms.ToArray();
                    if (!File.Exists(script) || !File.ReadAllBytes(script).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(script, bytes);
                }
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Phrases \"{PhraseFile}\" -ParentId {Environment.ProcessId}")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
                var p = Process.Start(psi);
                _helper = p; _ready = false;
                new Thread(() =>
                {
                    try { string l; while ((l = p.StandardOutput.ReadLine()) != null) _lines.Enqueue(l.Trim()); } catch { }
                    _lines.Enqueue("gone");
                }) { IsBackground = true, Name = "HeroSkins voice" }.Start();
            }
            catch (Exception e) { _failed = true; _why = e.Message; Plugin.L.LogWarning("Voice search: could not start the listener - " + e.Message); }
        }

        static void Send(string line) { try { _helper.StandardInput.WriteLine(line); _helper.StandardInput.Flush(); } catch { } }

        /// <summary>Writes the library's names for the listener. True when they changed since last time.</summary>
        static bool WritePhrases()
        {
            var sections = SongLists.field_Public_Static_List_1_ObjectPublicStLi1SoBoInStInInUnique_0;
            if (sections == null) return false;
            int total = 0;
            for (int i = 0; i < sections.Count; i++) total += sections[i].field_Public_List_1_SongEntry_0?.Count ?? 0;
            if (total == _songCount || total == 0) return false;
            _songCount = total;
            _songOf.Clear(); _someSongs.Clear();

            var kinds = new[] { "artist", "song", "album", "genre" };
            var found = new Dictionary<string, string>[] { new(), new(), new(), new() };   // spoken form -> real name, per kind
            for (int i = 0; i < sections.Count; i++)
            {
                var songs = sections[i].field_Public_List_1_SongEntry_0;
                if (songs == null) continue;
                for (int k = 0; k < songs.Count; k++)
                {
                    var s = songs[k];
                    if (s == null) continue;
                    string title = Try(() => s.Name_StrippedTags);
                    if (_someSongs.Count < 3 && !string.IsNullOrWhiteSpace(title) && !_someSongs.Contains(title)) _someSongs.Add(title);
                    Note(found[0], Try(() => s.Artist_StrippedTags), "artist", title); Note(found[1], title, null, null);
                    Note(found[2], Try(() => s.Album_StrippedTags), "album", title); Note(found[3], Try(() => s.Genre_StrippedTags), "genre", title);
                }
            }
            _keys.Clear();
            var taken = new HashSet<string>();
            var sb = new StringBuilder();
            for (int kind = 0; kind < kinds.Length; kind++)
                foreach (var kv in found[kind])
                {
                    if (!taken.Add(kv.Key)) continue;   // the same words already stand for something earlier (an artist beats an album)
                    sb.Append(kinds[kind]).Append('\t').Append(_keys.Count).Append('\t').Append(kv.Key).Append('\n');
                    _keys.Add(kv.Value);
                }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PhraseFile, sb.ToString(), new UTF8Encoding(false));
            Plugin.L.LogInfo($"Voice search: {_keys.Count} names from {total} songs");
            return true;
        }

        static string Try(Func<string> f) { try { return f(); } catch { return null; } }

        static void Note(Dictionary<string, string> d, string name, string kind, string song)
        {
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Unknown ", StringComparison.OrdinalIgnoreCase)) return;
            if (kind != null && !string.IsNullOrWhiteSpace(song)) _songOf.TryAdd(kind + "|" + name.Trim(), song);
            var spoken = Spoken(name);
            if (spoken.Length < 2 || d.ContainsKey(spoken)) return;
            d[spoken] = name.Trim();
        }

        /// <summary>A name as it would be said: no accents, brackets or punctuation ("(Don't Fear) The Reaper" -> "don't fear the reaper").</summary>
        static string Spoken(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c == '&') sb.Append(" and ");
                else if (c < 128 && (char.IsLetterOrDigit(c) || c == '\'')) sb.Append(char.ToLowerInvariant(c));
                else sb.Append(' ');
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        // ---- quiet while listening -----------------------------------------------------------------------------------

        static string VolumeNote => Path.Combine(Dir, "voice-volume.txt");   // the game's volume before it was turned down

        /// <summary>Turns the game's own sound down while the microphone listens, so the song preview isn't heard as words.</summary>
        static void Duck()
        {
            try
            {
                if (File.Exists(VolumeNote) || waveOutGetVolume(IntPtr.Zero, out uint v) != 0) return;
                File.WriteAllText(VolumeNote, v.ToString());
                uint l = (v & 0xFFFF) / 12, r = (v >> 16) / 12;
                waveOutSetVolume(IntPtr.Zero, l | (r << 16));
            }
            catch { }
        }

        static void Unduck()
        {
            try
            {
                if (!File.Exists(VolumeNote)) return;
                if (uint.TryParse(File.ReadAllText(VolumeNote), out uint v)) waveOutSetVolume(IntPtr.Zero, v);
                File.Delete(VolumeNote);
            }
            catch { }
        }

        [DllImport("winmm.dll")] static extern int waveOutGetVolume(IntPtr dev, out uint volume);
        [DllImport("winmm.dll")] static extern int waveOutSetVolume(IntPtr dev, uint volume);

        static bool GameInFront()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)Environment.ProcessId;
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    }
}
