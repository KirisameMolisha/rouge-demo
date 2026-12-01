using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Rouge.Battle.Combat;
using Rouge.Battle.Player;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Tests
{
    /// <summary>
    /// <see cref="PlayerSkillController"/> 与 <see cref="SkillDefinitionSO"/> 的 EditMode 单元测试（Phase 2.3）。
    /// 覆盖：技能定义兜底 / 标签匹配、Q/E 双槽独立冷却、命中帧只结算一次、施法打断不返还冷却、
    /// 腐化原位侵蚀对伤害 / 冷却 / 判定形状的修饰、非法槽位的安全行为与 HUD 冷却事件。
    ///
    /// 冷却与施法进度全部由 Tick / TickCast 的 deltaTime 驱动（不依赖 Time.time），
    /// 因此测试可精确推进时间；命中结算在测试中不注入 HitResolver，避免 EditMode 下依赖物理查询，
    /// HitResolver → DamageInfo → DamageResolver 的真实链路由 PlayMode 验证。
    /// </summary>
    [TestFixture]
    public sealed class PlayerSkillControllerTests
    {
        private const float Tolerance = 0.0001f;

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private GameObject _go;
        private PlayerSkillController _skills;

        [SetUp]
        public void SetUp()
        {
            // PlayerSkillController 带 [RequireComponent(typeof(HitResolver))]，AddComponent 会自动补齐依赖。
            _go = new GameObject("SkillTestPlayer");
            _created.Add(_go);
            _skills = _go.AddComponent<PlayerSkillController>();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        // ───────────────────────────── 技能定义 SO ─────────────────────────────

        [Test]
        public void SkillDefinition_UsesFallbacksAndSanitizesIllegalValues()
        {
            SkillDefinitionSO definition = CreateDefinition("RuntimeSkill", 1f, 1f, 1f, 0.5f);
            definition.id = string.Empty;
            definition.displayName = string.Empty;
            definition.cooldown = -3f;
            definition.clipDuration = 0f;
            definition.hitTimeRatio = 2f;
            definition.damageMultiplier = -1f;
            definition.knockbackForce = -4f;
            definition.hitRange = 0f;
            definition.hitAngle = 0f;
            definition.hitOffset = -2f;
            definition.sweepDegrees = -5f;
            definition.hitBoxSize = new Vector2(-1f, -2f);

            definition.Sanitize();

            Assert.AreEqual("RuntimeSkill", definition.Id);
            Assert.AreEqual("RuntimeSkill", definition.DisplayName);
            Assert.AreEqual(0f, definition.Cooldown, Tolerance);
            Assert.AreEqual(0.01f, definition.ClipDuration, Tolerance);
            Assert.AreEqual(1f, definition.HitTimeRatio, Tolerance);
            Assert.AreEqual(0.01f, definition.HitTime, Tolerance);
            Assert.AreEqual(0f, definition.DamageMultiplier, Tolerance);
            Assert.AreEqual(0f, definition.KnockbackForce, Tolerance);
            Assert.AreEqual(0.05f, definition.HitRange, Tolerance);
            Assert.AreEqual(1f, definition.HitAngle, Tolerance);
            Assert.AreEqual(0f, definition.HitOffset, Tolerance);
            Assert.AreEqual(0f, definition.SweepDegrees, Tolerance);
            Assert.AreEqual(0.05f, definition.HitBoxSize.x, Tolerance);
            Assert.AreEqual(0.05f, definition.HitBoxSize.y, Tolerance);
        }

        [Test]
        public void SkillDefinition_MatchesMechanicTagsIgnoringCase()
        {
            SkillDefinitionSO definition = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            definition.skillTag = "Holy";
            definition.secondarySkillTag = "Slash";

            Assert.IsTrue(definition.HasSkillTag("holy"));
            Assert.IsTrue(definition.HasSkillTag("HOLY"));
            Assert.IsTrue(definition.HasSkillTag("Slash"));
            Assert.IsFalse(definition.HasSkillTag("light"));
            Assert.IsFalse(definition.HasSkillTag(string.Empty));
            Assert.IsFalse(definition.HasSkillTag(null));
        }

        [Test]
        public void SkillDefinition_SelectsCorruptedDescriptionOnlyWhenConfigured()
        {
            SkillDefinitionSO definition = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            definition.description = "origin";
            definition.corruptedDescription = string.Empty;

            Assert.IsFalse(definition.HasCorruptedVariant);
            Assert.AreEqual("origin", definition.GetDisplayDescription(true));

            definition.corruptedDescription = "corrupted";
            Assert.IsTrue(definition.HasCorruptedVariant);
            Assert.AreEqual("origin", definition.GetDisplayDescription(false));
            Assert.AreEqual("corrupted", definition.GetDisplayDescription(true));
        }

        // ───────────────────────────── 双槽冷却 ─────────────────────────────

        [Test]
        public void Tick_AdvancesTwoSlotsIndependently_AndRaisesCooldownEvents()
        {
            SkillDefinitionSO q = CreateDefinition("q", 2f, 1f, 1f, 0.5f);
            SkillDefinitionSO e = CreateDefinition("e", 4f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, e);

            int finishedSlot = -1;
            int cooldownChangedCount = 0;
            _skills.CooldownFinished += slot => finishedSlot = slot;
            _skills.CooldownChanged += (slot, remaining, duration) => cooldownChangedCount++;

            Assert.IsTrue(_skills.IsSlotReady(PlayerSkillController.SlotQ));
            Assert.IsTrue(_skills.IsSlotReady(PlayerSkillController.SlotE));

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(2f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
            Assert.AreEqual(2f, _skills.GetCooldownDuration(PlayerSkillController.SlotQ), Tolerance);
            Assert.AreEqual(1f, _skills.GetCooldownNormalized(PlayerSkillController.SlotQ), Tolerance);
            Assert.IsFalse(_skills.IsSlotReady(PlayerSkillController.SlotQ));
            Assert.IsTrue(_skills.IsSlotReady(PlayerSkillController.SlotE));

            _skills.CancelCast();

            _skills.Tick(1.5f);
            Assert.AreEqual(0.5f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
            Assert.AreEqual(0f, _skills.GetCooldownRemaining(PlayerSkillController.SlotE), Tolerance);
            Assert.IsFalse(_skills.IsSlotReady(PlayerSkillController.SlotQ));

            _skills.Tick(0.5f);
            Assert.IsTrue(_skills.IsSlotReady(PlayerSkillController.SlotQ));
            Assert.AreEqual(PlayerSkillController.SlotQ, finishedSlot);
            Assert.Greater(cooldownChangedCount, 0);

            // E 槽冷却不受 Q 影响。
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.AreEqual(4f, _skills.GetCooldownRemaining(PlayerSkillController.SlotE), Tolerance);
            Assert.AreEqual(0f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
        }

        [Test]
        public void TryBeginCast_FailsWhileCastingOrWhenSlotIsUnconfigured()
        {
            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            Assert.IsFalse(_skills.TryBeginCast(PlayerSkillController.SlotE), "E 槽未配置技能定义，不应开始施法。");
            Assert.IsFalse(_skills.IsCasting);

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(PlayerSkillController.SlotQ, _skills.ActiveSlot);
            Assert.IsFalse(_skills.TryBeginCast(PlayerSkillController.SlotE), "施法中不能同时释放另一槽位。");
            Assert.IsFalse(_skills.TryBeginCast(PlayerSkillController.SlotQ));
        }

        // ───────────────────────────── 施法与命中帧 ─────────────────────────────

        [Test]
        public void TickCast_ResolvesHitOnceAtHitTime_AndEndsAtClipDuration()
        {
            // 动画 1s、命中帧 40% → 0.4s；基础伤害 10 × 1.5 = 15。
            SkillDefinitionSO q = CreateDefinition("q", 5f, 1.5f, 1f, 0.4f);
            SkillDefinitionSO e = CreateDefinition("e", 5f, 1f, 1f, 0.5f);
            _skills.BaseDamage = 10;
            _skills.Configure(null, null, null, q, e);

            int hitCount = 0;
            int resolvedDamage = -1;
            int resolvedSlot = -1;
            int resolvedTargets = -1;
            _skills.CastHitResolved += (slot, damage, targets) =>
            {
                hitCount++;
                resolvedSlot = slot;
                resolvedDamage = damage;
                resolvedTargets = targets;
            };

            Assert.AreEqual(15, _skills.GetCastDamage(PlayerSkillController.SlotQ));
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(1f, _skills.CastDuration, Tolerance);
            Assert.AreEqual(0f, _skills.CastNormalized, Tolerance);
            Assert.AreEqual(0, hitCount);

            Assert.IsTrue(_skills.TickCast(0.3f));
            Assert.AreEqual(0, hitCount, "命中帧前不应结算伤害。");
            Assert.AreEqual(0, _skills.LastResolvedDamage);

            Assert.IsTrue(_skills.TickCast(0.11f));
            Assert.AreEqual(1, hitCount, "越过命中帧后必须只结算一次。");
            Assert.AreEqual(PlayerSkillController.SlotQ, resolvedSlot);
            Assert.AreEqual(15, resolvedDamage);
            Assert.AreEqual(0, resolvedTargets, "测试未注入 HitResolver，命中数为 0 但伤害应已计算。");
            Assert.AreEqual(15, _skills.LastResolvedDamage);

            Assert.IsTrue(_skills.TickCast(0.3f));
            Assert.AreEqual(1, hitCount, "命中帧之后不应重复结算。");

            Assert.IsFalse(_skills.TickCast(0.5f));
            Assert.IsFalse(_skills.IsCasting);
            Assert.AreEqual(-1, _skills.ActiveSlot);
            Assert.IsFalse(_skills.TickCast(0.1f), "未施法时 TickCast 应直接返回 false。");
            Assert.AreEqual(1, hitCount);
        }

        [Test]
        public void TickCast_UsesDefinitionHitTimeRatio()
        {
            // 动画 2.4s、命中帧 66% → 1.584s（对应 Joanna-LightCut-Full 实测命中帧）。
            SkillDefinitionSO e = CreateDefinition("e", 5f, 1f, 2.4f, 0.66f);
            _skills.Configure(null, null, null, null, e);

            Assert.AreEqual(1.584f, e.HitTime, Tolerance);
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotE));

            _skills.TickCast(1.5f);
            Assert.AreEqual(0, _skills.LastResolvedDamage);

            _skills.TickCast(0.1f);
            Assert.AreEqual(12, _skills.LastResolvedDamage);
        }

        [Test]
        public void CancelCast_InterruptsCast_AndDoesNotRefundCooldown()
        {
            SkillDefinitionSO e = CreateDefinition("e", 3f, 1f, 2f, 0.5f);
            _skills.Configure(null, null, null, null, e);

            int finishedSlot = -1;
            bool interrupted = false;
            _skills.CastFinished += (slot, flag) =>
            {
                finishedSlot = slot;
                interrupted = flag;
            };

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotE));
            _skills.TickCast(0.5f);
            Assert.IsTrue(_skills.CancelCast());
            Assert.IsFalse(_skills.IsCasting);
            Assert.AreEqual(PlayerSkillController.SlotE, finishedSlot);
            Assert.IsTrue(interrupted);
            Assert.AreEqual(3f, _skills.GetCooldownRemaining(PlayerSkillController.SlotE), Tolerance);
            Assert.IsFalse(_skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsFalse(_skills.CancelCast(), "未施法时 CancelCast 应返回 false。");

            _skills.Tick(3f);
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotE));
        }

        [Test]
        public void EndCast_FinishesNormally_AndRaisesNotInterrupted()
        {
            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            bool interrupted = true;
            _skills.CastFinished += (slot, flag) => interrupted = flag;

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            _skills.EndCast();
            Assert.IsFalse(_skills.IsCasting);
            Assert.IsFalse(interrupted);

            _skills.EndCast();
            Assert.IsFalse(_skills.IsCasting);
        }

        // ───────────────────────────── 腐化原位侵蚀 ─────────────────────────────

        [Test]
        public void ApplySlotErosion_ModifiesDamageCooldownAndHitShape()
        {
            SkillDefinitionSO q = CreateDefinition("q", 4f, 1.2f, 1f, 0.5f);
            q.hitRange = 1.5f;
            q.hitAngle = 90f;
            _skills.BaseDamage = 10;
            _skills.Configure(null, null, null, q, null);

            Assert.AreEqual(12, _skills.GetCastDamage(PlayerSkillController.SlotQ));
            Assert.AreEqual(4f, _skills.GetConfiguredCooldown(PlayerSkillController.SlotQ), Tolerance);

            int erodedSlot = -1;
            SkillErosionModifier received = SkillErosionModifier.CreateNone();
            _skills.SlotErosionChanged += (slot, modifier) =>
            {
                erodedSlot = slot;
                received = modifier;
            };

            SkillErosionModifier erosion = new SkillErosionModifier();
            erosion.affixId = "test_affix";
            erosion.damageMultiplierBonus = 0.8f;
            erosion.cooldownMultiplier = 0.5f;
            erosion.hitRangeBonus = 0.5f;
            erosion.hitAngleBonus = 30f;
            erosion.corruptionCost = 3;
            erosion.description = "test";

            _skills.ApplySlotErosion(PlayerSkillController.SlotQ, erosion);

            Assert.IsTrue(_skills.HasSlotErosion(PlayerSkillController.SlotQ));
            Assert.AreEqual(PlayerSkillController.SlotQ, erodedSlot);
            Assert.AreEqual("test_affix", received.affixId);
            Assert.AreEqual(20, _skills.GetCastDamage(PlayerSkillController.SlotQ), "10 × (1.2 + 0.8) = 20。");
            Assert.AreEqual(2f, _skills.GetConfiguredCooldown(PlayerSkillController.SlotQ), Tolerance);
            Assert.AreEqual(2f, _skills.GetCooldownDuration(PlayerSkillController.SlotQ), Tolerance);

            HitShape shape = _skills.GetHitShape(PlayerSkillController.SlotQ);
            Assert.AreEqual(HitShape.ShapeType.Sector, shape.Shape);
            Assert.AreEqual(2f, shape.Radius, Tolerance);
            Assert.AreEqual(120f, shape.Angle, Tolerance);
            Assert.AreEqual(0.4f, shape.ForwardOffset, Tolerance);

            // 下一次释放使用被侵蚀后的冷却时长。
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(2f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
            _skills.CancelCast();

            _skills.ClearSlotErosion(PlayerSkillController.SlotQ);
            Assert.IsFalse(_skills.HasSlotErosion(PlayerSkillController.SlotQ));
            Assert.AreEqual(12, _skills.GetCastDamage(PlayerSkillController.SlotQ));
            Assert.AreEqual(1.5f, _skills.GetHitShape(PlayerSkillController.SlotQ).Radius, Tolerance);
        }

        [Test]
        public void ApplySlotErosion_DoesNotRescaleCooldownThatIsAlreadyRunning()
        {
            SkillDefinitionSO q = CreateDefinition("q", 4f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(4f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
            _skills.CancelCast();

            SkillErosionModifier erosion = new SkillErosionModifier();
            erosion.affixId = "cooldown_affix";
            erosion.cooldownMultiplier = 0.25f;
            _skills.ApplySlotErosion(PlayerSkillController.SlotQ, erosion);

            Assert.AreEqual(4f, _skills.GetCooldownDuration(PlayerSkillController.SlotQ), Tolerance,
                            "进行中的冷却保持开始时长度，避免 HUD 进度跳变。");
            Assert.AreEqual(1f, _skills.GetConfiguredCooldown(PlayerSkillController.SlotQ), Tolerance);

            _skills.Tick(4f);
            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            Assert.AreEqual(1f, _skills.GetCooldownRemaining(PlayerSkillController.SlotQ), Tolerance);
        }

        [Test]
        public void CorruptionCostRequested_IsRaisedAtHitFrame()
        {
            SkillDefinitionSO q = CreateDefinition("q", 5f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            int requestedSlot = -1;
            int requestedCost = 0;
            _skills.CorruptionCostRequested += (slot, cost) =>
            {
                requestedSlot = slot;
                requestedCost = cost;
            };

            SkillErosionModifier erosion = new SkillErosionModifier();
            erosion.affixId = "corruption_affix";
            erosion.corruptionCost = 7;
            _skills.ApplySlotErosion(PlayerSkillController.SlotQ, erosion);

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            _skills.TickCast(0.6f);

            Assert.AreEqual(PlayerSkillController.SlotQ, requestedSlot);
            Assert.AreEqual(7, requestedCost);
        }

        // ───────────────────────────── 冲刺方向锁存（task-76） ─────────────────────────────

        [Test]
        public void DashDirection_AimIsLatchedOnceForTheWholeWindow()
        {
            // E 类高速冲刺：角色冲过鼠标世界点后「角色位置 → 指针世界点」会反向 180°，
            // 位移方向必须保持冲刺窗口首帧锁存的向量，不能逐帧重采样（修复「绕鼠标位置震颤」）。
            SkillDefinitionSO e = CreateDashDefinition("e", true);
            PlayerMotor motor;
            AimController aim;
            VisualFacing facing;
            PlayerSkillController skills = CreateDashRig(e, out motor, out aim, out facing);

            aim.SetAimDirection(Vector2.right);
            AssertApproximately(Vector2.right, aim.AimDirection, "测试装配失败：瞄准方向未生效。");

            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsFalse(skills.HasLatchedDashDirection, "冲刺窗口开始前不应锁存方向。");
            Assert.IsFalse(motor.IsSkillDashing, "冲刺窗口开始前不应推进位移。");

            Assert.IsTrue(skills.TickCast(0.25f));
            Assert.IsTrue(skills.HasLatchedDashDirection, "进入冲刺窗口首帧应锁存方向。");
            AssertApproximately(Vector2.right, skills.LatchedDashDirection, "窗口首帧应锁存指针方向。");
            Assert.IsTrue(motor.IsSkillDashing);
            AssertApproximately(Vector2.right, GetMotorDashDirection(motor), "冲刺应沿锁存方向推进。");

            // 模拟角色已冲过鼠标世界点：指针方向反向 180°。
            aim.SetAimDirection(Vector2.left);
            AssertApproximately(Vector2.left, aim.AimDirection, "测试装配失败：反向瞄准未生效。");

            Assert.IsTrue(skills.TickCast(0.1f));
            AssertApproximately(Vector2.right, skills.LatchedDashDirection, "窗口内指针反向不得改变锁存方向。");
            AssertApproximately(Vector2.right, GetMotorDashDirection(motor), "窗口内位移方向不得跟随指针翻转。");
            Assert.IsTrue(motor.IsSkillDashing);

            // 越过冲刺窗口：立即收束并清除锁存。
            Assert.IsTrue(skills.TickCast(0.3f));
            Assert.IsFalse(motor.IsSkillDashing, "冲刺窗口结束后应停止冲刺。");
            Assert.IsFalse(skills.HasLatchedDashDirection, "冲刺窗口结束后应清除锁存。");

            // 到达动画末尾正常结束。
            Assert.IsFalse(skills.TickCast(0.4f));
            Assert.IsFalse(skills.IsCasting);
            Assert.IsFalse(skills.HasLatchedDashDirection);

            // 下一次施法必须重新锁存新的指针方向，不能沿用旧向量。
            skills.ResetCooldowns();
            aim.SetAimDirection(Vector2.down);
            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsTrue(skills.TickCast(0.25f));
            AssertApproximately(Vector2.down, skills.LatchedDashDirection, "每次施法都应在窗口首帧重新锁存。");
        }

        [Test]
        public void DashDirection_WithoutAim_UsesLatchedFacingAndIgnoresFacingFlips()
        {
            // dashUsesAimDirection=false 时方向取角色朝向；技能期间点击鼠标仍会翻转 VisualFacing，
            // 锁存后整个窗口不得跟随翻转。
            SkillDefinitionSO e = CreateDashDefinition("e", false);
            PlayerMotor motor;
            AimController aim;
            VisualFacing facing;
            PlayerSkillController skills = CreateDashRig(e, out motor, out aim, out facing);

            facing.SetFacing(1);
            aim.SetAimDirection(Vector2.up);
            AssertApproximately(Vector2.up, aim.AimDirection, "测试装配失败：瞄准方向未生效。");

            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsTrue(skills.TickCast(0.25f));
            AssertApproximately(Vector2.right, skills.LatchedDashDirection,
                                "dashUsesAimDirection=false 时应锁存角色朝向，而不是指针方向。");
            AssertApproximately(Vector2.right, GetMotorDashDirection(motor), "冲刺应沿锁存朝向推进。");

            // 技能中点击鼠标会翻转 VisualFacing（JoannaPlayer.ApplyClickFacing 在技能状态仍生效）。
            facing.SetFacing(-1);
            Assert.IsTrue(skills.TickCast(0.1f));
            AssertApproximately(Vector2.right, skills.LatchedDashDirection, "冲刺中朝向翻转不得改变已锁存方向。");
            AssertApproximately(Vector2.right, GetMotorDashDirection(motor), "冲刺中位移方向不得跟随朝向翻转。");
        }

        [Test]
        public void DashDirection_IsSampledAtDashWindowStart_NotAtCastBegin()
        {
            // E 起手约 1.58s 内玩家仍可转动指针：方向应在突进窗口首帧采样，
            // 而不是按下技能键就锁死（否则起手期间重新瞄准会失效）。
            SkillDefinitionSO e = CreateDashDefinition("e", true);
            PlayerMotor motor;
            AimController aim;
            VisualFacing facing;
            PlayerSkillController skills = CreateDashRig(e, out motor, out aim, out facing);

            aim.SetAimDirection(Vector2.right);
            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));

            aim.SetAimDirection(Vector2.up);
            Assert.IsFalse(skills.HasLatchedDashDirection, "进入冲刺窗口前不应锁存方向。");
            Assert.IsTrue(skills.TickCast(0.25f));
            AssertApproximately(Vector2.up, skills.LatchedDashDirection, "应锁存冲刺窗口首帧的指针方向。");
        }

        [Test]
        public void DashLatch_IsClearedByCancelResetAndEnd()
        {
            SkillDefinitionSO e = CreateDashDefinition("e", true);
            PlayerMotor motor;
            AimController aim;
            VisualFacing facing;
            PlayerSkillController skills = CreateDashRig(e, out motor, out aim, out facing);

            aim.SetAimDirection(Vector2.right);

            // 打断链路：受击 / 死亡 EnterDead → CancelCast / OnDisable 都会走 StopCasting。
            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsTrue(skills.TickCast(0.25f));
            Assert.IsTrue(skills.HasLatchedDashDirection);
            Assert.IsTrue(skills.CancelCast());
            Assert.IsFalse(skills.HasLatchedDashDirection, "打断施法应清除冲刺方向锁存。");
            Assert.IsFalse(motor.IsSkillDashing);

            // Reset 链路：复活 / 关卡重置。
            skills.ResetCooldowns();
            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsTrue(skills.TickCast(0.25f));
            Assert.IsTrue(skills.HasLatchedDashDirection);
            skills.ResetCooldowns();
            Assert.IsFalse(skills.HasLatchedDashDirection, "Reset 应清除冲刺方向锁存。");
            skills.CancelCast();

            // 正常结束链路：TickCast 到达动画末尾。
            skills.ResetCooldowns();
            Assert.IsTrue(skills.TryBeginCast(PlayerSkillController.SlotE));
            Assert.IsTrue(skills.TickCast(0.25f));
            Assert.IsTrue(skills.HasLatchedDashDirection);
            Assert.IsFalse(skills.TickCast(0.8f), "施法到达动画末尾应结束。");
            Assert.IsFalse(skills.HasLatchedDashDirection, "施法结束应清除冲刺方向锁存。");
        }

        // ───────────────────────────── 边界与装配 ─────────────────────────────

        [Test]
        public void InvalidSlotIndices_AreIgnoredWithoutThrowing()
        {
            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            Assert.IsFalse(_skills.TryBeginCast(-1));
            Assert.IsFalse(_skills.TryBeginCast(PlayerSkillController.SlotCapacity));
            Assert.IsFalse(_skills.IsSlotReady(99));
            Assert.IsFalse(_skills.IsValidSlot(-1));
            Assert.IsFalse(_skills.HasSlotErosion(-1));
            Assert.IsNull(_skills.GetSlotDefinition(2));
            Assert.AreEqual(0f, _skills.GetCooldownRemaining(42), Tolerance);
            Assert.AreEqual(0f, _skills.GetCooldownDuration(42), Tolerance);
            Assert.AreEqual(0, _skills.GetCastDamage(42));
            Assert.IsFalse(_skills.CanCast(42));
            Assert.DoesNotThrow(() => _skills.ApplySlotErosion(7, new SkillErosionModifier()));
            Assert.DoesNotThrow(() => _skills.ClearSlotErosion(-3));
            Assert.DoesNotThrow(() => _skills.SetSlotDefinition(2, q));
        }

        [Test]
        public void SetSlotDefinition_SwapsSkillAndInterruptsCastingSlot()
        {
            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            SkillDefinitionSO replacement = CreateDefinition("q2", 2f, 2f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, null);

            int changedSlot = -1;
            _skills.SlotDefinitionChanged += (slot, definition) => changedSlot = slot;

            _skills.SetSlotDefinition(PlayerSkillController.SlotQ, replacement);
            Assert.AreEqual(PlayerSkillController.SlotQ, changedSlot);
            Assert.AreSame(replacement, _skills.GetSlotDefinition(PlayerSkillController.SlotQ));
            Assert.AreEqual(2f, _skills.GetConfiguredCooldown(PlayerSkillController.SlotQ), Tolerance);

            Assert.IsTrue(_skills.TryBeginCast(PlayerSkillController.SlotQ));
            _skills.SetSlotDefinition(PlayerSkillController.SlotQ, q);
            Assert.IsFalse(_skills.IsCasting, "替换正在释放的槽位技能应打断施法。");
            Assert.AreSame(q, _skills.GetSlotDefinition(PlayerSkillController.SlotQ));
            Assert.AreEqual(1f, _skills.GetConfiguredCooldown(PlayerSkillController.SlotQ), Tolerance);
        }

        [Test]
        public void BaseDamage_IsClampedToOne()
        {
            _skills.BaseDamage = 0;
            Assert.AreEqual(1, _skills.BaseDamage);

            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            q.damageMultiplier = 0f;
            _skills.Configure(null, null, null, q, null);
            Assert.AreEqual(1, _skills.GetCastDamage(PlayerSkillController.SlotQ), "最低伤害为 1。");
        }

        [Test]
        public void AssignedDefaultSkills_AreExposedForHud()
        {
            SkillDefinitionSO q = CreateDefinition("q", 1f, 1f, 1f, 0.5f);
            SkillDefinitionSO e = CreateDefinition("e", 1f, 1f, 1f, 0.5f);
            _skills.Configure(null, null, null, q, e);

            Assert.AreSame(q, _skills.SkillQ);
            Assert.AreSame(e, _skills.SkillE);
            Assert.AreSame(q, _skills.GetSlotDefinition(PlayerSkillController.SlotQ));
            Assert.AreSame(e, _skills.GetSlotDefinition(PlayerSkillController.SlotE));
        }

        // ───────────────────────────── 工具 ─────────────────────────────

        private SkillDefinitionSO CreateDefinition(
            string name,
            float cooldown,
            float damageMultiplier,
            float clipDuration,
            float hitTimeRatio)
        {
            SkillDefinitionSO definition = ScriptableObject.CreateInstance<SkillDefinitionSO>();
            definition.name = name;
            definition.id = name;
            definition.displayName = name;
            definition.cooldown = cooldown;
            definition.damageMultiplier = damageMultiplier;
            definition.clipDuration = clipDuration;
            definition.hitTimeRatio = hitTimeRatio;
            definition.hitRange = 1.5f;
            definition.hitAngle = 90f;
            definition.hitOffset = 0.4f;
            definition.sweepDegrees = 60f;
            definition.knockbackForce = 3f;
            definition.skillTag = "test";
            _created.Add(definition);
            return definition;
        }

        /// <summary>
        /// 构造一个带冲刺窗口的 E 类技能定义（动画 1s，窗口 20%~60% = 0.2~0.6s，速度 10）。
        /// dashDistance 留 0，确保位移速度取 dashSpeed，断言方向即可代表实际位移方向。
        /// </summary>
        private SkillDefinitionSO CreateDashDefinition(string name, bool usesAimDirection)
        {
            SkillDefinitionSO definition = CreateDefinition(name, 5f, 1f, 1f, 0.5f);
            definition.hasDash = true;
            definition.dashSpeed = 10f;
            definition.dashDistance = 0f;
            definition.dashStartNormalized = 0.2f;
            definition.dashEndNormalized = 0.6f;
            definition.dashUsesAimDirection = usesAimDirection;
            return definition;
        }

        /// <summary>
        /// 装配一个带移动 / 瞄准 / 表现朝向的独立玩家，供冲刺方向测试使用。
        /// 引用组件必须先于 PlayerSkillController 添加：其 Awake / EnsureInitialized 通过 GetComponent 解析引用。
        /// </summary>
        private PlayerSkillController CreateDashRig(
            SkillDefinitionSO eDefinition,
            out PlayerMotor motor,
            out AimController aim,
            out VisualFacing facing)
        {
            GameObject go = new GameObject("SkillDashTestPlayer");
            _created.Add(go);

            motor = go.AddComponent<PlayerMotor>();
            aim = go.AddComponent<AimController>();
            aim.EnsureInitialized();   // EditMode 不会触发 Awake，显式补齐瞄准锚点
            facing = go.AddComponent<VisualFacing>();
            PlayerSkillController skills = go.AddComponent<PlayerSkillController>();

            Assert.IsNotNull(aim.AimOrigin, "AimController 未完成 EditMode 初始化，无法注入瞄准方向。");
            Assert.IsNotNull(facing, "VisualFacing 装配失败。");

            skills.Configure(null, null, aim, null, eDefinition);
            return skills;
        }

        /// <summary>读 PlayerMotor 实际压给刚体的冲刺方向（无公开 getter，只能反射核对）。</summary>
        private static Vector2 GetMotorDashDirection(PlayerMotor motor)
        {
            FieldInfo field = typeof(PlayerMotor).GetField(
                "_skillDashDirection",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.IsNotNull(field, "PlayerMotor 私有字段 _skillDashDirection 缺失，测试需同步维护。");
            return (Vector2)field.GetValue(motor);
        }

        private static void AssertApproximately(Vector2 expected, Vector2 actual, string message)
        {
            Assert.AreEqual(expected.x, actual.x, Tolerance, message);
            Assert.AreEqual(expected.y, actual.y, Tolerance, message);
        }
    }
}
