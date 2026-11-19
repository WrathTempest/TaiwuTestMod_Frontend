using Game.Views.Combat;
using HarmonyLib;
using Spine;
using Spine.Unity;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TaiwuTestMod_Frontend.BossAnimPatches
{
    public static class Util
    {
        public static void Set(object o, string name, object v)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = o.GetType();
            FieldInfo f = t.GetField(name, F);
            if (f != null) { f.SetValue(o, v); return; }
            PropertyInfo p = t.GetProperty(name, F);
            if (p != null) p.SetValue(o, v, null);
        }

        public static object Get(object o, string name)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = o.GetType();
            FieldInfo f = t.GetField(name, F);
            if (f != null) return f.GetValue(o);
            PropertyInfo p = t.GetProperty(name, F);
            return p != null ? p.GetValue(o, null) : null;
        }

        public static List<string> ExtractPrefixes(object item)
        {
            List<string> result = new List<string>();
            object raw = Get(item, "AniPrefix");
            if (raw is string single)
            {
                if (!string.IsNullOrEmpty(single)) result.Add(single);
            }
            else if (raw is IEnumerable list)
            {
                foreach (object entry in list)
                {
                    string s = entry as string;
                    if (!string.IsNullOrEmpty(s)) result.Add(s);
                }
            }
            return result;
        }

        public static List<short> ExtractSkillIds(object item)
        {
            List<short> result = new List<short>();
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = item.GetType();

            foreach (FieldInfo f in t.GetFields(F))
                AppendShorts(f.GetValue(item), result);
            foreach (PropertyInfo p in t.GetProperties(F))
            {
                if (p.GetIndexParameters().Length == 0 && p.CanRead)
                    AppendShorts(p.GetValue(item, null), result);
            }
            return result;
        }

        static void AppendShorts(object val, List<short> dst)
        {
            if (val is short[] arr)
            {
                for (int i = 0; i < arr.Length; i++)
                    if (arr[i] > 0 && !dst.Contains(arr[i])) dst.Add(arr[i]);
            }
            else if (val is IList<short> list)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] > 0 && !dst.Contains(list[i])) dst.Add(list[i]);
            }
        }
    }

    public static class BossCast
    {
        const short SentinelBase = 30000;
        const string FallbackPrepareAsset = "boss6";

        // Same boss6 fallback the backend uses for prepare animations.
        const string FallbackPrepareBase = "S_boss6_C_007";

        // Must match the backend list.
        static readonly string[] WeaponFixes = { "_flute" };

        public class SourceConfig
        {
            public string SourceKey;
            public string AssetPath;
            public short CombatSkeletonId = -1;
            public float Scale = 1f;
            public bool FlipX = false;
            public Vector3 Offset = Vector3.zero;
        }

        class PrefixSource
        {
            public string Prefix;
            public SourceConfig Source;
        }

        class SkillRoute
        {
            public short SkillId;
            public SourceConfig Source;
            public string CastAni;
            public string PrepareBaseAni;
            public bool NeedsFallbackPrepareAsset;
        }

        class SourceState
        {
            public SourceConfig Config;
            public short SentinelId;
            public SkeletonDataAsset Data;
            public bool LoadStarted;
            public bool Ready;
        }

        class Clone
        {
            public string SourceKey;
            public SkeletonAnimation Sk;
            public MeshRenderer PlayerRenderer;
            public bool Active;
            public bool OnceRunning;
        }

        // Per-source overrides for scale/facing/offset tuning
        public static readonly Dictionary<string, SourceConfig> SourceConfigs = new Dictionary<string, SourceConfig>();
        static readonly Dictionary<short, SkillRoute> SkillRoutes = new Dictionary<short, SkillRoute>();
        static readonly Dictionary<string, SkillRoute> AniRoutes = new Dictionary<string, SkillRoute>();
        static readonly Dictionary<string, SourceState> Sources = new Dictionary<string, SourceState>();
        static readonly Dictionary<int, Dictionary<string, Clone>> ClonesByChar = new Dictionary<int, Dictionary<string, Clone>>();
        static readonly Dictionary<int, Clone> ActiveCloneByChar = new Dictionary<int, Clone>();

        static bool _tableBuilt;
        static short _nextSentinel = SentinelBase;

        static readonly AccessTools.FieldRef<ViewCombat, List<short>> NeedList =
            AccessTools.FieldRefAccess<ViewCombat, List<short>>("_needLoadAssetSkillList");
        static readonly AccessTools.FieldRef<ViewCombat, List<short>> LoadedList =
            AccessTools.FieldRefAccess<ViewCombat, List<short>>("_loadedAssetSkillList");
        static readonly AccessTools.FieldRef<ViewCombat, List<string>> ParticleNames =
            AccessTools.FieldRefAccess<ViewCombat, List<string>>("_skillAndSpecialParticleNameList");
        static readonly AccessTools.FieldRef<ViewCombat, Dictionary<string, AudioClip>> SoundDict =
            AccessTools.FieldRefAccess<ViewCombat, Dictionary<string, AudioClip>>("_skillAndSpecialSoundDict");
        static readonly AccessTools.FieldRef<ViewCombat, Dictionary<int, string>> LoopDict =
            AccessTools.FieldRefAccess<ViewCombat, Dictionary<int, string>>("_loopAniDict");
        static readonly AccessTools.FieldRef<ViewCombat, RectTransform> Holder =
            AccessTools.FieldRefAccess<ViewCombat, RectTransform>("particlePrefabHolder");
        static readonly Func<ViewCombat, int, SkeletonAnimation> Player =
            (Func<ViewCombat, int, SkeletonAnimation>)Delegate.CreateDelegate(
                typeof(Func<ViewCombat, int, SkeletonAnimation>),
                AccessTools.Method(typeof(ViewCombat), "GetSkeleton"));
        static readonly MethodInfo MiPlayAni = AccessTools.Method(typeof(ViewCombat), "PlayAni");
        static readonly MethodInfo MiTryFinish = AccessTools.Method(typeof(ViewCombat), "TryFinishLoad");

        // Remove a music-weapon suffix such as "_flute" from an animation name.
        static string StripFix(string n)
        {
            for (int k = 0; k < WeaponFixes.Length; k++)
            {
                int i = n.IndexOf(WeaponFixes[k], StringComparison.Ordinal);
                if (i >= 0) return n.Remove(i, WeaponFixes[k].Length);
            }
            return n;
        }

        static SourceConfig RegisterSource(string sourceKey, string assetPath, object configItem)
        {
            SourceConfig srcCfg;
            if (!SourceConfigs.TryGetValue(sourceKey, out srcCfg))
            {
                short skelId = -1;
                object rawSkel = Util.Get(configItem, "CombatSkeleton");
                if (rawSkel is IConvertible)
                    skelId = Convert.ToInt16(rawSkel);

                srcCfg = new SourceConfig
                {
                    SourceKey = sourceKey,
                    AssetPath = assetPath,
                    CombatSkeletonId = skelId,
                    Scale = 1f,
                    FlipX = false,
                    Offset = Vector3.zero
                };
                SourceConfigs[sourceKey] = srcCfg;
            }

            if (!Sources.ContainsKey(sourceKey))
            {
                Sources[sourceKey] = new SourceState
                {
                    Config = srcCfg,
                    SentinelId = _nextSentinel++
                };
            }
            return srcCfg;
        }

        static bool TryRegisterSkillRoute(short skillId, SourceConfig srcCfg, string prefix)
        {
            if (SkillRoutes.ContainsKey(skillId)) return true;
            var cfg = Config.CombatSkill.Instance[skillId];
            if (cfg == null) return false;

            string existingCast = Util.Get(cfg, "PlayerCastBossSkillAni") as string;
            string rawCast = Util.Get(cfg, "CastAnimation") as string;
            if (string.IsNullOrEmpty(rawCast)) return false;

            string fullCast = prefix + rawCast;
            if (!string.IsNullOrEmpty(existingCast) && existingCast != fullCast) return false;

            string rawPrep = Util.Get(cfg, "PrepareAnimation") as string;
            string prepBase = !string.IsNullOrEmpty(rawPrep) ? (prefix + rawPrep) : null;
            string assetFile = Util.Get(cfg, "AssetFileName") as string;

            SkillRoute route = new SkillRoute
            {
                SkillId = skillId,
                Source = srcCfg,
                CastAni = fullCast,
                PrepareBaseAni = prepBase,
                NeedsFallbackPrepareAsset = string.IsNullOrEmpty(assetFile)
            };

            SkillRoutes[skillId] = route;
            AniRoutes[fullCast] = route;
            if (!string.IsNullOrEmpty(prepBase))
            {
                AniRoutes[prepBase + "_1"] = route;
                AniRoutes[prepBase + "_1_1"] = route;
            }
            return true;
        }

        static void EnsureTable()
        {
            if (_tableBuilt) return;
            _tableBuilt = true;

            List<PrefixSource> allPrefixes = new List<PrefixSource>();

            // 1. Bosses
            for (sbyte bossId = 0; bossId < Config.Boss.Instance.Count; bossId++)
            {
                var boss = Config.Boss.Instance[bossId];
                if (boss == null || string.IsNullOrEmpty(boss.AssetFileName) || boss.AniPrefix == null)
                    continue;

                string path = "RemakeResources/Combat/CombatBoss/" + boss.AssetFileName + "/" + boss.AssetFileName;
                SourceConfig srcCfg = RegisterSource("boss:" + boss.AssetFileName, path, boss);

                for (int p = 0; p < boss.AniPrefix.Count; p++)
                {
                    string prefix = boss.AniPrefix[p];
                    if (!string.IsNullOrEmpty(prefix))
                        allPrefixes.Add(new PrefixSource { Prefix = prefix, Source = srcCfg });
                }

                if (boss.PhaseAttackSkills == null) continue;
                for (int p = 0; p < boss.PhaseAttackSkills.Count; p++)
                {
                    short[] phaseSkills = boss.PhaseAttackSkills[p];
                    if (phaseSkills == null || p >= boss.AniPrefix.Count) continue;
                    string prefix = boss.AniPrefix[p];

                    for (int i = 0; i < phaseSkills.Length; i++)
                        TryRegisterSkillRoute(phaseSkills[i], srcCfg, prefix);
                }
            }

            // 2. Animals
            for (short animalId = 0; animalId < Config.Animal.Instance.Count; animalId++)
            {
                var animal = Config.Animal.Instance[animalId];
                if (animal == null || string.IsNullOrEmpty(animal.AssetFileName))
                    continue;

                string path = "RemakeResources/Combat/CombatAnimals/" + animal.AssetFileName + "/" + animal.AssetFileName;
                SourceConfig srcCfg = RegisterSource("animal:" + animal.AssetFileName, path, animal);

                List<string> prefixes = Util.ExtractPrefixes(animal);
                for (int i = 0; i < prefixes.Count; i++)
                    allPrefixes.Add(new PrefixSource { Prefix = prefixes[i], Source = srcCfg });

                if (prefixes.Count == 0) continue;
                List<short> animalSkills = Util.ExtractSkillIds(animal);
                for (int i = 0; i < animalSkills.Count; i++)
                {
                    for (int p = 0; p < prefixes.Count; p++)
                    {
                        if (TryRegisterSkillRoute(animalSkills[i], srcCfg, prefixes[p]))
                            break;
                    }
                }
            }

            // 3. Fallback prefix match across remaining CombatSkills (longest prefix first)
            allPrefixes.Sort(delegate (PrefixSource a, PrefixSource b)
            {
                return b.Prefix.Length.CompareTo(a.Prefix.Length);
            });

            for (short skillId = 0; skillId < Config.CombatSkill.Instance.Count; skillId++)
            {
                if (SkillRoutes.ContainsKey(skillId)) continue;
                var cfg = Config.CombatSkill.Instance[skillId];
                if (cfg == null) continue;

                string existingCast = Util.Get(cfg, "PlayerCastBossSkillAni") as string;
                string rawCast = Util.Get(cfg, "CastAnimation") as string;
                if (string.IsNullOrEmpty(rawCast)) continue;

                string particle = Util.Get(cfg, "CastParticle") as string ?? string.Empty;
                string sound = Util.Get(cfg, "CastSoundEffect") as string ?? string.Empty;

                for (int i = 0; i < allPrefixes.Count; i++)
                {
                    string prefix = allPrefixes[i].Prefix;
                    bool matchesMeta = particle.IndexOf(prefix, StringComparison.Ordinal) >= 0 ||
                                       sound.IndexOf(prefix, StringComparison.Ordinal) >= 0;
                    bool matchesExisting = !string.IsNullOrEmpty(existingCast) && existingCast == prefix + rawCast;
                    if (!matchesMeta && !matchesExisting) continue;

                    if (TryRegisterSkillRoute(skillId, allPrefixes[i].Source, prefix))
                        break;
                }
            }
        }

        [HarmonyPatch(typeof(ViewCombat), "OnInit")]
        [HarmonyPrefix]
        static void OnInit_Prefix()
        {
            EnsureTable();

            foreach (var kv in SkillRoutes)
            {
                if (!kv.Value.NeedsFallbackPrepareAsset) continue;
                var cfg = Config.CombatSkill.Instance[kv.Key];
                if (cfg != null) Util.Set(cfg, "AssetFileName", FallbackPrepareAsset);
            }

            foreach (var charKv in ClonesByChar)
            {
                foreach (var c in charKv.Value.Values)
                {
                    if (c.PlayerRenderer) c.PlayerRenderer.enabled = true;
                    if (c.Sk) UnityEngine.Object.Destroy(c.Sk.gameObject);
                }
            }
            ClonesByChar.Clear();
            ActiveCloneByChar.Clear();

            foreach (var src in Sources.Values)
            {
                src.Data = null;
                src.LoadStarted = false;
                src.Ready = false;
            }
        }

        [HarmonyPatch(typeof(ViewCombat), "OnGetProactiveSkillList")]
        [HarmonyPrefix]
        static void OnGetProactiveSkillList_Prefix(ViewCombat __instance, int charId)
        {
            EnsureTable();
            var model = SingletonObject.getInstance<CombatModel>();
            if (charId != model.SelfCharId) return;

            var need = NeedList(__instance);
            var skills = model.ProactiveSkillData[charId];
            for (int i = 0; i < skills.Count; i++)
            {
                SkillRoute route;
                if (!SkillRoutes.TryGetValue(skills[i].TemplateId, out route)) continue;

                SourceState src = Sources[route.Source.SourceKey];
                if (src.LoadStarted) continue;
                src.LoadStarted = true;

                if (!need.Contains(src.SentinelId)) need.Add(src.SentinelId);
                StartLoad(__instance, src);
            }
        }

        // NOTE: aniName is now "ref" so we can rewrite it (strip "_flute" etc.).
        // The rewritten name is also what the original PlayAni receives when we return true.
        [HarmonyPatch(typeof(ViewCombat), "PlayAni")]
        [HarmonyPrefix]
        static bool PlayAni_Prefix(ViewCombat __instance, int charId, ref string aniName, bool loop, ref TrackEntry __result)
        {
            try
            {
                // Normalize music-weapon suffixed names.
                if (!string.IsNullOrEmpty(aniName) && !AniRoutes.ContainsKey(aniName))
                {
                    string stripped = StripFix(aniName);
                    if (stripped != aniName &&
                        (AniRoutes.ContainsKey(stripped) ||
                         stripped.StartsWith(FallbackPrepareBase, StringComparison.Ordinal)))
                    {
                        aniName = stripped;
                    }
                }

                Clone activeClone;
                ActiveCloneByChar.TryGetValue(charId, out activeClone);

                SkillRoute route;
                if (!string.IsNullOrEmpty(aniName) && AniRoutes.TryGetValue(aniName, out route))
                {
                    SourceState src = Sources[route.Source.SourceKey];
                    if (!src.Ready) { __result = null; return false; }

                    Clone c = GetClone(__instance, charId, src);
                    var anim = c.Sk.Skeleton.Data.FindAnimation(aniName);
                    if (anim == null && !string.IsNullOrEmpty(route.PrepareBaseAni) && aniName != route.CastAni)
                        anim = c.Sk.Skeleton.Data.FindAnimation(route.PrepareBaseAni);

                    if (anim == null)
                    {
                        Debug.LogWarning("[BossCast] Animation '" + aniName + "' missing on " + src.Config.SourceKey);
                        __result = null;
                        return false;
                    }

                    if (activeClone != null && activeClone != c) Restore(charId, activeClone);

                    c.PlayerRenderer.enabled = false;
                    c.Sk.gameObject.SetActive(true);
                    c.Active = true;
                    ActiveCloneByChar[charId] = c;

                    var t = c.Sk.AnimationState.SetAnimation(0, anim, loop);
                    t.MixDuration = 0f;
                    if (!loop)
                    {
                        c.OnceRunning = true;
                        Clone captured = c;
                        t.Complete += delegate (TrackEntry e) { OnOnceComplete(__instance, charId, captured); };
                    }
                    else
                    {
                        c.OnceRunning = false;
                    }

                    __result = t;
                    return false;
                }

                if (activeClone != null && activeClone.Active)
                {
                    if (loop && activeClone.OnceRunning) { __result = null; return false; }
                    Restore(charId, activeClone);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[BossCast] " + ex);
                return true;
            }
        }

        [HarmonyPatch(typeof(ViewCombat), "LateUpdate")]
        [HarmonyPostfix]
        static void LateUpdate_Postfix(ViewCombat __instance)
        {
            foreach (var kv in ActiveCloneByChar)
            {
                Clone c = kv.Value;
                if (c != null && c.Active && c.Sk)
                {
                    if (c.PlayerRenderer && c.PlayerRenderer.enabled)
                        c.PlayerRenderer.enabled = false;
                    c.Sk.timeScale = Player(__instance, kv.Key).timeScale;
                }
            }
        }

        static void RegisterParticle(ViewCombat vc, string name, GameObject prefab)
        {
            if (CombatPoolAdaptor.HasObject(name)) return;
            GameObject po = UnityEngine.Object.Instantiate(prefab, Holder(vc));
            ParticleNames(vc).Add(name);
            CombatPoolAdaptor.SetSrcObject(name, po, 0);
            po.SetActive(false);
        }

        static void RegisterSound(ViewCombat vc, string name, AudioClip clip)
        {
            Dictionary<string, AudioClip> dict = SoundDict(vc);
            if (!dict.ContainsKey(name)) dict.Add(name, clip);
        }

        static void StartLoad(ViewCombat vc, SourceState src)
        {
            ResLoader.Load<SpecialCombatCharAsset>(
                src.Config.AssetPath,
                delegate (SpecialCombatCharAsset asset)
                {
                    src.Data = asset.SkeletonData;
                    src.Data.GetSkeletonData(false);

                    if (asset.ParticleDict != null)
                    {
                        foreach (var kv in asset.ParticleDict)
                        {
                            // Register under the original name plus every weapon-suffixed
                            // name (e.g. "Particle_boss10_S_000_flute"). Each name gets
                            // its own instance so the pool treats them independently.
                            RegisterParticle(vc, kv.Key, kv.Value);
                            for (int i = 0; i < WeaponFixes.Length; i++)
                                RegisterParticle(vc, kv.Key + WeaponFixes[i], kv.Value);
                        }
                    }

                    if (asset.AudioDict != null)
                    {
                        foreach (var kv in asset.AudioDict)
                        {
                            RegisterSound(vc, kv.Key, kv.Value);
                            for (int i = 0; i < WeaponFixes.Length; i++)
                                RegisterSound(vc, kv.Key + WeaponFixes[i], kv.Value);
                        }
                    }

                    src.Ready = true;
                    var loaded = LoadedList(vc);
                    if (!loaded.Contains(src.SentinelId)) loaded.Add(src.SentinelId);
                    MiTryFinish.Invoke(vc, null);
                }, null, false);
        }

        static Clone GetClone(ViewCombat vc, int charId, SourceState src)
        {
            Dictionary<string, Clone> perSource;
            if (!ClonesByChar.TryGetValue(charId, out perSource))
            {
                perSource = new Dictionary<string, Clone>();
                ClonesByChar[charId] = perSource;
            }

            Clone c;
            if (perSource.TryGetValue(src.Config.SourceKey, out c) && c.Sk) return c;

            SkeletonAnimation player = Player(vc, charId);
            SkeletonAnimation sk = SkeletonAnimation.NewSkeletonAnimationGameObject(src.Data);
            sk.gameObject.layer = player.gameObject.layer;
            sk.initialSkinName = "default";
            sk.Initialize(true);

            if (src.Config.CombatSkeletonId >= 0 && src.Config.CombatSkeletonId < Config.CombatSkeleton.Instance.Count)
            {
                var skelCfg = Config.CombatSkeleton.Instance[src.Config.CombatSkeletonId];
                if (skelCfg != null)
                    CombatAnimationUtils.UpdateSkeletonSpecial(sk, skelCfg);
            }

            Transform t = sk.transform;
            t.SetParent(player.transform, false);
            t.SetAsLastSibling();
            t.localPosition = src.Config.Offset;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one * src.Config.Scale;

            MeshRenderer pr = player.GetComponent<MeshRenderer>();
            MeshRenderer cr = sk.GetComponent<MeshRenderer>();
            cr.sortingLayerID = pr.sortingLayerID;
            cr.sortingOrder = pr.sortingOrder;
            sk.Skeleton.ScaleX = src.Config.FlipX ? -1f : 1f;
            sk.gameObject.SetActive(false);

            c = new Clone
            {
                SourceKey = src.Config.SourceKey,
                Sk = sk,
                PlayerRenderer = pr
            };
            perSource[src.Config.SourceKey] = c;
            return c;
        }

        static void Restore(int charId, Clone c)
        {
            c.Sk.AnimationState.ClearTracks();
            c.Sk.gameObject.SetActive(false);
            if (c.PlayerRenderer) c.PlayerRenderer.enabled = true;
            c.Active = false;
            c.OnceRunning = false;
            Clone cur;
            if (ActiveCloneByChar.TryGetValue(charId, out cur) && cur == c)
                ActiveCloneByChar.Remove(charId);
        }

        static void OnOnceComplete(ViewCombat vc, int charId, Clone c)
        {
            c.OnceRunning = false;
            string loopAni;
            LoopDict(vc).TryGetValue(charId, out loopAni);
            if (string.IsNullOrEmpty(loopAni)) { Restore(charId, c); return; }
            MiPlayAni.Invoke(vc, new object[] { charId, loopAni, true, null });
        }
    }
}