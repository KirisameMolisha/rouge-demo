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
            return UIText.Format(ConfigUITexts.Character.FormatSeconds, value);
        }

        public static string FormatSpeed(float value)
        {
            if (value < 0f || float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            return UIText.Format(ConfigUITexts.Character.FormatSpeed, value);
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
                    return ConfigUITexts.Character.StatKindMaxHp;
                case BuildStatKind.MoveSpeed:
                    return ConfigUITexts.Character.StatKindMoveSpeed;
                case BuildStatKind.AttackDamage:
                    return ConfigUITexts.Character.StatKindAttackDamage;
                case BuildStatKind.Defense:
                    return ConfigUITexts.Character.StatKindDefense;
                case BuildStatKind.SkillCooldown:
                    return ConfigUITexts.Character.StatKindSkillCooldown;
                case BuildStatKind.MaxSanity:
                    return ConfigUITexts.Character.StatKindMaxSanity;
                default:
                    return ConfigUITexts.Character.StatKindOther;
            }
        }

        public static string GetRarityLabel(BlessingRarity rarity)
        {
            switch (rarity)
            {
                case BlessingRarity.Rare:
                    return ConfigUITexts.Common.RarityRare;
                case BlessingRarity.Epic:
                    return ConfigUITexts.Common.RarityEpic;
                default:
                    return ConfigUITexts.Common.RarityCommon;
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
                    return UIText.Format(ConfigUITexts.Character.SlotFormat, FormatInt(slot));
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
            if (modifiers == null || modifiers.Length == 0) return ConfigUITexts.Character.StatNoModifier;

            List<string> parts = new List<string>(modifiers.Length);
            for (int i = 0; i < modifiers.Length; i++)
            {
                string part = DescribeModifier(modifiers[i]);
                if (!string.IsNullOrEmpty(part)) parts.Add(part);
            }

            return parts.Count == 0 ? ConfigUITexts.Character.StatNoModifier : string.Join("、", parts.ToArray());
        }

        /// <summary>技能侵蚀（腐化词条）的效果摘要。</summary>
        public static string DescribeErosionModifier(in SkillErosionModifier modifier)
        {
            List<string> parts = new List<string>(5);

            if (!Mathf.Approximately(modifier.damageMultiplierBonus, 0f))
            {
                parts.Add(UIText.Format(ConfigUITexts.Character.ModifierDamage, FormatMultiplier(1f + modifier.damageMultiplierBonus)));
            }

            float cooldown = modifier.ResolveCooldownMultiplier();
            if (!Mathf.Approximately(cooldown, 1f))
            {
                parts.Add(UIText.Format(ConfigUITexts.Character.ModifierCooldown, FormatMultiplier(cooldown)));
            }

            if (!Mathf.Approximately(modifier.hitRangeBonus, 0f))
            {
                parts.Add(UIText.Format(ConfigUITexts.Character.ModifierRange, FormatWeight(modifier.hitRangeBonus)));
            }

            if (!Mathf.Approximately(modifier.hitAngleBonus, 0f))
            {
                parts.Add(UIText.Format(ConfigUITexts.Character.ModifierAngle, FormatWeight(modifier.hitAngleBonus)));
            }

            if (modifier.corruptionCost != 0)
            {
                parts.Add(UIText.Format(ConfigUITexts.Character.ModifierCorruption, FormatInt(modifier.corruptionCost)));
            }

            return parts.Count == 0 ? ConfigUITexts.Character.ModifierNone : string.Join("｜", parts.ToArray());
        }

        // ───────────────────────────── 属性行：生命 ─────────────────────────────

        public static BattleStatLine HpLine(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null)
            {
                return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoHealth);
            }

            int current = Mathf.Max(0, health.CurrentHp);
            int max = Mathf.Max(1, health.MaxHp);
            int bonus = aggregator != null ? aggregator.AppliedMaxHpBonus : 0;

            string value = FormatInt(current) + " / " + FormatInt(max);
            string detail = bonus != 0
                ? UIText.Format(ConfigUITexts.Character.HpBonusCap, (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)))
                : FormatRatioPercent(max > 0 ? (float)current / max : 0f);
            return new BattleStatLine(value, detail);
        }

        public static string HpTooltip(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return ConfigUITexts.Character.HealthMissing;

            int current = Mathf.Max(0, health.CurrentHp);
            int max = Mathf.Max(1, health.MaxHp);
            int bonus = aggregator != null ? aggregator.AppliedMaxHpBonus : 0;

            string text = UIText.Format(ConfigUITexts.Character.HealthSummary, FormatInt(current), FormatInt(max),
                FormatRatioPercent(max > 0 ? (float)current / max : 0f));
            text += UIText.Format(ConfigUITexts.Character.HealthDefenseLine, FormatInt(Mathf.Max(0, health.Defense)));
            text += UIText.Format(ConfigUITexts.Character.HealthBuildBonus,
                bonus == 0 ? ConfigUITexts.Common.None : (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)));
            if (health.IsDead) text += ConfigUITexts.Character.HealthDead;
            return text;
        }

        // ───────────────────────────── 属性行：攻击 ─────────────────────────────

        public static BattleStatLine AttackLine(PlayerCombat combat, PlayerStatAggregator aggregator)
        {
            if (combat == null) return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoCombat);

            float multiplier = aggregator != null ? aggregator.AppliedDamageMultiplier : combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            if (baseDamages == null || baseDamages.Length == 0)
            {
                return new BattleStatLine(FormatMultiplier(multiplier), ConfigUITexts.Character.CombatNoComboConfig);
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
                UIText.Format(ConfigUITexts.Character.CombatMultiplierSummary, FormatMultiplier(multiplier),
                    average.ToString("0.#", CultureInfo.InvariantCulture)));
        }

        public static string AttackTooltip(PlayerCombat combat, PlayerStatAggregator aggregator)
        {
            if (combat == null) return ConfigUITexts.Character.CombatMissing;

            float multiplier = aggregator != null ? aggregator.AppliedDamageMultiplier : combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            string text = ConfigUITexts.Character.CombatFormulaHint;
            text += UIText.Format(ConfigUITexts.Character.CombatMultiplierLine, FormatMultiplier(multiplier));
            if (aggregator != null && aggregator.IsConfigured)
            {
                text += UIText.Format(ConfigUITexts.Character.CombatBuildTotal, FormatSignedPercent(multiplier - 1f));
            }

            if (baseDamages == null || baseDamages.Length == 0)
            {
                text += ConfigUITexts.Character.CombatComboMissing;
                return text;
            }

            for (int i = 0; i < baseDamages.Length; i++)
            {
                int final = Mathf.Max(1, Mathf.RoundToInt(baseDamages[i] * multiplier));
                text += UIText.Format(ConfigUITexts.Character.CombatSegmentLine, FormatInt(i + 1),
                    FormatInt(baseDamages[i]), FormatInt(final));
            }

            if (combat.IsAttacking)
            {
                text += UIText.Format(ConfigUITexts.Character.CombatComboActive, FormatInt(combat.ComboIndex + 1));
            }

            return text;
        }

        // ───────────────────────────── 属性行：移速 ─────────────────────────────

        // ───────────────────── 单行紧凑摘要（背包面板左栏复用） ─────────────────────

        /// <summary>「攻击：×1.00（12/15/22）」——背包面板左栏的单行摘要；无组件时给出占位符。</summary>
        public static string CompactAttackLine(PlayerCombat combat)
        {
            if (combat == null) return UIText.Format(ConfigUITexts.Character.AttackValue, Dash);

            float multiplier = combat.DamageMultiplier;
            int[] baseDamages = ResolveComboDamages(combat);

            if (baseDamages == null || baseDamages.Length == 0)
            {
                return UIText.Format(ConfigUITexts.Character.AttackValue, FormatMultiplier(multiplier));
            }

            int[] finals = new int[baseDamages.Length];
            for (int i = 0; i < baseDamages.Length; i++)
            {
                finals[i] = Mathf.Max(1, Mathf.RoundToInt(baseDamages[i] * multiplier));
            }

            return UIText.Format(ConfigUITexts.Character.AttackValueWithSegments, FormatMultiplier(multiplier),
                string.Join("/", ToStringArray(finals)));
        }

        /// <summary>「移速：4.20（负重 ×0.84）」——背包面板左栏的单行摘要；倍区为 1 时不显示括号。</summary>
        public static string CompactMoveSpeedLine(PlayerMotor motor)
        {
            if (motor == null) return UIText.Format(ConfigUITexts.Character.MoveValue, Dash);

            string text = UIText.Format(ConfigUITexts.Character.MoveValue, FormatSpeed(motor.CurrentMoveSpeed));

            if (!Mathf.Approximately(motor.WeightSpeedMultiplier, 1f))
            {
                text += UIText.Format(ConfigUITexts.Character.MoveWeightMultiplier, FormatMultiplier(motor.WeightSpeedMultiplier));
            }
            else if (!Mathf.Approximately(motor.BuildSpeedMultiplier, 1f))
            {
                text += UIText.Format(ConfigUITexts.Character.MoveBuildMultiplier, FormatMultiplier(motor.BuildSpeedMultiplier));
            }

            return text;
        }

        /// <summary>「理智：100%」/「理智：—（无数据源）」。</summary>
        public static string CompactSanityLine(RunAxesController axes)
        {
            if (axes == null) return UIText.Format(ConfigUITexts.Character.SanityValue, Dash) + ConfigUITexts.Character.NoSource;

            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = UIText.Format(ConfigUITexts.Character.SanityValuePercent, FormatInt(sanity));
            if (axes.IsInsane) text += ConfigUITexts.Character.SanityInsaneSuffix;
            return text;
        }

        /// <summary>「腐化：35%（第一层侵蚀）」/「腐化：—（无数据源）」。</summary>
        public static string CompactCorruptionLine(RunAxesController axes)
        {
            if (axes == null) return UIText.Format(ConfigUITexts.Character.CorruptionValue, Dash) + ConfigUITexts.Character.NoSource;

            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return UIText.Format(ConfigUITexts.Character.CorruptionValuePercent, FormatInt(corruption),
                ShortCorruptionStage(corruption));
        }

        private static string ShortCorruptionStage(int corruption)
        {
            if (corruption >= CorruptionErosionDriver.TierMutation) return ConfigUITexts.Character.CorruptionStageMutationShort;
            if (corruption >= CorruptionErosionDriver.TierSecondErosion) return ConfigUITexts.Character.CorruptionStageSecondShort;
            if (corruption >= CorruptionErosionDriver.TierFirstErosion) return ConfigUITexts.Character.CorruptionStageFirstShort;
            return string.Empty;
        }

        public static BattleStatLine MoveSpeedLine(PlayerMotor motor)
        {
            if (motor == null) return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoMotor);

            float current = motor.CurrentMoveSpeed;
            string detail = UIText.Format(ConfigUITexts.Character.MoveDetail,
                FormatWeight(motor.MoveSpeed),
                FormatMultiplier(motor.WeightSpeedMultiplier),
                FormatMultiplier(motor.BuildSpeedMultiplier));

            return new BattleStatLine(FormatSpeed(current), detail);
        }

        public static string MoveSpeedTooltip(PlayerMotor motor, PlayerInventory inventory)
        {
            if (motor == null) return ConfigUITexts.Character.MoveMissing;

            string text = ConfigUITexts.Character.MoveFormulaHint;
            text += UIText.Format(ConfigUITexts.Character.MoveBaseLine, FormatSpeed(motor.MoveSpeed));
            text += UIText.Format(ConfigUITexts.Character.MoveWeightLine, FormatMultiplier(motor.WeightSpeedMultiplier));
            text += UIText.Format(ConfigUITexts.Character.MoveBuildLine, FormatMultiplier(motor.BuildSpeedMultiplier));
            text += UIText.Format(ConfigUITexts.Character.MoveCurrentLine, FormatSpeed(motor.CurrentMoveSpeed));

            if (movementMultiplierOverride(motor))
            {
                text += ConfigUITexts.Character.MoveRunHint;
            }

            if (inventory != null)
            {
                text += UIText.Format(ConfigUITexts.Character.WeightLine,
                    FormatWeight(inventory.CurrentTotalWeight), FormatWeight(inventory.MaxWeight),
                    FormatRatioPercent(inventory.WeightRatio));
                if (inventory.IsWeightCapped) text += ConfigUITexts.Character.WeightCappedState;
                else if (inventory.IsOverweight) text += ConfigUITexts.Character.WeightOverState;
            }

            return text;
        }

        // ───────────────────────────── 属性行：技能冷却 ─────────────────────────────

        public static BattleStatLine CooldownLine(PlayerSkillController skills, PlayerStatAggregator aggregator)
        {
            if (skills == null) return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoSkills);

            string value = string.Empty;
            string remaining = string.Empty;

            for (int slot = 0; slot < PlayerSkillController.SlotCapacity; slot++)
            {
                SkillDefinitionSO definition = skills.GetSlotDefinition(slot);
                string slotText;
                if (definition == null)
                {
                    slotText = UIText.Format(ConfigUITexts.Character.SkillSlotEmpty, GetSlotLabel(slot));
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
                    remaining += GetSlotLabel(slot) + UIText.Format(ConfigUITexts.Character.SkillRemaining, FormatSeconds(left));
                }
            }

            if (remaining.Length == 0) remaining = ConfigUITexts.Character.SkillAllReady;

            float buildMultiplier = aggregator != null ? aggregator.AppliedSkillCooldownMultiplier : 1f;
            if (!Mathf.Approximately(buildMultiplier, 1f))
            {
                remaining += UIText.Format(ConfigUITexts.Character.SkillBuildMultiplier, FormatMultiplier(buildMultiplier));
            }

            return new BattleStatLine(value.Length == 0 ? Dash : value, remaining);
        }

        public static string CooldownTooltip(PlayerSkillController skills, PlayerStatAggregator aggregator)
        {
            if (skills == null) return ConfigUITexts.Character.SkillMissing;

            string text = ConfigUITexts.Character.SkillFormulaHint;

            for (int slot = 0; slot < PlayerSkillController.SlotCapacity; slot++)
            {
                SkillDefinitionSO definition = skills.GetSlotDefinition(slot);
                string name = definition != null && !string.IsNullOrEmpty(definition.displayName)
                    ? definition.displayName
                    : ConfigUITexts.Common.Unassigned;

                SkillErosionModifier erosion = skills.GetSlotErosion(slot);
                float configured = skills.GetConfiguredCooldown(slot);
                float remaining = skills.GetCooldownRemaining(slot);

                text += UIText.Format(ConfigUITexts.Character.SkillConfigLine, GetSlotLabel(slot), name,
                    FormatSeconds(configured));
                if (erosion.IsActive && !Mathf.Approximately(erosion.ResolveCooldownMultiplier(), 1f))
                {
                    text += UIText.Format(ConfigUITexts.Character.SkillErosionMultiplier,
                        FormatMultiplier(erosion.ResolveCooldownMultiplier()));
                }

                text += remaining > 0.05f
                    ? UIText.Format(ConfigUITexts.Character.SkillRemainingSuffix, FormatSeconds(remaining))
                    : ConfigUITexts.Character.SkillReadySuffix;
            }

            if (aggregator != null)
            {
                text += UIText.Format(ConfigUITexts.Character.SkillBuildCooldownLine,
                            FormatMultiplier(aggregator.AppliedSkillCooldownMultiplier))
                        + (Mathf.Approximately(aggregator.AppliedSkillCooldownMultiplier, 1f)
                            ? string.Empty
                            : ConfigUITexts.Character.SkillBuildCooldownNote);
            }

            return text;
        }

        // ───────────────────────────── 属性行：防御 / 负重 ─────────────────────────────

        public static BattleStatLine DefenseLine(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoHealth);

            int bonus = aggregator != null ? aggregator.AppliedDefenseBonus : 0;
            string detail = bonus != 0
                ? UIText.Format(ConfigUITexts.Character.DefenseBonusValue, (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)))
                : ConfigUITexts.Character.DefenseBaseOnly;

            return new BattleStatLine(FormatInt(Mathf.Max(0, health.Defense)), detail);
        }

        public static string DefenseTooltip(Health health, PlayerStatAggregator aggregator)
        {
            if (health == null) return ConfigUITexts.Character.DefenseMissing;

            int baseDefense = Mathf.Max(0, health.Defense);
            int bonus = aggregator != null ? aggregator.AppliedDefenseBonus : 0;
            int baseValue = Mathf.Max(0, baseDefense - bonus);

            string text = ConfigUITexts.Character.DefenseFormulaHint;
            text += UIText.Format(ConfigUITexts.Character.DefenseCurrentLine, FormatInt(baseDefense));
            text += UIText.Format(ConfigUITexts.Character.DefenseBaseLine, FormatInt(baseValue));
            text += UIText.Format(ConfigUITexts.Character.DefenseBuildLine,
                bonus == 0 ? ConfigUITexts.Common.None : (bonus > 0 ? "+" : "-") + FormatInt(Mathf.Abs(bonus)));
            return text;
        }

        public static BattleStatLine WeightLine(PlayerInventory inventory)
        {
            if (inventory == null) return new BattleStatLine(Dash, ConfigUITexts.Character.ErrorNoInventory);

            string value = FormatWeight(inventory.CurrentTotalWeight) + " / " + FormatWeight(inventory.MaxWeight);
            string detail = FormatRatioPercent(inventory.WeightRatio);
            if (inventory.IsWeightCapped) detail += ConfigUITexts.Character.WeightFullSuffix;
            else if (inventory.IsOverweight) detail += ConfigUITexts.Character.WeightOverSuffix;
            return new BattleStatLine(value, detail);
        }

        public static string WeightTooltip(PlayerInventory inventory)
        {
            if (inventory == null) return ConfigUITexts.Character.WeightMissing;

            string text = ConfigUITexts.Character.WeightFormulaHint;
            text += UIText.Format(ConfigUITexts.Character.WeightTotalLine, FormatWeight(inventory.CurrentTotalWeight));
            text += UIText.Format(ConfigUITexts.Character.WeightMaxLine, FormatWeight(inventory.MaxWeight));
            text += UIText.Format(ConfigUITexts.Character.WeightRatioLine, FormatRatioPercent(inventory.WeightRatio));
            text += UIText.Format(ConfigUITexts.Character.WeightMultiplierLine, FormatMultiplier(inventory.CurrentSpeedMultiplier));
            if (inventory.IsWeightCapped) text += ConfigUITexts.Character.WeightCappedLine;
            else if (inventory.IsOverweight) text += ConfigUITexts.Character.WeightOverState;
            return text;
        }

        // ───────────────────────────── 双轴：理智 / 腐化 ─────────────────────────────

        public static string SanityHeadline(RunAxesController axes)
        {
            if (axes == null) return UIText.Format(ConfigUITexts.Character.SanityValue, Dash);
            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return UIText.Format(ConfigUITexts.Character.SanityFullValue, FormatInt(sanity),
                FormatInt(RunAxesController.AxisMax));
        }

        public static string SanityStage(RunAxesController axes)
        {
            if (axes == null) return ConfigUITexts.Character.ErrorNoAxes;
            if (axes.IsInsane) return ConfigUITexts.Character.SanityStateCollapsed;

            int sanity = axes.Sanity;
            if (sanity <= 25) return ConfigUITexts.Character.SanityStateCritical;
            if (sanity <= 60) return ConfigUITexts.Character.SanityStateShaken;
            return ConfigUITexts.Character.SanityStateStable;
        }

        public static string SanityTooltip(RunAxesController axes, PlayerStatAggregator aggregator)
        {
            if (axes == null) return ConfigUITexts.Character.SanityMissing;

            int sanity = Mathf.Clamp(axes.Sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = UIText.Format(ConfigUITexts.Character.SanityFormulaHint, FormatInt(RunAxesController.AxisMax));
            text += UIText.Format(ConfigUITexts.Character.SanityCurrentLine, FormatInt(sanity), SanityStage(axes));
            if (aggregator != null)
            {
                text += UIText.Format(ConfigUITexts.Character.SanityBuildBonusLine,
                    aggregator.AppliedMaxSanityBonus == 0
                        ? ConfigUITexts.Common.None
                        : "+" + FormatInt(aggregator.AppliedMaxSanityBonus));
            }

            return text;
        }

        public static string CorruptionHeadline(RunAxesController axes)
        {
            if (axes == null) return UIText.Format(ConfigUITexts.Character.CorruptionValue, Dash);
            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            return UIText.Format(ConfigUITexts.Character.CorruptionFullValue, FormatInt(corruption),
                FormatInt(RunAxesController.AxisMax));
        }

        /// <summary>腐化阶段名称（30 / 60 / 85 三条阈值来自 CorruptionErosionDriver）。</summary>
        public static string CorruptionStage(int corruption)
        {
            if (corruption >= CorruptionErosionDriver.TierMutation) return ConfigUITexts.Character.CorruptionStateMutation;
            if (corruption >= CorruptionErosionDriver.TierSecondErosion) return ConfigUITexts.Character.CorruptionStateSecond;
            if (corruption >= CorruptionErosionDriver.TierFirstErosion) return ConfigUITexts.Character.CorruptionStateFirst;
            if (corruption > 0) return ConfigUITexts.Character.CorruptionStateEarly;
            return ConfigUITexts.Character.CorruptionStatePure;
        }

        public static string CorruptionStageLine(RunAxesController axes)
        {
            if (axes == null) return ConfigUITexts.Character.ErrorNoAxes;
            string stage = CorruptionStage(axes.Corruption);
            if (axes.IsCorruptionFull) stage += ConfigUITexts.Character.CorruptionFullSuffix;
            return stage;
        }

        public static string CorruptionTooltip(RunAxesController axes, CorruptionErosionDriver driver)
        {
            if (axes == null) return ConfigUITexts.Character.CorruptionMissing;

            int corruption = Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
            string text = UIText.Format(ConfigUITexts.Character.CorruptionFormulaHint, FormatInt(RunAxesController.AxisMax));
            text += UIText.Format(ConfigUITexts.Character.CorruptionCurrentLine, FormatInt(corruption), CorruptionStage(corruption));
            text += UIText.Format(ConfigUITexts.Character.CorruptionThresholdLine,
                TierState(corruption, CorruptionErosionDriver.TierFirstErosion, driver),
                TierState(corruption, CorruptionErosionDriver.TierSecondErosion, driver),
                TierState(corruption, CorruptionErosionDriver.TierMutation, driver));

            if (driver != null)
            {
                text += UIText.Format(ConfigUITexts.Character.CorruptionErodedSlotsLine,
                    FormatInt(driver.ErodedSlotCount), FormatInt(CorruptionErosionDriver.SlotCount));
                text += UIText.Format(ConfigUITexts.Character.CorruptionMutationsLine,
                    FormatInt(driver.AppliedMutations != null ? driver.AppliedMutations.Count : 0));
            }

            if (axes.PermanentCorruptionFloor > 0)
            {
                text += UIText.Format(ConfigUITexts.Character.CorruptionFloorLine, FormatInt(axes.PermanentCorruptionFloor));
            }

            return text;
        }

        /// <summary>三条侵蚀阈值的状态行（够用即可，用于面板底部小字）。</summary>
        public static string CorruptionTierText(RunAxesController axes, CorruptionErosionDriver driver)
        {
            int corruption = axes != null ? Mathf.Clamp(axes.Corruption, 0, RunAxesController.AxisMax) : 0;
            string text = UIText.Format(ConfigUITexts.Character.CorruptionTierFirstLine,
                TierState(corruption, CorruptionErosionDriver.TierFirstErosion, driver));
            text += UIText.Format(ConfigUITexts.Character.CorruptionTierSecondLine,
                TierState(corruption, CorruptionErosionDriver.TierSecondErosion, driver));
            text += UIText.Format(ConfigUITexts.Character.CorruptionTierMutationLine,
                TierState(corruption, CorruptionErosionDriver.TierMutation, driver));
            if (axes == null) text += ConfigUITexts.Character.CorruptionNoAxesSuffix;
            return text;
        }

        private static string TierState(int corruption, int tier, CorruptionErosionDriver driver)
        {
            bool fired = driver != null ? driver.HasFiredTier(tier) : corruption >= tier;
            return fired ? ConfigUITexts.Character.TierTriggered : ConfigUITexts.Character.TierNotTriggered;
        }

        // ───────────────────────────── 赐福 / 突变续写 ─────────────────────────────

        public static string BlessingTooltip(BlessingDefinitionSO blessing)
        {
            if (blessing == null) return ConfigUITexts.Character.BlessingInvalid;

            string text = blessing.Description;
            if (string.IsNullOrEmpty(text)) text = ConfigUITexts.Character.TooltipNoDescription;

            text += UIText.Format(ConfigUITexts.Character.BlessingQualityLine, GetRarityLabel(blessing.Rarity));
            text += UIText.Format(ConfigUITexts.Character.TooltipEffectLine, DescribeModifiers(blessing.Modifiers));
            if (blessing.CorruptionGain != 0)
            {
                text += UIText.Format(ConfigUITexts.Character.BlessingCorruptionLine, FormatInt(blessing.CorruptionGain));
            }

            if (blessing.IsEvilPantheon) text += ConfigUITexts.Character.BlessingEvilSourceLine;
            return text;
        }

        public static string MutationTooltip(AbyssMutationSO mutation)
        {
            if (mutation == null) return ConfigUITexts.Character.MutationInvalid;

            string text = mutation.description;
            if (string.IsNullOrEmpty(text)) text = ConfigUITexts.Character.TooltipNoDescription;

            text += UIText.Format(ConfigUITexts.Character.MutationTypeLine, mutation.KindDisplayName);
            text += UIText.Format(ConfigUITexts.Character.TooltipEffectLine, mutation.BuildEffectText());
            text += UIText.Format(ConfigUITexts.Character.MutationMaxStacksLine, FormatInt(mutation.MaxStacks));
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

        private static readonly string[] StatTitles =
        {
            ConfigUITexts.Character.StatTitleHp,
            ConfigUITexts.Character.StatTitleAttack,
            ConfigUITexts.Character.StatKindMoveSpeed,
            ConfigUITexts.Character.StatKindSkillCooldown,
            ConfigUITexts.Character.StatKindDefense,
            ConfigUITexts.Character.StatTitleWeight,
        };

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
            return UIText.Format(ConfigUITexts.Character.ErosionSlotLine, BattleStatFormat.GetSlotLabel(erosionSlots[index]), name);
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
                pageHintText.text = ConfigUITexts.Character.HintBackToBag;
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
                    if (blessing.CorruptionGain > 0)
                    {
                        badge += UIText.Format(ConfigUITexts.Character.BlessingCorruptionBadge,
                            BattleStatFormat.FormatInt(blessing.CorruptionGain));
                    }

                    if (blessing.IsEvilPantheon) badge += ConfigUITexts.Character.BlessingEvilBadge;

                    items.Add(new RowContent(
                        blessing.DisplayName,
                        BattleStatFormat.DescribeModifiers(blessing.Modifiers),
                        badge,
                        BattleStatFormat.BlessingTooltip(blessing),
                        BattleStatFormat.GetRarityColor(blessing.Rarity)));
                }
            }

            SetHeader(blessingHeaderText, ConfigUITexts.Character.BlessingHeader, blessingModels.Count);
            ApplyRows(
                items,
                blessingContainer,
                blessingRowTemplate,
                blessingRows,
                blessingEmptyText,
                blessingListText,
                ConfigUITexts.Character.BlessingEmpty);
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
                        ? UIText.Format(ConfigUITexts.Character.ErosionCorruptionBadge,
                            BattleStatFormat.FormatInt(modifier.corruptionCost))
                        : ConfigUITexts.Character.ErosionErodedBadge;

                    items.Add(new RowContent(
                        UIText.Format(ConfigUITexts.Character.ErosionSlotLine, BattleStatFormat.GetSlotLabel(slot),
                            ResolveAffixName(modifier)),
                        BattleStatFormat.DescribeErosionModifier(modifier),
                        badge,
                        BuildErosionTooltip(modifier),
                        new Color(0.95f, 0.45f, 0.42f)));
                }
            }

            SetHeader(erosionHeaderText, ConfigUITexts.Character.ErosionHeader, erosionModels.Count);
            ApplyRows(
                items,
                erosionContainer,
                erosionRowTemplate,
                erosionRows,
                erosionEmptyText,
                erosionListText,
                ConfigUITexts.Character.ErosionEmpty);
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
                        UIText.Format(ConfigUITexts.Character.MutationEffectLine, mutation.KindDisplayName,
                            mutation.BuildEffectText()),
                        UIText.Format(ConfigUITexts.Character.MutationMaxStacksBadge,
                            BattleStatFormat.FormatInt(mutation.MaxStacks)),
                        BattleStatFormat.MutationTooltip(mutation),
                        new Color(0.72f, 0.48f, 0.95f)));
                }
            }

            SetHeader(mutationHeaderText, ConfigUITexts.Character.MutationHeader, mutationModels.Count);
            ApplyRows(
                items,
                mutationContainer,
                mutationRowTemplate,
                mutationRows,
                mutationEmptyText,
                mutationListText,
                ConfigUITexts.Character.MutationEmpty);
        }

        private void SetHeader(TMP_Text header, string prefix, int count)
        {
            if (header == null) return;
            header.text = UIText.Format(ConfigUITexts.Common.HeaderCount, prefix, BattleStatFormat.FormatInt(count));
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

            return string.IsNullOrEmpty(modifier.affixId) ? ConfigUITexts.Character.ErosionUnknown : modifier.affixId;
        }

        private string BuildErosionTooltip(in SkillErosionModifier modifier)
        {
            string text = string.IsNullOrEmpty(modifier.description)
                ? ConfigUITexts.Character.ErosionNoDescription
                : modifier.description;
            text += UIText.Format(ConfigUITexts.Character.TooltipEffectLine, BattleStatFormat.DescribeErosionModifier(modifier));
            if (!string.IsNullOrEmpty(modifier.affixId))
            {
                text += UIText.Format(ConfigUITexts.Character.ErosionIdLine, modifier.affixId);
            }

            if (modifier.corruptionCost > 0)
            {
                text += UIText.Format(ConfigUITexts.Character.ErosionExtraCostLine,
                    BattleStatFormat.FormatInt(modifier.corruptionCost));
            }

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
                    ConfigUITexts.Character.Title,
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
                    ConfigUITexts.Character.Close,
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
                    ConfigUITexts.Character.TabAttributes,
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
                    ConfigUITexts.Character.TabSkilltree,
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
                "StatsHeader", leftColumn, ConfigUITexts.Character.AttributesHeader, 18f, new Color(0.86f, 0.88f, 0.75f), TextAlignmentOptions.Left);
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
                "AxesHeader", leftColumn, ConfigUITexts.Character.AxesHeader, 18f, new Color(0.86f, 0.88f, 0.75f), TextAlignmentOptions.Left);
            SetAnchoredRow(axesHeader.rectTransform, -324f, 24f);

            sanityFill = BuildAxisBlock(
                leftColumn,
                -352f,
                ConfigUITexts.Character.SanityAxisLabel,
                new Color(0.32f, 0.62f, 0.95f),
                out sanityValueText,
                out sanityStageText);

            corruptionFill = BuildAxisBlock(
                leftColumn,
                -428f,
                ConfigUITexts.Character.CorruptionAxisLabel,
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
                    : CreateText("BlessingHeader", rightColumn, ConfigUITexts.Character.BlessingHeaderPlaceholder, 17f,
                        new Color(0.90f, 0.86f, 0.66f), TextAlignmentOptions.Left);

                blessingContainer = BuildListBlock(rightColumn, blessingHeaderText, 0.60f, 1f, out blessingEmptyText);
            }

            if (erosionContainer == null)
            {
                erosionHeaderText = erosionHeaderText != null
                    ? erosionHeaderText
                    : CreateText("ErosionHeader", rightColumn, ConfigUITexts.Character.ErosionHeaderPlaceholder, 17f,
                        new Color(0.90f, 0.72f, 0.68f), TextAlignmentOptions.Left);

                erosionContainer = BuildListBlock(rightColumn, erosionHeaderText, 0.32f, 0.58f, out erosionEmptyText);
            }

            if (mutationContainer == null)
            {
                mutationHeaderText = mutationHeaderText != null
                    ? mutationHeaderText
                    : CreateText("MutationHeader", rightColumn, ConfigUITexts.Character.MutationHeaderPlaceholder, 17f,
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
                "Header", page, ConfigUITexts.Character.TabSkilltree, 20f, new Color(0.90f, 0.86f, 0.66f), TextAlignmentOptions.Left);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.offsetMin = new Vector2(28f, -46f);
            header.rectTransform.offsetMax = new Vector2(-28f, -12f);

            TextMeshProUGUI notice = CreateText(
                "Notice",
                page,
                SkillTreePlaceholderUI.PlaceholderNotice + ConfigUITexts.Character.SkilltreeBuilderNote,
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
