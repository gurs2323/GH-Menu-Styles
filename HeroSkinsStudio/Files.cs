using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HeroSkinsStudio
{
    /// <summary>One style folder: style.json (kept as a JSON tree so fields the app doesn't know survive) + logo.png.</summary>
    sealed class StyleDoc
    {
        public string Folder, Id;
        public JsonObject Json;
        public bool Dirty;
        public string JsonPath => Path.Combine(Folder, "style.json");
        public string LogoPath => Path.Combine(Folder, "logo.png");
        public string Name => Json?["Name"]?.GetValue<string>() ?? Id;
        public string Era => Json?["Era"]?.GetValue<string>() ?? "";

        static readonly JsonSerializerOptions Out = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        static readonly JsonDocumentOptions In = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        public static List<StyleDoc> LoadAll()
        {
            var list = new List<StyleDoc>();
            if (!Directory.Exists(Paths.Styles)) return list;
            foreach (var dir in Directory.GetDirectories(Paths.Styles))
            {
                if (!File.Exists(Path.Combine(dir, "style.json"))) continue;
                var d = new StyleDoc { Folder = dir, Id = Path.GetFileName(dir) };
                d.Reload();
                list.Add(d);
            }
            // only the themes the mod shows (ShownStyles in its cfg, default GH3, GH Live, RB4), in that order
            var shown = ShownStyles();
            if (shown.Length > 0)
            {
                var only = list.Where(d => shown.Contains(d.Id, StringComparer.OrdinalIgnoreCase))
                               .OrderBy(d => Array.FindIndex(shown, x => string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase))).ToList();
                if (only.Count > 0) return only;
            }
            // the mod's own order: Guitar Hero games by release, then Rock Band
            string[] order = { "gh1", "gh2", "gh80s", "gh3", "ghaero", "gharcade", "ghwt", "ghmet", "ghsmash", "gh5", "bh", "ghwor", "ghlive", "rb1", "rb2", "rb3", "rb4" };
            return list.OrderBy(d => { int i = Array.IndexOf(order, d.Id); return i < 0 ? 99 : i; }).ThenBy(d => d.Id).ToList();
        }

        /// <summary>The mod's ShownStyles setting: "gh3, ghlive, rb4" unless the cfg says otherwise; empty = every style.</summary>
        public static string[] ShownStyles()
        {
            string value = "gh3, ghlive, rb4";
            try
            {
                if (File.Exists(Paths.ModConfig))
                    foreach (var line in File.ReadAllLines(Paths.ModConfig))
                    {
                        var l = line.Trim();
                        if (!l.StartsWith("ShownStyles", StringComparison.OrdinalIgnoreCase)) continue;
                        int eq = l.IndexOf('=');
                        if (eq > 0) { value = l.Substring(eq + 1).Trim(); break; }
                    }
            }
            catch { }
            return value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        }

        public void Reload()
        {
            Json = JsonNode.Parse(File.ReadAllText(JsonPath), documentOptions: In) as JsonObject ?? new JsonObject();
            Dirty = false;
        }

        public void Save()
        {
            File.WriteAllText(JsonPath, Json.ToJsonString(Out), new UTF8Encoding(false));
            Dirty = false;
            Paths.PokeMod();
        }

        public JsonObject Obj(string key)
        {
            if (Json[key] is JsonObject o) return o;
            o = new JsonObject(); Json[key] = o; return o;
        }
    }

    /// <summary>A BepInEx .cfg file: sections, entries with their description / type / default, rewritten in place.</summary>
    sealed class CfgFile
    {
        public sealed class Entry
        {
            public string Section, Key, Value, Description, Type, Default;
            public List<string> Acceptable = new();
            public int Line;
        }

        public readonly string PathName;
        public List<string> Lines = new();
        public List<Entry> Entries = new();

        public CfgFile(string path) { PathName = path; Load(); }

        public void Load()
        {
            Lines = File.Exists(PathName) ? File.ReadAllLines(PathName).ToList() : new List<string>();
            Entries.Clear();
            string section = "", desc = null, type = null, def = null; var acc = new List<string>();
            for (int i = 0; i < Lines.Count; i++)
            {
                var l = Lines[i].Trim();
                if (l.StartsWith("[") && l.EndsWith("]")) { section = l.Trim('[', ']'); desc = type = def = null; acc = new(); continue; }
                if (l.StartsWith("## ")) { desc = desc == null ? l[3..] : desc + " " + l[3..]; continue; }
                if (l.StartsWith("# Setting type:")) { type = l["# Setting type:".Length..].Trim(); continue; }
                if (l.StartsWith("# Default value:")) { def = l["# Default value:".Length..].Trim(); continue; }
                if (l.StartsWith("# Acceptable values:")) { acc = l["# Acceptable values:".Length..].Split(',').Select(x => x.Trim()).ToList(); continue; }
                if (l.StartsWith("#") || l.Length == 0) continue;
                int eq = l.IndexOf('=');
                if (eq <= 0) continue;
                Entries.Add(new Entry { Section = section, Key = l[..eq].Trim(), Value = l[(eq + 1)..].Trim(), Description = desc, Type = type, Default = def, Acceptable = acc, Line = i });
                desc = type = def = null; acc = new();
            }
        }

        public Entry Get(string section, string key) => Entries.FirstOrDefault(e => e.Section == section && e.Key == key);

        public void Set(Entry e, string value)
        {
            e.Value = value;
            Lines[e.Line] = $"{e.Key} = {value}";
        }

        public void Save() => File.WriteAllLines(PathName, Lines, new UTF8Encoding(false));
    }
}
