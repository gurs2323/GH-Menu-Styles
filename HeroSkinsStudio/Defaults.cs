using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HeroSkins;

namespace HeroSkinsStudio
{
    /// <summary>What the mod actually uses for a style: a style.json that leaves something out gets the mod's
    /// built-in choice (StyleDef.cs is shared with the mod, so these rules stay in step with it).</summary>
    static class Defaults
    {
        static readonly Dictionary<string, StyleDef> BuiltIn = StyleDef.BuiltIn().ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        static readonly JsonSerializerOptions Opt = new() { IncludeFields = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        static StyleDef B(StyleDoc d) => BuiltIn.TryGetValue(d.Id, out var b) ? b : null;

        /// <summary>The GHLarp theme the mod will switch to; "" = it leaves GHLarp alone.</summary>
        public static string Theme(StyleDoc d, out bool fromBuiltIn)
        {
            var theme = d.Json["GHLarpTheme"]?.GetValue<string>();
            bool locked = d.Json["GHLarpThemeLocked"]?.GetValue<bool>() ?? false;
            var b = B(d);
            fromBuiltIn = theme == null || (!locked && b != null && StyleDef.OldFamilyThemes.Contains(theme));
            return fromBuiltIn ? b?.GHLarpTheme ?? theme ?? "" : theme;
        }

        public static void SetTheme(StyleDoc d, string theme)
        {
            d.Json["GHLarpTheme"] = theme ?? "";
            d.Json["GHLarpThemeLocked"] = true;
        }

        /// <summary>The GHLarp HUD switches the mod writes (a missing part = left as set in GHLarp).</summary>
        public static JsonObject Hud(StyleDoc d, out bool fromBuiltIn)
        {
            fromBuiltIn = d.Json["GHLarpHud"] is not JsonObject;
            if (!fromBuiltIn) return (JsonObject)d.Json["GHLarpHud"];
            var h = B(d)?.GHLarpHud;
            return h == null ? new JsonObject() : JsonNode.Parse(JsonSerializer.Serialize(h, Opt)) as JsonObject;
        }

        /// <summary>Makes the effective HUD the file's own, so editing one part keeps the others as they were.</summary>
        public static JsonObject OwnHud(StyleDoc d)
        {
            if (d.Json["GHLarpHud"] is JsonObject o) return o;
            o = Hud(d, out _);
            d.Json["GHLarpHud"] = o;
            return o;
        }

        /// <summary>The song list look the mod uses (a file without "Page" and with no colours set gets the
        /// style's built-in look).</summary>
        public static JsonObject List(StyleDoc d)
        {
            var list = d.Json["List"] as JsonObject ?? new JsonObject();
            if (list["Page"] != null) return list;
            string[] colours = { "Row", "Header", "Selected", "Text", "HeaderText", "SelectedText" };
            bool unset = colours.All(k => string.IsNullOrEmpty(list[k]?.GetValue<string>()));
            var look = ListDef.BuiltInLook(d.Id);
            if (look != null && unset) return JsonNode.Parse(JsonSerializer.Serialize(look, Opt)) as JsonObject;
            if (look == null) return list;
            var copy = JsonNode.Parse(list.ToJsonString()) as JsonObject;
            copy["Page"] = look.Page; copy["PageColor"] = look.PageColor; copy["LineColor"] = look.LineColor; copy["MarginColor"] = look.MarginColor;
            return copy;
        }
    }
}
