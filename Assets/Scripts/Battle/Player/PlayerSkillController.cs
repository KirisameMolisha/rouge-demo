using System;
using Rouge.Battle.Combat;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// 单个技能槽的腐化修饰符（Phase 2.3 预留的「原位侵蚀」挂点）。
    /// 控制器只负责把修饰符叠加到伤害 / 冷却 / 判定尺寸并广播事件；
    /// 词条抽取、代价结算（耗血 / 耗智 / 加腐化）由后续 2.3 / 腐化系统实现。
    /// </summary>
    [Serializable]
    public struct SkillErosionModifier
    {
        [Tooltip("词条 ID（存档与 HUD 展示用）。")]
        public string affixId;

        [Tooltip("伤害倍率加成（加法，叠加到 SkillDefinitionSO.damageMultiplier）。")]
        public float damageMultiplierBonus;

        [Tooltip("冷却时长倍率（乘法；0 或负数表示不修改，1 = 不变，0.85 = 冷却缩短 15%）。")]
        public float cooldownMultiplier;

        [Tooltip("命中范围加成（扇形半径 / 矩形长度，加法）。")]
        public float hitRangeBonus;

        [Tooltip("扇形张角加成（度，加法）。")]
        public float hitAngleBonus;

        [Tooltip("释放时请求的腐化代价；> 0 时控制器会广播 CorruptionCostRequested 事件。")]
        public int corruptionCost;

        [Tooltip("堕化描述（HUD / 提示用）。")]
        public string description;

        /// <summary>是否携带任何有效修改（空修饰符不会影响技能数值）。</summary>
        public bool IsActive
        {
            get
            {
                return !string.IsNullOrEmpty(affixId)
                    || !Mathf.Approximately(damageMultiplierBonus, 0f)
                    || (cooldownMultiplier > 0f && !Mathf.Approximately(cooldownMultiplier, 1f))
                    || !Mathf.Approximately(hitRangeBonus, 0f)
                    || !Mathf.Approximately(hitAngleBonus, 0f)
                    || corruptionCost != 0;
            }
        }

        /// <summary>解析冷却倍率：未填写（0 / 负数）视为 1，避免空修饰符把冷却清零。</summary>
        public float ResolveCooldownMultiplier()
        {
            return cooldownMultiplier <= 0f ? 1f : cooldownMultiplier;
        }

        /// <summary>构造一个不改变任何数值的空修饰符。</summary>
        public static SkillErosionModifier CreateNone()
        {
            SkillErosionModifier modifier = default(SkillErosionModifier);
            modifier.affixId = string.Empty;
            modifier.cooldownMultiplier = 1f;
            modifier.description = string.Empty;
            return modifier;
        }
    }

    /// <summary>
    /// Q / E 两个主动技能槽的施法控制器（Phase 2.3「技能实体化」）。
    /// 职责：
    /// 1. 每槽独立维护冷却计时与就绪判定（不从属于普攻连段，也不与另一槽共享冷却）；
    /// 2. 按 <see cref="SkillDefinitionSO"/> 的动画时长与命中帧推进施法，在命中帧用当前指针方向
    ///    构造 360° <see cref="HitShape"/>，走 <see cref="HitResolver"/> → <see cref="DamageInfo"/> →
    ///    <see cref="DamageResolver"/> 的真实伤害链路，并播放斩击特效；
    /// 3. 预留腐化原位侵蚀挂点（<see cref="ApplySlotErosion"/> / <see cref="ClearSlotErosion"/> /
    ///    <see cref="CorruptionCostRequested"/>）与冷却查询事件（<see cref="CooldownChanged"/> 等），
    ///    供后续 2.4 HUD 冷却遮罩与 2.3 腐化词条直接订阅，无需改本类内部状态。
    /// 冷却剩余 / 施法进度全部由本类用 <see cref="Tick"/> / <see cref="TickCast"/> 的 deltaTime 驱动，
    /// 不依赖 Time.time，便于 EditMode 单元测试精确推进时间。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(HitResolver))]
    public sealed class PlayerSkillController : MonoBehaviour
    {
        /// <summary>槽位总数（Q / E）。</summary>
        public const int SlotCapacity = 2;

        /// <summary>Q 槽索引。</summary>
        public const int SlotQ = 0;

        /// <summary>E 槽索引。</summary>
        public const int SlotE = 1;

        [Header("引用（留空则自动从同物体 / 子物体解析）")]
        [Tooltip("命中结算器；留空时自动 GetComponent（预制体上已挂载）。")]
        [SerializeField] private HitResolver hitResolver;

        [Tooltip("斩击特效；留空时自动从子物体查找（Joanna.prefab 的 SlashFX）。")]
        [SerializeField] private RotatingSlashEffect slashEffect;

        [Tooltip("指针瞄准器；留空时自动 GetComponent，命中方向取其 AimDirection。")]
        [SerializeField] private AimController aimController;

        [Tooltip("技能冲刺执行器；留空时自动 GetComponent（与控制器同物体），负责 Cast 阶段的物理前冲。")]
        [SerializeField] private PlayerMotor motor;

        [Tooltip("角色表现朝向；冲刺不跟随指针时用它决定前冲方向（左 / 右）。")]
        [SerializeField] private VisualFacing visualFacing;

        [Tooltip("自身生命组件：治疗类技能（healMaxHpPercent > 0）在命中帧按最大生命比例回血；留空时自动 GetComponent。")]
        [SerializeField] private Health health;

        [Header("默认技能配置（Q / E 槽）")]
        [Tooltip("Q 槽默认技能（Joanna-HolySlash-Full 对应配置）。")]
        [SerializeField] private SkillDefinitionSO skillQ;

        [Tooltip("E 槽默认技能（Joanna-LightCut-Full 对应配置）。")]
        [SerializeField] private SkillDefinitionSO skillE;

        [Header("伤害")]
        [Tooltip("角色基础伤害；实际伤害 = 基础伤害 × 技能伤害倍率（含腐化词条加成），至少 1 点。")]
        [Min(1)]
        [SerializeField] private int baseDamage = 12;

        private readonly SkillDefinitionSO[] _slotDefinitions = new SkillDefinitionSO[SlotCapacity];
        private readonly SkillErosionModifier[] _slotErosion = new SkillErosionModifier[SlotCapacity];

        /// <summary>
        /// 槽位是否被显式清空（技能树未解锁时不装配任何技能）。
        /// 与 _slotDefinitions[slot] == null 区分：后者表示「回退到预制体 Inspector 默认技能」。
        /// </summary>
        private readonly bool[] _slotCleared = new bool[SlotCapacity];
        private readonly float[] _cooldownDuration = new float[SlotCapacity];
        private readonly float[] _cooldownRemaining = new float[SlotCapacity];

        private bool _initialized;
        private bool _isCasting;
        private int _activeSlot = -1;
        private float _castElapsed;
        private float _castDuration;
        private float _castHitTime;
        private bool _hitResolved;

        /// <summary>
        /// 本次施法冲刺窗口锁存的方向（单位向量）：进入冲刺窗口的第一帧采样一次后固定，
        /// 整个窗口都沿该向量推进，不再每帧按「角色位置 → 指针世界点」重新取向。
        /// 否则角色高速冲过指针世界点后方向会逐帧 180° 翻转，表现为围着鼠标位置来回震颤。
        /// </summary>
        private Vector2 _latchedDashDirection;

        /// <summary>本次施法是否已锁存冲刺方向（每次施法只在冲刺窗口首帧锁存一次，结束 / 打断 / Reset 时清除）。</summary>
        private bool _hasLatchedDashDirection;

        /// <summary>冷却数值发生变化（槽位, 剩余秒, 总秒）。施法开始时、每帧 Tick 冷却中、冷却结束与腐化改冷却时广播，HUD 可直接订阅。</summary>
        public event Action<int, float, float> CooldownChanged;

        /// <summary>某个槽位冷却归零、重新可释放（槽位）。</summary>
        public event Action<int> CooldownFinished;

        /// <summary>开始施法（槽位, 技能定义）。</summary>
        public event Action<int, SkillDefinitionSO> CastStarted;

        /// <summary>施法结束（槽位, 是否被打断）。打断不返还冷却，避免受击取消被滥用。</summary>
        public event Action<int, bool> CastFinished;

        /// <summary>命中帧结算完成（槽位, 伤害, 命中目标数）。供打击感 / 音效 / 顿帧等表现层订阅。</summary>
        public event Action<int, int, int> CastHitResolved;

        /// <summary>治疗技能在命中帧结算完成（槽位, 实际回复量）。治疗技能不会触发对敌伤害。</summary>
        public event Action<int, int> HealResolved;

        /// <summary>腐化代价请求（槽位, 代价数值）；2.3 腐化资源系统接管具体扣减。</summary>
        public event Action<int, int> CorruptionCostRequested;

        /// <summary>槽位的腐化修饰符变化（槽位, 新修饰符）。</summary>
        public event Action<int, SkillErosionModifier> SlotErosionChanged;

        /// <summary>槽位的技能定义被替换（槽位, 新定义；null 表示该槽已清空 / 无技能可放）。</summary>
        public event Action<int, SkillDefinitionSO> SlotDefinitionChanged;

        /// <summary>是否正在施放技能。</summary>
        public bool IsCasting
        {
            get { return _isCasting; }
        }

        /// <summary>当前施法槽位；未施法时为 -1。</summary>
        public int ActiveSlot
        {
            get { return _isCasting ? _activeSlot : -1; }
        }

        /// <summary>本次施法已推进的时间（秒）。</summary>
        public float CastElapsed
        {
            get { return _isCasting ? _castElapsed : 0f; }
        }

        /// <summary>本次施法的总时长（秒，= 技能动画片段时长）。</summary>
        public float CastDuration
        {
            get { return _isCasting ? _castDuration : 0f; }
        }

        /// <summary>本次施法的进度 0~1（供施法条 / 动画对齐调试）。</summary>
        public float CastNormalized
        {
            get { return _isCasting && _castDuration > 0f ? Mathf.Clamp01(_castElapsed / _castDuration) : 0f; }
        }

        /// <summary>
        /// 本次施法冲刺窗口锁存的方向（单位向量）；未进入冲刺窗口、窗口已结束或未施法时为 <see cref="Vector2.zero"/>。
        /// 供 PlayMode 探针 / 调试面板核对冲刺方向；技能位移始终使用该向量，不会逐帧跟随指针。
        /// </summary>
        public Vector2 LatchedDashDirection
        {
            get { return _hasLatchedDashDirection ? _latchedDashDirection : Vector2.zero; }
        }

        /// <summary>本次施法是否已锁存冲刺方向（冲刺窗口首帧锁存一次，不再逐帧重采样）。</summary>
        public bool HasLatchedDashDirection
        {
            get { return _hasLatchedDashDirection; }
        }

        /// <summary>最近一次命中的伤害值（未命中帧时为 0）。</summary>
        public int LastResolvedDamage { get; private set; }

        /// <summary>最近一次命中帧实际命中的目标数。</summary>
        public int LastHitCount { get; private set; }

        /// <summary>角色基础伤害（最小 1）。</summary>
        public int BaseDamage
        {
            get { return baseDamage; }
            set { baseDamage = Mathf.Max(1, value); }
        }

        /// <summary>Q 槽的默认技能定义（序列化配置，只读）。</summary>
        public SkillDefinitionSO SkillQ
        {
            get { return skillQ; }
        }

        /// <summary>E 槽的默认技能定义（序列化配置，只读）。</summary>
        public SkillDefinitionSO SkillE
        {
            get { return skillE; }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnDisable()
        {
            CancelCast();
        }

        /// <summary>供测试 / 运行时装配使用：注入引用与两槽默认技能，并清空冷却与腐化修饰。</summary>
        public void Configure(
            HitResolver resolver,
            RotatingSlashEffect effect,
            AimController aim,
            SkillDefinitionSO q,
            SkillDefinitionSO e)
        {
            EnsureInitialized();
            hitResolver = resolver;
            slashEffect = effect;
            aimController = aim;
            skillQ = q;
            skillE = e;
            _slotDefinitions[SlotQ] = q;
            _slotDefinitions[SlotE] = e;
            _slotCleared[SlotQ] = false;
            _slotCleared[SlotE] = false;
            _slotErosion[SlotQ] = SkillErosionModifier.CreateNone();
            _slotErosion[SlotE] = SkillErosionModifier.CreateNone();
            CancelCast();
            ResetCooldowns();

            if (SlotDefinitionChanged != null)
            {
                SlotDefinitionChanged(SlotQ, q);
                SlotDefinitionChanged(SlotE, e);
            }
        }

        /// <summary>槽位索引是否合法（0 = Q，1 = E）。</summary>
        public bool IsValidSlot(int slot)
        {
            return slot >= 0 && slot < SlotCapacity;
        }

        /// <summary>取槽位当前生效的技能定义：运行时注入优先，未注入时回退到序列化默认值。</summary>
        public SkillDefinitionSO GetSlotDefinition(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return null;
            }

            EnsureInitialized();
            if (_slotCleared[slot])
            {
                return null;
            }

            if (_slotDefinitions[slot] != null)
            {
                return _slotDefinitions[slot];
            }

            return slot == SlotQ ? skillQ : skillE;
        }

        /// <summary>替换槽位技能（战前配装 / 测试注入）。若该槽正在施法会被打断且不返还冷却。</summary>
        public void SetSlotDefinition(int slot, SkillDefinitionSO definition)
        {
            if (!IsValidSlot(slot))
            {
                return;
            }

            EnsureInitialized();
            if (_isCasting && _activeSlot == slot)
            {
                CancelCast();
            }

            if (!_slotCleared[slot] && _slotDefinitions[slot] == definition)
            {
                return;
            }

            _slotCleared[slot] = false;
            _slotDefinitions[slot] = definition;
            if (_cooldownRemaining[slot] <= 0f)
            {
                _cooldownDuration[slot] = 0f;
            }

            RaiseCooldownChanged(slot);
            if (SlotDefinitionChanged != null)
            {
                SlotDefinitionChanged(slot, definition);
            }
        }

        /// <summary>
        /// 清空槽位（技能树未解锁该技能时使用）：此后该槽没有可释放技能，
        /// 不会回退到预制体 Inspector 的默认技能。再次 <see cref="SetSlotDefinition"/> 即恢复。
        /// </summary>
        public void ClearSlotDefinition(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return;
            }

            EnsureInitialized();
            if (_slotCleared[slot] && _slotDefinitions[slot] == null)
            {
                return;
            }

            if (_isCasting && _activeSlot == slot)
            {
                CancelCast();
            }

            _slotCleared[slot] = true;
            _slotDefinitions[slot] = null;
            _cooldownRemaining[slot] = 0f;
            _cooldownDuration[slot] = 0f;
            RaiseCooldownChanged(slot);
            if (SlotDefinitionChanged != null)
            {
                SlotDefinitionChanged(slot, null);
            }
        }

        /// <summary>槽位是否被显式清空（无技能）。</summary>
        public bool IsSlotCleared(int slot)
        {
            return IsValidSlot(slot) && _slotCleared[slot];
        }

        /// <summary>槽位是否就绪（有技能定义且冷却归零）。</summary>
        public bool IsSlotReady(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return false;
            }

            return GetSlotDefinition(slot) != null && _cooldownRemaining[slot] <= 0f;
        }

        /// <summary>当前是否可以释放该槽位（槽位合法 / 有定义 / 未在施法 / 冷却归零）。</summary>
        public bool CanCast(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return false;
            }

            EnsureInitialized();
            if (_isCasting)
            {
                return false;
            }

            return GetSlotDefinition(slot) != null && _cooldownRemaining[slot] <= 0f;
        }

        /// <summary>
        /// 申请释放技能：通过冷却与施法校验后立即开始冷却、广播事件、打开命中收集窗口并记录预览判定。
        /// 返回 false 时不改变任何状态（不切状态、不播放动画、不消耗资源）。
        /// </summary>
        public bool TryBeginCast(int slot)
        {
            EnsureInitialized();
            if (!CanCast(slot))
            {
                return false;
            }

            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null)
            {
                return false;
            }

            _isCasting = true;
            _activeSlot = slot;
            _castElapsed = 0f;
            _castDuration = definition.ClipDuration;
            _castHitTime = definition.HitTime;
            _hitResolved = false;
            LastResolvedDamage = 0;
            LastHitCount = 0;

            // 每次施法都从「未锁存」开始：冲刺方向只由冲刺窗口首帧采样一次。
            ClearLatchedDashDirection();

            if (motor != null)
            {
                motor.StopSkillDash();
            }

            float cooldown = ResolveConfiguredCooldown(slot);
            _cooldownDuration[slot] = cooldown;
            _cooldownRemaining[slot] = cooldown;

            if (hitResolver != null)
            {
                hitResolver.BeginSwing();
                hitResolver.SetPreview(GetHitShape(slot), ResolveAimDirection());
            }

            if (CastStarted != null)
            {
                CastStarted(slot, definition);
            }

            RaiseCooldownChanged(slot);
            return true;
        }

        /// <summary>
        /// 推进施法时间：到达命中帧时用当前指针方向结算一次真实伤害并播放特效；
        /// 到达动画时长时结束施法。返回 true 表示仍在施法（调用方应保持在技能状态）。
        /// </summary>
        public bool TickCast(float deltaTime)
        {
            EnsureInitialized();
            if (!_isCasting)
            {
                return false;
            }

            float step = deltaTime > 0f ? deltaTime : 0f;
            _castElapsed += step;

            if (!_hitResolved && _castElapsed >= _castHitTime)
            {
                _hitResolved = true;
                ResolveHit(_activeSlot);
            }

            UpdateDash();

            if (_castElapsed >= _castDuration)
            {
                StopCasting(false);
                return false;
            }

            return true;
        }

        /// <summary>正常结束施法（到达动画末尾）。</summary>
        public void EndCast()
        {
            if (!_isCasting)
            {
                return;
            }

            StopCasting(false);
        }

        /// <summary>打断施法（受击 / 死亡 / 读条 / 组件禁用）；已开始的冷却不返还。</summary>
        public bool CancelCast()
        {
            if (!_isCasting)
            {
                return false;
            }

            StopCasting(true);
            return true;
        }

        /// <summary>推进两槽冷却（由 JoannaPlayer.Update 每帧调用；死亡 / 禁用期间自然暂停）。</summary>
        public void Tick(float deltaTime)
        {
            EnsureInitialized();
            if (deltaTime <= 0f)
            {
                return;
            }

            for (int slot = 0; slot < SlotCapacity; slot++)
            {
                if (_cooldownRemaining[slot] <= 0f)
                {
                    continue;
                }

                _cooldownRemaining[slot] = Mathf.Max(0f, _cooldownRemaining[slot] - deltaTime);
                RaiseCooldownChanged(slot);

                if (_cooldownRemaining[slot] <= 0f && CooldownFinished != null)
                {
                    CooldownFinished(slot);
                }
            }
        }

        /// <summary>清空两槽冷却（复活 / 关卡重置 / 测试用）。</summary>
        public void ResetCooldowns()
        {
            EnsureInitialized();
            ClearLatchedDashDirection();

            for (int slot = 0; slot < SlotCapacity; slot++)
            {
                _cooldownRemaining[slot] = 0f;
                _cooldownDuration[slot] = 0f;
                RaiseCooldownChanged(slot);
            }
        }

        /// <summary>槽位剩余冷却秒数（0 = 就绪）。</summary>
        public float GetCooldownRemaining(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return 0f;
            }

            return Mathf.Max(0f, _cooldownRemaining[slot]);
        }

        /// <summary>槽位冷却总时长（当前冷却进行中时取本次冷却的实际时长）。</summary>
        public float GetCooldownDuration(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return 0f;
            }

            if (_cooldownDuration[slot] > 0f)
            {
                return _cooldownDuration[slot];
            }

            return ResolveConfiguredCooldown(slot);
        }

        /// <summary>槽位冷却进度 0~1（1 = 刚释放，0 = 就绪），供 HUD 遮罩填充使用。</summary>
        public float GetCooldownNormalized(int slot)
        {
            float duration = GetCooldownDuration(slot);
            if (duration <= 0f)
            {
                return 0f;
            }

            return Mathf.Clamp01(GetCooldownRemaining(slot) / duration);
        }

        /// <summary>该槽位下一次释放时的冷却时长（含腐化词条倍率，未进入冷却时也可查询）。</summary>
        public float GetConfiguredCooldown(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return 0f;
            }

            return ResolveConfiguredCooldown(slot);
        }

        /// <summary>该槽位本次释放会造成的伤害（基础伤害 × 倍率，最少 1；治疗技能恒为 0）。</summary>
        public int GetCastDamage(int slot)
        {
            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null)
            {
                return 0;
            }

            if (definition.IsHealSkill)
            {
                return 0;
            }

            float multiplier = definition.DamageMultiplier + GetSlotErosion(slot).damageMultiplierBonus;
            if (multiplier < 0f)
            {
                multiplier = 0f;
            }

            return Mathf.Max(1, Mathf.RoundToInt(baseDamage * multiplier));
        }

        /// <summary>
        /// 该槽位本次释放的自身治疗量（最大生命 × healMaxHpPercent，四舍五入）。
        /// 非治疗技能或找不到生命组件时返回 0。
        /// </summary>
        public int GetHealAmount(int slot)
        {
            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null || !definition.IsHealSkill)
            {
                return 0;
            }

            Health target = ResolveSelfHealth();
            if (target == null)
            {
                return 0;
            }

            return Mathf.Max(0, Mathf.RoundToInt(target.MaxHp * definition.HealMaxHpPercent));
        }

        /// <summary>该槽位当前生效的命中判定（含腐化词条的范围 / 张角加成）。</summary>
        public HitShape GetHitShape(int slot)
        {
            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null)
            {
                return HitShape.Sector(0.05f, 1f);
            }

            return BuildHitShape(definition, GetSlotErosion(slot));
        }

        /// <summary>取槽位当前腐化修饰符（未侵蚀时为不改变数值的空修饰符）。</summary>
        public SkillErosionModifier GetSlotErosion(int slot)
        {
            if (!IsValidSlot(slot))
            {
                return SkillErosionModifier.CreateNone();
            }

            return _slotErosion[slot];
        }

        /// <summary>槽位是否已被腐化原位侵蚀。</summary>
        public bool HasSlotErosion(int slot)
        {
            return IsValidSlot(slot) && _slotErosion[slot].IsActive;
        }

        /// <summary>
        /// 施加 / 覆盖槽位的腐化原位侵蚀修饰（2.3 词条系统挂点）。
        /// 冷却倍率只影响下一次释放；正在进行的冷却保持开始时的时长，避免 HUD 进度跳变。
        /// </summary>
        public void ApplySlotErosion(int slot, SkillErosionModifier modifier)
        {
            if (!IsValidSlot(slot))
            {
                return;
            }

            EnsureInitialized();
            _slotErosion[slot] = modifier;

            if (_cooldownRemaining[slot] <= 0f)
            {
                _cooldownDuration[slot] = 0f;
                RaiseCooldownChanged(slot);
            }

            if (SlotErosionChanged != null)
            {
                SlotErosionChanged(slot, modifier);
            }
        }

        /// <summary>清除槽位的腐化原位侵蚀。</summary>
        public void ClearSlotErosion(int slot)
        {
            ApplySlotErosion(slot, SkillErosionModifier.CreateNone());
        }

        private void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            if (hitResolver == null)
            {
                hitResolver = GetComponent<HitResolver>();
            }

            if (aimController == null)
            {
                aimController = GetComponent<AimController>();
            }

            if (motor == null)
            {
                motor = GetComponent<PlayerMotor>();
            }

            if (visualFacing == null)
            {
                visualFacing = GetComponent<VisualFacing>();
            }

            if (slashEffect == null)
            {
                slashEffect = GetComponentInChildren<RotatingSlashEffect>(true);
            }
        }

        private void StopCasting(bool interrupted)
        {
            int slot = _activeSlot;

            _isCasting = false;
            _activeSlot = -1;
            _castElapsed = 0f;
            _castDuration = 0f;
            _castHitTime = 0f;
            _hitResolved = false;
            ClearLatchedDashDirection();

            if (hitResolver != null)
            {
                hitResolver.EndSwing();
            }

            if (motor != null)
            {
                motor.StopSkillDash();
            }

            if (CastFinished != null)
            {
                CastFinished(slot, interrupted);
            }
        }

        /// <summary>
        /// 按技能定义的归一化窗口推进冲刺：窗口内持续要求移动组件压速度，窗口外立即收束。
        /// 冲刺方向在进入窗口的第一帧锁存一次（指针方向，或关闭 dashUsesAimDirection 时的角色朝向），
        /// 整个窗口都沿该单位向量推进——不再每帧按「角色位置 → 指针世界点」重采样，
        /// 否则角色高速冲过指针世界点后方向会逐帧 180° 翻转，表现为绕着鼠标位置来回震颤。
        /// 位移走 Rigidbody2D.velocity，撞墙由物理碰撞阻挡，不会穿墙。
        /// </summary>
        private void UpdateDash()
        {
            if (motor == null)
            {
                return;
            }

            SkillDefinitionSO definition = _activeSlot >= 0 ? GetSlotDefinition(_activeSlot) : null;
            if (definition == null || !definition.HasDash)
            {
                if (motor.IsSkillDashing)
                {
                    motor.StopSkillDash();
                }

                ClearLatchedDashDirection();
                return;
            }

            if (_castElapsed < definition.DashStartTime || _castElapsed >= definition.DashEndTime)
            {
                if (motor.IsSkillDashing)
                {
                    motor.StopSkillDash();
                }

                // 冲刺窗口尚未开始或已经结束：清掉旧窗口的锁存，保证同一施法内只在窗口首帧锁存一次。
                ClearLatchedDashDirection();
                return;
            }

            if (!_hasLatchedDashDirection)
            {
                Vector2 direction = definition.DashUsesAimDirection ? ResolveAimDirection() : ResolveFacingDirection();
                if (direction.sqrMagnitude <= 0.0001f)
                {
                    direction = Vector2.right;
                }

                _latchedDashDirection = direction.normalized;
                _hasLatchedDashDirection = true;
            }

            // 速度优先：dashSpeed > 0 时整个冲刺窗口都按该速度推进，位移 = 速度 × 窗口时长，
            // 设计师在检视器里改 dashSpeed 会立即生效；dashDistance 只在速度留 0 时按窗口折算兜底。
            float window = Mathf.Max(0.01f, definition.DashEndTime - definition.DashStartTime);
            float speed;
            if (definition.DashSpeed > 0.05f)
            {
                speed = definition.DashSpeed;
            }
            else if (definition.DashDistance > 0.01f)
            {
                speed = definition.DashDistance / window;
            }
            else
            {
                speed = 0.05f;
            }

            speed = Mathf.Max(0.05f, speed);

            motor.StartSkillDash(_latchedDashDirection, speed);
        }

        /// <summary>
        /// 清除冲刺方向锁存：技能结束 / 打断 / 死亡（CancelCast 链路）/ Reset 时调用，
        /// 保证下一次施法从全新的冲刺窗口首帧重新锁存。
        /// </summary>
        private void ClearLatchedDashDirection()
        {
            _latchedDashDirection = Vector2.zero;
            _hasLatchedDashDirection = false;
        }

        private Vector2 ResolveFacingDirection()
        {
            int sign = visualFacing != null ? visualFacing.FacingSign : 1;
            return sign >= 0 ? Vector2.right : Vector2.left;
        }

        private void ResolveHit(int slot)
        {
            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null)
            {
                return;
            }

            // 治疗类技能：命中帧只给自己回血，不进入 HitResolver，也不结算腐化代价（不改理智 / 腐化双轴）。
            if (definition.IsHealSkill)
            {
                ResolveHeal(slot, definition);
                return;
            }

            Vector2 direction = ResolveAimDirection();
            HitShape shape = GetHitShape(slot);
            int damageAmount = GetCastDamage(slot);

            LastResolvedDamage = damageAmount;
            LastHitCount = 0;

            if (hitResolver != null)
            {
                DamageInfo damage = new DamageInfo(
                    damageAmount,
                    gameObject,
                    transform.position,
                    direction,
                    definition.KnockbackForce,
                    DamageType.Physical);

                LastHitCount = hitResolver.Resolve(shape, damage, direction);
            }

            if (slashEffect != null)
            {
                slashEffect.Play(direction, ResolveSlashRadius(shape), definition.SweepDegrees);
            }

            if (CastHitResolved != null)
            {
                CastHitResolved(slot, damageAmount, LastHitCount);
            }

            ApplyCorruptionCost(slot);
        }

        /// <summary>治疗技能命中帧：按最大生命比例回复自身，广播 HealResolved 与 CastHitResolved(0 命中)。</summary>
        private void ResolveHeal(int slot, SkillDefinitionSO definition)
        {
            Health target = ResolveSelfHealth();
            int requested = target != null
                ? Mathf.Max(0, Mathf.RoundToInt(target.MaxHp * definition.HealMaxHpPercent))
                : 0;
            int healed = 0;

            if (target != null && requested > 0)
            {
                int before = target.CurrentHp;
                target.Heal(requested);
                healed = Mathf.Max(0, target.CurrentHp - before);
            }

            // 治疗不造成伤害：显式归零，避免 HUD / 测试读到上一次施法的残留值。
            LastResolvedDamage = 0;
            LastHitCount = 0;

            if (HealResolved != null)
            {
                HealResolved(slot, healed);
            }

            if (CastHitResolved != null)
            {
                CastHitResolved(slot, 0, 0);
            }
        }

        private void ApplyCorruptionCost(int slot)
        {
            SkillErosionModifier erosion = GetSlotErosion(slot);
            if (erosion.corruptionCost > 0 && CorruptionCostRequested != null)
            {
                CorruptionCostRequested(slot, erosion.corruptionCost);
            }
        }

        private Health ResolveSelfHealth()
        {
            if (health == null)
            {
                health = GetComponent<Health>();
            }

            return health;
        }

        private Vector2 ResolveAimDirection()
        {
            Vector2 direction = aimController != null ? aimController.AimDirection : Vector2.right;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                direction = Vector2.right;
            }

            return direction;
        }

        private float ResolveConfiguredCooldown(int slot)
        {
            SkillDefinitionSO definition = GetSlotDefinition(slot);
            if (definition == null)
            {
                return 0f;
            }

            return Mathf.Max(0f, definition.Cooldown * GetSlotErosion(slot).ResolveCooldownMultiplier());
        }

        private void RaiseCooldownChanged(int slot)
        {
            if (CooldownChanged != null)
            {
                CooldownChanged(slot, Mathf.Max(0f, _cooldownRemaining[slot]), GetCooldownDuration(slot));
            }
        }

        private static HitShape BuildHitShape(SkillDefinitionSO definition, SkillErosionModifier erosion)
        {
            if (definition.hitShape == SkillHitShapeType.Box)
            {
                Vector2 size = definition.HitBoxSize;
                size.x = Mathf.Max(0.05f, size.x + erosion.hitRangeBonus);
                return HitShape.Box(size, definition.HitOffset);
            }

            float radius = Mathf.Max(0.05f, definition.HitRange + erosion.hitRangeBonus);
            float angle = Mathf.Clamp(definition.HitAngle + erosion.hitAngleBonus, 1f, 360f);
            return HitShape.Sector(radius, angle, definition.HitOffset);
        }

        private static float ResolveSlashRadius(HitShape shape)
        {
            return shape.Shape == HitShape.ShapeType.Sector
                ? shape.Radius
                : Mathf.Max(shape.BoxSize.x, shape.BoxSize.y) * 0.5f;
        }
    }
}
