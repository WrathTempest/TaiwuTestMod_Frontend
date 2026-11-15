using Config;
using Config.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace TaiwuTestMod_Frontend.Utils
{
    internal class ConfigHandler
    {
        private static readonly Dictionary<Type, int> VanillaLastTemplateIds = new Dictionary<Type, int>();
        public static T Get<T>() where T : class, IConfigData
        {
            foreach (var item in ConfigCollection.Items)
            {
                if (item is T t)
                    return t;
            }
            return null;
        }
        private static void ValidateTemplateIds(
    IList originalList,
    IList incomingList,
    FieldInfo templateIdField,
    Type itemType)
        {
            // Capture the vanilla ID boundary only once per config type.
            if (!VanillaLastTemplateIds.ContainsKey(itemType))
            {
                int lastVanillaId = -1;

                foreach (var item in originalList)
                {
                    if (item == null)
                        continue;

                    object rawId = templateIdField.GetValue(item);

                    if (rawId == null)
                        continue;

                    int id = Convert.ToInt32(rawId);

                    if (id > lastVanillaId)
                        lastVanillaId = id;
                }

                VanillaLastTemplateIds[itemType] = lastVanillaId;

                Debug.LogWarning(
                    $"[Template Validation] {itemType.Name}: " +
                    $"Last vanilla TemplateId = {lastVanillaId}, " +
                    $"expected first custom ID = {lastVanillaId + 1}");
            }

            int expectedStart = VanillaLastTemplateIds[itemType] + 1;

            // Existing IDs are replacements, not new additions.
            HashSet<int> existingIds = new HashSet<int>();

            foreach (var item in originalList)
            {
                if (item == null)
                    continue;

                object rawId = templateIdField.GetValue(item);

                if (rawId != null)
                    existingIds.Add(Convert.ToInt32(rawId));
            }

            List<int> newIds = new List<int>();
            HashSet<int> incomingIds = new HashSet<int>();

            foreach (var item in incomingList)
            {
                if (item == null)
                    continue;

                object rawId = templateIdField.GetValue(item);

                if (rawId == null)
                    continue;

                int id = Convert.ToInt32(rawId);

                // Check for duplicates inside the incoming JSON.
                if (!incomingIds.Add(id))
                {
                    Debug.LogWarning(
                        $"[Template Validation] {itemType.Name}: " +
                        $"Duplicate TemplateId {id} in incoming data!");
                }

                // Ignore existing IDs because they are replacements.
                if (!existingIds.Contains(id))
                    newIds.Add(id);
            }

            if (newIds.Count == 0)
            {
                Debug.LogWarning(
                    $"[Template Validation] {itemType.Name}: " +
                    "No new entries to validate.");

                return;
            }

            newIds.Sort();

            bool valid = true;

            for (int i = 0; i < newIds.Count; i++)
            {
                int expectedId = expectedStart + i;
                int actualId = newIds[i];

                if (actualId != expectedId)
                {
                    valid = false;

                    Debug.LogWarning(
                        $"[Template Validation] {itemType.Name}: " +
                        $"Expected TemplateId {expectedId}, but found {actualId}!");
                }
            }

            if (valid)
            {
                Debug.LogWarning(
                    $"[Template Validation] {itemType.Name}: " +
                    $"All {newIds.Count} custom entries have sequential IDs " +
                    $"({newIds[0]} - {newIds[newIds.Count - 1]}).");
            }
            else
            {
                Debug.LogWarning(
                    $"[Template Validation] {itemType.Name}: " +
                    "Custom TemplateId validation FAILED!");
            }
        }
        public static void MergeListsByTemplateId(
    object originalListObj,
    object incomingListObj,
    Type itemType)
        {
            var originalList = originalListObj as IList;
            var incomingList = incomingListObj as IList;

            if (originalList == null || incomingList == null)
                return;

            var field = itemType.GetField(
                "TemplateId",
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Instance);

            if (field == null)
                throw new Exception(
                    $"TemplateId field not found in {itemType.Name}");

            // NEW: Validate incoming custom TemplateIds before merging.
            ValidateTemplateIds(
                originalList,
                incomingList,
                field,
                itemType);

            var lookup = new Dictionary<object, int>();

            for (int i = 0; i < originalList.Count; i++)
            {
                var id = field.GetValue(originalList[i]);

                if (id != null && !lookup.ContainsKey(id))
                    lookup[id] = i;
            }

            int added = 0;
            int replaced = 0;

            foreach (var item in incomingList)
            {
                var id = field.GetValue(item);

                if (id == null)
                    continue;

                if (lookup.TryGetValue(id, out int index))
                {
                    originalList[index] = item;
                    replaced++;
                }
                else
                {
                    originalList.Add(item);
                    added++;
                }
            }

            Debug.LogWarning(
                $"[Merge] {itemType.Name} → Added: {added}, Replaced: {replaced}");
        }
        public static void MergeAllConfigs(Dictionary<string, object> loadedData)
        {
            try
            {
                UnityEngine.Debug.LogWarning("[MergeAllConfigs] Starting merge...");

                foreach (var config in ConfigCollection.Items)
                {
                    try
                    {
                        if (config == null)
                            continue;

                        Type configType = config.GetType();
                        string configName = configType.Name;
                        string itemTypeName = configName + "Item";

                        // 🔍 Check if we have matching JSON data
                        if (!loadedData.TryGetValue(itemTypeName, out var jsonListObj))
                            continue;

                        // 🔍 Get _dataArray field
                        var field = configType.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);

                        if (field == null)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] {configName} has no _dataArray");
                            continue;
                        }

                        var originalList = field.GetValue(config);
                        if (originalList == null)
                            continue;

                        // 🔧 Get list type (List<T>)
                        var listType = originalList.GetType();

                        if (!listType.IsGenericType)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] {configName} _dataArray is not generic");
                            continue;
                        }

                        Type itemType = listType.GetGenericArguments()[0];

                        // 🔍 Validate type match
                        if (itemType.Name != itemTypeName)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] Type mismatch: {itemType.Name} != {itemTypeName}");
                            continue;
                        }

                        // 🔄 Merge using reflection
                        MergeListsByTemplateId(originalList, jsonListObj, itemType);

                        // 📊 Logging
                        int count = ((System.Collections.ICollection)originalList).Count;
                        UnityEngine.Debug.LogWarning($"[MergeAllConfigs] Merged {itemTypeName} → New Count: {count}");
                    }
                    catch (Exception innerEx)
                    {
                        UnityEngine.Debug.LogError($"[MergeAllConfigs] ERROR processing config:\n{innerEx}");
                    }
                }

                UnityEngine.Debug.LogWarning("[MergeAllConfigs] Merge complete.");
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[MergeAllConfigs] FATAL ERROR:\n{ex}");
            }
        }
        public static void MergeByTemplateId<T>(List<T> original, List<T> incoming)
        {
            if (original == null || incoming == null)
                return;

            var type = typeof(T);

            // 🔍 Find TemplateId field
            var field = type.GetField("TemplateId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (field == null)
                throw new Exception($"Type {type.Name} does not contain a TemplateId field");

            // 🔧 Build lookup for original list
            var lookup = new Dictionary<object, int>();

            for (int i = 0; i < original.Count; i++)
            {
                var id = field.GetValue(original[i]);
                if (id != null && !lookup.ContainsKey(id))
                    lookup[id] = i;
            }

            // 🔄 Merge incoming
            foreach (var item in incoming)
            {
                var id = field.GetValue(item);

                if (id == null)
                    continue;

                if (lookup.TryGetValue(id, out int index))
                {
                    // 🔁 Overwrite existing
                    original[index] = item;
                }
                else
                {
                    // ➕ Add new
                    original.Add(item);
                }
            }
        }

    }
}
