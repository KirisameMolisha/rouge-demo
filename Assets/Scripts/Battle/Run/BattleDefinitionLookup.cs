using System;
using System.Collections.Generic;
using System.Text;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 战斗场景内的「id → ScriptableObject」解析器（技能 / 物品）。
    ///
    /// 背景：项目当前没有技能目录 SO，也没有物品运行时目录 SO，<c>Assets/Resources</c> 下只有 DOTween 设置。
    /// 但战斗场景加载时，玩家预制体已序列化引用 Q/E 技能资产，掉落容器配置 / 结算面板已引用物品资产，
    /// 因此 <see cref="Resources.FindObjectsOfTypeAll{T}"/> 能覆盖当前项目的全部技能与物品资产。
    ///
    /// 约定：
    /// · 只做「已加载资产」解析，找不到就返回 null，由调用方回退到预制体默认值，绝不凭空创建资产；
    /// · 键做归一化（小写 + 去分隔符），并对 id / 资产名 / 去类别前缀三种写法建别名，
    ///   因此 <c>skill_q_holyslash</c>、<c>Skill_Q_HolySlash</c>、<c>q_holyslash</c> 都能命中同一资产；
    /// · 同名键「先注册者优先」，重复注册不会覆盖既有资产引用，避免不同场景互相污染；
    /// · 静态缓存只持有资产引用，不持有场景对象，跨场景加载安全；测试可用 <see cref="Invalidate"/> 重置。
    /// </summary>
    public static class BattleDefinitionLookup
    {
        private static readonly Dictionary<string, SkillDefinitionSO> s_skills =
            new Dictionary<string, SkillDefinitionSO>(StringComparer.Ordinal);

        private static readonly Dictionary<string, ItemDefinitionSO> s_items =
            new Dictionary<string, ItemDefinitionSO>(StringComparer.Ordinal);

        private static bool s_skillScanDone;
        private static bool s_itemScanDone;
        private static bool s_scanning;

        /// <summary>已登记的技能键数量（观测 / 测试用）。</summary>
        public static int SkillKeyCount { get { return s_skills.Count; } }

        /// <summary>已登记的物品键数量（观测 / 测试用）。</summary>
        public static int ItemKeyCount { get { return s_items.Count; } }

        /// <summary>清空缓存并允许下一次查询重新扫描已加载资产。</summary>
        public static void Invalidate()
        {
            s_skills.Clear();
            s_items.Clear();
            s_skillScanDone = false;
            s_itemScanDone = false;
        }

        /// <summary>显式登记一个技能定义（供未来的技能目录 / 测试注入使用）。</summary>
        public static void RegisterSkill(SkillDefinitionSO skill)
        {
            if (skill == null)
            {
                return;
            }

            string[] keys = BuildKeys(skill.Id, skill.name, SkillPrefixes);
            for (int i = 0; i < keys.Length; i++)
            {
                if (!s_skills.ContainsKey(keys[i]))
                {
                    s_skills.Add(keys[i], skill);
                }
            }
        }

        /// <summary>显式登记一个物品定义（供未来的物品目录 / 场景物品表使用）。</summary>
        public static void RegisterItem(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return;
            }

            string[] keys = BuildKeys(item.Id, item.name, ItemPrefixes);
            for (int i = 0; i < keys.Length; i++)
            {
                if (!s_items.ContainsKey(keys[i]))
                {
                    s_items.Add(keys[i], item);
                }
            }
        }

        /// <summary>批量登记物品定义（结算面板的 Inspector 物品表可直接灌入）。</summary>
        public static void RegisterItems(IEnumerable<ItemDefinitionSO> items)
        {
            if (items == null)
            {
                return;
            }

            foreach (ItemDefinitionSO item in items)
            {
                RegisterItem(item);
            }
        }

        /// <summary>
        /// 按技能 id（或资产名）解析技能定义；找不到返回 null。
        /// </summary>
        public static SkillDefinitionSO FindSkill(string skillId)
        {
            string[] queries = BuildQueryKeys(skillId, SkillPrefixes);
            if (queries.Length == 0)
            {
                return null;
            }

            EnsureSkillScan();
            for (int i = 0; i < queries.Length; i++)
            {
                SkillDefinitionSO found;
                if (s_skills.TryGetValue(queries[i], out found))
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>
        /// 按物品 id（或资产名）解析物品定义；找不到返回 null。
        /// </summary>
        public static ItemDefinitionSO FindItem(string itemId)
        {
            string[] queries = BuildQueryKeys(itemId, ItemPrefixes);
            if (queries.Length == 0)
            {
                return null;
            }

            EnsureItemScan();
            for (int i = 0; i < queries.Length; i++)
            {
                ItemDefinitionSO found;
                if (s_items.TryGetValue(queries[i], out found))
                {
                    return found;
                }
            }

            return null;
        }

        // ───────────────────────────── 扫描 ─────────────────────────────

        private static void EnsureSkillScan()
        {
            if (s_skillScanDone)
            {
                return;
            }

            s_skillScanDone = true;
            if (s_scanning)
            {
                // 防御：扫描期间若有资产 getter 触发再次查询，直接放行（此时缓存可能不完整）。
                return;
            }

            s_scanning = true;
            try
            {
                // 先加载 Resources 目录下的技能资产：新增技能 SO（如破阵重斩 / 圣疗术）不一定被场景或
                // 预制体引用，单靠 FindObjectsOfTypeAll 在真机运行时可能根本不会把它们载入内存。
                SkillDefinitionSO[] resourceSkills = Resources.LoadAll<SkillDefinitionSO>(string.Empty);
                for (int i = 0; i < resourceSkills.Length; i++)
                {
                    RegisterSkill(resourceSkills[i]);
                }

                SkillDefinitionSO[] loaded = Resources.FindObjectsOfTypeAll<SkillDefinitionSO>();
                for (int i = 0; i < loaded.Length; i++)
                {
                    RegisterSkill(loaded[i]);
                }
            }
            finally
            {
                s_scanning = false;
            }
        }

        private static void EnsureItemScan()
        {
            if (s_itemScanDone)
            {
                return;
            }

            s_itemScanDone = true;
            if (s_scanning)
            {
                return;
            }

            s_scanning = true;
            try
            {
                ItemDefinitionSO[] loaded = Resources.FindObjectsOfTypeAll<ItemDefinitionSO>();
                for (int i = 0; i < loaded.Length; i++)
                {
                    RegisterItem(loaded[i]);
                }
            }
            finally
            {
                s_scanning = false;
            }
        }

        // ───────────────────────────── 键归一化 ─────────────────────────────

        private static readonly string[] SkillPrefixes = { "skill" };

        private static readonly string[] ItemPrefixes = { "item", "loot", "consumable", "build" };

        /// <summary>把 id / 资产名 / 去前缀写法归一化成查询键（去重、保持顺序）。</summary>
        private static string[] BuildQueryKeys(string raw, string[] prefixes)
        {
            List<string> keys = new List<string>(6);
            AddKey(keys, raw);
            AddKey(keys, NormalizeKey(raw));

            if (!string.IsNullOrEmpty(raw))
            {
                for (int i = 0; i < prefixes.Length; i++)
                {
                    AddKey(keys, StripCategoryPrefix(raw, prefixes[i]));
                }
            }

            return keys.ToArray();
        }

        /// <summary>为「定义」建立 id / 资产名 / 去前缀别名。</summary>
        private static string[] BuildKeys(string rawId, string assetName, string[] prefixes)
        {
            List<string> keys = new List<string>(8);
            AddKey(keys, rawId);
            AddKey(keys, assetName);

            for (int i = 0; i < prefixes.Length; i++)
            {
                AddKey(keys, StripCategoryPrefix(rawId, prefixes[i]));
                AddKey(keys, StripCategoryPrefix(assetName, prefixes[i]));
            }

            return keys.ToArray();
        }

        private static void AddKey(List<string> keys, string raw)
        {
            string key = NormalizeKey(raw);
            if (key.Length == 0 || keys.Contains(key))
            {
                return;
            }

            keys.Add(key);
        }

        /// <summary>小写 + 只保留字母数字（含中文），使 id 与资产名忽略大小写与下划线差异。</summary>
        public static string NormalizeKey(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c))
                {
                    builder.Append(char.ToLowerInvariant(c));
                }
            }

            return builder.ToString();
        }

        /// <summary>去掉类别前缀（如 skill_ / loot_ / consumable_ / build_ / item_），返回剩余部分。</summary>
        private static string StripCategoryPrefix(string raw, string prefix)
        {
            if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(prefix))
            {
                return raw;
            }

            string trimmed = raw.Trim();
            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            int index = prefix.Length;
            while (index < trimmed.Length && !char.IsLetterOrDigit(trimmed[index]))
            {
                index++;
            }

            return index < trimmed.Length ? trimmed.Substring(index) : trimmed;
        }
    }
}
