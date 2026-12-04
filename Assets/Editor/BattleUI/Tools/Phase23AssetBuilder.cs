#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Rouge.Battle.Loot;
using Rouge.Core.Data;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 2.3 数据资产生成器（蓝图 §4.4 ①）。
    /// 产物：8 条堕化词条 + 词条池 + 3 条深渊突变 + 突变池 + 隐藏容器「理智门槛」配置副本。
    /// 全部按固定路径复用，重复执行不会产生新 GUID、不会重复建资产（幂等）。
    /// 数值只写在 SO 里（蓝图 R12），C# 侧常量仅用于构建期校验。
    /// </summary>
    public static class Phase23AssetBuilder
    {
        public const string AffixFolder = "Assets/ScriptableObjects/Corruption/Affixes";
        public const string MutationFolder = "Assets/ScriptableObjects/Corruption/Mutations";
        public const string PoolFolder = "Assets/ScriptableObjects/Corruption";
        public const string AffixPoolPath = PoolFolder + "/CorruptionAffixPool.asset";
        public const string MutationPoolPath = PoolFolder + "/AbyssMutationPool.asset";
        public const string SanityGateConfigPath = PoolFolder + "/LootConfig_HiddenChest_SanityGate.asset";
        public const string SourceHiddenConfigPath = "Assets/ScriptableObjects/Loot/LootConfig_HiddenChest.asset";
        public const string LogPath = "B:/Unity/Phase23_assets.log";

        /// <summary>蓝图 §3.1 / §3.2 的权威数值：id, 名称, 需求 Tag, 伤害, 冷却, 距离, 角度, 腐化代价。</summary>
        private struct AffixRow
        {
            public string id;
            public string displayName;
            public string tag;
            public float damage;
            public float cooldown;
            public float range;
            public float angle;
            public int cost;
            public string description;

            public AffixRow(string id, string displayName, string tag, float damage, float cooldown,
                float range, float angle, int cost, string description)
            {
                this.id = id;
                this.displayName = displayName;
                this.tag = tag;
                this.damage = damage;
                this.cooldown = cooldown;
                this.range = range;
                this.angle = angle;
                this.cost = cost;
                this.description = description;
            }
        }

        private static readonly AffixRow[] Rows =
        {
            new AffixRow("affix_heavy", "重压", "", 0.35f, 1.00f, 0f, 0f, 3, "伤害 +35%，范围不变；每次施放 +3 腐化。"),
            new AffixRow("affix_carving", "刻痕", "", 0f, 1.00f, 0.60f, 0f, 2, "攻击距离 +0.6，伤害不变；每次施放 +2 腐化。"),
            new AffixRow("affix_broad", "扩界", "", 0f, 1.15f, 0f, 40f, 2, "攻击角度 +40°，冷却 ×1.15；每次施放 +2 腐化。"),
            new AffixRow("affix_bloodpact", "血契", "", 0.50f, 1.00f, 0f, 0f, 6, "伤害 +50%，代价沉重；每次施放 +6 腐化。"),
            new AffixRow("affix_afterimage", "残影", "slash", 0f, 0.75f, -0.30f, 0f, 3, "冷却 ×0.75，攻击距离 -0.3；每次施放 +3 腐化。"),
            new AffixRow("affix_sweep", "横扫", "slash", -0.15f, 1.00f, 0f, 70f, 2, "攻击角度 +70°，伤害 -15%；每次施放 +2 腐化。"),
            new AffixRow("affix_desecrate", "堕圣", "holy", 0.60f, 1.00f, 0f, -20f, 6, "伤害 +60%，攻击角度 -20°；每次施放 +6 腐化。"),
            new AffixRow("affix_devourlight", "噬光", "light", 0f, 0.60f, 0f, 0f, 4, "冷却 ×0.6；每次施放 +4 腐化。"),
        };

        private const int ExpectedAffixCount = 8;
        private const int ExpectedMutationCount = 3;

        [MenuItem("Rouge/Phase 2.3/① 生成 2.3 数据资产", false, 2310)]
        public static void BuildAssetsFromMenu()
        {
            // 菜单入口与批处理入口共用同一实现；不弹模态框，避免阻塞自动化调用。
            BuildAll();
            Debug.Log("[Phase23AssetBuilder] 结果明细见 " + LogPath);
        }

        /// <summary>供批处理 / PlayMode 前置调用；不弹窗。</summary>
        public static void BuildAll()
        {
            ResetLog();
            Log("=== Phase 2.3 数据资产构建 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");

            EnsureFolder(AffixFolder);
            EnsureFolder(MutationFolder);

            CorruptionAffixSO[] affixes = BuildAffixes();
            CorruptionAffixPoolSO affixPool = BuildAffixPool(affixes);
            AbyssMutationSO[] mutations = BuildMutations();
            AbyssMutationPoolSO mutationPool = BuildMutationPool(mutations);
            LootContainerConfigSO gate = BuildSanityGateConfig();

            AssetDatabase.SaveAssets();

            int pass = 0;
            int fail = 0;
            Verify("pool.affixCount", affixPool != null && affixPool.Count == ExpectedAffixCount,
                "count=" + (affixPool != null ? affixPool.Count : -1), ref pass, ref fail);
            Verify("pool.mutationCount", mutationPool != null && mutationPool.Count == ExpectedMutationCount,
                "count=" + (mutationPool != null ? mutationPool.Count : -1), ref pass, ref fail);
            Verify("pool.affixUnique", affixPool != null && affixPool.ValidatePool() == null,
                "validate=" + (affixPool != null ? (affixPool.ValidatePool() ?? "null") : "pool=null"), ref pass, ref fail);
            Verify("pool.mutationUnique", mutationPool != null && mutationPool.ValidatePool() == null,
                "validate=" + (mutationPool != null ? (mutationPool.ValidatePool() ?? "null") : "pool=null"), ref pass, ref fail);
            Verify("loot.sanityGateConfig", gate != null && gate.RequireSanityForInteraction
                && gate.SanityRevealThreshold > 0f, "path=" + SanityGateConfigPath, ref pass, ref fail);

            // 8 条数值与蓝图逐项比对（A-27 的构建期前置校验）。
            for (int i = 0; i < Rows.Length && affixPool != null; i++)
            {
                CorruptionAffixSO affix = affixPool.GetById(Rows[i].id);
                bool ok = affix != null
                    && Mathf.Approximately(affix.damageMultiplierBonus, Rows[i].damage)
                    && Mathf.Approximately(affix.cooldownMultiplier, Rows[i].cooldown)
                    && Mathf.Approximately(affix.hitRangeBonus, Rows[i].range)
                    && Mathf.Approximately(affix.hitAngleBonus, Rows[i].angle)
                    && affix.corruptionCost == Rows[i].cost
                    && string.Equals(affix.requiredSkillTag, Rows[i].tag, StringComparison.Ordinal);
                Verify("affix." + Rows[i].id, ok,
                    affix == null ? "asset=null" : string.Format("dmg={0} cd={1} range={2} angle={3} cost={4} tag='{5}'",
                        affix.damageMultiplierBonus, affix.cooldownMultiplier, affix.hitRangeBonus,
                        affix.hitAngleBonus, affix.corruptionCost, affix.requiredSkillTag), ref pass, ref fail);
            }

            Log("# SUMMARY pass=" + pass + " fail=" + fail);
            Debug.Log("[Phase23AssetBuilder] DONE pass=" + pass + " fail=" + fail);
        }

        private static CorruptionAffixSO[] BuildAffixes()
        {
            CorruptionAffixSO[] result = new CorruptionAffixSO[Rows.Length];
            for (int i = 0; i < Rows.Length; i++)
            {
                AffixRow row = Rows[i];
                string path = AffixFolder + "/Affix_" + row.id + ".asset";
                CorruptionAffixSO affix = EnsureAsset<CorruptionAffixSO>(path);
                if (affix == null)
                {
                    Log("ERROR 无法创建词条资产 " + path);
                    continue;
                }

                affix.id = row.id;
                affix.displayName = row.displayName;
                affix.description = row.description;
                affix.requiredSkillTag = row.tag;
                affix.damageMultiplierBonus = row.damage;
                affix.cooldownMultiplier = row.cooldown;
                affix.hitRangeBonus = row.range;
                affix.hitAngleBonus = row.angle;
                affix.corruptionCost = row.cost;
                affix.Sanitize();
                Edit(affix);
                result[i] = affix;
                Verify("asset.affix." + row.id, true, "path=" + path, ref _dummyPass, ref _dummyFail);
            }

            return result;
        }

        private static CorruptionAffixPoolSO BuildAffixPool(CorruptionAffixSO[] affixes)
        {
            CorruptionAffixPoolSO pool = EnsureAsset<CorruptionAffixPoolSO>(AffixPoolPath);
            if (pool == null)
            {
                Log("ERROR 无法创建词条池 " + AffixPoolPath);
                return null;
            }

            pool.affixes = affixes;
            Edit(pool);
            Verify("asset.affixPool", true, "path=" + AffixPoolPath, ref _dummyPass, ref _dummyFail);
            return pool;
        }

        private static AbyssMutationSO[] BuildMutations()
        {
            AbyssMutationSO echo = EnsureMutation("Mutation_Echo", "mutation_echo", "回响",
                AbyssMutationKind.CooldownEcho, 0.2f, 2f, 3, 3f, 0, 0,
                "技能命中后 2 秒内，另一个技能槽冷却 -20%。");
            AbyssMutationSO rift = EnsureMutation("Mutation_Rift", "mutation_rift", "裂界",
                AbyssMutationKind.DamageStack, 0.15f, 0f, 3, 3f, 1, 0,
                "同一目标 3 秒内被本职业技能连续命中，每层伤害 +15%（最多 3 层），每层使腐化 +1。");
            AbyssMutationSO hunger = EnsureMutation("Mutation_Hunger", "mutation_hunger", "饥渴",
                AbyssMutationKind.SanityHunger, 0.25f, 0f, 3, 3f, 0, 1,
                "技能伤害 +25%，但每次施放 -1 理智。");
            return new[] { echo, rift, hunger };
        }

        private static AbyssMutationSO EnsureMutation(string assetName, string id, string displayName,
            AbyssMutationKind kind, float magnitude, float durationSeconds, int maxStacks, float windowSeconds,
            int corruptionPerStack, int sanityCostPerCast, string description)
        {
            string path = MutationFolder + "/" + assetName + ".asset";
            AbyssMutationSO mutation = EnsureAsset<AbyssMutationSO>(path);
            if (mutation == null)
            {
                Log("ERROR 无法创建突变资产 " + path);
                return null;
            }

            mutation.id = id;
            mutation.displayName = displayName;
            mutation.description = description;
            mutation.kind = kind;
            mutation.magnitude = magnitude;
            mutation.durationSeconds = durationSeconds;
            mutation.maxStacks = maxStacks;
            mutation.windowSeconds = windowSeconds;
            mutation.corruptionPerStack = corruptionPerStack;
            mutation.sanityCostPerCast = sanityCostPerCast;
            mutation.Sanitize();
            Edit(mutation);
            Verify("asset.mutation." + id, true, "path=" + path, ref _dummyPass, ref _dummyFail);
            return mutation;
        }

        private static AbyssMutationPoolSO BuildMutationPool(AbyssMutationSO[] mutations)
        {
            AbyssMutationPoolSO pool = EnsureAsset<AbyssMutationPoolSO>(MutationPoolPath);
            if (pool == null)
            {
                Log("ERROR 无法创建突变池 " + MutationPoolPath);
                return null;
            }

            pool.mutations = mutations;
            Edit(pool);
            Verify("asset.mutationPool", true, "path=" + MutationPoolPath, ref _dummyPass, ref _dummyFail);
            return pool;
        }

        /// <summary>
        /// 隐藏容器需要「理智 &lt; 60 才能交互」，但原配置资产不在本任务写域内，
        /// 因此在写域内复制一份门槛配置，再由 Phase23SceneBuilder 把场景实例指向它。
        /// </summary>
        private static LootContainerConfigSO BuildSanityGateConfig()
        {
            LootContainerConfigSO source = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(SourceHiddenConfigPath);
            if (source == null)
            {
                Log("ERROR 缺少源配置 " + SourceHiddenConfigPath + "，跳过理智门槛副本");
                return null;
            }

            // 用 AssetDatabase.CopyAsset 在文件层复制（含正确导入），
            // 避免「先 CreateAsset 空实例、再 CopySerialized 覆盖」触发
            // NativeFormatImporter 的 inconsistent result 警告。
            LootContainerConfigSO gate = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(SanityGateConfigPath);
            if (gate == null)
            {
                if (!AssetDatabase.CopyAsset(SourceHiddenConfigPath, SanityGateConfigPath))
                {
                    Log("ERROR 复制理智门槛配置失败：" + SanityGateConfigPath);
                    return null;
                }

                AssetDatabase.ImportAsset(SanityGateConfigPath,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                gate = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(SanityGateConfigPath);
                Log("复制资产 " + SourceHiddenConfigPath + " → " + SanityGateConfigPath);
            }

            if (gate == null)
            {
                Log("ERROR 无法加载理智门槛配置 " + SanityGateConfigPath);
                return null;
            }

            SerializedObject so = new SerializedObject(gate);
            Set(so, "containerType", (int)ContainerType.Hidden);
            Set(so, "sanityRevealThreshold", 60f);
            Set(so, "requireSanityForInteraction", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            Edit(gate);
            Verify("asset.sanityGate", gate.RequireSanityForInteraction && Mathf.Approximately(gate.SanityRevealThreshold, 60f),
                "threshold=" + gate.SanityRevealThreshold + " require=" + gate.RequireSanityForInteraction,
                ref _dummyPass, ref _dummyFail);
            return gate;
        }

        // ---------- 基础设施 ----------

        private static int _dummyPass;
        private static int _dummyFail;

        private static void Verify(string id, bool ok, string detail, ref int pass, ref int fail)
        {
            if (ok)
            {
                pass++;
            }
            else
            {
                fail++;
            }

            Log((ok ? "PASS" : "FAIL") + " | " + id + " | " + detail);
            if (!ok)
            {
                Debug.LogError("[Phase23AssetBuilder] FAIL " + id + " :: " + detail);
            }
        }

        private static T EnsureAsset<T>(string path) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            Log("创建资产 " + path);
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static void Edit(UnityEngine.Object asset)
        {
            if (asset == null)
            {
                return;
            }

            EditorUtility.SetDirty(asset);
            string path = AssetDatabase.GetAssetPath(asset);
            if (!string.IsNullOrEmpty(path))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
        }

        private static void Set(SerializedObject so, string field, int value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.intValue = value;
        }

        private static void Set(SerializedObject so, string field, float value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.floatValue = value;
        }

        private static void Set(SerializedObject so, string field, bool value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Log("MISSING FIELD " + so.targetObject.GetType().Name + "." + field);
                return;
            }

            property.boolValue = value;
        }

        private static void EnsureFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string[] parts = folderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }

        private static readonly StringBuilder Buffer = new StringBuilder();

        private static void ResetLog()
        {
            try
            {
                File.WriteAllText(LogPath, string.Empty, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Phase23AssetBuilder] 无法写日志 " + LogPath + " :: " + exception.Message);
            }
        }

        private static void Log(string message)
        {
            Buffer.Clear();
            Buffer.Append('[').Append(DateTime.Now.ToString("HH:mm:ss")).Append("] ").Append(message);
            try
            {
                File.AppendAllText(LogPath, Buffer.ToString() + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception)
            {
                // 日志失败不影响构建。
            }

            Debug.Log("[Phase23AssetBuilder] " + message);
        }
    }
}
#endif
