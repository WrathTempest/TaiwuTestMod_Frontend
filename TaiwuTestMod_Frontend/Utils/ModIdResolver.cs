using Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace TaiwuTestMod_Frontend.Utils   // backend: TaiwuModTest_Backend.Utils
{
    internal static class ModIdResolver
    {
        // Set from each plugin's Initialize (see end of answer)
        public static Action<string> Log = s => { };

        // vanilla list size per item type, captured ONCE and never updated
        private static readonly Dictionary<string, int> VanillaCount = new Dictionary<string, int>();
        // "SpecialEffectItem:AegisImmortal" -> 1849
        private static readonly Dictionary<string, int> Allocated = new Dictionary<string, int>();
        private static readonly Dictionary<string, string> ResolvedJson = new Dictionary<string, string>();

        private static readonly Regex RefPattern =
            new Regex(@"^@(\w+Item):([\w\.\-]+)$", RegexOptions.Compiled);

        public static string GetJson(string itemTypeName)
        {
            string json;
            return ResolvedJson.TryGetValue(itemTypeName, out json) ? json : null;
        }

        public static int GetVanillaCount(string itemTypeName)
        {
            int n;
            return VanillaCount.TryGetValue(itemTypeName, out n) ? n : 0;
        }

        private static IList FindList(string itemTypeName)
        {
            foreach (var config in ConfigCollection.Items)
            {
                if (config == null) continue;
                Type t = config.GetType();
                if (t.Name + "Item" != itemTypeName) continue;
                var f = t.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);
                return f?.GetValue(config) as IList;
            }
            return null;
        }

        public static void Prepare(string folder)
        {
            Allocated.Clear();
            ResolvedJson.Clear();

            if (!Directory.Exists(folder)) return;

            // Read every file
            var raw = new Dictionary<string, JArray>();
            foreach (var file in Directory.GetFiles(folder, "*.json")
                                          .OrderBy(f => f, StringComparer.Ordinal))
            {
                try { raw[Path.GetFileNameWithoutExtension(file)] = JArray.Parse(File.ReadAllText(file)); }
                catch (Exception ex) { Log($"[ModId] Failed to parse {file}: {ex.Message}"); }
            }

            // PASS 1: allocate IDs for every entry with a string TemplateId
            foreach (var kv in raw)
            {
                IList list = FindList(kv.Key);
                if (list == null) continue;

                if (!VanillaCount.ContainsKey(kv.Key))
                    VanillaCount[kv.Key] = list.Count;   // first sighting = vanilla

                int next = 0;
                foreach (JObject entry in kv.Value.OfType<JObject>().ToList())
                {
                    JToken idTok = entry["TemplateId"];
                    if (idTok == null || idTok.Type != JTokenType.String) continue;

                    string full = kv.Key + ":" + (string)idTok;
                    if (Allocated.ContainsKey(full))
                    {
                        Log($"[ModId] Duplicate key {full}, entry dropped");
                        entry.Remove();
                        continue;
                    }

                    int id = VanillaCount[kv.Key] + next++;
                    Allocated[full] = id;
                    entry["TemplateId"] = id;
                }
            }

            // PASS 2: resolve @Type:Key references anywhere in the JSON
            foreach (var arr in raw.Values)
            {
                var strings = arr.Descendants().OfType<JValue>()
                                 .Where(v => v.Type == JTokenType.String).ToList();
                foreach (var v in strings)
                {
                    var m = RefPattern.Match((string)v.Value);
                    if (!m.Success) continue;

                    int id;
                    string full = m.Groups[1].Value + ":" + m.Groups[2].Value;
                    if (!Allocated.TryGetValue(full, out id))
                    {
                        Log($"[ModId] Unresolved reference {full}, using -1");
                        id = -1;
                    }
                    v.Replace(new JValue(id));
                }
            }

            foreach (var kv in raw)
                ResolvedJson[kv.Key] = kv.Value.ToString(Formatting.None);

            foreach (var a in Allocated)   // compare this log between frontend and backend
                Log($"[ModId] {a.Key} => {a.Value}");
        }
    }
}