using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Rouge.Battle.Blessing;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>角色详情面板的页签。</summary>
    public enum CharacterPanelPage
    {
        /// <summary>属性页：基础属性 + 双轴 + 词条 / 赐福 / 突变。</summary>
        Attributes = 0,

        /// <summary>技能树页：复用 <see cref="SkillTreePlaceholderUI"/>。</summary>
        SkillTree = 1,
    }

    /// <summary>一条属性行的展示文案（主值 + 次要说明）。</summary>
    public readonly struct BattleStatLine
    {
        public readonly string Value;
        public readonly string Detail;

        public BattleStatLine(string value, string detail)
        {
            Value = value ?? string.Empty;
            Detail = detail ?? string.Empty;
        }
    }

    /// <summary>
    /// ▸ 模块：BattleStatFormat（战斗数值展示口径）
    ///   是什么：把运行时真值（Health / PlayerCombat / PlayerMotor / PlayerSkillController /
    ///           PlayerInventory / RunAxesController / PlayerStatAggregator）翻译成中文文案的**唯一**入口。
    ///   怎么用：CharacterPanelUI（角色详情）与 InventoryPanelUI（背包左栏）共用，避免两处口径漂移。
    ///   约束：只做展示，不写入任何战斗状态；数值全部来自运行时组件或 PlayerStatAggregator 的观测值，
    ///         找不到数据源时一律降级为「—」，绝不写死效果数值（蓝图 R12）。
    /// </summary>
    public static class BattleStatFormat
    {
        /// <summary>缺数据源时的占位符。</summary>
        public const string Dash = "—";

        private static readonly FieldInfo CombatComboField =
            typeof(PlayerCombat).GetField("combo", BindingFlags.Instance | BindingFlags.NonPublic);

        private static FieldInfo attackStepDamageField;

        // ───────────────────────────── 基础格式化 ─────────────────────────────

        public static string FormatInt(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatWeight(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "0";
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static string FormatSeconds(float value)
        {
            if (value < 0f || float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            return value.ToString("0.0", CultureInfo.InvariantCulture) + " 秒";
        }

        public static string FormatSpeed(float value)
        {
            if (value < 0f || float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            return value.ToString("0.00", CultureInfo.InvariantCulture) + " 米/秒";
        }

        /// <summary>0~1 的比例 → 「68%」。</summary>
        public static string FormatRatioPercent(float ratio)
        {
            if (float.IsNaN(ratio) || float.IsInfinity(ratio)) ratio = 0f;
            return Mathf.RoundToInt(Mathf.Clamp01(ratio) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>倍率差值（0.35）→ 「+35%」；-0.25 → 「-25%」。</summary>
        public static string FormatSignedPercent(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            int percent = Mathf.RoundToInt(value * 100f);
            if (percent == 0) return "±0%";
            return (percent > 0 ? "+" : "-") + Mathf.Abs(percent).ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>倍率 → 「×1.25」。</summary>
        public static string FormatMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier <= 0f) multiplier = 1f;
            return "×" + multiplier.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // ───────────────────────────── 枚举文案 ─────────────────────────────

        public static string GetStatKindName(BuildStatKind kind)
        {
            switch (kind)
            {
                case BuildStatKind.MaxHp:
                    return "生命上限";
                case BuildStatKind.MoveSpeed:
                    return "移速";
                case BuildStatKind.AttackDamage:
                    return "攻击伤害";
                case BuildStatKind.Defense:
                    return "防御";
                case BuildStatKind.SkillCooldown:
                    return "技能冷却";
                case BuildStatKind.MaxSanity:
                    return "理智上限";
                default:
                    return "属性";
            }
        }

        public static string GetRarityLabel(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Rare:
                    return "稀有";
                case BlessingRarity.Epic:
                    return "史诗";
                default:
                    return "普通";
            }
        }

        public static Color GetRarityColor(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Rare:
                    return new Color(0.42f, 0.64f, 0.95f);
                case BlessingRarity.Epic:
                    return new Color(0.72f, 0.48f, 0.95f);
                default:
                    return new Color(0.78f, 0.78f, 0.78f);
            }
        }

        public static string GetSlotLabel(int slot)
        {
            switch (slot)
            {
                case PlayerSkillController.SlotQ:
                    return "Q";
                case PlayerSkillController.SlotE:
                    return "E";
                default:
                    return "槽" + FormatInt(slot);
            }
        }

        // ───────────────────────────── 加成 / 词条文案 ─────────────────────────────

        /// <summary>单条属性加成的可读文案（与 PlayerStatAggregator 的聚合口径一致）。</summary>
        public static string DescribeModifier(BuildStatModifier modifier)
        {
            if (modifier.IsZero) return string.Empty;

            string name = GetStatKindName(modifier.kind);
            // 注意口径差异：MaxSanity 在 PlayerStatAggregator 里是「base*(1+percent)+flat」，
            // flat 是点数而不是乘区，因此不能并进倍率类一起展示。
            bool isMultiplierKind =
                modifier.kind == BuildStatKind.MoveSpeed ||
                modifier.kind == BuildStatKind.AttackDamage ||
                modifier.kind == BuildStatKind.SkillCooldown;

            if (isMultiplierKind)
            {
                // 倍率类：final = 1 * (1 + Σpercent) + Σflat → 直接合成一个倍率展示。
                float multiplier = 1f + modifier.percent + modifier.flat;
                return name + " " + FormatMultiplier(multiplier);
            }

            int flat = Mathf.RoundToInt(modifier.flat);
            string text = name;
            if (flat != 0)
            {
                text += flat > 0 ? " +" : " -";
                text += Mathf.Abs(flat).ToString(CultureInfo.InvariantCulture);
            }

            if (!Mathf.Approximately(modifier.percent, 0f))
            {
                text += "（" + FormatSignedPercent(modifier.percent) + "）";
            }

            return text;
        }

        public static string DescribeModifiers(BuildStatModifier[] modifiers)
        {
            if (modifiers == null || modifiers.Length == 0) return "无属性加成";

            List<string> parts = new List<string>(modifiers.Length);
            for (int i = 0; i < modifiers.Length; i++)
            {
                string part = DescribeModifier(modifiers[i]);
                if (!string.IsNullOrEmpty(part)) parts.Add(part);
            }

            return parts.Count == 0 ? "无属性加成" : string.Join("、", parts.ToArray());
        }

        /// <summary>技能侵蚀（腐化词条）的效果摘要。</summary>
        public static string DescribeErosionModifier(in SkillErosionModifier modifier)
        {
            List<string> parts = new List<string>(5);

            if (!Mathf.Approximately(modifier.damageMultiplierBonus, 0f))
            {
                parts.Add("伤害 " + FormatMultiplier(1f + modifier.damageMultiplierBonus));
            }

            float cooldown = modifier.ResolveCooldownMultiplier();
            if (!Mathf.Approximately(cooldown, 1f))
            {
                parts.Add("冷却 " + FormatMultiplier(cooldown));
            }

            if (!Mathf.Approximately(modifier.hitRangeBonus, 0f))
            {
                parts.Add("范围 +" + FormatWeight(modifier.hitRangeBonus) + " 米");
            }

            if (!Mathf.Approximately(modifier.hitAngleBonus, 0f))
            {
                parts.Add("张角 +" + FormatWeight(modifier.hitAngleBonus) + "°");
            }

            if (modifier.corruptionCost != 0)
            {
                parts.Add("腐化 +" + FormatInt(modifier.corruptionCost));
            }

            return parts.Count == 0 ? "无数值影响" : string.Join("｜", parts.ToArray());
        }

        // ───────────────────────────── 属性行：生命 ─────────────────────────────

        public static BattleStatLine HpLine(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null)
            {
                return new BattleStatLine(Dash, "未找到 Health");
            }

            int current = Mathf.Max(0, health.CurrentHp);
            int max = Mathf.Max(1, health.MaxHp);
            int bonus = aggregator != null ? aggregator.AppliedMaxHpBonus : 0;

            string value = FormatInt(current) + " / " + FormatInt(max);
            string detail = bonus != 0
                ? "上限 " + (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus))
                : FormatRatioPercent(max > 0 ? (float)current / max : 0f);
            return new BattleStatLine(value, detail);
        }

        public static string HpTooltip(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return "未找到 Health 组件，无法读取生命值。";

            int current = Mathf.Max(0, health.CurrentHp);
            int max = Mathf.Max(1, health.MaxHp);
            int bonus = aggregator != null ? aggregator.AppliedMaxHpBonus : 0;

            string text = "生命：当前 " + FormatInt(current) + " / " + FormatInt(max)
                          + "（" + FormatRatioPercent(max > 0 ? (float)current / max : 0f) + "）";
            text += "\n防御：-" + FormatInt(Mathf.Max(0, health.Defense)) + " 点伤害";
            text += "\n构筑生命上限加成：" + (bonus == 0 ? "无" : (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)));
            if (health.IsDead) text += "\n状态：已阵亡";
            return text;
        }

        // ───────────────────────────── 属性行：攻击 ─────────────────────────────

        public static BattleStatLine AttackLine(PlayerCombat combat, PlayerStatAggregator aggregator)
        {
            if (combat == null) return new BattleStatLine(Dash, "未找到 PlayerCombat");

            float multiplier = aggregator != null ? aggregator.AppliedDamageMultiplier : combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            if (baseDamages == null || baseDamages.Length == 0)
            {
                return new BattleStatLine(FormatMultiplier(multiplier), "无法读取连击配置");
            }

            int[] finals = new int[baseDamages.Length];
            int sum = 0;
            for (int i = 0; i < baseDamages.Length; i++)
            {
                finals[i] = Mathf.Max(1, Mathf.RoundToInt(baseDamages[i] * multiplier));
                sum += finals[i];
            }

            float average = finals.Length > 0 ? (float)sum / finals.Length : 0f;
            return new BattleStatLine(
                string.Join(" / ", ToStringArray(finals)),
                "倍率 " + FormatMultiplier(multiplier) + "｜均值 " + average.ToString("0.#", CultureInfo.InvariantCulture));
        }

        public static string AttackTooltip(PlayerCombat combat, PlayerStatAggregator aggregator)
        {
            if (combat == null) return "未找到 PlayerCombat 组件，无法读取普攻配置。";

            float multiplier = aggregator != null ? aggregator.AppliedDamageMultiplier : combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            string text = "伤害公式：每段基础值 × 伤害倍率（夹 0.1~5），结果至少 1 点。";
            text += "\n当前伤害倍率：" + FormatMultiplier(multiplier);
            if (aggregator != null && aggregator.IsConfigured)
            {
                text += "（构筑合计 " + FormatSignedPercent(multiplier - 1f) + "）";
            }

            if (baseDamages == null || baseDamages.Length == 0)
            {
                text += "\n无法读取 PlayerCombat 的连击段配置。";
                return text;
            }

            for (int i = 0; i < baseDamages.Length; i++)
            {
                int final = Mathf.Max(1, Mathf.RoundToInt(baseDamages[i] * multiplier));
                text += "\n第 " + FormatInt(i + 1) + " 段：基础 " + FormatInt(baseDamages[i]) + " → " + FormatInt(final);
            }

            if (combat.IsAttacking)
            {
                text += "\n状态：连击中（第 " + FormatInt(combat.ComboIndex + 1) + " 段）";
            }

            return text;
        }

        // ───────────────────────────── 属性行：移速 ─────────────────────────────

        // ───────────────────── 单行紧凑摘要（背包面板左栏复用） ─────────────────────

        /// <summary>「攻击：×1.00（12/15/22）」——背包面板左栏的单行摘要；无组件时给出占位符。</summary>
        public static string CompactAttackLine(PlayerCombat combat)
        {
            if (combat == null) return "攻击：" + Dash;

            float multiplier = combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            if (baseDamages == null || baseDamages.Length == 0)
            {
                return "攻击：" + FormatMultiplier(multiplier);
            }

            int[] finals = new int[baseDamages.Length];
            for (int i = 0; i < baseDamages.Length; i++)
            {
                finals[i] = Mathf.Max(1, Mathf.RoundToInt(baseDamages[i] * multiplier));
            }

            return "攻击：" + FormatMultiplier(multiplier) + "（" + string.Join("/", ToStringArray(finals)) + "）";
        }

        /// <summary>「移速：4.20（负重 ×0.84）」——背包面板左栏的单行摘要；倍区为 1 时不显示括号。</summary>
        public static string CompactMoveSpeedLine(PlayerMotor motor)
        {
            if (motor == null) return "移速：" + Dash;

            string text = "移速：" + FormatSpeed(motor.CurrentMoveSpeed);

            if (!Mathf.Approximately(motor.WeightSpeedMultiplier, 1f))
            {
                text += "（负重 " + FormatMultiplier(motor.WeightSpeedMultiplier) + "）";
            }
            else if (!Mathf.Approximately(motor.BuildSpeedMultiplier, 1f))
            {
                text += "（构筑 " + FormatMultiplier(motor.BuildSpeedMultiplier) + "）";
            }

            return text;
        }

        /// <summary>「理智：100%」/「理智：—（无数据源）」。</summary>
        public static string CompactSanityLine(RunAxesController axes)
        {
            if (axes == null) return "理智：" + Dash + "（无数据源）";

            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = "理智：" + FormatInt(sanity) + "%";
            if (axes.IsInsane) text += "（癫狂）";
            return text;
        }

        /// <summary>「腐化：35%（第一层侵蚀）」/「腐化：—（无数据源）」。</summary>
        public static string CompactCorruptionLine(RunAxesController axes)
        {
            if (axes == null) return "腐化：" + Dash + "（无数据源）";

            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return "腐化：" + FormatInt(corruption) + "%" + ShortCorruptionStage(corruption);
        }

        private static string ShortCorruptionStage(int corruption)
        {
            if (corruption >= CorruptionErosionDriver.TierMutation) return "（深渊突变）";
            if (corruption >= CorruptionErosionDriver.TierSecondErosion) return "（第二层侵蚀）";
            if (corruption >= CorruptionErosionDriver.TierFirstErosion) return "（第一层侵蚀）";
            return string.Empty;
        }

        public static BattleStatLine MoveSpeedLine(PlayerMotor motor)
        {
            if (motor == null) return new BattleStatLine(Dash, "未找到 PlayerMotor");

            float current = motor.CurrentMoveSpeed;
            string detail =
                "基础 " + FormatWeight(motor.MoveSpeed)
                + "｜负重 " + FormatMultiplier(motor.WeightSpeedMultiplier)
                + "｜构筑 " + FormatMultiplier(motor.BuildSpeedMultiplier);

            return new BattleStatLine(FormatSpeed(current), detail);
        }

        public static string MoveSpeedTooltip(PlayerMotor motor, PlayerInventory inventory)
        {
            if (motor == null) return "未找到 PlayerMotor 组件，无法读取移速。";

            string text = "移速 = 基础移速 ×（跑动倍率）×（负重乘区）×（构筑乘区）。";
            text += "\n基础移速：" + FormatSpeed(motor.MoveSpeed);
            text += "\n负重乘区：" + FormatMultiplier(motor.WeightSpeedMultiplier);
            text += "\n构筑乘区：" + FormatMultiplier(motor.BuildSpeedMultiplier);
            text += "\n当前移速：" + FormatSpeed(motor.CurrentMoveSpeed);

            if (movementMultiplierOverride(motor))
            {
                text += "\n（跑动时按跑动倍率额外提升）";
            }

            if (inventory != null)
            {
                text += "\n负重：" + FormatWeight(inventory.CurrentTotalWeight) + " / " + FormatWeight(inventory.MaxWeight)
                        + "（" + FormatRatioPercent(inventory.WeightRatio) + "）";
                if (inventory.IsWeightCapped) text += "\n状态：负重上限（移速已被压到最低乘区）";
                else if (inventory.IsOverweight) text += "\n状态：超重（移速降低）";
            }

            return text;
        }

        // ───────────────────────────── 属性行：技能冷却 ─────────────────────────────

        public static BattleStatLine CooldownLine(PlayerSkillController skills, PlayerStatAggregator aggregator)
        {
            if (skills == null) return new BattleStatLine(Dash, "未找到 PlayerSkillController");

            string value = string.Empty;
            string remaining = string.Empty;

            for (int slot = 0; slot < PlayerSkillController.SlotCapacity; slot++)
            {
                SkillDefinitionSO definition = skills.GetSlotDefinition(slot);
                string slotText;
                if (definition == null)
                {
                    slotText = GetSlotLabel(slot) + " 未装配";
                }
                else
                {
                    slotText = GetSlotLabel(slot) + " " + FormatSeconds(skills.GetConfiguredCooldown(slot));
                }

                value += value.Length == 0 ? slotText : " · " + slotText;

                float left = skills.GetCooldownRemaining(slot);
                if (left > 0.05f)
                {
                    remaining += remaining.Length == 0 ? string.Empty : "｜";
                    remaining += GetSlotLabel(slot) + " 剩余 " + FormatSeconds(left);
                }
            }

            if (remaining.Length == 0) remaining = "全部就绪";

            float buildMultiplier = aggregator != null ? aggregator.AppliedSkillCooldownMultiplier : 1f;
            if (!Mathf.Approximately(buildMultiplier, 1f))
            {
                remaining += "｜构筑 " + FormatMultiplier(buildMultiplier) + "（尚未下发到技能）";
            }

            return new BattleStatLine(value.Length == 0 ? Dash : value, remaining);
        }

        public static string CooldownTooltip(PlayerSkillController skills, PlayerStatAggregator aggregator)
        {
            if (skills == null) return "未找到 PlayerSkillController 组件，无法读取技能冷却。";

            string text = "冷却 = 技能配置冷却 × 词条冷却倍率；Build 冷却倍率当前尚未下发到技能控制器。";

            for (int slot = 0; slot < PlayerSkillController.SlotCapacity; slot++)
            {
                SkillDefinitionSO definition = skills.GetSlotDefinition(slot);
                string name = definition != null && !string.IsNullOrEmpty(definition.displayName)
                    ? definition.displayName
                    : "未装配";

                SkillErosionModifier erosion = skills.GetSlotErosion(slot);
                float configured = skills.GetConfiguredCooldown(slot);
                float remaining = skills.GetCooldownRemaining(slot);

                text += "\n" + GetSlotLabel(slot) + " · " + name
                        + "：配置 " + FormatSeconds(configured);
                if (erosion.IsActive && !Mathf.Approximately(erosion.ResolveCooldownMultiplier(), 1f))
                {
                    text += "（词条 " + FormatMultiplier(erosion.ResolveCooldownMultiplier()) + "）";
                }

                text += remaining > 0.05f ? "｜剩余 " + FormatSeconds(remaining) : "｜就绪";
            }

            if (aggregator != null)
            {
                text += "\n构筑冷却倍率：" + FormatMultiplier(aggregator.AppliedSkillCooldownMultiplier)
                        + (Mathf.Approximately(aggregator.AppliedSkillCooldownMultiplier, 1f) ? string.Empty : "（模型已计算，尚未接入技能结算）");
            }

            return text;
        }

        // ───────────────────────────── 属性行：防御 / 负重 ─────────────────────────────

        public static BattleStatLine DefenseLine(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return new BattleStatLine(Dash, "未找到 Health");

            int bonus = aggregator != null ? aggregator.AppliedDefenseBonus : 0;
            string detail = bonus != 0
                ? "构筑 " + (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus))
                : "仅基础值";

            return new BattleStatLine(FormatInt(Mathf.Max(0, health.Defense)), detail);
        }

        public static string DefenseTooltip(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return "未找到 Health 组件，无法读取防御。";

            int baseDefense = Mathf.Max(0, health.Defense);
            int bonus = aggregator != null ? aggregator.AppliedDefenseBonus : 0;
            int baseValue = Mathf.Max(0, baseDefense - bonus);

            string text = "防御：每点抵消 1 点最终伤害，最低仍受 1 点。";
            text += "\n当前防御：" + FormatInt(baseDefense);
            text += "\n基础防御：" + FormatInt(baseValue);
            text += "\n构筑加成：" + (bonus == 0 ? "无" : (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)));
            return text;
        }

        public static BattleStatLine WeightLine(PlayerInventory inventory)
        {
            if (inventory == null) return new BattleStatLine(Dash, "未找到 PlayerInventory");

            string value = FormatWeight(inventory.CurrentTotalWeight) + " / " + FormatWeight(inventory.MaxWeight);
            string detail = FormatRatioPercent(inventory.WeightRatio);
            if (inventory.IsWeightCapped) detail += "｜已满载";
            else if (inventory.IsOverweight) detail += "｜超重";
            return new BattleStatLine(value, detail);
        }

        public static string WeightTooltip(PlayerInventory inventory)
        {
            if (inventory == null) return "未找到 PlayerInventory 组件，无法读取负重。";

            string text = "背包总重 / 负重上限决定负重乘区，进而影响移速。";
            text += "\n当前总重：" + FormatWeight(inventory.CurrentTotalWeight);
            text += "\n负重上限：" + FormatWeight(inventory.MaxWeight);
            text += "\n占比：" + FormatRatioPercent(inventory.WeightRatio);
            text += "\n负重乘区：" + FormatMultiplier(inventory.CurrentSpeedMultiplier);
            if (inventory.IsWeightCapped) text += "\n状态：已到负重上限（无法继续拾取）";
            else if (inventory.IsOverweight) text += "\n状态：超重（移速降低）";
            return text;
        }

        // ───────────────────────────── 双轴：理智 / 腐化 ─────────────────────────────

        public static string SanityHeadline(RunAxesController axes)
        {
            if (axes == null) return "理智：" + Dash;
            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return "理智：" + FormatInt(sanity) + " / " + FormatInt(RunAxesController.AxisMax);
        }

        public static string SanityStage(RunAxesController axes)
        {
            if (axes == null) return "未接入 RunAxesController";
            if (axes.IsInsane) return "崩溃（理智耗尽）";

            int sanity = axes.Sanity;
            if (sanity <= 25) return "濒临崩溃";
            if (sanity <= 60) return "动摇";
            return "稳定";
        }

        public static string SanityTooltip(RunAxesController axes, PlayerStatAggregator aggregator)
        {
            if (axes == null) return "未接入 RunAxesController，无法读取理智。";

            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = "理智（蓝轴）：0~" + FormatInt(RunAxesController.AxisMax) + "，归零视为崩溃。";
            text += "\n当前：" + FormatInt(sanity) + "（" + SanityStage(axes) + "）";
            if (aggregator != null)
            {
                text += "\n构筑理智上限加成：" +
                        (aggregator.AppliedMaxSanityBonus == 0 ? "无" : "+" + FormatInt(aggregator.AppliedMaxSanityBonus));
            }

            return text;
        }

        public static string CorruptionHeadline(RunAxesController axes)
        {
            if (axes == null) return "腐化：" + Dash;
            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return "腐化：" + FormatInt(corruption) + " / " + FormatInt(RunAxesController.AxisMax);
        }

        /// <summary>腐化阶段名称（30 / 60 / 85 三条阈值来自 CorruptionErosionDriver）。</summary>
        public static string CorruptionStage(int corruption)
        {
            if (corruption >= CorruptionErosionDriver.TierMutation) return "深渊突变（≥85%）";
            if (corruption >= CorruptionErosionDriver.TierSecondErosion) return "第二层侵蚀（60%~）";
            if (corruption >= CorruptionErosionDriver.TierFirstErosion) return "第一层侵蚀（30%~）";
            if (corruption > 0) return "初现（低于 30%）";
            return "纯净";
        }

        public static string CorruptionStageLine(RunAxesController axes)
        {
            if (axes == null) return "未接入 RunAxesController";
            string stage = CorruptionStage(axes.Corruption);
            if (axes.IsCorruptionFull) stage += "·已满";
            return stage;
        }

        public static string CorruptionTooltip(RunAxesController axes, CorruptionErosionDriver driver)
        {
            if (axes == null) return "未接入 RunAxesController，无法读取腐化。";

            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = "腐化（红轴）：0~" + FormatInt(RunAxesController.AxisMax)
                          + "，30% / 60% 触发技能槽侵蚀，85% 触发深渊突变。";
            text += "\n当前：" + FormatInt(corruption) + "（" + CorruptionStage(corruption) + "）";
            text += "\n侵蚀阈值：30% " + TierState(corruption, CorruptionErosionDriver.TierFirstErosion, driver)
                    + "｜60% " + TierState(corruption, CorruptionErosionDriver.TierSecondErosion, driver)
                    + "｜85% " + TierState(corruption, CorruptionErosionDriver.TierMutation, driver);

            if (driver != null)
            {
                text += "\n已侵蚀技能槽：" + FormatInt(driver.ErodedSlotCount) + " / " + FormatInt(CorruptionErosionDriver.SlotCount);
                text += "\n已生效突变：" + FormatInt(driver.AppliedMutations != null ? driver.AppliedMutations.Count : 0);
            }

            if (axes.PermanentCorruptionFloor > 0)
            {
                text += "\n永久腐化下限：" + FormatInt(axes.PermanentCorruptionFloor) + "%";
            }

            return text;
        }

        /// <summary>三条侵蚀阈值的状态行（够用即可，用于面板底部小字）。</summary>
        public static string CorruptionTierText(RunAxesController axes, CorruptionErosionDriver driver)
        {
            int corruption = axes != null ? Mathf.Clamp(axes.Corruption, 0, RunAxesController.AxisMax) : 0;
            string text = "30% 技能槽侵蚀：" + TierState(corruption, CorruptionErosionDriver.TierFirstErosion, driver);
            text += "｜60% 第二槽侵蚀：" + TierState(corruption, CorruptionErosionDriver.TierSecondErosion, driver);
            text += "\n85% 深渊突变：" + TierState(corruption, CorruptionErosionDriver.TierMutation, driver);
            if (axes == null) text += "（未接入 RunAxesController）";
            return text;
        }

        private static string TierState(int corruption, int tier, CorruptionErosionDriver driver)
        {
            bool fired = driver != null ? driver.HasFiredTier(tier) : corruption >= tier;
            return fired ? "已触发" : "未触发";
        }

        // ───────────────────────────── 赐福 / 突变续写 ─────────────────────────────

        public static string BlessingTooltip(BlessingDefinitionSO blessing)
        {
            if (blessing == null) return "无效的赐福定义。";

            string text = blessing.Description;
            if (string.IsNullOrEmpty(text)) text = "（无描述）";

            text += "\n品质：" + GetRarityLabel(blessing.Rarity);
            text += "\n效果：" + DescribeModifiers(blessing.Modifiers);
            if (blessing.CorruptionGain != 0) text += "\n代价：腐化 +" + FormatInt(blessing.CorruptionGain);
            if (blessing.IsEvilPantheon) text += "\n来源：邪神赐福";
            return text;
        }

        public static string MutationTooltip(AbyssMutationSO mutation)
        {
            if (mutation == null) return "无效的深渊突变。";

            string text = mutation.description;
            if (string.IsNullOrEmpty(text)) text = "（无描述）";

            text += "\n类型：" + mutation.KindDisplayName;
            text += "\n效果：" + mutation.BuildEffectText();
            text += "\n层数上限：" + FormatInt(mutation.MaxStacks);
            return text;
        }

        // ───────────────────────────── 内部工具 ─────────────────────────────

        private static string[] ToStringArray(int[] values)
        {
            string[] result = new string[values.Length];
            for (int i = 0; i < values.Length; i++) result[i] = FormatInt(values[i]);
            return result;
        }

        /// <summary>
        /// 反射读取 PlayerCombat 的私有连击段数组（该类型没有公开访问器）。
        /// 只读、结果稳定；读不到时返回 null，由调用方降级展示。
        /// </summary>
        private static int[] ResolveComboDamages(PlayerCombat combat)
        {
            if (combat == null || CombatComboField == null) return null;

            Array combo;
            try
            {
                combo = CombatComboField.GetValue(combat) as Array;
            }
            catch (Exception)
            {
                return null;
            }

            if (combo == null || combo.Length == 0) return null;

            int[] damages = new int[combo.Length];
            for (int i = 0; i < combo.Length; i++)
            {
                object step = combo.GetValue(i);
                if (step == null)
                {
                    damages[i] = 0;
                    continue;
                }

                if (attackStepDamageField == null)
                {
                    attackStepDamageField = step.GetType().GetField("Damage", BindingFlags.Instance | BindingFlags.Public);
                }

                damages[i] = attackStepDamageField != null
                    ? Convert.ToInt32(attackStepDamageField.GetValue(step), CultureInfo.InvariantCulture)
                    : 0;
            }

            return damages;
        }

        /// <summary>PlayerMotor 是否有跑动倍率（仅用于提示文案；读不到就当没有）。</summary>
        private static bool movementMultiplierOverride(PlayerMotor motor)
        {
            return motor != null && motor.IsRunning;
        }
    }

    /// <summary>
    /// ▸ 模块：CharacterPanelUI（角色详情页视图，M3-T5 并入背包面板第三页签）
    ///   是什么：背包面板「角色详情」页签的内容视图——展示已触发腐化词条、深渊突变、已接受赐福；
    ///           基础属性（6 行）与双轴数值已上移到背包左栏常驻显示，本页不再重复。
    ///   怎么用：不再是独立模态面板（没有 UIPanelId / 不自行 Open），由 <see cref="InventoryPanelUI"/>
    ///           作为第三页签内容持有：切到「角色详情」时调 <see cref="SetPageVisible"/>(true)，
    ///           切走或关面板时调 false。可见性用 CanvasGroup 控制（节点常驻激活，Awake 只跑一次）。
    ///           场景构建器把控件序列化进 hpValueText / attackValueText … blessingContainer 等字段，
    ///           全部留空时由 buildFallbackLayoutWhenUnwired 自建一套可交互的兜底版式。
    ///           运行时数据源可用 BindXxx / BindAll 注入，留空则自动查找。
    ///   约束：不自己处理 Esc（HandleBack 恒返回 false，由背包面板统一关面板）；
    ///         不重复登记战斗模态（模态由背包面板统一登记，避免双重挂起）；
    ///         不再提供鼠标悬停浮窗（文本说明已整体移除）；
    ///         数据源缺失时全部降级为「—」，不写死任何效果数值。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class CharacterPanelUI : MonoBehaviour
    {
        private const int StatCount = 6;
        private const int StatHp = 0;
        private const int StatAttack = 1;
        private const int StatMoveSpeed = 2;
        private const int StatCooldown = 3;
        private const int StatDefense = 4;
        private const int StatWeight = 5;

        private static readonly string[] StatTitles = { "生命", "攻击", "移速", "技能冷却", "防御", "负重" };

        // 自建行的版式常量：右侧徽标宽度，以及标题/说明文本向右缩进的量（徽标宽度 + 间隙）。
        private const float RowBadgeWidth = 150f;
        private const float RowTextRightInset = -(RowBadgeWidth + 6f);
        private const float RowHeight = 52f;

        private static readonly Color[] StatAccents =
        {
            new Color(0.86f, 0.32f, 0.38f),
            new Color(0.95f, 0.63f, 0.28f),
            new Color(0.36f, 0.80f, 0.66f),
            new Color(0.44f, 0.66f, 0.95f),
            new Color(0.66f, 0.71f, 0.82f),
            new Color(0.86f, 0.76f, 0.46f),
        };

        // ───────────────────────────── 序列化：骨架 ─────────────────────────────

        [Header("骨架（留空则自动构建兜底版式）")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button attributesTabButton;
        [SerializeField] private Button skillTreeTabButton;
        [SerializeField] private GameObject attributesPage;
        [SerializeField] private GameObject skillTreePageRoot;
        [SerializeField] private SkillTreePlaceholderUI skillTreePage;
        [SerializeField] private TMP_Text pageHintText;

        // ───────────────────────────── 序列化：基础属性行 ─────────────────────────────

        [Header("基础属性（数值文本；与 statRows 二选一或并存）")]
        [SerializeField] private TMP_Text hpValueText;
        [SerializeField] private TMP_Text attackValueText;
        [SerializeField] private TMP_Text moveSpeedValueText;
        [SerializeField] private TMP_Text cooldownValueText;
        [SerializeField] private TMP_Text defenseValueText;
        [SerializeField] private TMP_Text weightValueText;
        [SerializeField] private Image hpFill;
        [SerializeField] private TMP_Text summaryText;

        [Header("基础属性（行级悬停；顺序：生命/攻击/移速/冷却/防御/负重）")]
        [SerializeField] private CharacterPanelRow[] statRows;

        // ───────────────────────────── 序列化：双轴 ─────────────────────────────

        [Header("双轴：理智（蓝）")]
        [SerializeField] private Image sanityFill;
        [SerializeField] private TMP_Text sanityValueText;
        [SerializeField] private TMP_Text sanityStageText;

        [Header("双轴：腐化（红）")]
        [SerializeField] private Image corruptionFill;
        [SerializeField] private TMP_Text corruptionValueText;
        [SerializeField] private TMP_Text corruptionStageText;
        [SerializeField] private TMP_Text corruptionTierText;

        // ───────────────────────────── 序列化：三类列表 ─────────────────────────────

        [Header("已接受赐福列表")]
        [SerializeField] private RectTransform blessingContainer;
        [SerializeField] private CharacterPanelRow blessingRowTemplate;
        [SerializeField] private TMP_Text blessingHeaderText;
        [SerializeField] private TMP_Text blessingEmptyText;
        [SerializeField] private TMP_Text blessingListText;

        [Header("腐化词条（技能侵蚀）列表")]
        [SerializeField] private RectTransform erosionContainer;
        [SerializeField] private CharacterPanelRow erosionRowTemplate;
        [SerializeField] private TMP_Text erosionHeaderText;
        [SerializeField] private TMP_Text erosionEmptyText;
        [SerializeField] private TMP_Text erosionListText;

        [Header("深渊突变列表")]
        [SerializeField] private RectTransform mutationContainer;
        [SerializeField] private CharacterPanelRow mutationRowTemplate;
        [SerializeField] private TMP_Text mutationHeaderText;
        [SerializeField] private TMP_Text mutationEmptyText;
        [SerializeField] private TMP_Text mutationListText;

        // ───────────────────────────── 序列化：数据源 ─────────────────────────────

        [Header("数据源（留空自动查找）")]
        [SerializeField] private Health healthSource;
        [SerializeField] private PlayerCombat combatSource;
        [SerializeField] private PlayerMotor motorSource;
        [SerializeField] private PlayerSkillController skillsSource;
        [SerializeField] private PlayerInventory inventorySource;
        [SerializeField] private RunAxesController axesSource;
        [SerializeField] private PlayerStatAggregator aggregatorSource;
        [SerializeField] private CorruptionErosionDriver erosionSource;
        [SerializeField] private BlessingRunState blessingSource;
        [SerializeField] private CorruptionAffixPoolSO affixPool;

        // ───────────────────────────── 序列化：交互 ─────────────────────────────

        [Header("刷新")]
        [SerializeField] private bool buildFallbackLayoutWhenUnwired = true;
        [SerializeField] private bool autoRefreshWhileOpen = true;
        [SerializeField] private float refreshIntervalSeconds = 0.15f;
        [SerializeField] private Color rowNormalColor = new Color(1f, 1f, 1f, 0.06f);
        [SerializeField] private Color rowHoverColor = new Color(1f, 1f, 1f, 0.17f);

        [Header("外部事件")]
        [SerializeField] private UnityEvent onOpenedForExternal;
        [SerializeField] private UnityEvent onClosedForExternal;

        // ───────────────────────────── 运行时 ─────────────────────────────

        private Health health;
        private PlayerCombat combat;
        private PlayerMotor motor;
        private PlayerSkillController skills;
        private PlayerInventory inventory;
        private RunAxesController axes;
        private PlayerStatAggregator aggregator;
        private CorruptionErosionDriver erosion;
        private BlessingRunState blessings;

        /// <summary>页视图根节点的 CanvasGroup（可见性 / 交互开关，节点本身常驻激活）。</summary>
        private CanvasGroup canvasGroup;

        /// <summary>视图与订阅是否已建立（幂等，避免 Awake 与外部提前调用重复执行）。</summary>
        private bool initialized;

        /// <summary>本页当前是否可见（由背包面板的页签切换驱动）。</summary>
        private bool pageVisible;

        private CharacterPanelRow[] statRowSlots;
        private TMP_Text[] statValueSlots;
        private readonly string[] statValues = new string[StatCount];
        private readonly string[] statDetails = new string[StatCount];
        private readonly string[] statBodies = new string[StatCount];
        private string[] statTitles;

        private readonly List<CharacterPanelRow> blessingRows = new List<CharacterPanelRow>();
        private readonly List<CharacterPanelRow> erosionRows = new List<CharacterPanelRow>();
        private readonly List<CharacterPanelRow> mutationRows = new List<CharacterPanelRow>();

        private readonly List<BlessingDefinitionSO> blessingModels = new List<BlessingDefinitionSO>();
        private readonly List<SkillErosionModifier> erosionModels = new List<SkillErosionModifier>();
        private readonly List<int> erosionSlots = new List<int>();
        private readonly List<AbyssMutationSO> mutationModels = new List<AbyssMutationSO>();

        private CharacterPanelPage activePage = CharacterPanelPage.Attributes;
        private bool listsDirty = true;
        private bool subscribed;
        private bool initializedVisuals;
        private bool builtFallbackLayout;

        private Coroutine refreshRoutine;
        private string sanityValue = BattleStatFormat.Dash;
        private string sanityStage = string.Empty;
        private string corruptionValue = BattleStatFormat.Dash;
        private string corruptionStage = string.Empty;
        private string corruptionTiers = string.Empty;

        private TMP_FontAsset defaultFont;
        private GameObject fallbackSkillTreePage;
        private Image attributesTabImage;
        private Image skillTreeTabImage;


        // ───────────────────────────── 公共属性（探针友好） ─────────────────────────────

        /// <summary>本页是否处于可见状态（背包面板切到「角色详情」页签时为 true）。</summary>
        public bool IsPageVisible { get { return pageVisible; } }

        /// <summary>页内「关闭」按钮被点击时触发（由背包面板接管为关闭整个面板）。</summary>
        public event Action CloseRequested;

        public CharacterPanelPage ActivePage
        {
            get { return activePage; }
        }

        public SkillTreePlaceholderUI SkillTreePage
        {
            get { return skillTreePage; }
        }

        public bool IsFallbackLayout { get { return builtFallbackLayout; } }

        public Color RowNormalColor { get { return rowNormalColor; } }

        public Color RowHoverColor { get { return rowHoverColor; } }

        public string HpLabel { get { return statValues[StatHp]; } }

        public string AttackLabel { get { return statValues[StatAttack]; } }

        public string MoveSpeedLabel { get { return statValues[StatMoveSpeed]; } }

        public string CooldownLabel { get { return statValues[StatCooldown]; } }

        public string DefenseLabel { get { return statValues[StatDefense]; } }

        public string WeightLabel { get { return statValues[StatWeight]; } }

        public string HpDetail { get { return statDetails[StatHp]; } }

        public string AttackDetail { get { return statDetails[StatAttack]; } }

        public string MoveSpeedDetail { get { return statDetails[StatMoveSpeed]; } }

        public string SanityLabel { get { return sanityValue; } }

        public string SanityStageLabel { get { return sanityStage; } }

        public string CorruptionLabel { get { return corruptionValue; } }

        public string CorruptionStageLabel { get { return corruptionStage; } }

        public string CorruptionTierLabel { get { return corruptionTiers; } }

        public int BlessingCount { get { return blessingModels.Count; } }

        public int ErosionCount { get { return erosionModels.Count; } }

        public int MutationCount { get { return mutationModels.Count; } }

        public IReadOnlyList<BlessingDefinitionSO> AcceptedBlessings { get { return blessingModels; } }

        /// <summary>第 index 条赐福行的标题（供探针断言）。</summary>
        public string GetBlessingTitle(int index)
        {
            return index >= 0 && index < blessingModels.Count && blessingModels[index] != null
                ? blessingModels[index].DisplayName
                : string.Empty;
        }

        public string GetBlessingTooltip(int index)
        {
            return index >= 0 && index < blessingModels.Count
                ? BattleStatFormat.BlessingTooltip(blessingModels[index])
                : string.Empty;
        }

        public string GetErosionTitle(int index)
        {
            if (index < 0 || index >= erosionModels.Count) return string.Empty;
            string name = ResolveAffixName(erosionModels[index]);
            return BattleStatFormat.GetSlotLabel(erosionSlots[index]) + " 槽 · " + name;
        }

        public string GetErosionTooltip(int index)
        {
            if (index < 0 || index >= erosionModels.Count) return string.Empty;
            return BuildErosionTooltip(erosionModels[index]);
        }

        public string GetMutationTitle(int index)
        {
            return index >= 0 && index < mutationModels.Count && mutationModels[index] != null
                ? mutationModels[index].DisplayName
                : string.Empty;
        }

        public string GetMutationTooltip(int index)
        {
            return index >= 0 && index < mutationModels.Count
                ? BattleStatFormat.MutationTooltip(mutationModels[index])
                : string.Empty;
        }

        // ───────────────────────────── 生命周期（背包面板「角色详情」页签的内容视图） ─────────────────────────────

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            // 节点被重新激活时（例如场景重建 / 面板重开）恢复上一次的可见性状态。
            if (initialized)
            {
                ApplyVisibility(pageVisible);
            }
        }

        /// <summary>幂等初始化：建立控件引用、订阅与默认页。背包面板与场景构建器都可提前调用。</summary>
        public void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }

            initialized = true;

            canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup == null)
            {
                canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }

            statRowSlots = new CharacterPanelRow[StatCount];
            statValueSlots = new TMP_Text[StatCount];
            statTitles = new string[StatCount];
            for (int i = 0; i < StatCount; i++)
            {
                statTitles[i] = StatTitles[i];
                statValues[i] = BattleStatFormat.Dash;
                statDetails[i] = string.Empty;
                statBodies[i] = string.Empty;
            }

            AssignSerializedStatReferences();

            if (!initializedVisuals)
            {
                initializedVisuals = true;
                if (IsLayoutUnwired() && buildFallbackLayoutWhenUnwired)
                {
                    BuildFallbackLayout();
                }
            }

            WireExistingLayout();
            ResolveServices();
            RebindSubscriptions();
            ShowPage(CharacterPanelPage.Attributes);
            RefreshNumbers();
            RebuildLists();

            if (pageHintText != null && string.IsNullOrEmpty(pageHintText.text))
            {
                pageHintText.text = "Esc 返回背包";
            }

            // 默认收起：只关 CanvasGroup，不 SetActive(false)，节点常驻激活以便随时切回本页。
            ApplyVisibility(false);
        }

        /// <summary>
        /// 由背包面板的页签切换驱动：true = 切到「角色详情」页，false = 切走或关闭面板。
        /// 显示时补一次数据源解析与全量刷新并启动刷新协程；隐藏时停协程并收起悬停浮窗。
        /// </summary>
        public void SetPageVisible(bool visible)
        {
            EnsureInitialized();

            if (pageVisible == visible)
            {
                if (visible)
                {
                    RefreshAll();
                }

                return;
            }

            pageVisible = visible;
            ApplyVisibility(visible);

            if (visible)
            {
                ResolveServices();
                RebindSubscriptions();
                RefreshAll();
                StartRefreshLoop();

                if (onOpenedForExternal != null)
                {
                    onOpenedForExternal.Invoke();
                }
            }
            else
            {
                StopRefreshLoop();

                if (onClosedForExternal != null)
                {
                    onClosedForExternal.Invoke();
                }
            }
        }

        /// <summary>只切可见性（不刷新、不触发事件），供初始化与 OnEnable 复用。</summary>
        private void ApplyVisibility(bool visible)
        {
            if (canvasGroup == null)
            {
                return;
            }

            canvasGroup.alpha = visible ? 1f : 0f;
            canvasGroup.interactable = visible;
            canvasGroup.blocksRaycasts = visible;
        }

        private void OnDestroy()
        {
            StopRefreshLoop();
            UnsubscribeAll();
        }

        /// <summary>Esc：本页不再有悬停浮窗，直接交还给背包面板处理。</summary>
        public bool HandleBack()
        {
            return false;
        }

        /// <summary>页内关闭按钮：请求外层背包面板关闭。</summary>
        private void HandleCloseClicked()
        {
            Action handler = CloseRequested;
            if (handler != null)
            {
                handler();
            }
        }

        // ───────────────────────────── 公共入口 ─────────────────────────────

        /// <summary>刷新全部内容（数值 + 三张列表）。背包面板切页 / 构建器可直接调用。</summary>
        public void RefreshAll()
        {
            EnsureInitialized();
            ResolveServices();
            RefreshNumbers();
            RebuildLists();
        }

        public void ShowPage(CharacterPanelPage page)
        {
            EnsureInitialized();
            activePage = page;

            bool attributes = page == CharacterPanelPage.Attributes;

            if (attributesPage != null) attributesPage.SetActive(attributes);

            GameObject skillRoot = ResolveSkillTreeRoot();
            if (skillRoot != null && skillRoot != attributesPage) skillRoot.SetActive(!attributes);

            if (!attributes) RefreshSkillTreePage();
            RefreshTabVisuals();
        }

        // ───────────────────────────── Bind（场景构建器 / 桥接脚本） ─────────────────────────────

        public void BindPlayer(Health targetHealth, PlayerCombat targetCombat, PlayerMotor targetMotor)
        {
            UnsubscribeAll();
            if (targetHealth != null) health = targetHealth;
            if (targetCombat != null) combat = targetCombat;
            if (targetMotor != null) motor = targetMotor;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindSkills(PlayerSkillController targetSkills)
        {
            UnsubscribeAll();
            if (targetSkills != null) skills = targetSkills;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindInventory(PlayerInventory targetInventory)
        {
            UnsubscribeAll();
            if (targetInventory != null) inventory = targetInventory;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindAxes(RunAxesController targetAxes)
        {
            UnsubscribeAll();
            if (targetAxes != null) axes = targetAxes;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindAggregator(PlayerStatAggregator targetAggregator)
        {
            UnsubscribeAll();
            if (targetAggregator != null) aggregator = targetAggregator;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindCorruption(CorruptionErosionDriver targetErosion)
        {
            UnsubscribeAll();
            if (targetErosion != null) erosion = targetErosion;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindBlessings(BlessingRunState targetBlessings)
        {
            UnsubscribeAll();
            if (targetBlessings != null) blessings = targetBlessings;
            RebindSubscriptions();
            MarkDirty();
        }

        public void BindAffixPool(CorruptionAffixPoolSO pool)
        {
            if (pool != null) affixPool = pool;
            MarkDirty();
        }

        public void BindSkillTreePage(SkillTreePlaceholderUI page)
        {
            if (page == null) return;
            skillTreePage = page;
            if (skillTreePageRoot == null) skillTreePageRoot = page.gameObject;
            if (builtFallbackLayout && fallbackSkillTreePage != null) fallbackSkillTreePage.SetActive(false);
            ShowPage(activePage);
        }

        /// <summary>一次性注入全部数据源（顺序与字段声明一致，便于场景构建器一行完成接线）。</summary>
        public void BindAll(
            Health targetHealth,
            PlayerCombat targetCombat,
            PlayerMotor targetMotor,
            PlayerSkillController targetSkills,
            PlayerInventory targetInventory,
            RunAxesController targetAxes = null,
            PlayerStatAggregator targetAggregator = null,
            CorruptionErosionDriver targetErosion = null,
            BlessingRunState targetBlessings = null,
            CorruptionAffixPoolSO pool = null,
            SkillTreePlaceholderUI treePage = null)
        {
            UnsubscribeAll();
            health = targetHealth != null ? targetHealth : health;
            combat = targetCombat != null ? targetCombat : combat;
            motor = targetMotor != null ? targetMotor : motor;
            skills = targetSkills != null ? targetSkills : skills;
            inventory = targetInventory != null ? targetInventory : inventory;
            axes = targetAxes != null ? targetAxes : axes;
            aggregator = targetAggregator != null ? targetAggregator : aggregator;
            erosion = targetErosion != null ? targetErosion : erosion;
            blessings = targetBlessings != null ? targetBlessings : blessings;
            if (pool != null) affixPool = pool;
            if (treePage != null) BindSkillTreePage(treePage);

            RebindSubscriptions();
            MarkDirty();
        }

        /// <summary>
        /// 显式绑定基础属性行（左栏常驻的 6 行由场景构建器注入；本页不再持有自己的属性列表）。
        /// </summary>
        public void BindStatRows(CharacterPanelRow[] rows)
        {
            if (rows == null || rows.Length < StatCount) return;

            if (statRowSlots == null) statRowSlots = new CharacterPanelRow[StatCount];
            for (int i = 0; i < StatCount; i++)
            {
                statRowSlots[i] = rows[i];
                if (statRowSlots[i] != null)
                {
                    statRowSlots[i].Configure(this, null, null, null, null, null);
                }
            }

            RefreshNumbers();
        }

        /// <summary>
        /// 常驻监视开关：左栏属性行必须时刻刷新，不能等页签切到本页。
        /// 打开时不做可见性改动，只启动/停止刷新协程。
        /// </summary>
        public void SetMonitorActive(bool active)
        {
            EnsureInitialized();

            if (active)
            {
                ResolveServices();
                RebindSubscriptions();
                RefreshAll();
                StartRefreshLoop();
            }
            else if (!pageVisible)
            {
                StopRefreshLoop();
            }
        }

        /// <summary>立即全量刷新一次（供背包面板打开 / 关闭时调用，保证常驻数值不过期）。</summary>
        public void RefreshNow()
        {
            EnsureInitialized();
            ResolveServices();
            RefreshNumbers();
            RebuildLists();
        }

        // ───────────────────────────── 视觉绑定 ─────────────────────────────

        private void AssignSerializedStatReferences()
        {
            if (statRows != null)
            {
                for (int i = 0; i < statRows.Length && i < StatCount; i++) statRowSlots[i] = statRows[i];
            }

            if (hpValueText != null) statValueSlots[StatHp] = hpValueText;
            if (attackValueText != null) statValueSlots[StatAttack] = attackValueText;
            if (moveSpeedValueText != null) statValueSlots[StatMoveSpeed] = moveSpeedValueText;
            if (cooldownValueText != null) statValueSlots[StatCooldown] = cooldownValueText;
            if (defenseValueText != null) statValueSlots[StatDefense] = defenseValueText;
            if (weightValueText != null) statValueSlots[StatWeight] = weightValueText;

            for (int i = 0; i < StatCount; i++)
            {
                if (statRowSlots[i] != null) statRowSlots[i].Configure(this, null, null, null, null, null);
            }
        }

        /// <summary>
        /// 判定「场景里没有接线」。
        /// 注意 Unity 反序列化会把未赋值的序列化数组变成长度 0 的空数组（而不是 null），
        /// 所以数组必须同时判 null 与 Length == 0，否则场景构建器漏接线时不会走自建兜底。
        /// </summary>
        private bool IsLayoutUnwired()
        {
            return titleText == null
                   && closeButton == null
                   && attributesPage == null
                   && summaryText == null
                   && hpValueText == null
                   && blessingContainer == null
                   && erosionContainer == null
                   && mutationContainer == null
                   && (statRows == null || statRows.Length == 0)
                   && blessingListText == null
                   && erosionListText == null
                   && mutationListText == null;
        }

        private void WireExistingLayout()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(HandleCloseClicked);
                closeButton.onClick.AddListener(HandleCloseClicked);
            }

            if (attributesTabButton != null)
            {
                attributesTabButton.onClick.RemoveAllListeners();
                attributesTabButton.onClick.AddListener(OnAttributesTabClicked);
                attributesTabImage = attributesTabButton.targetGraphic as Image;
            }

            if (skillTreeTabButton != null)
            {
                skillTreeTabButton.onClick.RemoveAllListeners();
                skillTreeTabButton.onClick.AddListener(OnSkillTreeTabClicked);
                skillTreeTabImage = skillTreeTabButton.targetGraphic as Image;
            }

            if (skillTreePage == null && skillTreePageRoot != null)
            {
                skillTreePage = skillTreePageRoot.GetComponent<SkillTreePlaceholderUI>();
            }

            if (skillTreePage == null)
            {
                skillTreePage = GetComponentInChildren<SkillTreePlaceholderUI>(true);
            }

            if (sanityFill != null) ConfigureBar(sanityFill, true);
            if (corruptionFill != null) ConfigureBar(corruptionFill, true);
            if (hpFill != null) ConfigureBar(hpFill, true);
        }

        private void OnAttributesTabClicked()
        {
            ShowPage(CharacterPanelPage.Attributes);
        }

        private void OnSkillTreeTabClicked()
        {
            ShowPage(CharacterPanelPage.SkillTree);
        }

        private GameObject ResolveSkillTreeRoot()
        {
            if (skillTreePageRoot != null) return skillTreePageRoot;
            if (skillTreePage != null) return skillTreePage.gameObject;
            return fallbackSkillTreePage;
        }

        private void RefreshTabVisuals()
        {
            Color selected = new Color(1f, 0.83f, 0.35f, 0.26f);
            Color normal = new Color(1f, 1f, 1f, 0.07f);

            if (attributesTabImage != null)
            {
                attributesTabImage.color = activePage == CharacterPanelPage.Attributes ? selected : normal;
            }

            if (skillTreeTabImage != null)
            {
                skillTreeTabImage.color = activePage == CharacterPanelPage.SkillTree ? selected : normal;
            }
        }

        private void RefreshSkillTreePage()
        {
            if (skillTreePage == null) return;

            // SkillTreePlaceholderUI 自己维护节点选中与文案，这里只在打开页签时让它刷新一次。
            skillTreePage.SelectNode(Mathf.Max(0, skillTreePage.SelectedNodeIndex));
        }

        // ───────────────────────────── 数据源解析 / 订阅 ─────────────────────────────

        private void ResolveServices()
        {
            if (motor == null) motor = motorSource != null ? motorSource : FindFirst<PlayerMotor>();

            if (combat == null)
            {
                combat = combatSource != null
                    ? combatSource
                    : motor != null && motor.GetComponent<PlayerCombat>() != null
                        ? motor.GetComponent<PlayerCombat>()
                        : FindFirst<PlayerCombat>();
            }

            if (health == null)
            {
                health = healthSource != null
                    ? healthSource
                    : motor != null && motor.GetComponent<Health>() != null
                        ? motor.GetComponent<Health>()
                        : FindFirst<Health>();
            }

            if (skills == null)
            {
                skills = skillsSource != null
                    ? skillsSource
                    : motor != null && motor.GetComponent<PlayerSkillController>() != null
                        ? motor.GetComponent<PlayerSkillController>()
                        : FindFirst<PlayerSkillController>();
            }

            if (inventory == null)
            {
                inventory = inventorySource != null
                    ? inventorySource
                    : motor != null && motor.GetComponent<PlayerInventory>() != null
                        ? motor.GetComponent<PlayerInventory>()
                        : FindFirst<PlayerInventory>();
            }

            if (aggregator == null) aggregator = aggregatorSource != null ? aggregatorSource : PlayerStatAggregator.Active;
            if (axes == null) axes = axesSource != null ? axesSource : RunAxesController.Active;
            if (erosion == null) erosion = erosionSource != null ? erosionSource : CorruptionErosionDriver.Active;
            if (blessings == null) blessings = blessingSource != null ? blessingSource : BlessingRunState.Active;
        }

        private static T FindFirst<T>() where T : Component
        {
            return FindObjectOfType<T>(true);
        }

        private void RebindSubscriptions()
        {
            UnsubscribeAll();
            SubscribeAll();
        }

        private void SubscribeAll()
        {
            if (subscribed) return;
            subscribed = true;

            if (health != null) health.HealthChanged += OnHealthChanged;
            if (aggregator != null) aggregator.ModifiersChanged += OnAggregatorChanged;
            if (axes != null) axes.AxesChanged += OnAxesChanged;
            if (erosion != null)
            {
                erosion.TierActivated += OnTierActivated;
                erosion.SlotEroded += OnSlotEroded;
                erosion.MutationApplied += OnMutationApplied;
            }

            if (blessings != null) blessings.OfferResolved += OnOfferResolved;
            if (skills != null)
            {
                skills.CooldownChanged += OnCooldownChanged;
                skills.SlotDefinitionChanged += OnSlotDefinitionChanged;
                skills.SlotErosionChanged += OnSlotErosionChanged;
            }

            if (inventory != null)
            {
                inventory.InventoryChanged += OnInventoryChanged;
                inventory.OverweightChanged += OnOverweightChanged;
            }
        }

        private void UnsubscribeAll()
        {
            if (!subscribed) return;
            subscribed = false;

            if (health != null) health.HealthChanged -= OnHealthChanged;
            if (aggregator != null) aggregator.ModifiersChanged -= OnAggregatorChanged;
            if (axes != null) axes.AxesChanged -= OnAxesChanged;
            if (erosion != null)
            {
                erosion.TierActivated -= OnTierActivated;
                erosion.SlotEroded -= OnSlotEroded;
                erosion.MutationApplied -= OnMutationApplied;
            }

            if (blessings != null) blessings.OfferResolved -= OnOfferResolved;
            if (skills != null)
            {
                skills.CooldownChanged -= OnCooldownChanged;
                skills.SlotDefinitionChanged -= OnSlotDefinitionChanged;
                skills.SlotErosionChanged -= OnSlotErosionChanged;
            }

            if (inventory != null)
            {
                inventory.InventoryChanged -= OnInventoryChanged;
                inventory.OverweightChanged -= OnOverweightChanged;
            }
        }

        private void OnHealthChanged(int current, int max) { MarkDirty(); }

        private void OnAggregatorChanged() { MarkDirty(); }

        private void OnAxesChanged(int corruption, int sanity) { MarkDirty(); }

        private void OnTierActivated(int tier) { MarkDirty(); }

        private void OnSlotEroded(int slot, SkillErosionModifier modifier) { MarkDirty(); }

        private void OnMutationApplied(AbyssMutationSO mutation) { MarkDirty(); }

        private void OnOfferResolved(BlessingDefinitionSO blessing) { MarkDirty(); }

        private void OnCooldownChanged(int slot, float remaining, float duration) { MarkDirty(false); }

        private void OnSlotDefinitionChanged(int slot, SkillDefinitionSO definition) { MarkDirty(false); }

        private void OnSlotErosionChanged(int slot, SkillErosionModifier modifier) { MarkDirty(); }

        private void OnInventoryChanged() { MarkDirty(false); }

        private void OnOverweightChanged(bool overweight) { MarkDirty(false); }

        private void MarkDirty(bool listsNeedRebuild = true)
        {
            if (listsNeedRebuild) listsDirty = true;

            // 页不可见时只记脏标记，等背包面板切回本页时由 RefreshAll 统一补刷，避免隐藏页空转。
            if (!pageVisible) return;

            RefreshNumbers();
            if (listsDirty) RebuildLists();
        }

        // ───────────────────────────── 刷新循环 ─────────────────────────────

        private void StartRefreshLoop()
        {
            StopRefreshLoop();
            if (!autoRefreshWhileOpen) return;
            if (!isActiveAndEnabled) return;
            refreshRoutine = StartCoroutine(RefreshLoop());
        }

        private void StopRefreshLoop()
        {
            if (refreshRoutine == null) return;
            StopCoroutine(refreshRoutine);
            refreshRoutine = null;
        }

        private IEnumerator RefreshLoop()
        {
            WaitForSecondsRealtime wait = new WaitForSecondsRealtime(Mathf.Max(0.05f, refreshIntervalSeconds));
            while (true)
            {
                RefreshNumbers();
                if (listsDirty) RebuildLists();
                yield return wait;
            }
        }

        // ───────────────────────────── 数值刷新 ─────────────────────────────

        private void RefreshNumbers()
        {
            SetStat(StatHp, BattleStatFormat.HpLine(health, aggregator), BattleStatFormat.HpTooltip(health, aggregator));
            SetStat(StatAttack, BattleStatFormat.AttackLine(combat, aggregator), BattleStatFormat.AttackTooltip(combat, aggregator));
            SetStat(StatMoveSpeed, BattleStatFormat.MoveSpeedLine(motor), BattleStatFormat.MoveSpeedTooltip(motor, inventory));
            SetStat(StatCooldown, BattleStatFormat.CooldownLine(skills, aggregator), BattleStatFormat.CooldownTooltip(skills, aggregator));
            SetStat(StatDefense, BattleStatFormat.DefenseLine(health, aggregator), BattleStatFormat.DefenseTooltip(health, aggregator));
            SetStat(StatWeight, BattleStatFormat.WeightLine(inventory), BattleStatFormat.WeightTooltip(inventory));

            RefreshAxes();
            RefreshSummary();
        }

        private void SetStat(int slot, BattleStatLine line, string tooltipBody)
        {
            statValues[slot] = line.Value;
            statDetails[slot] = line.Detail;
            statBodies[slot] = tooltipBody ?? string.Empty;

            if (statValueSlots[slot] != null) statValueSlots[slot].text = line.Value;

            CharacterPanelRow row = statRowSlots[slot];
            if (row != null)
            {
                row.SetContent(statTitles[slot], line.Detail, line.Value, statBodies[slot], StatAccents[slot]);
            }
        }

        private void RefreshSummary()
        {
            if (summaryText == null) return;

            string text = string.Empty;
            for (int i = 0; i < StatCount; i++)
            {
                string detail = string.IsNullOrEmpty(statDetails[i]) ? string.Empty : "（" + statDetails[i] + "）";
                string line = statTitles[i] + "：" + statValues[i] + detail;
                text += text.Length == 0 ? line : "\n" + line;
            }

            summaryText.text = text;
        }

        private void RefreshAxes()
        {
            RunAxesController axesController = axes;

            int sanity = axesController != null
                ? Mathf.Clamp(axesController.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax)
                : 0;
            int corruption = axesController != null
                ? Mathf.Clamp(axesController.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax)
                : 0;

            float sanityRatio = axesController != null ? (float)sanity / RunAxesController.AxisMax : 0f;
            float corruptionRatio = axesController != null ? (float)corruption / RunAxesController.AxisMax : 0f;

            sanityValue = BattleStatFormat.SanityHeadline(axesController);
            sanityStage = BattleStatFormat.SanityStage(axesController);
            corruptionValue = BattleStatFormat.CorruptionHeadline(axesController);
            corruptionStage = BattleStatFormat.CorruptionStageLine(axesController);
            corruptionTiers = BattleStatFormat.CorruptionTierText(axesController, erosion);

            if (sanityValueText != null) sanityValueText.text = sanityValue;
            if (sanityStageText != null) sanityStageText.text = sanityStage;
            if (sanityFill != null) sanityFill.fillAmount = Mathf.Clamp01(sanityRatio);

            if (corruptionValueText != null) corruptionValueText.text = corruptionValue;
            if (corruptionStageText != null) corruptionStageText.text = corruptionStage;
            if (corruptionFill != null) corruptionFill.fillAmount = Mathf.Clamp01(corruptionRatio);

            if (corruptionTierText != null) corruptionTierText.text = corruptionTiers;

            if (hpFill != null && health != null)
            {
                hpFill.fillAmount = health.MaxHp > 0 ? Mathf.Clamp01((float)health.CurrentHp / health.MaxHp) : 0f;
            }
        }

        // ───────────────────────────── 列表刷新 ─────────────────────────────

        private void RebuildLists()
        {
            listsDirty = false;
            RebuildBlessings();
            RebuildErosion();
            RebuildMutations();
        }

        private void RebuildBlessings()
        {
            blessingModels.Clear();

            List<RowContent> items = new List<RowContent>();
            IReadOnlyList<BlessingDefinitionSO> accepted = blessings != null ? blessings.Accepted : null;

            if (accepted != null)
            {
                for (int i = 0; i < accepted.Count; i++)
                {
                    BlessingDefinitionSO blessing = accepted[i];
                    if (blessing == null) continue;

                    blessingModels.Add(blessing);

                    string badge = BattleStatFormat.GetRarityLabel(blessing.Rarity);
                    if (blessing.CorruptionGain > 0) badge += " · 腐化 +" + BattleStatFormat.FormatInt(blessing.CorruptionGain);
                    if (blessing.IsEvilPantheon) badge += " · 邪神";

                    items.Add(new RowContent(
                        blessing.DisplayName,
                        BattleStatFormat.DescribeModifiers(blessing.Modifiers),
                        badge,
                        BattleStatFormat.BlessingTooltip(blessing),
                        BattleStatFormat.GetRarityColor(blessing.Rarity)));
                }
            }

            SetHeader(blessingHeaderText, "已接受赐福", blessingModels.Count);
            ApplyRows(
                items,
                blessingContainer,
                blessingRowTemplate,
                blessingRows,
                blessingEmptyText,
                blessingListText,
                "尚未接受赐福（战斗段落结束后的三选一）");
        }

        private void RebuildErosion()
        {
            erosionModels.Clear();
            erosionSlots.Clear();

            List<RowContent> items = new List<RowContent>();
            CorruptionErosionDriver driver = erosion;

            if (driver != null)
            {
                for (int slot = 0; slot < CorruptionErosionDriver.SlotCount; slot++)
                {
                    if (!driver.HasSlotErosion(slot)) continue;

                    SkillErosionModifier modifier = driver.GetSlotErosion(slot);
                    if (!modifier.IsActive) continue;

                    erosionModels.Add(modifier);
                    erosionSlots.Add(slot);

                    string badge = modifier.corruptionCost > 0
                        ? "腐化 +" + BattleStatFormat.FormatInt(modifier.corruptionCost)
                        : "已侵蚀";

                    items.Add(new RowContent(
                        BattleStatFormat.GetSlotLabel(slot) + " 槽 · " + ResolveAffixName(modifier),
                        BattleStatFormat.DescribeErosionModifier(modifier),
                        badge,
                        BuildErosionTooltip(modifier),
                        new Color(0.95f, 0.45f, 0.42f)));
                }
            }

            SetHeader(erosionHeaderText, "腐化词条 · 技能侵蚀", erosionModels.Count);
            ApplyRows(
                items,
                erosionContainer,
                erosionRowTemplate,
                erosionRows,
                erosionEmptyText,
                erosionListText,
                "尚未发生技能侵蚀（腐化 30% / 60% 时触发）");
        }

        private void RebuildMutations()
        {
            mutationModels.Clear();

            List<RowContent> items = new List<RowContent>();
            CorruptionErosionDriver driver = erosion;
            IReadOnlyList<AbyssMutationSO> applied = driver != null ? driver.AppliedMutations : null;

            if (applied != null)
            {
                for (int i = 0; i < applied.Count; i++)
                {
                    AbyssMutationSO mutation = applied[i];
                    if (mutation == null) continue;

                    mutationModels.Add(mutation);
                    items.Add(new RowContent(
                        mutation.DisplayName,
                        mutation.KindDisplayName + "｜" + mutation.BuildEffectText(),
                        "层数上限 " + BattleStatFormat.FormatInt(mutation.MaxStacks),
                        BattleStatFormat.MutationTooltip(mutation),
                        new Color(0.72f, 0.48f, 0.95f)));
                }
            }

            SetHeader(mutationHeaderText, "深渊突变", mutationModels.Count);
            ApplyRows(
                items,
                mutationContainer,
                mutationRowTemplate,
                mutationRows,
                mutationEmptyText,
                mutationListText,
                "尚未触发深渊突变（腐化 85% 时三选一）");
        }

        private void SetHeader(TMP_Text header, string prefix, int count)
        {
            if (header == null) return;
            header.text = prefix + "（" + BattleStatFormat.FormatInt(count) + "）";
        }

        private void ApplyRows(
            List<RowContent> items,
            RectTransform container,
            CharacterPanelRow template,
            List<CharacterPanelRow> rows,
            TMP_Text emptyText,
            TMP_Text flatText,
            string emptyMessage)
        {
            if (container != null)
            {
                EnsureRowCapacity(items.Count, container, template, rows);

                int visible = Mathf.Min(items.Count, rows.Count);
                for (int i = 0; i < visible; i++)
                {
                    CharacterPanelRow row = rows[i];
                    if (row == null) continue;

                    RowContent content = items[i];
                    row.SetContent(content.Title, content.Detail, content.Badge, content.Tooltip, content.Accent);
                    row.SetVisible(true);
                    row.RectTransform.SetSiblingIndex(i);
                }

                for (int i = visible; i < rows.Count; i++)
                {
                    if (rows[i] != null) rows[i].SetVisible(false);
                }

                if (emptyText != null)
                {
                    bool showEmpty = items.Count == 0;
                    emptyText.gameObject.SetActive(showEmpty);
                    if (showEmpty) emptyText.text = emptyMessage;
                }

                if (flatText != null) flatText.gameObject.SetActive(false);
                return;
            }

            // 文本兜底：没有行容器时，用一整块文本列出条目（或空态文案）。
            if (emptyText != null)
            {
                bool showEmpty = items.Count == 0;
                emptyText.gameObject.SetActive(showEmpty);
                if (showEmpty) emptyText.text = emptyMessage;
            }

            if (flatText == null) return;

            flatText.gameObject.SetActive(true);
            if (items.Count == 0)
            {
                flatText.text = emptyMessage;
                return;
            }

            string text = string.Empty;
            for (int i = 0; i < items.Count; i++)
            {
                RowContent content = items[i];
                string line = "· " + content.Title;
                if (!string.IsNullOrEmpty(content.Badge)) line += "（" + content.Badge + "）";
                if (!string.IsNullOrEmpty(content.Detail)) line += "\n    " + content.Detail;
                text += text.Length == 0 ? line : "\n" + line;
            }

            flatText.text = text;
        }

        private void EnsureRowCapacity(int count, RectTransform container, CharacterPanelRow template, List<CharacterPanelRow> rows)
        {
            // 场景里的「模板行」如果就摆在容器下，必须隐藏，否则它会作为一条多余的空行显示在列表里。
            // （只处理场景实例；模板若是预制体资产则不能 SetActive，Unity 会报错。）
            if (template != null && container != null
                && template.transform.IsChildOf(container) && template.gameObject.activeSelf)
            {
                template.gameObject.SetActive(false);
            }

            while (rows.Count < count)
            {
                CharacterPanelRow row;
                if (template != null)
                {
                    row = Instantiate(template, container);
                }
                else
                {
                    row = CreateProceduralRow(container);
                }

                if (row == null) break;

                row.name = "Row " + BattleStatFormat.FormatInt(rows.Count);
                row.Configure(this, null, null, null, null, null);
                rows.Add(row);
            }
        }

        private string ResolveAffixName(in SkillErosionModifier modifier)
        {
            if (affixPool != null && !string.IsNullOrEmpty(modifier.affixId))
            {
                CorruptionAffixSO affix = affixPool.GetById(modifier.affixId);
                if (affix != null && !string.IsNullOrEmpty(affix.DisplayName)) return affix.DisplayName;
            }

            return string.IsNullOrEmpty(modifier.affixId) ? "未知词条" : modifier.affixId;
        }

        private string BuildErosionTooltip(in SkillErosionModifier modifier)
        {
            string text = string.IsNullOrEmpty(modifier.description) ? "（该词条没有描述文本）" : modifier.description;
            text += "\n效果：" + BattleStatFormat.DescribeErosionModifier(modifier);
            if (!string.IsNullOrEmpty(modifier.affixId)) text += "\n词条 ID：" + modifier.affixId;
            if (modifier.corruptionCost > 0) text += "\n额外代价：腐化 +" + BattleStatFormat.FormatInt(modifier.corruptionCost);
            return text;
        }

        // ───────────────────────────── 自建兜底版式 ─────────────────────────────

        private void BuildFallbackLayout()
        {
            if (builtFallbackLayout) return;
            builtFallbackLayout = true;

            RectTransform root = (RectTransform)transform;

            Image background = CreateImage("Background", root, new Color(0.04f, 0.045f, 0.06f, 0.95f));
            Stretch(background.rectTransform, 0f);

            if (titleText == null)
            {
                TextMeshProUGUI caption = CreateText(
                    "Title",
                    root,
                    "角色详情",
                    28f,
                    new Color(0.96f, 0.93f, 0.84f),
                    TextAlignmentOptions.Left);

                RectTransform captionRect = caption.rectTransform;
                captionRect.anchorMin = new Vector2(0f, 1f);
                captionRect.anchorMax = new Vector2(1f, 1f);
                captionRect.offsetMin = new Vector2(28f, -74f);
                captionRect.offsetMax = new Vector2(-170f, -26f);
                titleText = caption;
            }

            if (closeButton == null)
            {
                closeButton = CreateButton(
                    "CloseButton",
                    root,
                    "关闭 (Esc)",
                    new Vector2(1f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(-24f, -26f),
                    new Vector2(120f, 38f),
                    new Vector2(1f, 1f),
                    HandleCloseClicked);
            }

            RectTransform content = CreateChildRect("Content", root);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(1f, 1f);
            content.offsetMin = new Vector2(0f, 0f);
            content.offsetMax = new Vector2(0f, -134f);

            GameObject attributesRoot = attributesPage;
            if (attributesRoot == null)
            {
                RectTransform pageRect = CreateChildRect("AttributesPage", content);
                Stretch(pageRect, 0f);
                attributesRoot = pageRect.gameObject;
                attributesPage = attributesRoot;
            }

            RectTransform pageTransform = (RectTransform)attributesRoot.transform;
            RectTransform leftColumn = CreateChildRect("LeftColumn", pageTransform);
            leftColumn.anchorMin = new Vector2(0f, 0f);
            leftColumn.anchorMax = new Vector2(0.44f, 1f);
            leftColumn.offsetMin = new Vector2(28f, 16f);
            leftColumn.offsetMax = new Vector2(-8f, 0f);

            RectTransform rightColumn = CreateChildRect("RightColumn", pageTransform);
            rightColumn.anchorMin = new Vector2(0.46f, 0f);
            rightColumn.anchorMax = new Vector2(1f, 1f);
            rightColumn.offsetMin = new Vector2(8f, 16f);
            rightColumn.offsetMax = new Vector2(-28f, 0f);

            BuildFallbackTabs(root);
            BuildFallbackAttributes(leftColumn);
            BuildFallbackLists(rightColumn);
            BuildFallbackSkillTreePage(content);

            WireExistingLayout();
        }

        private void BuildFallbackTabs(RectTransform root)
        {
            if (attributesTabButton == null)
            {
                attributesTabButton = CreateButton(
                    "AttributesTab",
                    root,
                    "属性",
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    new Vector2(28f, -86f),
                    new Vector2(120f, 36f),
                    new Vector2(0f, 1f),
                    OnAttributesTabClicked);
            }

            if (skillTreeTabButton == null)
            {
                skillTreeTabButton = CreateButton(
                    "SkillTreeTab",
                    root,
                    "技能树",
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    new Vector2(156f, -86f),
                    new Vector2(120f, 36f),
                    new Vector2(0f, 1f),
                    OnSkillTreeTabClicked);
            }

            attributesTabImage = attributesTabButton.targetGraphic as Image;
            skillTreeTabImage = skillTreeTabButton.targetGraphic as Image;
        }

        private void BuildFallbackAttributes(RectTransform leftColumn)
        {
            TextMeshProUGUI statsHeader = CreateText(
                "StatsHeader", leftColumn, "基础属性", 18f, new Color(0.86f, 0.88f, 0.75f), TextAlignmentOptions.Left);
            SetAnchoredRow(statsHeader.rectTransform, -4f, 24f);

            for (int i = 0; i < StatCount; i++)
            {
                if (statRowSlots[i] == null)
                {
                    statRowSlots[i] = CreateProceduralRow(leftColumn);
                    if (statRowSlots[i] != null)
                    {
                        statRowSlots[i].name = "StatRow " + StatTitles[i];
                        statRowSlots[i].Configure(this, null, null, null, null, null);
                        statRowSlots[i].SetContent(StatTitles[i], string.Empty, BattleStatFormat.Dash, string.Empty, StatAccents[i]);
                    }
                }

                if (statRowSlots[i] != null)
                {
                    SetAnchoredRow(statRowSlots[i].RectTransform, -32f - i * 46f, 42f);
                }
            }

            TextMeshProUGUI axesHeader = CreateText(
                "AxesHeader", leftColumn, "状态", 18f, new Color(0.86f, 0.88f, 0.75f), TextAlignmentOptions.Left);
            SetAnchoredRow(axesHeader.rectTransform, -324f, 24f);

            sanityFill = BuildAxisBlock(
                leftColumn,
                -352f,
                "理智（蓝）",
                new Color(0.32f, 0.62f, 0.95f),
                out sanityValueText,
                out sanityStageText);

            corruptionFill = BuildAxisBlock(
                leftColumn,
                -428f,
                "腐化（红）",
                new Color(0.86f, 0.26f, 0.34f),
                out corruptionValueText,
                out corruptionStageText);

            corruptionTierText = CreateText(
                "CorruptionTiers",
                leftColumn,
                string.Empty,
                13f,
                new Color(0.62f, 0.64f, 0.70f),
                TextAlignmentOptions.TopLeft);
            SetAnchoredRow(corruptionTierText.rectTransform, -506f, 66f);
        }

        private Image BuildAxisBlock(
            RectTransform parent,
            float top,
            string title,
            Color fillColor,
            out TMP_Text valueText,
            out TMP_Text stageText)
        {
            RectTransform block = CreateChildRect(title, parent);
            SetAnchoredRow(block, top, 72f);

            TextMeshProUGUI label = CreateText(
                "Label", block, title, 16f, new Color(0.88f, 0.90f, 0.94f), TextAlignmentOptions.Left);
            label.rectTransform.anchorMin = new Vector2(0f, 1f);
            label.rectTransform.anchorMax = new Vector2(1f, 1f);
            label.rectTransform.offsetMin = new Vector2(4f, -24f);
            label.rectTransform.offsetMax = new Vector2(-4f, 0f);

            valueText = CreateText(
                "Value", block, BattleStatFormat.Dash, 16f, new Color(0.92f, 0.92f, 0.96f), TextAlignmentOptions.Right);
            valueText.rectTransform.anchorMin = new Vector2(0f, 1f);
            valueText.rectTransform.anchorMax = new Vector2(1f, 1f);
            valueText.rectTransform.offsetMin = new Vector2(4f, -24f);
            valueText.rectTransform.offsetMax = new Vector2(-4f, 0f);

            RectTransform track = CreateChildRect("Track", block);
            track.anchorMin = new Vector2(0f, 1f);
            track.anchorMax = new Vector2(1f, 1f);
            track.offsetMin = new Vector2(4f, -46f);
            track.offsetMax = new Vector2(-4f, -28f);

            Image trackImage = track.gameObject.AddComponent<Image>();
            trackImage.color = new Color(1f, 1f, 1f, 0.12f);
            trackImage.raycastTarget = false;

            RectTransform fillRect = CreateChildRect("Fill", track);
            Stretch(fillRect, 0f);

            Image fill = fillRect.gameObject.AddComponent<Image>();
            fill.color = fillColor;
            fill.raycastTarget = false;
            ConfigureBar(fill, true);

            stageText = CreateText(
                "Stage", block, string.Empty, 13f, new Color(0.66f, 0.68f, 0.74f), TextAlignmentOptions.TopLeft);
            stageText.rectTransform.anchorMin = new Vector2(0f, 1f);
            stageText.rectTransform.anchorMax = new Vector2(1f, 1f);
            stageText.rectTransform.offsetMin = new Vector2(4f, -70f);
            stageText.rectTransform.offsetMax = new Vector2(-4f, -48f);

            return fill;
        }

        private void BuildFallbackLists(RectTransform rightColumn)
        {
            if (blessingContainer == null)
            {
                blessingHeaderText = blessingHeaderText != null
                    ? blessingHeaderText
                    : CreateText("BlessingHeader", rightColumn, "已接受赐福（0）", 17f,
                        new Color(0.90f, 0.86f, 0.66f), TextAlignmentOptions.Left);

                blessingContainer = BuildListBlock(rightColumn, blessingHeaderText, 0.60f, 1f, out blessingEmptyText);
            }

            if (erosionContainer == null)
            {
                erosionHeaderText = erosionHeaderText != null
                    ? erosionHeaderText
                    : CreateText("ErosionHeader", rightColumn, "腐化词条 · 技能侵蚀（0）", 17f,
                        new Color(0.90f, 0.72f, 0.68f), TextAlignmentOptions.Left);

                erosionContainer = BuildListBlock(rightColumn, erosionHeaderText, 0.32f, 0.58f, out erosionEmptyText);
            }

            if (mutationContainer == null)
            {
                mutationHeaderText = mutationHeaderText != null
                    ? mutationHeaderText
                    : CreateText("MutationHeader", rightColumn, "深渊突变（0）", 17f,
                        new Color(0.80f, 0.72f, 0.94f), TextAlignmentOptions.Left);

                mutationContainer = BuildListBlock(rightColumn, mutationHeaderText, 0f, 0.30f, out mutationEmptyText);
            }
        }

        private RectTransform BuildListBlock(
            RectTransform parent,
            TMP_Text header,
            float anchorMinY,
            float anchorMaxY,
            out TMP_Text emptyText)
        {
            string name = header != null ? header.name + " Block" : "ListBlock";
            RectTransform block = CreateChildRect(name, parent);
            block.anchorMin = new Vector2(0f, anchorMinY);
            block.anchorMax = new Vector2(1f, anchorMaxY);
            block.offsetMin = new Vector2(0f, 6f);
            block.offsetMax = new Vector2(0f, -6f);

            RectTransform headerRect = (RectTransform)header.transform;
            if (headerRect.parent != block)
            {
                headerRect.SetParent(block, false);
            }

            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.offsetMin = new Vector2(4f, -24f);
            headerRect.offsetMax = new Vector2(-4f, 0f);

            RectTransform container = CreateChildRect("Items", block);
            container.anchorMin = new Vector2(0f, 0f);
            container.anchorMax = new Vector2(1f, 1f);
            container.offsetMin = new Vector2(0f, 0f);
            container.offsetMax = new Vector2(0f, -28f);

            VerticalLayoutGroup layout = container.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, 0, 0);
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperLeft;

            emptyText = CreateText(
                "Empty",
                container,
                string.Empty,
                13f,
                new Color(0.58f, 0.60f, 0.66f),
                TextAlignmentOptions.TopLeft);

            LayoutElement emptyLayout = emptyText.gameObject.AddComponent<LayoutElement>();
            emptyLayout.preferredHeight = 40f;

            return container;
        }

        private void BuildFallbackSkillTreePage(RectTransform content)
        {
            if (fallbackSkillTreePage != null) return;

            RectTransform page = CreateChildRect("SkillTreePage", content);
            Stretch(page, 0f);
            fallbackSkillTreePage = page.gameObject;

            TextMeshProUGUI header = CreateText(
                "Header", page, "技能树", 20f, new Color(0.90f, 0.86f, 0.66f), TextAlignmentOptions.Left);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.offsetMin = new Vector2(28f, -46f);
            header.rectTransform.offsetMax = new Vector2(-28f, -12f);

            TextMeshProUGUI notice = CreateText(
                "Notice",
                page,
                SkillTreePlaceholderUI.PlaceholderNotice + "\n\n（技能树节点由场景构建器接入 SkillTreePlaceholderUI；"
                + "本面板只负责页签切换与展示。）",
                15f,
                new Color(0.74f, 0.76f, 0.82f),
                TextAlignmentOptions.TopLeft);
            notice.rectTransform.anchorMin = new Vector2(0f, 1f);
            notice.rectTransform.anchorMax = new Vector2(1f, 1f);
            notice.rectTransform.offsetMin = new Vector2(28f, -180f);
            notice.rectTransform.offsetMax = new Vector2(-28f, -56f);

            fallbackSkillTreePage.SetActive(false);
        }

        // ───────────────────────────── 自建控件工厂 ─────────────────────────────

        private CharacterPanelRow CreateProceduralRow(RectTransform container)
        {
            if (container == null) return null;

            Image background = CreateImage("Row", container, rowNormalColor);
            RectTransform rowRect = background.rectTransform;

            LayoutElement layout = background.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = RowHeight;

            Image accent = CreateImage("Accent", rowRect, Color.white);
            accent.raycastTarget = false;
            accent.rectTransform.anchorMin = new Vector2(0f, 0f);
            accent.rectTransform.anchorMax = new Vector2(0f, 1f);
            accent.rectTransform.pivot = new Vector2(0f, 0.5f);
            accent.rectTransform.sizeDelta = new Vector2(4f, -8f);
            accent.rectTransform.anchoredPosition = new Vector2(2f, 0f);

            TextMeshProUGUI title = CreateText(
                "Title", rowRect, string.Empty, 17f, new Color(0.94f, 0.94f, 0.97f), TextAlignmentOptions.Left);
            title.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.offsetMin = new Vector2(14f, 0f);
            title.rectTransform.offsetMax = new Vector2(RowTextRightInset, -2f);

            TextMeshProUGUI detail = CreateText(
                "Detail", rowRect, string.Empty, 13f, new Color(0.68f, 0.70f, 0.76f), TextAlignmentOptions.Left);
            detail.rectTransform.anchorMin = new Vector2(0f, 0f);
            detail.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            detail.rectTransform.offsetMin = new Vector2(14f, 2f);
            detail.rectTransform.offsetMax = new Vector2(RowTextRightInset, 0f);

            TextMeshProUGUI badge = CreateText(
                "Badge", rowRect, string.Empty, 14f, new Color(0.82f, 0.84f, 0.90f), TextAlignmentOptions.Right);
            badge.rectTransform.anchorMin = new Vector2(1f, 0f);
            badge.rectTransform.anchorMax = new Vector2(1f, 1f);
            badge.rectTransform.pivot = new Vector2(1f, 0.5f);
            badge.rectTransform.sizeDelta = new Vector2(RowBadgeWidth, -8f);
            badge.rectTransform.anchoredPosition = new Vector2(-10f, 0f);

            CharacterPanelRow row = background.gameObject.AddComponent<CharacterPanelRow>();
            row.Configure(this, background, accent, title, detail, badge);
            return row;
        }

        private Button CreateButton(
            string name,
            Transform parent,
            string label,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 anchoredPosition,
            Vector2 size,
            Vector2 pivot,
            UnityAction onClick)
        {
            Image image = CreateImage(name, parent, new Color(1f, 1f, 1f, 0.09f));
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = anchoredPosition;

            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            if (onClick != null) button.onClick.AddListener(onClick);

            TextMeshProUGUI text = CreateText("Label", rect, label, 16f, new Color(0.95f, 0.95f, 0.98f), TextAlignmentOptions.Center);
            Stretch(text.rectTransform, 0f);

            return button;
        }

        private RectTransform CreateChildRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            return rect;
        }

        private Image CreateImage(string name, Transform parent, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;

            Image image = go.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            string content,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;

            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.text = content ?? string.Empty;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;

            TMP_FontAsset font = ResolveDefaultFont();
            if (font != null) text.font = font;

            return text;
        }

        private TMP_FontAsset ResolveDefaultFont()
        {
            if (defaultFont != null) return defaultFont;

            try
            {
                defaultFont = TMP_Settings.defaultFontAsset;
            }
            catch (Exception)
            {
                defaultFont = null;
            }

            if (defaultFont == null)
            {
                defaultFont = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            }

            return defaultFont;
        }

        private static void Stretch(RectTransform rect, float inset)
        {
            if (rect == null) return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        private static void SetAnchoredRow(RectTransform rect, float top, float height)
        {
            if (rect == null) return;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, top);
            rect.sizeDelta = new Vector2(0f, height);
        }

        private static void ConfigureBar(Image fill, bool horizontal)
        {
            if (fill == null) return;
            fill.type = Image.Type.Filled;
            fill.fillMethod = horizontal ? Image.FillMethod.Horizontal : Image.FillMethod.Vertical;
            fill.fillOrigin = 0; // OriginHorizontal.Left / OriginVertical.Bottom 都是 0
            fill.fillAmount = Mathf.Clamp01(fill.fillAmount);
            fill.raycastTarget = false;
        }

        // ───────────────────────────── 行数据 ─────────────────────────────

        private readonly struct RowContent
        {
            public readonly string Title;
            public readonly string Detail;
            public readonly string Badge;
            public readonly string Tooltip;
            public readonly Color Accent;

            public RowContent(string title, string detail, string badge, string tooltip, Color accent)
            {
                Title = title ?? string.Empty;
                Detail = detail ?? string.Empty;
                Badge = badge ?? string.Empty;
                Tooltip = tooltip ?? string.Empty;
                Accent = accent;
            }
        }
    }

}
