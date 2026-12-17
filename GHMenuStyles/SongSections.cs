using System;
using HarmonyLib;
using Section = ObjectPublicStLi1SoBoInStInInUnique;            // one song-list section: name, songs, collapsed flag, counts
using SongLists = ObjectPublicAbstractSealedLi1SoDi2ObInLi1SoUnique; // Clone Hero's static song library / sorter

namespace GHMenuStyles
{
    /// <summary>
    /// "Flat song list": Clone Hero groups the song list into sections (by letter, artist, genre...) that can be
    /// collapsed. With Plugin.FlatList on, every time it builds the sections we open them all and the collapse
    /// toggle is ignored; with Plugin.OneSection also on, they are folded into one "All Songs" section instead.
    /// Clone Hero's names are obfuscated, so the methods are looked up by signature; if they are not found the
    /// feature switches itself off and says so in the log.
    /// </summary>
    internal static class SongSections
    {
        static bool _logged;

        public static void Init(Harmony h)
        {
            try
            {
                var group = AccessTools.Method(typeof(SongLists), "Method_Private_Static_Void_Func_2_SongEntry_String_Func_2_SongEntry_String_Boolean_0");
                var toggle = AccessTools.Method(typeof(SongLists), "Method_Public_Static_Void_ObjectPublicStLi1SoBoInStInInUnique_0");
                if (group == null) { Plugin.L.LogWarning("Flat song list: section builder not found (Clone Hero changed?) - off"); return; }
                h.Patch(group, postfix: new HarmonyMethod(typeof(SongSections), nameof(AfterGroup)));
                if (toggle != null) h.Patch(toggle, prefix: new HarmonyMethod(typeof(SongSections), nameof(BeforeToggle)));
                Plugin.L.LogInfo($"Flat song list: hooked (toggle hook {(toggle != null ? "on" : "not found")})");
            }
            catch (Exception e) { Plugin.L.LogWarning($"Flat song list: could not hook - {e.Message}"); }
        }

        static void AfterGroup()
        {
            try
            {
                var list = SongLists.field_Public_Static_List_1_ObjectPublicStLi1SoBoInStInInUnique_0;
                if (list == null) return;
                if (!_logged)
                {
                    _logged = true;
                    Plugin.L.LogInfo($"Flat song list: Clone Hero made {list.Count} sections");
                    for (int i = 0; i < list.Count && i < 4; i++)
                    {
                        var s = list[i];
                        Plugin.L.LogInfo($"  section '{s.field_Private_String_0}' songs={s.field_Public_List_1_SongEntry_0?.Count} flag={s.field_Public_Boolean_0} int={s.field_Private_Int32_0} p0={Safe(() => s.prop_Int32_0)} p1={Safe(() => s.prop_Int32_1)} name={Safe(() => s.prop_String_0)}");
                    }
                }
                if (!Plugin.FlatList.Value || list.Count == 0) return;

                if (!Plugin.OneSection.Value)
                {
                    // keep Clone Hero's sections and headings, but every one open
                    for (int i = 0; i < list.Count; i++) list[i].field_Public_Boolean_0 = false;
                    return;
                }

                var first = list[0];
                var all = first.field_Public_List_1_SongEntry_0;
                if (all == null) return;
                for (int i = 1; i < list.Count; i++)
                {
                    var songs = list[i].field_Public_List_1_SongEntry_0;
                    if (songs == null) continue;
                    for (int k = 0; k < songs.Count; k++) all.Add(songs[k]);
                }
                if (list.Count > 1) list.RemoveRange(1, list.Count - 1);
                first.field_Public_Boolean_0 = false;
                first.field_Private_String_0 = "All Songs";
            }
            catch (Exception e) { Plugin.L.LogWarning($"Flat song list: {e.Message}"); }
        }

        static bool _reopening;
        static float _nextCheck;
        static int _reopened;

        /// <summary>Called every frame: Clone Hero can collapse sections without the toggle (e.g. the section-list
        /// jump), so a few times a second any collapsed section is opened again through Clone Hero's own toggle,
        /// which also rebuilds the visible list.</summary>
        public static void Enforce()
        {
            if (!Plugin.FlatList.Value || Plugin.OneSection.Value) return;
            float now = UnityEngine.Time.unscaledTime;
            if (now < _nextCheck) return;
            _nextCheck = now + 0.25f;
            try
            {
                var list = SongLists.field_Public_Static_List_1_ObjectPublicStLi1SoBoInStInInUnique_0;
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    if (s == null || !s.field_Public_Boolean_0) continue;
                    _reopening = true;
                    try { SongLists.Method_Public_Static_Void_ObjectPublicStLi1SoBoInStInInUnique_0(s); }
                    finally { _reopening = false; }
                    if (s.field_Public_Boolean_0) s.field_Public_Boolean_0 = false;   // toggle didn't flip it: force
                    if (_reopened++ < 5) Plugin.L.LogInfo($"Flat song list: reopened section '{s.field_Private_String_0}'");
                }
            }
            catch (Exception e) { if (_reopened++ < 5) Plugin.L.LogWarning($"Flat song list: reopen failed - {e.Message}"); }
        }

        // sections stay open: ignore collapsing while the flat list is on
        static bool BeforeToggle(Section __0)
        {
            if (_reopening || !Plugin.FlatList.Value) return true;
            if (!Plugin.OneSection.Value && __0 != null && __0.field_Public_Boolean_0) return true;   // opening is fine
            Plugin.L.LogInfo("Flat song list: collapse ignored");
            return false;
        }

        static string Safe(Func<object> f) { try { return f()?.ToString(); } catch (Exception e) { return "!" + e.GetType().Name; } }
    }
}
