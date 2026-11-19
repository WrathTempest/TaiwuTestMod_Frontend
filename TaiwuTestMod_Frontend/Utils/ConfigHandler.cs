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
        public static T Get<T>() where T : class, IConfigData
        {
            foreach (var item in ConfigCollection.Items)
            {
                if (item is T t)
                    return t;
            }
            return null;
        }

        // CHANGED: appended items must land exactly on their own index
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
                throw new Exception($"TemplateId field not found in {itemType.Name}");

            var lookup = new Dictionary<object, int>();

            for (int i = 0; i < originalList.Count; i++)
            {
                var id = field.GetValue(originalList[i]);

                if (id != null && !lookup.ContainsKey(id))
                    lookup[id] = i;
            }

            int added = 0;
            int replaced = 0;
            int skipped = 0;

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
                else if (Convert.ToInt32(id) == originalList.Count)
                {
                    originalList.Add(item);
                    lookup[id] = originalList.Count - 1;
                    added++;
                }
                else
                {
                    Debug.LogWarning(
                        $"[Merge] {itemType.Name}: id {id} would leave a gap (Count={originalList.Count}), skipped");
                    skipped++;
                }
            }

            Debug.LogWarning(
                $"[Merge] {itemType.Name} → Added: {added}, Replaced: {replaced}, Skipped: {skipped}");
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

                        if (!loadedData.TryGetValue(itemTypeName, out var jsonListObj))
                            continue;

                        var field = configType.GetField("_dataArray", BindingFlags.NonPublic | BindingFlags.Instance);

                        if (field == null)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] {configName} has no _dataArray");
                            continue;
                        }

                        var originalList = field.GetValue(config);
                        if (originalList == null)
                            continue;

                        var listType = originalList.GetType();

                        if (!listType.IsGenericType)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] {configName} _dataArray is not generic");
                            continue;
                        }

                        Type itemType = listType.GetGenericArguments()[0];

                        if (itemType.Name != itemTypeName)
                        {
                            UnityEngine.Debug.LogWarning($"[MergeAllConfigs] Type mismatch: {itemType.Name} != {itemTypeName}");
                            continue;
                        }

                        MergeListsByTemplateId(originalList, jsonListObj, itemType);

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

            var field = type.GetField("TemplateId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (field == null)
                throw new Exception($"Type {type.Name} does not contain a TemplateId field");

            var lookup = new Dictionary<object, int>();

            for (int i = 0; i < original.Count; i++)
            {
                var id = field.GetValue(original[i]);
                if (id != null && !lookup.ContainsKey(id))
                    lookup[id] = i;
            }

            foreach (var item in incoming)
            {
                var id = field.GetValue(item);

                if (id == null)
                    continue;

                if (lookup.TryGetValue(id, out int index))
                    original[index] = item;
                else
                    original.Add(item);
            }
        }
    }
}