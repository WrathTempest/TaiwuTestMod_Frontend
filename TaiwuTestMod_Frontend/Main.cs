using CharacterDataMonitor;
using Config;
using Game.Views.Combat;
using GameData.Domains.Character.Display;
using GameData.Domains.CombatSkill;
using GameData.Domains.Item.Display;
using HarmonyLib;
using Spine.Unity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TaiwuModdingLib.Core.Plugin;
using TaiwuTestMod_Frontend.Utils;
using TMPro;
using UICommon.Character;
using UnityEngine;

namespace TaiwuTestMod_Frontend
{
    [PluginConfig("TaiwuBossMod", "Izayoixx", "1.0.0")]
    public class TaiwuTestMod_FrontendPlugin : TaiwuRemakePlugin
    {
        private const string MyGUID = "com.Taba.TaiwuBossMod_Frontend";
        //private const string PluginName = "TaiwuBossMod_Frontend";
        //private const string VersionString = "1.0.0";
        public static string pluginDir;
        public static Dictionary<string, object> ModConfigData;
        public static string PlayerScaleInput = "";
        public static float PlayerScale = 1f;
        public static int BossID = 14;
        public static bool SetImmortal = false;

        private Harmony harmony;

        public override void Initialize()
        {
            Debug.LogWarning($"Loading FrontEnd Plugin!");
            this.harmony = Harmony.CreateAndPatchAll(typeof(TaiwuTestMod_FrontendPlugin), null);
            pluginDir = ModManager.GetModInfo(base.ModIdStr).DirectoryName;
            //DataFileHandler.DumpAllConfigs();
            LoadConfigData();
        }

        public override void OnLoadedArchiveData()
        {
            base.OnLoadedArchiveData();
            LoadConfigData();

        }

        public override void OnEnterNewWorld()
        {
            base.OnEnterNewWorld();
            LoadConfigData();
        }
        public static void InitializeModConfig()
        {
            ModConfigData = DataFileHandler.LoadAllJsons();
        }

        public static void LoadConfigData()
        {
            InitializeModConfig();
            DataFileHandler.LoadAndMergeAll();
            
                   
        }
        //force unlock all buildings
        public static void UnlockBuildingList()
        {
            List<ShortList> BuildingList = new List<ShortList>
            {
                new ShortList(new short[]
                {
                    -1
                }),
                new ShortList(new short[]
                {
                    -1
                }),
                new ShortList(new short[]
                {
                    -1
                }),
                new ShortList(new short[]
                {
                    -1
                }),
                new ShortList(new short[]
                {
                    -1
                })
            };
            foreach (LifeSkillItem item in Config.LifeSkill.Instance)
            {
                Helpers.SetPrivateField<List<ShortList>>(item, "UnlockBuildingList", BuildingList);
            }
        }
        public override void OnModSettingUpdate()
        {
            ModManager.GetSetting(base.ModIdStr, "BossID", ref BossID);
            ModManager.GetSetting(base.ModIdStr, "PlayerScaleInput", ref PlayerScaleInput);
            ModManager.GetSetting(base.ModIdStr, "SetImmortal", ref SetImmortal);
            PlayerScale = float.TryParse(PlayerScaleInput, out PlayerScale) ? PlayerScale : 1f;
            if (BossID >= 14 || BossID == 10)
            {
                BossID = -1;
            }
            //DumpSectIds();
        }
        public override void Dispose()
        {
            bool flag = this.harmony != null;
            if (flag)
            {
                this.harmony.UnpatchSelf();
            }
        }

        [HarmonyPatch(typeof(ViewCombat), "InitSkeleton")]
        [HarmonyPrefix]
        public static void ChangeSkeleton(ViewCombat __instance, SkeletonAnimation skeleton, bool isAlly, int charId, bool isMainCharacter)
        {
            Debug.LogWarning($"In InitSkeleton Patch!");
            if (!isMainCharacter) return;
            if (SingletonObject.getInstance<BasicGameData>().TaiwuCharId != charId) return;
            if (!IsBossEnabled())
            {
                RefreshCharId2BossId();
            }
            else
            {
                var dict = Helpers.GetPrivateProperty<IReadOnlyDictionary<int, CharacterDisplayData>>(__instance, "_charDisplayDataDict");
                short charTemplateId = dict[charId].TemplateId;
                AppendTemplateId2BossID(charTemplateId);
            }

        }

        [HarmonyPatch(typeof(ViewCombat), "TryGetBossConfig")]
        [HarmonyPostfix]
        public static void BossPreload(ViewCombat __instance, int charId, ref bool __result)
        {
            if (!IsBossEnabled())
            {
                RefreshCharId2BossId();
            }
            else
            {
                if (SingletonObject.getInstance<BasicGameData>().TaiwuCharId != charId) return;
                // Debug.LogWarning($"Attempting to append taiwu to bossdict");
                var dict = Helpers.GetPrivateProperty<IReadOnlyDictionary<int, CharacterDisplayData>>(__instance, "_charDisplayDataDict");
                short charTemplateId = dict[SingletonObject.getInstance<BasicGameData>().TaiwuCharId].TemplateId;
                AppendTemplateId2BossID(charTemplateId);
                __result = true;
            }

        }

        [HarmonyPatch(typeof(CombatAnimationUtils), "UpdateSkeleton", new Type[] { typeof(SkeletonAnimation), typeof(CharacterDisplayData), typeof(List<ItemDisplayData>), typeof(List<sbyte>) })]
        [HarmonyPostfix]
        public static void ChangeSkeletonSize(SkeletonAnimation skeletonAnimation, CharacterDisplayData charData)
        {
            if (charData.CharacterId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            Debug.LogWarning($"Increasing Player Scale!");
            skeletonAnimation.transform.localScale = new Vector3(PlayerScale, PlayerScale, PlayerScale);

        }

        [HarmonyPatch(typeof(CharacterAvatarArea), "UpdateAge")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void UpdateAge(CharacterAvatarArea __instance)
        {
            if (!SetImmortal) return;
            AgeHealthMonitor _ageHealthMonitor = Helpers.GetPrivateField<AgeHealthMonitor>(__instance, "_ageHealthMonitor");
            if (_ageHealthMonitor.CharacterId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            if (!Character.Instance[_ageHealthMonitor.TemplateId].HideAge) return;
            //Debug.LogWarning($"In UpdateAge Patch!");
            TooltipInvoker ageMouseTip = Helpers.GetPrivateField<TooltipInvoker>(__instance, "ageTips");
            TextMeshProUGUI age = Helpers.GetPrivateField<TextMeshProUGUI>(__instance, "age");
            age.text = "<color=#fda63a>Immortal</color>";
            Helpers.SetPrivateField<TextMeshProUGUI>(__instance, "age", age);
            ageMouseTip.enabled = false;
        }

        [HarmonyPatch(typeof(UI_CharacterMenuTeam), "GetCharHideAge")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void HideAge(UI_CharacterMenuTeam __instance, ref bool __result, int charId)
        {
            Debug.LogWarning($"In GetCharHideAge Patch!");
            if (charId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            Dictionary<int, short> _templateIdDict = Helpers.GetPrivateField<Dictionary<int, short>>(__instance, "_templateIdDict");
            CharacterItem characterConfig = Character.Instance.GetItem(_templateIdDict[charId]);
            if (characterConfig == null) return;
            if (!characterConfig.HideAge) return;
            __result = true;
            Debug.LogWarning($"End GetCharHideAge Patch!");
        }

        //[HarmonyPatch(typeof(CommonUtils), "GetSpecialEffectDescInternal")]
        //[HarmonyPrefix]
        //[HarmonyPriority(0)]
        //public static bool TestDesc(CombatSkillEffectDescriptionDisplayData effectDescription, bool autoCheckBoss, int index, int countByLast, ref string __result)
        //{

        //    SpecialEffectItem config = SpecialEffect.Instance[effectDescription.EffectId];

        //    Debug.LogWarning($"Effect ID: {effectDescription.EffectId}");
        //    Debug.LogWarning($"Config null: {config == null}");

        //    if (config == null)
        //    {
        //        __result =  string.Empty;
        //        return false;
        //    }
                

        //    Debug.LogWarning($"Desc null: {config.Desc == null}");
        //    Debug.LogWarning($"Desc length: {config.Desc?.Length ?? -1}");
        //    Debug.LogWarning($"Index: {index}");
        //    Debug.LogWarning($"CountByLast: {countByLast}");

        //    if (config.Desc == null || config.Desc.Length == 0)
        //    {
        //        __result = string.Empty;
        //        return false;
        //    }

        //    index = countByLast > 0
        //        ? config.Desc.Length - countByLast
        //        : index;

        //    index = Mathf.Clamp(index, 0, config.Desc.Length - 1);

        //    string[] descSource = config.Desc;

        //    Debug.LogWarning($"Selected array length: {descSource.Length}");
        //    Debug.LogWarning($"Final index: {index}");

        //    __result =  descSource[index];
        //    return false;
        //}

        public static bool IsBossEnabled()
        {
            if (BossID < 0 || BossID >= Config.Boss.Instance.Count || Config.Boss.Instance[BossID] == null) return false;
            return true;
        }

        public static bool IsBoss(short templateId)
        {
            if (ViewCombat.CharId2BossId.ContainsKey(templateId)) return true;
            return false;
        }

        public static void RefreshCharId2BossId()
        {
            //reset
            ViewCombat.CharId2BossId.Clear();
            sbyte bossId = 0;
            while ((int)bossId < Config.Boss.Instance.Count)
            {
                short[] charIdList = Config.Boss.Instance[bossId].CharacterIdList;
                foreach (short charId in charIdList)
                {
                    ViewCombat.CharId2BossId[charId] = bossId;
                }
                bossId += 1;
            }
        }

        public static void AppendTemplateId2BossID(short templateId)
        {
            //reset
            if (ViewCombat.CharId2BossId.ContainsKey(templateId) && ViewCombat.CharId2BossId[templateId] == BossID) return;
            ViewCombat.CharId2BossId.Clear();
            sbyte bossId = 0;
            while ((int)bossId < Config.Boss.Instance.Count)
            {
                short[] charIdList = Config.Boss.Instance[bossId].CharacterIdList;
                foreach (short charId in charIdList)
                {
                    ViewCombat.CharId2BossId[charId] = bossId;
                }
                bossId += 1;
            }
            ViewCombat.CharId2BossId[templateId] = (sbyte)BossID;
            foreach (short id in Config.Boss.Instance[BossID].CharacterIdList)
            {
                Config.CharacterItem charConfig = Config.Character.Instance[id];
                if (charConfig.SpecialCombatSkeleton != -1)
                {
                    Config.CharacterItem taiwuConfig = Config.Character.Instance[templateId];
                    Helpers.SetPrivateField<sbyte>(taiwuConfig, "SpecialCombatSkeleton", charConfig.SpecialCombatSkeleton);
                    break;
                }
            }
        }


    }
}
