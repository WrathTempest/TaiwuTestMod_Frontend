using CharacterDataMonitor;
using Config;
using Game.Components.Character;
using Game.Views.CharacterMenu.Team;
using Game.Views.Combat;
using Game.Views.Select;
using GameData.Domains.Character.Display;
using GameData.Domains.CombatSkill;
using GameData.Domains.Item.Display;
using GameData.Domains.World;
using HarmonyLib;
using Spine;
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
using TaiwuTestMod_Frontend.BossAnimPatches;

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
        public static bool DumpJson = false;

        private Harmony harmony;

        public override void Initialize()
        {
            Debug.LogWarning($"Loading FrontEnd Plugin!");
            ModIdResolver.Log = s => Debug.LogWarning(s);
            this.harmony = Harmony.CreateAndPatchAll(typeof(TaiwuTestMod_FrontendPlugin), null);
            harmony.PatchAll(typeof(BossCast));
            pluginDir = ModManager.GetModInfo(base.ModIdStr).DirectoryName;
            DataFileHandler.DumpAllConfigs();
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
            ModManager.GetSetting(base.ModIdStr, "DumpJson", ref DumpJson);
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

        //Patch for release version so that there is no crash when reverting from being a boss
        [HarmonyPatch(typeof(CombatAnimationUtils), nameof(CombatAnimationUtils.UpdateSkeletonWeapon))]
        [HarmonyPrefix]
        public static bool UpdateSkeletonPatch(ISkeletonAnimation skeleton, int weaponTemplateId)
        {
            // Skip the original method if the skeleton is unavailable.
            if (skeleton == null || skeleton.Skeleton == null)
                return false;

            WeaponItem configData = Weapon.Instance[weaponTemplateId];

            if (configData == null)
                return false;

            SetWeaponAttachment(skeleton, "Weapons_L", configData.CombatPictureL);
            SetWeaponAttachment(skeleton, "Weapons_R", configData.CombatPictureR);

            // Skip the original method.
            return false;
        }

        private static void SetWeaponAttachment(
        ISkeletonAnimation skeleton,
        string slotName,
        string attachmentName)
        {
            Skeleton spineSkeleton = skeleton.Skeleton;

            Slot slot = spineSkeleton.FindSlot(slotName);

            // The skeleton might not even have this weapon slot.
            if (slot == null)
                return;

            // Handle empty attachment names.
            if (string.IsNullOrEmpty(attachmentName))
            {
                slot.Attachment = null;
                return;
            }

            // Check whether the attachment exists in the current skeleton.
            Attachment attachment = spineSkeleton.GetAttachment(
                slotName,
                attachmentName
            );

            // Check whether the game provides an external attachment.
            Attachment externAttachment = skeleton.GetExternAttachment(
                slotName,
                attachmentName
            );

            if (attachment != null)
            {
                // Normal attachment exists.
                spineSkeleton.SetAttachment(slotName, attachmentName);
            }
            else if (externAttachment == null)
            {
                // Neither the normal nor external attachment exists.
                // Hide the weapon instead of throwing an exception.
                slot.Attachment = null;
            }

            // Preserve the original external attachment override.
            if (externAttachment != null)
            {
                slot.Attachment = externAttachment;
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
            Debug.LogWarning($"In UpdateAge Patch!");
            AgeHealthMonitor _ageHealthMonitor = Helpers.GetPrivateField<AgeHealthMonitor>(__instance, "_ageHealthMonitor");
            if (_ageHealthMonitor.CharacterId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            if (!Character.Instance[_ageHealthMonitor.TemplateId].HideAge) return;       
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

        [HarmonyPatch(typeof(UI_CharacterMenuTeam), "UpdateCharInfoState")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void HideAgePatch(UI_CharacterMenuTeam __instance, int charId, Refers charRefers)
        {
            Debug.LogWarning($"In UpdateCharInfoState Patch!");
            if (charId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            if (!SetImmortal) return;
            TextMeshProUGUI ageLabel = charRefers.CGet<TextMeshProUGUI>("AgeLabel");
            ageLabel.text = "<color=#fda63a>Immortal</color>";
        }

        [HarmonyPatch(typeof(CharacterAge), nameof(CharacterAge.FillElement))]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void HideAgePatch(CharacterAge __instance)
        {
            Debug.LogWarning($"In FillElement Patch!");
            AgeHealthMonitor Item = Helpers.GetPrivateProperty<AgeHealthMonitor>(__instance, "Item");
            if (Item.CharacterId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            if (!SetImmortal) return;
            TextMeshProUGUI _ageLabel = Helpers.GetPrivateField<TextMeshProUGUI>(__instance, "_ageLabel");
            _ageLabel.text = "<color=#fda63a>Immortal</color>";
        }


        //only these patches seem to work now in release version
        [HarmonyPatch(typeof(ViewCharacterMenuTeam), "GetAgeDisplayString")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void SetAgeTip(ViewCharacterMenuTeam __instance, GroupCharDisplayData data, ref string __result)
        {
            if (data.CharacterId != SingletonObject.getInstance<BasicGameData>().TaiwuCharId) return;
            if (!SetImmortal) return;
            Debug.LogWarning($"In Team.GetAgeDisplayString Patch!");
            __result = "-";
        }

        [HarmonyPatch(typeof(CharacterCircle), "SetAgeTip")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void SetAgeTip(CharacterCircle __instance, CharacterDisplayData displayData)
        {
            if (__instance == null) return;
            if (displayData == null) return;
            if (!SetImmortal) return;

            var gameData = SingletonObject.getInstance<BasicGameData>();
            if (gameData == null) return;

            if (displayData.CharacterId != gameData.TaiwuCharId) return;

            TooltipInvoker ageTip = null;

            try
            {
                ageTip = Helpers.GetPrivateField<TooltipInvoker>(__instance, "ageTip");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"Failed to retrieve ageTip field: {ex}");
                return;
            }

            if (ageTip == null) return;

            Debug.LogWarning("In SetAgeTip Patch!");
            ageTip.enabled = false;
        }

        [HarmonyPatch(typeof(CharacterCircle), "SetBirthAndAge")]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void SetBirthAndAge(CharacterCircle __instance, CharacterDisplayData displayData)
        {
            if (__instance == null) return;
            if (displayData == null) return;
            if (!SetImmortal) return;

            var gameData = SingletonObject.getInstance<BasicGameData>();
            if (gameData == null) return;

            if (displayData.CharacterId != gameData.TaiwuCharId) return;

            TextMeshProUGUI age = Helpers.GetPrivateField<TextMeshProUGUI>(__instance, "age");
            TextMeshProUGUI birth = Helpers.GetPrivateField<TextMeshProUGUI>(__instance, "birth");

            if (age == null || birth == null) return;

            Debug.LogWarning("In SetBirthAndAge Patch!");
            age.text = "<color=#fda63a>Immortal</color>";
            birth.text = "-";
        }

        [HarmonyPatch(typeof(ChallengeModeData), nameof(ChallengeModeData.ApplyChallengeModeBuildingWorkHard))]
        [HarmonyPostfix]
        [HarmonyPriority(0)]
        public static void FastBuilding(ChallengeModeData __instance, ref int needProgress)
        {
            needProgress = 0;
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
