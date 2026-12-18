using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace HeroSkinsStudio
{
    /// <summary>Two comforts for playing on a TV: Studio opens with the game, and a laptop keeps running with its
    /// lid closed while the game is open. Windows' own lid setting is put back when the game closes.</summary>
    static class WhilePlaying
    {
        public static bool OpenWithGame => Library.Prefs().GetValueOrDefault("openWithGame") == "1";
        public static bool KeepLidAwake => Library.Prefs().GetValueOrDefault("lidAwake") == "1";

        /// <summary>The note the mod reads when the game starts: where Studio is. No note, no start.</summary>
        static string Note => Path.Combine(Paths.Game, "BepInEx", "config", "heroskins-studio.txt");

        public static void SetOpenWithGame(bool on) { Library.SavePref("openWithGame", on ? "1" : "0"); WriteNote(); }
        public static void SetKeepLidAwake(bool on) { Library.SavePref("lidAwake", on ? "1" : "0"); Tick(); }

        /// <summary>Keeps the note in step with the option (Studio may have been moved since last time).</summary>
        public static void WriteNote()
        {
            try
            {
                if (!Setup.GameFound || !Directory.Exists(Path.GetDirectoryName(Note))) return;
                if (OpenWithGame) File.WriteAllText(Note, Environment.ProcessPath);
                else if (File.Exists(Note)) File.Delete(Note);
            }
            catch { }
        }

        // ---- the lid ---------------------------------------------------------------------------------------------

        static string Before => Path.Combine(Paths.Cache, "lid-before.txt");   // "<power plan> <what closing the lid did>"
        public static bool LidChanged => File.Exists(Before);

        /// <summary>Called every couple of seconds, and when Studio closes (closing: true).</summary>
        public static void Tick(bool closing = false)
        {
            try
            {
                bool want = !closing && KeepLidAwake && Setup.GameRunning;
                if (want && !LidChanged)
                {
                    var plan = ActivePlan();
                    if (PowerReadACValueIndex(IntPtr.Zero, ref plan, ref Buttons, ref LidAction, out uint was) != 0 || was == 0) return;   // already "do nothing"
                    File.WriteAllText(Before, plan + " " + was);
                    Write(plan, 0);
                }
                else if (!want && LidChanged)
                {
                    var p = File.ReadAllText(Before).Split(' ');
                    var plan = Guid.Parse(p[0]); uint was = uint.Parse(p[1]);
                    // only undo our own change: if it was changed again by hand in the meantime, that stays
                    if (PowerReadACValueIndex(IntPtr.Zero, ref plan, ref Buttons, ref LidAction, out uint now) == 0 && now == 0) Write(plan, was);
                    File.Delete(Before);
                }
            }
            catch { }
        }

        static void Write(Guid plan, uint value)
        {
            PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref Buttons, ref LidAction, value);
            var active = ActivePlan();
            PowerSetActiveScheme(IntPtr.Zero, ref active);   // makes Windows take the new value now
        }

        static Guid ActivePlan()
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) throw new Exception("no power plan");
            try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
        }

        static Guid Buttons = new("4f971e89-eebd-4455-a8de-9e59040e7347"), LidAction = new("5ca83367-6e45-459f-a27b-476b1d01c936");
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }
}
