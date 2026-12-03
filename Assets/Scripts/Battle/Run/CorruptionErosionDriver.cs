using System;
using System.Collections;
using System.Collections.Generic;
using Rouge.Battle.Player;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// ▸ 模块：CorruptionErosionDriver（腐化侵蚀驱动）
    ///   是什么：订阅 <see cref="RunAxesController.AxesChanged"/> 推导 30% / 60% / 85% 三个腐化阈值的跨过瞬间，
    ///           30% / 60% 各侵蚀一个尚未被侵蚀的技能槽（挂 <see cref="CorruptionAffixSO"/> 堕化词条），
    ///           85% 触发「深渊突变三选一」（用户 A3 拍板：进图已 ≥85% 时开局直接弹出，不静默随机；B2：不可拒绝）。
    ///   怎么用：场景里挂在管理节点上，<see cref="Configure"/> 注入技能控制器 / 轴控制器 / 两个池资产。
    ///   约束：
    ///     1. 不改 <c>IRunAxesService</c>、不改 <see cref="PlayerSkillController"/> 内部，全部通过公开事件与
    ///        <see cref="PlayerSkillController.ApplySlotErosion"/> 落地；
    ///     2. 同一次场景生命周期内每个阈值只触发一次（<c>firedTiers</c> 只增不减，数值回落不清锁）；
    ///     3. 技能释放的腐化代价由本类订阅 <see cref="PlayerSkillController.CorruptionCostRequested"/> 结算，
    ///        词条只是"请求"，扣减落在 <see cref="RunAxesController.AddCorruption"/>。
    /// </summary>
    [AddComponentMenu("Rouge/腐化/腐化侵蚀驱动")]
    [DisallowMultipleComponent]
    public sealed class CorruptionErosionDriver : MonoBehaviour
    {
        /// <summary>受侵蚀的技能槽数量（Q / E）。</summary>
        public const int SlotCount = ConfigConstants.Corruption.SlotCount;

        /// <summary>第一段侵蚀阈值（腐化百分比）。</summary>
        public const int TierFirstErosion = ConfigConstants.Corruption.TierFirstErosion;

        /// <summary>第二段侵蚀阈值。</summary>
        public const int TierSecondErosion = ConfigConstants.Corruption.TierSecondErosion;

        /// <summary>深渊突变阈值。</summary>
        public const int TierMutation = ConfigConstants.Corruption.TierMutation;

        private static CorruptionErosionDriver _active;

        /// <summary>当前场景的驱动实例（探针 / 调试用）。</summary>
        public static CorruptionErosionDriver Active
        {
            get { return _active; }
        }

        [Header("引用")]
        [SerializeField]
        [Tooltip("玩家技能控制器（Q / E 槽位与腐化修饰符挂点）。")]
        private PlayerSkillController skills;

        [SerializeField]
        [Tooltip("本局轴控制器（腐化 / 理智真源）。")]
        private RunAxesController axes;

        [SerializeField]
        [Tooltip("堕化词条池资产（30 / 60 侵蚀时抽取）。")]
        private CorruptionAffixPoolSO affixPool;

        [SerializeField]
        [Tooltip("深渊突变池资产（85 时组三选一）。")]
        private AbyssMutationPoolSO mutationPool;

        [SerializeField]
        [Tooltip("深渊突变三选一面板（可空；为空时记录错误并取第一条，保证流程不卡死）。")]
        private AbyssMutationPanelUI mutationPanel;

        [SerializeField]
        [Tooltip("侵蚀提示条（可空；为空时不弹提示，仅写日志）。")]
        private ErosionToastUI erosionToast;

        [Header("阈值")]
        [SerializeField]
        [Tooltip("腐化阈值（升序无关，构建时自动排序；最高阈值走深渊突变，其余走技能侵蚀）。")]
        private int[] erosionTiers = new int[] { TierFirstErosion, TierSecondErosion, TierMutation };

        [Header("装配")]
        [SerializeField]
        [Tooltip("引用为空时是否在运行时自动查找（探针 / 临时场景友好）。")]
        private bool autoResolveReferences = true;

        [SerializeField]
        [Tooltip("随机种子（0 = 每局随机；非 0 = 可复现，供断言与复现 bug 用）。")]
        private int randomSeed;

        private readonly List<int> _firedTiers = new List<int>(3);
        private readonly SkillErosionModifier[] _slotErosion = new SkillErosionModifier[SlotCount];
        private readonly List<string> _usedAffixIds = new List<string>(2);
        private readonly List<AbyssMutationSO> _appliedMutations = new List<AbyssMutationSO>(3);
        private readonly List<AbyssMutationSO> _pendingOffer = new List<AbyssMutationSO>(3);
        private readonly int[] _knownTiers = new int[3];
        private readonly float[] _echoExpire = new float[SlotCount];

        private System.Random _rng;
        private AbyssMutationPanelUI _boundPanel;
        private int _knownTierCount;
        private int _lastCorruption;
        private bool _hasBaseline;
        private bool _evaluating;
        private bool _subscribedSkills;
        private bool _subscribedAxes;
        private int _damageStacks;
        private float _damageStackExpire;

        /// <summary>已触发的阈值（只读，升序）。</summary>
        public IReadOnlyList<int> FiredTiers
        {
            get { return _firedTiers; }
        }

        /// <summary>当前已被侵蚀的槽位数量（0 ~ 2）。</summary>
        public int ErodedSlotCount
        {
            get
            {
                int count = 0;
                for (int slot = 0; slot < SlotCount; slot++)
                {
                    if (_slotErosion[slot].IsActive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>本局已应用的深渊突变（只读）。</summary>
        public IReadOnlyList<AbyssMutationSO> AppliedMutations
        {
            get { return _appliedMutations; }
        }

        /// <summary>是否正等待玩家从三选一中做出选择。</summary>
        public bool IsMutationPending
        {
            get { return _pendingOffer.Count > 0; }
        }

        /// <summary>正在展示的三选一（只读）。</summary>
        public IReadOnlyList<AbyssMutationSO> PendingOffer
        {
            get { return _pendingOffer; }
        }

        /// <summary>
        /// 层叠 / 回响窗口使用的「战斗时钟」。
        /// 刻意用 <see cref="Time.time"/> 而不是 <see cref="Time.unscaledTime"/>：时间缩放被
        /// <see cref="BattleTimeScaleLock"/> 冻到 0 时 Time.time 一并停住，于是赐福 / 深渊突变 /
        /// 结算弹窗挂起期间层叠不会在后台偷偷过期（旧写法用 unscaledTime，玩家关掉面板时
        /// 层数往往已经掉光，等于白叠）。游戏恢复正常速度后窗口按剩余时间继续走。
        /// </summary>
        private static float BattleClock
        {
            get { return Time.time; }
        }

        /// <summary>裂界当前叠加层数（调试 / HUD 用）。</summary>
        public int DamageStackCount
        {
            get
            {
                return BattleClock <= _damageStackExpire ? _damageStacks : 0;
            }
        }

        /// <summary>本局实际使用的随机种子（日志 / 复现用）。</summary>
        public int RandomSeedUsed { get; private set; }

        /// <summary>阈值跨过（升序触发）。</summary>
        public event Action<int> TierActivated;

        /// <summary>技能槽被侵蚀（槽位, 新修饰符）。</summary>
        public event Action<int, SkillErosionModifier> SlotEroded;

        /// <summary>深渊突变已选定生效。</summary>
        public event Action<AbyssMutationSO> MutationApplied;

        /// <summary>深渊突变三选一已组出（展示前广播）。</summary>
        public event Action<AbyssMutationSO[]> MutationOfferPresented;

        /// <summary>取槽位当前挂着的修饰符（未被侵蚀时为 <see cref="PlayerSkillController.SkillErosionModifier.CreateNone"/>）。</summary>
        public SkillErosionModifier GetSlotErosion(int slot)
        {
            EnsureState();
            return slot >= 0 && slot < SlotCount ? _slotErosion[slot] : SkillErosionModifier.CreateNone();
        }

        /// <summary>槽位是否已被侵蚀。</summary>
        public bool HasSlotErosion(int slot)
        {
            return GetSlotErosion(slot).IsActive;
        }

        /// <summary>某阈值是否已触发（同局锁）。</summary>
        public bool HasFiredTier(int tier)
        {
            return _firedTiers.Contains(tier);
        }

        /// <summary>
        /// 注入引用与资产（由场景构建器 / 探针调用；可重复调用，幂等）。
        /// </summary>
        public void Configure(
            PlayerSkillController skillController,
            RunAxesController axisController,
            CorruptionAffixPoolSO affixPoolAsset,
            AbyssMutationPoolSO mutationPoolAsset)
        {
            skills = skillController;
            axes = axisController;
            affixPool = affixPoolAsset;
            mutationPool = mutationPoolAsset;
            EnsureState();
            Unsubscribe();
            EnsureSubscribed();
        }

        /// <summary>注入展示层（面板 / 提示条），幂等。</summary>
        public void ConfigurePresentation(AbyssMutationPanelUI panel, ErosionToastUI toast)
        {
            mutationPanel = panel;
            erosionToast = toast;
            BindPanel();
        }

        /// <summary>注入随机种子（0 = 随机）。</summary>
        public void SetRandomSeed(int seed)
        {
            randomSeed = seed;
            _rng = new System.Random(
                seed != 0 ? seed : unchecked(Environment.TickCount * 397 ^ GetInstanceID()));
            RandomSeedUsed = seed != 0 ? seed : 0;
        }

        /// <summary>
        /// 按当前腐化值补结算一次（用于进图时腐化已跨阈值：用户 A3 拍板"开局直接弹三选一"）。
        /// </summary>
        public void EvaluateNow(int corruption)
        {
            if (_evaluating)
            {
                return;
            }

            _evaluating = true;
            try
            {
                EnsureState();
                int clamped = Mathf.Clamp(corruption, RunAxesController.AxisMin, RunAxesController.AxisMax);
                if (!_hasBaseline)
                {
                    // 基线按 0 处理：进图腐化 90 会依次触发 30 / 60 / 85（含开局三选一）。
                    _lastCorruption = RunAxesController.AxisMin;
                    _hasBaseline = true;
                }

                int previous = _lastCorruption;
                for (int i = 0; i < _knownTierCount; i++)
                {
                    int tier = _knownTiers[i];
                    if (previous < tier && clamped >= tier)
                    {
                        ActivateTier(tier);
                    }
                }

                // 技能代价 / 突变叠层可能在结算途中再次改腐化，末尾统一校准基线，避免漏判。
                _lastCorruption = axes != null
                    ? Mathf.Clamp(axes.Corruption, RunAxesController.AxisMin, RunAxesController.AxisMax)
                    : clamped;
            }
            finally
            {
                _evaluating = false;
            }
        }

        /// <summary>强制触发某阈值（测试 / 探针用；同局锁仍然生效）。</summary>
        public bool TryActivateTier(int tier)
        {
            EnsureState();
            if (!IsKnownTier(tier))
            {
                Debug.LogWarning("[腐化侵蚀] 未知阈值 " + tier + "%（未在 erosionTiers 中配置），已忽略。");
                return false;
            }

            if (_firedTiers.Contains(tier))
            {
                return false;
            }

            ActivateTier(tier);
            return true;
        }

        /// <summary>清空本局状态（换局 / 探针反复驱动前调用）：阈值锁、词条、突变、槽位侵蚀全部复位。</summary>
        public void ResetRunState()
        {
            EnsureState();
            _firedTiers.Clear();
            _usedAffixIds.Clear();
            _appliedMutations.Clear();
            _pendingOffer.Clear();
            for (int slot = 0; slot < SlotCount; slot++)
            {
                _slotErosion[slot] = SkillErosionModifier.CreateNone();
                _echoExpire[slot] = 0f;
                if (skills != null && skills.HasSlotErosion(slot))
                {
                    skills.ClearSlotErosion(slot);
                }
            }

            if (_boundPanel != null && _boundPanel.IsShown)
            {
                _boundPanel.Hide();
            }

            _damageStacks = 0;
            _damageStackExpire = 0f;
            _lastCorruption = RunAxesController.AxisMin;
            _hasBaseline = false;
            SetRandomSeed(randomSeed);
        }

        /// <summary>技能伤害总倍率（含深渊突变加成；供 HUD / 后续系统查询）。</summary>
        public float GetSkillDamageMultiplier(int slot)
        {
            float multiplier = 1f;
            for (int i = 0; i < _appliedMutations.Count; i++)
            {
                AbyssMutationSO mutation = _appliedMutations[i];
                if (mutation == null)
                {
                    continue;
                }

                if (mutation.kind == AbyssMutationKind.SanityHunger)
                {
                    multiplier += mutation.Magnitude;
                }
                else if (mutation.kind == AbyssMutationKind.DamageStack)
                {
                    multiplier += mutation.Magnitude * DamageStackCount;
                }
            }

            return multiplier;
        }

        /// <summary>槽位冷却倍率（含回响临时缩短；供 HUD / 后续系统查询）。</summary>
        public float GetCooldownMultiplier(int slot)
        {
            if (slot < 0 || slot >= SlotCount || BattleClock > _echoExpire[slot])
            {
                return 1f;
            }

            for (int i = 0; i < _appliedMutations.Count; i++)
            {
                AbyssMutationSO mutation = _appliedMutations[i];
                if (mutation != null && mutation.kind == AbyssMutationKind.CooldownEcho)
                {
                    return Mathf.Max(0.1f, 1f - mutation.Magnitude);
                }
            }

            return 1f;
        }

        /// <summary>程序化选择深渊突变（面板确认 / 探针用），返回是否成功应用。</summary>
        public bool SelectMutationOption(int index)
        {
            EnsureState();
            if (_pendingOffer.Count == 0)
            {
                Debug.LogWarning("[腐化侵蚀] 当前没有待选的深渊突变。");
                return false;
            }

            if (index < 0 || index >= _pendingOffer.Count)
            {
                Debug.LogWarning("[腐化侵蚀] 深渊突变选项越界：" + index + "（可选 0 ~ " + (_pendingOffer.Count - 1) + "）。");
                return false;
            }

            AbyssMutationSO mutation = _pendingOffer[index];
            _pendingOffer.Clear();
            if (_boundPanel != null && _boundPanel.IsShown)
            {
                _boundPanel.Hide();
            }

            ApplyMutation(mutation);
            return mutation != null;
        }

        private void Awake()
        {
            _active = this;
            EnsureState();
            if (autoResolveReferences)
            {
                ResolveReferences();
            }

            BindPanel();
            EnsureSubscribed();
        }

        private void OnEnable()
        {
            _active = this;
            EnsureState();
            if (autoResolveReferences)
            {
                ResolveReferences();
            }

            BindPanel();
            EnsureSubscribed();
        }

        private void Start()
        {
            if (autoResolveReferences)
            {
                ResolveReferences();
            }

            BindPanel();
            EnsureSubscribed();

            // 进图补结算：腐化已 ≥ 阈值时立刻侵蚀 / 弹三选一。
            EvaluateNow(axes != null ? axes.Corruption : 0);
            StartCoroutine(EvaluateAfterBootstrap());
        }

        private void OnDisable()
        {
            Unsubscribe();
            if (_active == this)
            {
                _active = null;
            }
        }

        private IEnumerator EvaluateAfterBootstrap()
        {
            // 轴控制器可能在自身 Start 里从佣兵初始化，等一帧再校准一次。
            yield return null;
            if (axes != null)
            {
                EnsureSubscribed();
                EvaluateNow(axes.Corruption);
            }
        }

        private void EnsureState()
        {
            if (_rng == null)
            {
                SetRandomSeed(randomSeed);
            }

            for (int slot = 0; slot < SlotCount; slot++)
            {
                if (!_slotErosion[slot].IsActive)
                {
                    // 默认值 cooldownMultiplier = 0 会被解析成 1，但显式归一化更安全。
                    if (string.IsNullOrEmpty(_slotErosion[slot].affixId) && _slotErosion[slot].cooldownMultiplier <= 0f)
                    {
                        _slotErosion[slot] = SkillErosionModifier.CreateNone();
                    }
                }
            }

            RefreshKnownTiers();
        }

        private void RefreshKnownTiers()
        {
            int count = 0;
            if (erosionTiers != null)
            {
                for (int i = 0; i < erosionTiers.Length && count < _knownTiers.Length; i++)
                {
                    int tier = Mathf.Clamp(erosionTiers[i], 1, RunAxesController.AxisMax);
                    if (!ContainsTier(count, tier))
                    {
                        _knownTiers[count] = tier;
                        count++;
                    }
                }
            }

            if (count == 0)
            {
                _knownTiers[0] = TierFirstErosion;
                _knownTiers[1] = TierSecondErosion;
                _knownTiers[2] = TierMutation;
                count = 3;
            }

            // 升序，保证一次跨多档时按 30 → 60 → 85 顺序结算。
            for (int i = 0; i < count - 1; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (_knownTiers[j] < _knownTiers[i])
                    {
                        int temp = _knownTiers[i];
                        _knownTiers[i] = _knownTiers[j];
                        _knownTiers[j] = temp;
                    }
                }
            }

            _knownTierCount = count;
        }

        private bool ContainsTier(int count, int tier)
        {
            for (int i = 0; i < count; i++)
            {
                if (_knownTiers[i] == tier)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsKnownTier(int tier)
        {
            for (int i = 0; i < _knownTierCount; i++)
            {
                if (_knownTiers[i] == tier)
                {
                    return true;
                }
            }

            return false;
        }

        private int MutationTier
        {
            get { return _knownTierCount > 0 ? _knownTiers[_knownTierCount - 1] : TierMutation; }
        }

        private void ActivateTier(int tier)
        {
            if (_firedTiers.Contains(tier))
            {
                // 同局一次锁：数值回落再跨档不重复触发（A-22）。
                return;
            }

            _firedTiers.Add(tier);
            _firedTiers.Sort();
            Debug.Log("<color=#B07CF0>[腐化侵蚀]</color> 腐化跨过 " + tier + "%"
                + (tier == MutationTier ? "，触发深渊突变三选一。" : "，侵蚀一个技能槽。"));

            if (TierActivated != null)
            {
                TierActivated(tier);
            }

            if (tier == MutationTier)
            {
                OpenMutationOffer();
            }
            else
            {
                ApplyErosion(tier);
            }
        }

        private void ApplyErosion(int tier)
        {
            if (skills == null)
            {
                Debug.LogWarning("[腐化侵蚀] 缺少 PlayerSkillController，无法挂载堕化词条。");
                return;
            }

            if (affixPool == null)
            {
                Debug.LogWarning("[腐化侵蚀] 缺少堕化词条池资产，无法挂载堕化词条。");
                return;
            }

            List<int> candidates = new List<int>(SlotCount);
            for (int slot = 0; slot < SlotCount; slot++)
            {
                if (!_slotErosion[slot].IsActive)
                {
                    candidates.Add(slot);
                }
            }

            if (candidates.Count == 0)
            {
                Debug.LogWarning("[腐化侵蚀] 两个技能槽都已被侵蚀，阈值 " + tier + "% 不再新增侵蚀。");
                return;
            }

            int slotIndex = candidates[_rng.Next(candidates.Count)];
            SkillDefinitionSO definition = skills.GetSlotDefinition(slotIndex);
            CorruptionAffixSO affix;
            if (!affixPool.TryPick(definition, _usedAffixIds, _rng, out affix))
            {
                Debug.LogWarning("[腐化侵蚀] 词条池中没有可用的适配词条（技能 Tag 过滤/本局去重后为空）。");
                return;
            }

            SkillErosionModifier modifier = affix.ToModifier();
            skills.ApplySlotErosion(slotIndex, modifier);
            _slotErosion[slotIndex] = modifier;
            _usedAffixIds.Add(affix.Id);

            if (SlotEroded != null)
            {
                SlotEroded(slotIndex, modifier);
            }

            if (erosionToast != null)
            {
                string skillName = definition != null ? definition.DisplayName : "未知技能";
                string costText = modifier.corruptionCost > 0
                    ? "腐化 +" + modifier.corruptionCost
                    : "无额外代价";
                erosionToast.ShowErosion(slotIndex, skillName, affix.DisplayName, costText);
            }
        }

        private void OpenMutationOffer()
        {
            _pendingOffer.Clear();
            if (mutationPool == null)
            {
                Debug.LogWarning("[腐化侵蚀] 缺少深渊突变池资产，85% 突变无法组局。");
                return;
            }

            if (!mutationPool.TryBuildOffer(_rng, _pendingOffer))
            {
                _pendingOffer.Clear();
                Debug.LogWarning("[腐化侵蚀] 突变池无法组出 3 条有效选项（需至少 3 条互不重复）。");
                return;
            }

            AbyssMutationSO[] options = _pendingOffer.ToArray();
            if (MutationOfferPresented != null)
            {
                MutationOfferPresented(options);
            }

            BindPanel();
            if (_boundPanel != null)
            {
                _boundPanel.Present(options);
                return;
            }

            // 面板缺失属装配错误：不静默随机，取第一条并记录错误，保证流程不卡死。
            Debug.LogError("[腐化侵蚀] 场景缺少 AbyssMutationPanelUI，无法展示三选一；已自动取第一条（请修复装配）。");
            AbyssMutationSO fallback = options.Length > 0 ? options[0] : null;
            _pendingOffer.Clear();
            ApplyMutation(fallback);
        }

        private void ApplyMutation(AbyssMutationSO mutation)
        {
            if (mutation == null)
            {
                Debug.LogWarning("[腐化侵蚀] 深渊突变为空，已跳过。");
                return;
            }

            if (_appliedMutations.Contains(mutation))
            {
                return;
            }

            _appliedMutations.Add(mutation);
            Debug.Log("<color=#FF6E9C>[深渊突变]</color> 生效：" + mutation.DisplayName
                + "（" + mutation.BuildEffectText() + "）");

            if (MutationApplied != null)
            {
                MutationApplied(mutation);
            }
        }

        private void BindPanel()
        {
            if (mutationPanel == null)
            {
                mutationPanel = FindObjectOfType<AbyssMutationPanelUI>();
            }

            if (_boundPanel == mutationPanel)
            {
                return;
            }

            if (_boundPanel != null)
            {
                _boundPanel.OptionSelected -= HandlePanelOptionSelected;
            }

            _boundPanel = mutationPanel;
            if (_boundPanel != null)
            {
                _boundPanel.OptionSelected += HandlePanelOptionSelected;
            }
        }

        private void HandlePanelOptionSelected(int index)
        {
            SelectMutationOption(index);
        }

        private void ResolveReferences()
        {
            if (skills == null)
            {
                skills = GetComponentInParent<PlayerSkillController>();
            }

            if (skills == null)
            {
                skills = FindObjectOfType<PlayerSkillController>();
            }

            if (axes == null)
            {
                axes = RunAxesController.Active;
            }

            if (axes == null)
            {
                axes = FindObjectOfType<RunAxesController>();
            }

            if (erosionToast == null)
            {
                erosionToast = FindObjectOfType<ErosionToastUI>();
            }
        }

        private void EnsureSubscribed()
        {
            if (!_subscribedSkills && skills != null)
            {
                skills.CorruptionCostRequested += HandleCorruptionCostRequested;
                skills.CastHitResolved += HandleCastHitResolved;
                skills.CastStarted += HandleCastStarted;
                _subscribedSkills = true;
            }

            if (!_subscribedAxes && axes != null)
            {
                axes.AxesChanged += HandleAxesChanged;
                _subscribedAxes = true;
            }
        }

        private void Unsubscribe()
        {
            if (_subscribedSkills && skills != null)
            {
                skills.CorruptionCostRequested -= HandleCorruptionCostRequested;
                skills.CastHitResolved -= HandleCastHitResolved;
                skills.CastStarted -= HandleCastStarted;
            }

            _subscribedSkills = false;

            if (_subscribedAxes && axes != null)
            {
                axes.AxesChanged -= HandleAxesChanged;
            }

            _subscribedAxes = false;
        }

        private void HandleAxesChanged(int corruption, int sanity)
        {
            EvaluateNow(corruption);
        }

        private void HandleCorruptionCostRequested(int slot, int cost)
        {
            if (cost <= 0 || axes == null)
            {
                return;
            }

            axes.AddCorruption(cost);
        }

        private void HandleCastStarted(int slot, SkillDefinitionSO definition)
        {
            if (definition == null || axes == null)
            {
                return;
            }

            for (int i = 0; i < _appliedMutations.Count; i++)
            {
                AbyssMutationSO mutation = _appliedMutations[i];
                if (mutation != null && mutation.kind == AbyssMutationKind.SanityHunger && mutation.sanityCostPerCast > 0)
                {
                    axes.AddSanity(-mutation.sanityCostPerCast);
                }
            }
        }

        private void HandleCastHitResolved(int slot, int damage, int hitCount)
        {
            if (hitCount <= 0)
            {
                return;
            }

            // 与 BattleClock 一致：窗口按战斗时间计，弹窗冻结期间不计时、不丢层。
            float now = BattleClock;
            for (int i = 0; i < _appliedMutations.Count; i++)
            {
                AbyssMutationSO mutation = _appliedMutations[i];
                if (mutation == null)
                {
                    continue;
                }

                if (mutation.kind == AbyssMutationKind.CooldownEcho)
                {
                    // 「另一槽」冷却缩短：双槽按 1 - slot 取，多于两槽时环形取下一个。
                    int otherSlot = SlotCount == 2 ? 1 - slot : (slot + 1) % SlotCount;
                    if (otherSlot >= 0 && otherSlot < SlotCount)
                    {
                        _echoExpire[otherSlot] = now + mutation.DurationSeconds;
                    }
                }
                else if (mutation.kind == AbyssMutationKind.DamageStack)
                {
                    if (now > _damageStackExpire)
                    {
                        _damageStacks = 0;
                    }

                    _damageStacks = Mathf.Min(mutation.MaxStacks, _damageStacks + 1);
                    _damageStackExpire = now + mutation.WindowSeconds;

                    if (axes != null && mutation.corruptionPerStack > 0)
                    {
                        axes.AddCorruption(mutation.corruptionPerStack * _damageStacks);
                    }
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            _active = null;
        }
    }
}
