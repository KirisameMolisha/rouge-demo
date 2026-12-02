using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEngine;

namespace Rouge.Tests.EditMode
{
    /// <summary>
    /// M5 重制：20 节点技能树目录、击杀给点 / 真加点服务、存档 v5 迁移与圣疗术回血。
    /// 覆盖：拓扑与参考图一致性、圣光斩 / 光切的平行双交点前置、占位节点禁加点、
    /// 击杀经验 30 点换 1 点、属性节点下发到 PlayerStatAggregator、圣疗 30% 最大生命、
    /// 已解锁技能装配门禁、v4→v5 迁移与 v5 存档往返。
    /// </summary>
    [TestFixture]
    public sealed class SkillTreeServiceTests
    {
        private static readonly string[] ExpectedNodeIds =
        {
            "u0", "u1", "u40", "u41", "u42", "u3", "u4", "u7", "u8", "u9", "u10", "u11",
            "u19", "u20", "u21", "u22", "u23", "u24", "u25", "u36",
        };

        private readonly List<GameObject> _createdObjects = new List<GameObject>();
        private readonly List<ScriptableObject> _createdAssets = new List<ScriptableObject>();

        [SetUp]
        public void SetUp()
        {
            BattleDefinitionLookup.Invalidate();
            PlayerSkillTreeService.ClearLastKnownState();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdAssets.Count - 1; i >= 0; i--)
            {
                if (_createdAssets[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdAssets[i]);
                }
            }

            _createdAssets.Clear();

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();

            BattleDefinitionLookup.Invalidate();
            PlayerSkillTreeService.ClearLastKnownState();
        }

        // ───────────────────────────── 目录 / 拓扑 ─────────────────────────────

        [Test]
        public void Catalog_ContainsTwentyNodesTwentySixEdgesAndFourteenPointCost()
        {
            Assert.AreEqual(20, SkillTreeCatalog.NodeCount, "技能树应为 20 个节点");
            Assert.AreEqual(26, SkillTreeCatalog.EdgeCount, "连线应由前置派生，共 26 条");
            Assert.AreEqual(26, SkillTreeCatalog.GateEdges.Count, "门禁边与可视边同源，应为 26 条");
            Assert.AreEqual(14, SkillTreeCatalog.TotalPointCost, "真实节点总点数应为 14（10 属性 + 4 技能）");

            CollectionAssert.AreEquivalent(ExpectedNodeIds, SkillTreeCatalog.NodeIds);

            int rootCount = 0;
            int statCount = 0;
            int skillCount = 0;
            int placeholderCount = 0;
            foreach (SkillTreeNodeDefinition node in SkillTreeCatalog.Nodes)
            {
                switch (node.Type)
                {
                    case SkillTreeNodeType.Root:
                        rootCount++;
                        break;
                    case SkillTreeNodeType.StatBoost:
                        statCount++;
                        break;
                    case SkillTreeNodeType.SkillUnlock:
                        skillCount++;
                        break;
                    case SkillTreeNodeType.Placeholder:
                        placeholderCount++;
                        break;
                }
            }

            Assert.AreEqual(1, rootCount, "根节点应唯一");
            Assert.AreEqual(10, statCount, "属性加成真实节点应为 10 个（含 u1/u40/u41 盾系）");
            Assert.AreEqual(4, skillCount, "技能解锁节点应为 4 个");
            Assert.AreEqual(5, placeholderCount, "占位节点应为 5 个（u1 已转正）");
        }

        [Test]
        public void Catalog_NormalizedPositionsAndEdgesAreConsistent()
        {
            foreach (SkillTreeNodeDefinition node in SkillTreeCatalog.Nodes)
            {
                Assert.IsTrue(node.NormalizedPosition.x >= 0f && node.NormalizedPosition.x <= 1f,
                    node.Id + " 的归一化 X 越界");
                // 设计稿 §4.4 最下两行（u24/u36）参考 Y=3174.9，故意越过旧参考上限 3051，
                // 以保住 976px 行高；NormalizedPosition 只做下限截断，因此允许 6% 溢出。
                Assert.IsTrue(node.NormalizedPosition.y >= 0f && node.NormalizedPosition.y <= 1.06f,
                    node.Id + " 的归一化 Y 越界: " + node.NormalizedPosition.y);
                Assert.IsTrue(node.ReferencePosition.x >= SkillTreeCatalog.ReferenceMinX
                    && node.ReferencePosition.x <= SkillTreeCatalog.ReferenceMaxX, node.Id + " 参考 X 越界");
                Assert.IsTrue(node.ReferencePosition.y >= SkillTreeCatalog.ReferenceMinY
                    && node.ReferencePosition.y <= 3175f, node.Id + " 参考 Y 越界");
            }

            foreach (SkillTreeEdgeDefinition edge in SkillTreeCatalog.Edges)
            {
                Assert.IsTrue(SkillTreeCatalog.Contains(edge.From), "连线起点不存在：" + edge.From);
                Assert.IsTrue(SkillTreeCatalog.Contains(edge.To), "连线终点不存在：" + edge.To);
            }

            foreach (SkillTreeEdgeDefinition edge in SkillTreeCatalog.GateEdges)
            {
                Assert.IsTrue(SkillTreeCatalog.Contains(edge.From), "门禁起点不存在：" + edge.From);
                Assert.IsTrue(SkillTreeCatalog.Contains(edge.To), "门禁终点不存在：" + edge.To);
            }

            // 参考图根节点在顶部（y 最小），终极节点在底部（y 最大）。
            Assert.AreEqual("u0", SkillTreeCatalog.GetNode("u1").Prerequisites[0]);
            Assert.IsTrue(SkillTreeCatalog.GetReferencePosition("u0").y < SkillTreeCatalog.GetReferencePosition("u36").y);
        }

        [Test]
        public void Catalog_HolySlashAndLightCutAreParallelCrossNodes()
        {
            SkillTreeNodeDefinition lightCut = SkillTreeCatalog.GetNodeBySkillId("skill_e_lightcut");
            Assert.IsNotNull(lightCut);
            Assert.AreEqual("u9", lightCut.Id);
            // 光切只依赖剑术主干（u10）与圣光主干（u4），不再依赖剑势连携 u11。
            CollectionAssert.AreEquivalent(new[] { "u10", "u4" }, lightCut.Prerequisites.ToArray());

            SkillTreeNodeDefinition holySlash = SkillTreeCatalog.GetNodeBySkillId("skill_q_holyslash");
            Assert.IsNotNull(holySlash);
            Assert.AreEqual("u23", holySlash.Id);
            // 圣光斩只依赖破阵重斩（u10）与坚毅体魄（u19），不依赖光切 u9。
            CollectionAssert.AreEquivalent(new[] { "u10", "u19" }, holySlash.Prerequisites.ToArray());

            // 二者都不是默认解锁：只有根节点时既未解锁也不可解锁。
            PlayerSkillTreeService service = CreateService();
            service.Initialize("mercenary_joanna", null, 0);
            Assert.IsFalse(service.IsUnlocked("u9"));
            Assert.IsFalse(service.IsUnlocked("u23"));
            Assert.IsFalse(service.CanUnlock("u9"));
            Assert.IsFalse(service.CanUnlock("u23"));
        }

        // ───────────────────────────── 加点 / 击杀经验 ─────────────────────────────

        [Test]
        public void PlaceholderNodes_CannotBeUnlockedEvenWithEnoughPoints()
        {
            PlayerSkillTreeService service = CreateService();
            service.Initialize("mercenary_joanna", null, 300);

            foreach (string nodeId in SkillTreeCatalog.PlaceholderNodeIds)
            {
                Assert.IsFalse(service.CanUnlock(nodeId), nodeId + " 是占位节点，不应可加点");
                Assert.IsFalse(service.CanUnlock(nodeId, out string placeholderReason), nodeId + " 占位时 CanUnlock 应为 false");
                Assert.AreEqual("敬请期待", placeholderReason);
                Assert.IsFalse(service.TryUnlock(nodeId), nodeId + " 是占位节点，不应解锁成功");
                Assert.IsFalse(service.IsUnlocked(nodeId));
            }

            // Wave 1-B 的「点击节点装配」入口：非技能节点必须被拒绝，并给出原因。
            service.gameObject.AddComponent<PlayerSkillController>();
            Assert.IsFalse(service.TryEquipUnlockedSkill("u42", 0, out string equipReason), "占位节点不是技能解锁节点");
            Assert.IsTrue(equipReason != null && equipReason.Length > 0, "装配失败时应返回原因");

            Assert.AreEqual(0, service.SpentPoints);
        }

        [Test]
        public void KillProgress_AwardsOnePointPerThirtyExperience()
        {
            PlayerSkillTreeService service = CreateService();
            service.Initialize("mercenary_joanna", null, 0);

            Assert.AreEqual(0, service.EarnedPoints);
            Assert.AreEqual(30, service.ExpToNextPoint);

            service.AddKillProgress(SkillTreeCatalog.KillExpPerKill);
            Assert.AreEqual(15, service.SkillKillExp);
            Assert.AreEqual(0, service.EarnedPoints);
            Assert.AreEqual(15, service.ExpToNextPoint);

            int gained = 0;
            service.PointsGained += amount => gained += amount;

            service.AddKillProgress(SkillTreeCatalog.KillExpPerKill);
            Assert.AreEqual(30, service.SkillKillExp);
            Assert.AreEqual(1, service.EarnedPoints);
            Assert.AreEqual(1, service.AvailablePoints);
            Assert.AreEqual(30, service.ExpToNextPoint, "下一档仍需再攒 30 经验");
            Assert.AreEqual(1, gained, "跨过 30 经验阈值时应广播 1 点");

            gained = 0;
            service.AddKillProgress(30);
            Assert.AreEqual(60, service.SkillKillExp);
            Assert.AreEqual(2, service.EarnedPoints);
            Assert.AreEqual(1, gained, "一次跨 1 个阈值只广播 1 点");

            service.AddKillProgress(0);
            service.AddKillProgress(-5);
            Assert.AreEqual(60, service.SkillKillExp, "非正数经验必须被忽略");
        }

        [Test]
        public void TryUnlock_RequiresPrerequisitesAndDeductsPoint()
        {
            PlayerSkillTreeService service = CreateService();
            service.Initialize("mercenary_joanna", null, 60);

            Assert.IsFalse(service.TryUnlock("u10"), "破阵重斩需要前置 u3");
            Assert.IsFalse(service.CanUnlock("u10", out string prerequisiteReason), "前置未解锁时 CanUnlock 应为 false");
            Assert.IsFalse(string.IsNullOrEmpty(prerequisiteReason), "不可解锁时必须返回原因（供 UI Tooltip 使用）");
            Assert.IsTrue(service.TryUnlock("u3"));
            Assert.AreEqual(1, service.SpentPoints);
            Assert.AreEqual(1, service.AvailablePoints);

            Assert.IsTrue(service.TryUnlock("u10"));
            Assert.AreEqual(2, service.SpentPoints);
            Assert.AreEqual(0, service.AvailablePoints);
            Assert.IsTrue(service.IsUnlocked("u10"));

            Assert.IsFalse(service.TryUnlock("u7"), "点数不足时不可加点");
            Assert.IsFalse(service.TryUnlock("u3"), "已解锁节点不可重复加点");

            // 属性节点确实携带 BuildStatModifier。
            SkillTreeNodeDefinition swordMastery = SkillTreeCatalog.GetNode("u3");
            Assert.AreEqual(1, swordMastery.Modifiers.Count);
            Assert.AreEqual(BuildStatKind.AttackDamage, swordMastery.Modifiers[0].kind);
            Assert.AreEqual(0.10f, swordMastery.Modifiers[0].percent, 0.0001f);
        }

        [Test]
        public void UnlockedStatNodes_ApplyToPlayerStatAggregator()
        {
            GameObject player = CreateObject("SkillTreeStatTest");
            Health health = player.AddComponent<Health>();
            health.SetMaxHp(100, true);
            health.SetCurrentHp(100);

            PlayerStatAggregator aggregator = player.AddComponent<PlayerStatAggregator>();
            aggregator.Configure(health, null, null, null);

            PlayerSkillTreeService service = player.AddComponent<PlayerSkillTreeService>();
            service.Initialize("mercenary_joanna", null, 60);

            Assert.AreEqual(100, health.MaxHp, "未加点时不应改变最大生命");

            Assert.IsTrue(service.TryUnlock("u4"), "圣光启迪（MaxHp +15%）应可解锁");
            Assert.AreEqual(115, health.MaxHp, "MaxHp 应为 100 × (1 + 0.15)");

            Assert.IsTrue(service.TryUnlock("u19"), "坚毅体魄（MaxHp +20%）应可解锁");
            Assert.AreEqual(135, health.MaxHp, "MaxHp 应为 100 × (1 + 0.15 + 0.20)");

            service.ResetState();
            Assert.AreEqual(100, health.MaxHp, "重置后应注销属性来源并回到基础值");
        }

        // ───────────────────────────── 技能装配 ─────────────────────────────

        [Test]
        public void TryEquipUnlockedSkill_OnlyReplacesUnlockedSkillInFreeSlot()
        {
            SkillDefinitionSO lightCut = CreateSkill("skill_e_lightcut", 4f, 1f, 0.5f, 1.5f);
            SkillDefinitionSO placeholderQ = CreateSkill("skill_test_q", 4f, 1f, 0.5f, 1f);
            BattleDefinitionLookup.RegisterSkill(lightCut);
            BattleDefinitionLookup.RegisterSkill(placeholderQ);

            GameObject player = CreateObject("SkillEquipTest");
            PlayerSkillController controller = player.AddComponent<PlayerSkillController>();
            controller.Configure(null, null, null, placeholderQ, null);

            PlayerSkillTreeService service = player.AddComponent<PlayerSkillTreeService>();
            service.Initialize("mercenary_joanna", null, 300);

            Assert.IsFalse(service.TryEquipUnlockedSkill(controller, 1, "skill_e_lightcut"),
                "未解锁的光切不允许装配");

            // 沿前置链解锁：u3 → u10 → u8 → u11 → u4 → u9（u9 只认 u10+u4，u11 不是前置）。
            string[] chain = { "u3", "u10", "u8", "u11", "u4", "u9" };
            for (int i = 0; i < chain.Length; i++)
            {
                Assert.IsTrue(service.TryUnlock(chain[i]), "应可解锁 " + chain[i]);
            }

            Assert.IsTrue(service.TryEquipUnlockedSkill(controller, 1, "skill_e_lightcut"));
            SkillDefinitionSO equippedE = controller.GetSlotDefinition(PlayerSkillController.SlotE);
            Assert.IsNotNull(equippedE, "E 槽应已装配光切");
            Assert.AreEqual("skill_e_lightcut", equippedE.Id);
            SkillDefinitionSO equippedQ = controller.GetSlotDefinition(PlayerSkillController.SlotQ);
            Assert.IsNotNull(equippedQ);
            Assert.AreEqual("skill_test_q", equippedQ.Id, "另一槽不应被改动");

            Assert.IsFalse(service.TryEquipUnlockedSkill(controller, 0, "skill_e_lightcut"),
                "同一技能不能同时占用 Q/E 两槽");
        }

        // ───────────────────────────── 圣疗术 ─────────────────────────────

        [Test]
        public void SaintHeal_RestoresThirtyPercentMaxHpWithoutDealingDamage()
        {
            GameObject player = CreateObject("SaintHealTest");
            Health health = player.AddComponent<Health>();
            health.SetMaxHp(100, true);
            health.SetCurrentHp(40);

            SkillDefinitionSO saintHeal = CreateSkill("skill_holy_saintheal", 10f, 2f, 0.5f, 0f);
            saintHeal.healMaxHpPercent = 0.30f;
            saintHeal.animatorStateName = "SkillSaintHeal";

            PlayerSkillController controller = player.AddComponent<PlayerSkillController>();
            controller.Configure(null, null, null, saintHeal, null);

            int healed = -1;
            controller.HealResolved += (slot, amount) => healed = amount;

            Assert.AreEqual(30, controller.GetHealAmount(0), "圣疗应回复 30% 最大生命");
            Assert.AreEqual(0, controller.GetCastDamage(0), "治疗技能不应有伤害");
            Assert.AreEqual(10f, controller.GetConfiguredCooldown(0), 0.0001f, "冷却应为 10 秒");

            Assert.IsTrue(controller.TryBeginCast(0));
            controller.TickCast(1.1f); // clip 2s × hitTimeRatio 0.5 = 1s 命中帧

            Assert.AreEqual(70, health.CurrentHp, "40 + 30 = 70");
            Assert.AreEqual(30, healed);
            Assert.AreEqual(0, controller.LastResolvedDamage, "治疗不应写回伤害");
            Assert.AreEqual(0, controller.LastHitCount, "治疗不应命中敌人");
        }

        // ───────────────────────────── 存档 v5 ─────────────────────────────

        [Test]
        public void SaveMigration_V4ToV5_AddsSkillTreeFieldsToEveryMercenary()
        {
            const string json =
                "{\"hub\":{\"mercenaries\":[" +
                "{\"id\":\"mercenary_joanna\",\"name\":\"乔安娜\",\"classId\":\"joanna\",\"level\":3,\"experience\":120}," +
                "{\"id\":\"mercenary_other\",\"name\":\"备用\",\"classId\":\"joanna\",\"level\":1}" +
                "]}}";

            Assembly runtime = typeof(SaveConstants).Assembly;
            Type migrationType = runtime.GetType("Rouge.Save.SaveMigration", true);
            Assert.IsNotNull(migrationType);

            MethodInfo tryMigrate = migrationType.GetMethod(
                "TryMigrate",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(tryMigrate, "未找到 SaveMigration.TryMigrate");

            Type kindType = runtime.GetType("Rouge.Save.SaveKind", true);
            object slotKind = Enum.Parse(kindType, "Slot");

            object payload = ParseJson(json);
            object[] args = { payload, 4, 5, slotKind, null };
            bool migrated = (bool)tryMigrate.Invoke(null, args);
            Assert.IsTrue(migrated, "v4→v5 迁移失败：" + args[4]);

            string migratedJson = payload.ToString();
            Assert.AreEqual(2, CountOccurrences(migratedJson, "\"unlockedSkillNodeIds\""),
                "每个佣兵都应补上 unlockedSkillNodeIds");
            Assert.AreEqual(2, CountOccurrences(migratedJson, "\"skillKillExp\""),
                "每个佣兵都应补上 skillKillExp");

            // 迁移必须幂等：重复执行不应报错或重复添加字段。
            object[] again = { payload, 4, 5, slotKind, null };
            Assert.IsTrue((bool)tryMigrate.Invoke(null, again));
            Assert.AreEqual(2, CountOccurrences(payload.ToString(), "\"unlockedSkillNodeIds\""));
        }

        [Test]
        public void SaveService_RoundTripsSkillTreeFields_AndServiceInitializesFromSave()
        {
            string root = Path.Combine(
                Application.temporaryCachePath,
                "rouge_skilltree_tests_" + Guid.NewGuid().ToString("N"));
            SaveService save = new SaveService(root);

            try
            {
                SaveSlotData slot = SaveSlotData.CreateNew("技能树测试");
                SaveMercenary mercenary = SaveMercenary.Create(
                    SaveConstants.DefaultStarterMercenaryId,
                    "乔安娜",
                    "joanna");
                mercenary.unlockedSkillNodeIds = new List<string> { "u0", "u3", "u10" };
                mercenary.skillKillExp = 90;
                slot.hub.mercenaries.Add(mercenary);
                slot.hub.activeMercenaryId = mercenary.id;

                SaveOperationResult created = save.CreateSlot(0, slot);
                Assert.IsTrue(created.Success, created.Message);

                SaveSlotData loaded;
                SaveError error;
                string message;
                Assert.IsTrue(save.TryLoadSlot(0, out loaded, out error, out message), message);

                SaveMercenary reloaded = loaded.hub.FindMercenary(mercenary.id);
                Assert.IsNotNull(reloaded);
                CollectionAssert.AreEquivalent(new[] { "u0", "u3", "u10" }, reloaded.unlockedSkillNodeIds);
                Assert.AreEqual(90, reloaded.skillKillExp);

                PlayerSkillTreeService service = CreateService();
                Assert.IsTrue(service.InitializeFromSave(save, 0, mercenary.id), "应命中存档里的佣兵");
                Assert.IsTrue(service.IsUnlocked("u10"));
                Assert.AreEqual(90, service.SkillKillExp);
                Assert.AreEqual(3, service.EarnedPoints);
                Assert.AreEqual(2, service.SpentPoints);
                Assert.AreEqual(1, service.AvailablePoints);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                    {
                        Directory.Delete(root, true);
                    }
                }
                catch (IOException)
                {
                    // 临时目录清理失败不影响断言结果。
                }
            }
        }

        [Test]
        public void LastKnownState_IsScopedToTheSaveSlotItWasLoadedFrom()
        {
            string root = Path.Combine(
                Application.temporaryCachePath,
                "rouge_skilltree_slot_guard_" + Guid.NewGuid().ToString("N"));
            SaveService save = new SaveService(root);

            try
            {
                SaveSlotData slot = SaveSlotData.CreateNew("槽位守卫");
                SaveMercenary mercenary = SaveMercenary.Create(
                    SaveConstants.DefaultStarterMercenaryId,
                    "乔安娜",
                    "joanna");
                mercenary.unlockedSkillNodeIds = new List<string> { "u0", "u3" };
                mercenary.skillKillExp = 45;
                slot.hub.mercenaries.Add(mercenary);
                slot.hub.activeMercenaryId = mercenary.id;
                Assert.IsTrue(save.CreateSlot(0, slot).Success);

                PlayerSkillTreeService service = CreateService();
                Assert.IsTrue(service.InitializeFromSave(save, 0, mercenary.id));

                List<string> unlocked;
                int exp;
                Assert.IsTrue(
                    PlayerSkillTreeService.TryGetLastKnownState(mercenary.id, 0, out unlocked, out exp),
                    "同槽位应能读到兜底快照");
                Assert.AreEqual(45, exp);

                Assert.IsFalse(
                    PlayerSkillTreeService.TryGetLastKnownState(mercenary.id, 1, out unlocked, out exp),
                    "跨槽位不允许复用快照，否则会把上一局技能树写进别的存档");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                    {
                        Directory.Delete(root, true);
                    }
                }
                catch (IOException)
                {
                    // 临时目录清理失败不影响断言结果。
                }
            }
        }

        // ───────────────────────────── 辅助 ─────────────────────────────

        private PlayerSkillTreeService CreateService()
        {
            GameObject host = CreateObject("SkillTreeServiceTest");
            return host.AddComponent<PlayerSkillTreeService>();
        }

        private GameObject CreateObject(string name)
        {
            GameObject go = new GameObject(name);
            _createdObjects.Add(go);
            return go;
        }

        private SkillDefinitionSO CreateSkill(
            string id,
            float cooldown,
            float clipDuration,
            float hitTimeRatio,
            float damageMultiplier)
        {
            SkillDefinitionSO definition = ScriptableObject.CreateInstance<SkillDefinitionSO>();
            definition.id = id;
            definition.displayName = id;
            definition.cooldown = cooldown;
            definition.clipDuration = clipDuration;
            definition.hitTimeRatio = hitTimeRatio;
            definition.damageMultiplier = damageMultiplier;
            definition.knockbackForce = 0f;
            definition.hitShape = SkillHitShapeType.Sector;
            definition.hitRange = 1.5f;
            definition.hitAngle = 90f;
            _createdAssets.Add(definition);
            return definition;
        }

        private static object ParseJson(string json)
        {
            Type jObjectType = null;
            Assembly runtime = typeof(SaveConstants).Assembly;
            AssemblyName[] references = runtime.GetReferencedAssemblies();
            for (int i = 0; i < references.Length; i++)
            {
                if (string.Equals(references[i].Name, "Newtonsoft.Json", StringComparison.Ordinal))
                {
                    jObjectType = Assembly.Load(references[i]).GetType("Newtonsoft.Json.Linq.JObject");
                    break;
                }
            }

            if (jObjectType == null)
            {
                jObjectType = Type.GetType("Newtonsoft.Json.Linq.JObject, Newtonsoft.Json");
            }

            Assert.IsNotNull(jObjectType, "Newtonsoft.Json 未加载，无法构造迁移测试载荷");
            MethodInfo parse = jObjectType.GetMethod(
                "Parse",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(string) },
                null);
            Assert.IsNotNull(parse, "未找到 JObject.Parse(string)");
            return parse.Invoke(null, new object[] { json });
        }

        private static int CountOccurrences(string text, string token)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token))
            {
                return 0;
            }

            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += token.Length;
            }

            return count;
        }
    }
}
