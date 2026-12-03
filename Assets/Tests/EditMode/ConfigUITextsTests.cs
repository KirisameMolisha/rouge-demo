using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Rouge.Core.Data;
using UnityEngine;
using UnityEngine.TestTools;

namespace Rouge.Tests
{
    /// <summary>
    /// 14_UI文案 生成物回归：
    /// 1) 生成表完整性（All / EntryCount / 嵌套常量 / 占位符）；
    /// 2) 一期 A 127 条与二期 Wave2 587 条的分组条数；
    /// 3) UIText.Get / UIText.Format 的取值、缺失兜底与格式化异常兜底。
    ///
    /// 这些断言只依赖生成代码，不加载场景，适合在 EditMode 全量回归中常驻。
    /// </summary>
    public class ConfigUITextsTests
    {
        private const string HpFormatId = "ui.hud.hp_format";
        private const string LootTitleDefaultId = "ui.loot.title_default";

        /// <summary>
        /// 二期 Wave2 落表后的分组条数（合计 714 条 / 17 分组）。
        /// 一期 A 127 条逐格未动，二期新增 587 条。
        /// </summary>
        private static readonly Dictionary<string, int> ExpectedGroupCounts = new Dictionary<string, int>
        {
            { "Common", 16 },
            { "Hud", 23 },
            { "Inventory", 20 },
            { "Loot", 25 },
            { "Item", 11 },
            { "Tooltip", 4 },
            { "Extraction", 14 },
            { "Interaction", 2 },
            { "Erosion", 3 },
            { "Outcome", 23 },
            { "Pause", 10 },
            { "Character", 164 },
            { "SkillTree", 68 },
            { "Mutation", 4 },
            { "Blessing", 11 },
            { "Hub", 288 },
            { "Mainmenu", 28 },
        };

        [Test]
        public void GeneratedTable_PassesValidation()
        {
            Assert.DoesNotThrow(
                () => UITextValidation.ValidateAll(),
                "ConfigUITexts 生成物未通过校验，请检查 ui_texts.json 与生成器。");

            Assert.IsEmpty(
                UITextValidation.CollectErrors(),
                "UITextValidation.CollectErrors() 应返回空列表。");
        }

        [Test]
        public void GeneratedTable_EntryCountIs714()
        {
            Assert.AreEqual(714, ConfigUITexts.EntryCount, "二期 Wave2 落表后应为 714 条。");
            Assert.AreEqual(
                714,
                ExpectedGroupCounts.Values.Sum(),
                "测试内分组条数表自身必须合计 714。");
        }

        [Test]
        public void GeneratedTable_AllMatchesEntryCount()
        {
            Assert.Greater(ConfigUITexts.EntryCount, 0, "文案表不应为空。");

            int constantCount = 0;
            foreach (Type nested in typeof(ConfigUITexts).GetNestedTypes())
            {
                foreach (var field in nested.GetFields(
                             BindingFlags.Public |
                             BindingFlags.Static |
                             BindingFlags.FlattenHierarchy))
                {
                    if (!field.IsLiteral || field.FieldType != typeof(string))
                    {
                        continue;
                    }

                    constantCount++;
                    var value = (string)field.GetRawConstantValue();
                    Assert.IsFalse(string.IsNullOrWhiteSpace(value), field.Name + " 不应为空。");
                }
            }

            Assert.AreEqual(
                ConfigUITexts.EntryCount,
                constantCount,
                "嵌套常量数量必须与 EntryCount 一致。");
        }

        [Test]
        public void GeneratedTable_AllDictionaryHasOneEntryPerConstant()
        {
            FieldInfo allField = typeof(ConfigUITexts).GetField(
                "All",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(allField, "生成物应包含内部 All 字典。");

            var all = allField.GetValue(null) as IDictionary;
            Assert.IsNotNull(all, "All 字典类型异常。");
            Assert.AreEqual(ConfigUITexts.EntryCount, all.Count, "All 字典条数必须等于 EntryCount。");

            foreach (DictionaryEntry pair in all)
            {
                string id = pair.Key as string;
                string text = pair.Value as string;
                Assert.IsFalse(string.IsNullOrWhiteSpace(id), "All 字典存在空 id。");
                Assert.IsFalse(string.IsNullOrWhiteSpace(text), id + " 的文案为空。");
                StringAssert.StartsWith("ui.", id, "文案 id 必须以 ui. 开头。");
            }
        }

        [Test]
        public void GeneratedTable_GroupCountsMatchSecondWavePlan()
        {
            Type[] nestedTypes = typeof(ConfigUITexts).GetNestedTypes();
            Assert.AreEqual(
                ExpectedGroupCounts.Count,
                nestedTypes.Length,
                "分组数量应为 17：Common/Hud/Inventory/Loot/Item/Tooltip/Extraction/Interaction/Erosion/Outcome/Pause/Character/SkillTree/Mutation/Blessing/Hub/Mainmenu。");

            foreach (var expected in ExpectedGroupCounts)
            {
                Type nested = nestedTypes.FirstOrDefault(t => t.Name == expected.Key);
                Assert.IsNotNull(nested, "缺少分组嵌套类：" + expected.Key);

                int count = nested
                    .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                    .Count(f => f.IsLiteral && f.FieldType == typeof(string));

                Assert.AreEqual(
                    expected.Value,
                    count,
                    "分组 " + expected.Key + " 常量数不符（二期 Wave2 计划）。");
            }
        }

        [Test]
        public void GeneratedTable_PreservesWave1ConstantNames()
        {
            // 一期 A 已接入的常量名不得被二期重排破坏。
            string[] wave1Names =
            {
                "Confirm", "Cancel", "Parenthesized", "PercentFormat",
            };
            Type common = typeof(ConfigUITexts).GetNestedType("Common");
            Assert.IsNotNull(common);
            foreach (string name in wave1Names)
            {
                Assert.IsNotNull(
                    common.GetField(name, BindingFlags.Public | BindingFlags.Static),
                    "一期常量 Common." + name + " 丢失。");
            }

            Assert.IsNotNull(
                typeof(ConfigUITexts.Hud).GetField("HpFormat", BindingFlags.Public | BindingFlags.Static),
                "一期常量 Hud.HpFormat 丢失。");
            Assert.IsNotNull(
                typeof(ConfigUITexts.Inventory).GetField("WeightPercentSuffix", BindingFlags.Public | BindingFlags.Static),
                "一期常量 Inventory.WeightPercentSuffix 丢失。");
            Assert.IsNotNull(
                typeof(ConfigUITexts.Loot).GetField("TitleDefault", BindingFlags.Public | BindingFlags.Static),
                "一期常量 Loot.TitleDefault 丢失。");
            Assert.IsNotNull(
                typeof(ConfigUITexts.Tooltip).GetField("StatFormat", BindingFlags.Public | BindingFlags.Static),
                "一期常量 Tooltip.StatFormat 丢失。");
        }

        [Test]
        public void GeneratedTable_SecondWaveKeyValues()
        {
            Assert.AreEqual("角色详情", ConfigUITexts.Character.Title);
            Assert.AreEqual("生命", ConfigUITexts.Character.StatTitleHp);
            Assert.AreEqual("技能冷却", ConfigUITexts.Character.StatKindSkillCooldown);
            Assert.AreEqual("技能树 · 永久成长", ConfigUITexts.SkillTree.Title);
            Assert.AreEqual("剩余技能点：{0}", ConfigUITexts.SkillTree.PointsFormat);
            Assert.AreEqual("已解锁", ConfigUITexts.SkillTree.StateUnlocked);
            Assert.AreEqual("敬请期待", ConfigUITexts.SkillTree.StateComingSoon);
            Assert.AreEqual("前置未满足", ConfigUITexts.SkillTree.StatePrereqUnsatisfied);
            Assert.AreEqual("背包", ConfigUITexts.Inventory.Title);
            Assert.AreEqual("尚未加载存档槽", ConfigUITexts.Hub.DataNotLoaded);
            Assert.AreEqual("基础属性", ConfigUITexts.Hub.MercenarySectionBase);
            Assert.AreEqual("送往疗养院", ConfigUITexts.Hub.SanatoriumConfirmTitle);
            Assert.AreEqual("占位符", ConfigUITexts.Hub.WorkshopPlaceholder);
            Assert.AreEqual("按下按键…", ConfigUITexts.Mainmenu.KeyWaiting);
            Assert.AreEqual("确认", ConfigUITexts.Common.Confirm);
            Assert.AreEqual("取消", ConfigUITexts.Common.Cancel);
        }

        [Test]
        public void GeneratedTable_SecondWavePlaceholderShapes()
        {
            Assert.AreEqual(
                "剩余技能点：5",
                UIText.Format(ConfigUITexts.SkillTree.PointsFormat, 5));
            Assert.AreEqual(
                "基础属性（3）",
                UIText.Format(ConfigUITexts.Common.HeaderCount, "基础属性", 3));
            Assert.AreEqual(
                "卖出 2 x3，获得 120 物资",
                UIText.Format(ConfigUITexts.Hub.DataSellResult, 2, 3, 120));
            Assert.AreEqual(
                "技能树进度（已解锁 4 / 20）",
                UIText.Format(ConfigUITexts.Hub.MercenarySkilltreeProgress, 4, 20));
        }

        [Test]
        public void GeneratedTable_PlaceholderArgumentsNeverLeaveBraces()
        {
            var placeholderPattern = new Regex(@"\{(\d+)(?::[^}]*)?\}", RegexOptions.Compiled);
            int checkedCount = 0;

            foreach (Type nested in typeof(ConfigUITexts).GetNestedTypes())
            {
                foreach (var field in nested.GetFields(
                             BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                {
                    if (!field.IsLiteral || field.FieldType != typeof(string))
                    {
                        continue;
                    }

                    var value = (string)field.GetRawConstantValue();
                    var indices = placeholderPattern.Matches(value)
                        .Cast<Match>()
                        .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                        .ToList();
                    if (indices.Count == 0)
                    {
                        continue;
                    }

                    checkedCount++;
                    var args = new object[indices.Max() + 1];
                    for (int i = 0; i < args.Length; i++)
                    {
                        args[i] = "1";
                    }

                    string formatted;
                    try
                    {
                        formatted = UIText.Format(value, args);
                    }
                    catch (FormatException exception)
                    {
                        Assert.Fail(
                            nested.Name + "." + field.Name + " 占位符无法格式化：" + exception.Message);
                        return;
                    }

                    Assert.IsFalse(
                        placeholderPattern.IsMatch(formatted),
                        nested.Name + "." + field.Name + " 格式化后仍残留占位符：" + formatted);
                }
            }

            Assert.Greater(checkedCount, 190, "含占位符的文案条数异常（二期应有 190+ 条 Format 文案）。");
        }

        [Test]
        public void Get_ReturnsGeneratedText()
        {
            Assert.AreEqual(
                ConfigUITexts.Hud.HpFormat,
                UIText.Get(HpFormatId));
        }

        [Test]
        public void Format_UsesInvariantCultureAndArguments()
        {
            string expected = string.Format(
                CultureInfo.InvariantCulture,
                ConfigUITexts.Hud.HpFormat,
                12,
                30);

            Assert.AreEqual(
                expected,
                UIText.Format(HpFormatId, 12, 30));
        }

        [Test]
        public void Format_AcceptsGeneratedConstantValue()
        {
            Assert.AreEqual(
                string.Format(CultureInfo.InvariantCulture, ConfigUITexts.Hud.HpFormat, 12, 30),
                UIText.Format(ConfigUITexts.Hud.HpFormat, 12, 30),
                "生成常量的值就是文案，Format 应支持直接传常量。");

            Assert.AreEqual(
                string.Format(CultureInfo.InvariantCulture, ConfigUITexts.Tooltip.StatFormat, 2, "4.5"),
                UIText.Format(ConfigUITexts.Tooltip.StatFormat, 2, "4.5"));
        }

        [Test]
        public void Format_UnknownPlainId_StillMissing()
        {
            const string missingId = "ui.test.no_placeholder";
            Assert.AreEqual("[MISSING:" + missingId + "]", UIText.Format(missingId, 1));
        }

        [Test]
        public void Get_MissingId_IsMarkedInEditor()
        {
            const string missingId = "ui.test.this_id_does_not_exist";
            Assert.AreEqual("[MISSING:" + missingId + "]", UIText.Get(missingId));
        }

        [Test]
        public void Format_BadArguments_LogsErrorAndReturnsTemplate()
        {
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[UIText\] 文案格式化失败"));

            string result = UIText.Format(HpFormatId, 12);

            Assert.AreEqual(ConfigUITexts.Hud.HpFormat, result);
        }

        [Test]
        public void Format_NoArguments_ReturnsTemplate()
        {
            Assert.AreEqual(
                ConfigUITexts.Loot.TitleDefault,
                UIText.Format(LootTitleDefaultId));
        }
    }
}
