using Config;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace TaiwuTestMod_Frontend.Utils
{
    public static class DataFileHandler
    {
        private static readonly JsonSerializerSettings DumpSettings =
        new JsonSerializerSettings
        {
            ContractResolver = new ConfigContractResolver(),
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Formatting = Formatting.Indented
        };
        private static string pluginDir = TaiwuTestMod_FrontendPlugin.pluginDir;
        public static string FolderName = "ModConfig";

        private static string BasePath => TaiwuTestMod_FrontendPlugin.pluginDir;

        private static string FullFolderPath => Path.Combine(BasePath, FolderName);

        public static List<T> GetList<T>(Dictionary<string, object> dict)
        {
            if (dict.TryGetValue(typeof(T).Name, out var obj))
                return obj as List<T>;

            return new List<T>();
        }

        // CHANGED: takes the whole list so the base can be chosen per entry
        public static List<object> CreateObjectsFromJson(Type itemType, System.Collections.IList list, string json)
        {
            var result = new List<object>();

            try
            {
                var rawList = JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(json);

                if (rawList == null)
                    return result;

                int vanillaCount = ModIdResolver.GetVanillaCount(itemType.Name);

                foreach (var dict in rawList)
                {
                    object baseItem = null;
                    object tok;

                    if (dict.TryGetValue("$Base", out tok) && tok != null)
                    {
                        // explicit base: clone that vanilla entry
                        int baseId = Convert.ToInt32(tok);
                        if (baseId >= 0 && baseId < vanillaCount)
                            baseItem = list[baseId];
                    }
                    else if (dict.TryGetValue("TemplateId", out tok) && tok != null)
                    {
                        // numeric id on a vanilla slot: patch semantics
                        int id = Convert.ToInt32(tok);
                        if (id >= 0 && id < vanillaCount)
                            baseItem = list[id];
                    }

                    object newItem = baseItem != null ? Clone(baseItem) : CreateBlank(itemType);

                    ApplyValues(newItem, dict);   // "$Base" is not a field, so it is ignored

                    result.Add(newItem);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CreateObjectsFromJson] ERROR:\n{ex}");
            }

            return result;
        }

        // NEW: blank item with null strings/arrays/lists replaced by empty ones
        private static object CreateBlank(Type itemType)
        {
            object item = Activator.CreateInstance(itemType, true);

            foreach (var f in itemType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (f.GetValue(item) != null) continue;

                Type ft = f.FieldType;

                if (ft == typeof(string))
                    f.SetValue(item, "");
                else if (ft.IsArray)
                    f.SetValue(item, Array.CreateInstance(ft.GetElementType(), 0));
                else if (ft.IsGenericType && !ft.IsAbstract && ft.GetConstructor(Type.EmptyTypes) != null)
                    f.SetValue(item, Activator.CreateInstance(ft));
            }

            return item;
        }

        public static object Clone(object obj)
        {
            var method = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance);
            return method.Invoke(obj, null);
        }

        public static void ApplyValues(object target, Dictionary<string, object> data)
        {
            var type = target.GetType();

            foreach (var kvp in data)
            {
                try
                {
                    string name = kvp.Key;
                    object value = kvp.Value;

                    var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    if (field != null)
                    {
                        object converted = ConvertValue(value, field.FieldType);
                        field.SetValue(target, converted);
                        continue;
                    }

                    var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    if (prop != null && prop.CanWrite)
                    {
                        object converted = ConvertValue(value, prop.PropertyType);
                        prop.SetValue(target, converted, null);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ApplyValues] Failed on {kvp.Key}: {ex.Message}");
                }
            }
        }

        public static object ConvertValue(object value, Type targetType)
        {
            if (value == null)
                return null;

            try
            {
                if (value is Newtonsoft.Json.Linq.JToken token)
                    value = token.ToObject(targetType);

                if (targetType.IsAssignableFrom(value.GetType()))
                    return value;

                if (targetType.IsEnum)
                    return Enum.ToObject(targetType, Convert.ToInt32(value));

                if (targetType.IsArray && value is Newtonsoft.Json.Linq.JArray jArray)
                {
                    var elementType = targetType.GetElementType();
                    var array = Array.CreateInstance(elementType, jArray.Count);

                    for (int i = 0; i < jArray.Count; i++)
                    {
                        var elem = ConvertValue(jArray[i], elementType);
                        array.SetValue(elem, i);
                    }

                    return array;
                }

                if (targetType.IsGenericType &&
                    targetType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    var elementType = targetType.GetGenericArguments()[0];
                    var list = (System.Collections.IList)Activator.CreateInstance(targetType);

                    var jArray2 = value as Newtonsoft.Json.Linq.JArray;

                    if (jArray2 != null)
                    {
                        foreach (var item in jArray2)
                        {
                            list.Add(ConvertValue(item, elementType));
                        }
                    }

                    return list;
                }

                return Convert.ChangeType(value, targetType);
            }
            catch
            {
                return null;
            }
        }

        // CHANGED: runs the resolver first, builds items per entry, merges
        public static void LoadAndMergeAll()
        {
            EnsureFolder();
            ModIdResolver.Prepare(FullFolderPath);

            var files = Directory.GetFiles(FullFolderPath, "*.json");

            foreach (var file in files)
            {
                string fileName = Path.GetFileNameWithoutExtension(file);

                foreach (var config in ConfigCollection.Items)
                {
                    if (config == null) continue;

                    var configType = config.GetType();
                    var expectedItemName = configType.Name + "Item";

                    if (expectedItemName != fileName)
                        continue;

                    var field = configType.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);
                    var list = field?.GetValue(config) as System.Collections.IList;

                    if (list == null || list.Count == 0)
                        break;

                    var itemType = list.GetType().GetGenericArguments()[0];

                    // resolved JSON (string ids and @refs already replaced)
                    string json = ModIdResolver.GetJson(fileName) ?? File.ReadAllText(file);

                    var newItems = CreateObjectsFromJson(itemType, list, json);

                    ConfigHandler.MergeListsByTemplateId(list, newItems, itemType);

                    Debug.LogWarning($"[LoadAndMergeAll] Merged {fileName}");
                    break;
                }
            }
        }

        // CHANGED: same pipeline as the backend; returns List<object> per item type
        public static Dictionary<string, object> LoadAllJsons()
        {
            var result = new Dictionary<string, object>();

            try
            {
                EnsureFolder();
                ModIdResolver.Prepare(FullFolderPath);

                var files = Directory.GetFiles(FullFolderPath, "*.json");

                foreach (var file in files)
                {
                    try
                    {
                        string fileName = Path.GetFileNameWithoutExtension(file);

                        foreach (var config in ConfigCollection.Items)
                        {
                            if (config == null) continue;

                            var configType = config.GetType();
                            if (configType.Name + "Item" != fileName)
                                continue;

                            var field = configType.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);
                            var list = field?.GetValue(config) as System.Collections.IList;

                            if (list == null || list.Count == 0)
                                break;

                            var itemType = list.GetType().GetGenericArguments()[0];
                            string json = ModIdResolver.GetJson(fileName) ?? File.ReadAllText(file);

                            result[fileName] = CreateObjectsFromJson(itemType, list, json);
                            break;
                        }
                    }
                    catch (Exception innerEx)
                    {
                        LogError($"LoadAllJsons ({file})", innerEx);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("LoadAllJsons (FATAL)", ex);
            }

            return result;
        }

        private static void EnsureFolder()
        {
            if (!Directory.Exists(FullFolderPath))
                Directory.CreateDirectory(FullFolderPath);
        }

        private static string GetFilePath(Type type)
        {
            return Path.Combine(FullFolderPath, $"{type.Name}.json");
        }

        // =========================================================
        // DUMP
        // =========================================================
        public static void Dump<T>(IEnumerable<T> data)
        {
            try
            {
                EnsureFolder();
                var path = GetFilePath(typeof(T));
                string json = JsonConvert.SerializeObject(data, DumpSettings);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                LogError("Dump", ex);
            }
        }

        public static void Dump<T>(string fileName, IEnumerable<T> data)
        {
            try
            {
                EnsureFolder();

                if (fileName != typeof(T).Name)
                    throw new Exception($"Filename must match type name: {typeof(T).Name}");

                var path = Path.Combine(FullFolderPath, $"{fileName}.json");
                string json = JsonConvert.SerializeObject(data, DumpSettings);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                LogError("Dump (custom name)", ex);
            }
        }

        // =========================================================
        // LOAD
        // =========================================================
        public static List<T> Load<T>()
        {
            try
            {
                EnsureFolder();

                var type = typeof(T);
                var path = GetFilePath(type);

                if (!File.Exists(path))
                    return new List<T>();

                string json = File.ReadAllText(path);
                var data = JsonConvert.DeserializeObject<List<T>>(json);
                return data ?? new List<T>();
            }
            catch (Exception ex)
            {
                LogError("Load", ex);
                return new List<T>();
            }
        }

        public static bool ValidateFileName<T>(string filePath)
        {
            var expected = typeof(T).Name + ".json";
            var actual = Path.GetFileName(filePath);
            return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
        }

        private static void LogError(string context, Exception ex)
        {
            try
            {
                EnsureFolder();
                string path = Path.Combine(FullFolderPath, "error.log");
                File.AppendAllText(path, $"[{DateTime.Now}] {context} ERROR:\n{ex}\n\n");
            }
            catch
            {
            }
        }

        public static void DumpConfig<TConfig, TItem>() where TConfig : class
        {
            try
            {
                Debug.LogWarning($"Loading Config Files for {typeof(TConfig).Name}...");

                var instance = ConfigCollection.Items.OfType<TConfig>().FirstOrDefault();

                if (instance == null)
                {
                    Debug.LogError($"[DumpConfig] Could not find instance of {typeof(TConfig).Name}");
                    return;
                }

                var dataArray = Helpers.GetPrivateField<List<TItem>>(instance, "_dataArray");

                if (dataArray == null)
                {
                    Debug.LogError($"[DumpConfig] _dataArray is null for {typeof(TConfig).Name}");
                    return;
                }

                Debug.LogWarning($"Plugin Directory: {pluginDir}");
                Debug.LogWarning($"Dumping {dataArray.Count} entries of {typeof(TItem).Name}");

                DataFileHandler.Dump<TItem>(dataArray);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DumpConfig] ERROR:\n{ex}");
            }
        }

        public static void DumpAllConfigs()
        {
            try
            {
                Debug.LogWarning($"[DumpAllConfigs] Starting dump...");

                foreach (var config in ConfigCollection.Items)
                {
                    try
                    {
                        if (config == null)
                            continue;

                        Type configType = config.GetType();
                        string configName = configType.Name;
                        string itemTypeName = configName + "Item";

                        Debug.LogWarning($"[DumpAllConfigs] Processing {configName}...");

                        var field = configType.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);

                        if (field == null)
                        {
                            Debug.LogWarning($"[DumpAllConfigs] Skipped {configName} (no _dataArray)");
                            continue;
                        }

                        var data = field.GetValue(config);

                        if (data == null)
                        {
                            Debug.LogWarning($"[DumpAllConfigs] Skipped {configName} (_dataArray is null)");
                            continue;
                        }

                        Type itemType = configType.Assembly.GetTypes()
                            .FirstOrDefault(t => t.Name == itemTypeName);

                        string fileName = itemType != null ? itemType.Name : configName;

                        string folder = Path.Combine(pluginDir, "GameDataDump");
                        Directory.CreateDirectory(folder);

                        string path = Path.Combine(folder, fileName + ".json");

                        string json = JsonConvert.SerializeObject(data, DumpSettings);

                        File.WriteAllText(path, json);

                        int count = 0;
                        if (data is System.Collections.ICollection collection)
                            count = collection.Count;

                        Debug.LogWarning($"[DumpAllConfigs] Dumped {fileName} ({count} entries)");
                    }
                    catch (Exception innerEx)
                    {
                        Debug.LogError($"[DumpAllConfigs] ERROR processing config:\n{innerEx}");
                    }
                }

                Debug.LogWarning($"[DumpAllConfigs] Dump complete.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DumpAllConfigs] FATAL ERROR:\n{ex}");
            }
        }
    }
}