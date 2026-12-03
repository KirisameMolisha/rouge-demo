using System;
using System.Globalization;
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
    /// 2) UIText.Get / UIText.Format 的取值、缺失兜底与格式化异常兜底。
    ///
    /// 这些断言只依赖生成代码，不加载场景，适合在 EditMode 全量回归中常驻。
    /// </summary>
    public class ConfigUITextsTests
    {
        private const string HpFormatId = "ui.hud.hp_format";
        private const string LootTitleDefaultId = "ui.loot.title_default";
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
        public void GeneratedTable_AllMatchesEntryCount()
        {
            Assert.Greater(ConfigUITexts.EntryCount, 0, "文案表不应为空。");

            int constantCount = 0;
            foreach (Type nested in typeof(ConfigUITexts).GetNestedTypes())
            {
                foreach (var field in nested.GetFields(
                             System.Reflection.BindingFlags.Public |
                             System.Reflection.BindingFlags.Static |
                             System.Reflection.BindingFlags.FlattenHierarchy))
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
