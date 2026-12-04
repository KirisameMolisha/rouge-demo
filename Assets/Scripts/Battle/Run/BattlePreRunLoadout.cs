using System;
using System.Collections.Generic;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 战斗侧「战前载荷」应用器：把 <see cref="RunSessionContext"/> 里的据点上下文落到局内对象上。
    ///
    /// 职责（M4-Wave1-B1）：
    /// 1. 工作台生命加成：优先通过 <see cref="PlayerStatAggregator.RegisterSource"/> 注入 MaxHp flat 加成，
    ///    避免被聚合器用「基数」重算时覆盖；没有聚合器时回退直接 SetMaxHp。满血开局时同步补满当前生命。
    /// 2. Q/E 配装：按 <see cref="RunSessionContext.EquippedQSkillId"/> / <see cref="RunSessionContext.EquippedESkillId"/>
    ///    解析 <see cref="SkillDefinitionSO"/> 并写入 <see cref="PlayerSkillController"/> 的运行时槽位；
    ///    解析失败时保持预制体默认技能，不会清空槽位。
    /// 3. 战前补给：把 <see cref="RunSessionContext.CopyPreRunLoadoutItems"/> 逐堆放入 <see cref="PlayerInventory"/>；
    ///    placement 为 CarrySlot 的优先挪进随身补给槽，放不下的留在主背包并记录日志。
    /// 4. UI 刷新：调用 <see cref="BattlePlayerUIBridge.BindAll"/> 重新绑定 HUD（桥接内部注释保证可重复调用）。
    ///
    /// 纪律：
    /// · 只有存在战前上下文（显式佣兵 / 非空补给 / 工作台加成）时才应用，直接启动 battle.unity 时保持预制体默认行为不变；
    /// · 只应用一次（<see cref="_applied"/>），避免与 Phase 探针的 SetMaxHp 互相覆盖；
    /// · 不修改场景 / 预制体资产，所有装配都在运行时完成；
    /// · 不在这里做「战斗胜利后回据点」的流程，那属于结算面板与据点侧的职责。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class BattlePreRunLoadout : MonoBehaviour
    {
        private const int SlotQ = 0;
        private const int SlotE = 1;

        private static BattlePreRunLoadout s_active;

        [Tooltip("应用战前载荷时是否输出日志（缺失物品/技能会单独告警，不受此开关影响）。")]
        [SerializeField] private bool logLoadout = true;

        private bool _applied;
        private bool _noPayloadLogged;
        private bool _workshopAppliedViaAggregator;
        private BuildStatModifier[] _workshopModifiers;

        /// <summary>当前场景中的应用器（可能为 null）。</summary>
        public static BattlePreRunLoadout Active { get { return s_active; } }

        /// <summary>是否已经成功应用过一次战前载荷。</summary>
        public bool Applied { get { return _applied; } }

        /// <summary>工作台生命加成是否通过属性聚合器注入（否则为直接 SetMaxHp 回退）。</summary>
        public bool WorkshopAppliedViaAggregator { get { return _workshopAppliedViaAggregator; } }

        /// <summary>实际放入背包的物品件数（不含被拒绝 / 未解析的部分）。</summary>
        public int AppliedItemUnits { get; private set; }

        /// <summary>成功放入背包的物品堆数。</summary>
        public int AppliedItemStacks { get; private set; }

        /// <summary>因资产未加载而无法解析的物品堆数。</summary>
        public int UnresolvedItemStacks { get; private set; }

        /// <summary>解析成功后生效的 Q 技能 id（null 表示保持预制体默认）。</summary>
        public string AppliedQSkillId { get; private set; }

        /// <summary>解析成功后生效的 E 技能 id（null 表示保持预制体默认）。</summary>
        public string AppliedESkillId { get; private set; }

        // ───────────────────────────── 挂载 ─────────────────────────────

        /// <summary>
        /// 为玩家挂载（或复用）一个战前载荷应用器。由 <see cref="JoannaPlayer"/> 在 Awake 里调用，
        /// 保证任何含玩家的战斗场景都能读到上下文，无需改场景 / 预制体。
        /// </summary>
        public static BattlePreRunLoadout EnsureFor(JoannaPlayer player)
        {
            if (player == null)
            {
                return null;
            }

            BattlePreRunLoadout existing = player.GetComponent<BattlePreRunLoadout>();
            if (existing != null)
            {
                return existing;
            }

            return player.gameObject.AddComponent<BattlePreRunLoadout>();
        }

        /// <summary>场景里找不到应用器时按玩家自动创建（测试 / 后加载场景兜底）。</summary>
        public static BattlePreRunLoadout FindOrCreate()
        {
            if (s_active != null)
            {
                return s_active;
            }

            BattlePreRunLoadout found = FindObjectOfType<BattlePreRunLoadout>();
            if (found != null)
            {
                return found;
            }

            JoannaPlayer player = FindObjectOfType<JoannaPlayer>();
            return player != null ? EnsureFor(player) : null;
        }

        // ───────────────────────────── 生命周期 ─────────────────────────────

        private void Awake()
        {
            if (s_active == null)
            {
                s_active = this;
            }
        }

        private void Start()
        {
            // 聚合器的 base MaxHp 在它的 Start（默认 order 0）里捕获，
            // 本组件 order 100 保证注册倍率时基数已就绪。
            ApplyIfNeeded();
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(s_active, this))
            {
                s_active = null;
            }

            PlayerStatAggregator aggregator = GetComponent<PlayerStatAggregator>();
            if (aggregator == null)
            {
                aggregator = PlayerStatAggregator.Active;
            }

            if (aggregator != null)
            {
                aggregator.UnregisterSource(this);
            }
        }

        // ───────────────────────────── 应用 ─────────────────────────────

        /// <summary>
        /// 首次应用战前载荷；已应用过或没有上下文时返回 false。
        /// 供 Start 自动调用，也允许探针 / 跨场景流程在写上下文后手动调用。
        /// </summary>
        public bool ApplyIfNeeded()
        {
            if (_applied)
            {
                return false;
            }

            if (!RunSessionContext.HasPreRunPayload)
            {
                if (logLoadout && !_noPayloadLogged)
                {
                    _noPayloadLogged = true;
                    Debug.Log("[BattlePreRunLoadout] 未检测到战前载荷（直接启动战斗场景），保持预制体默认生命 / 技能 / 背包。");
                }

                return false;
            }

            ApplyWorkshopMaxHpBonus();
            ApplySkillTree();
            ApplyEquippedSkills();
            ApplyPreRunItems();
            RefreshBattleUi();

            _applied = true;

            if (logLoadout)
            {
                Debug.Log(string.Format(
                    "[BattlePreRunLoadout] 战前载荷已应用：槽位 {0}，佣兵 {1}，Q={2}，E={3}，工作台生命 +{4}（{5}），补给 {6} 堆 / {7} 件。",
                    RunSessionContext.ActiveSlotIndex,
                    RunSessionContext.ActiveMercenaryId,
                    AppliedQSkillId ?? "<预制体默认>",
                    AppliedESkillId ?? "<预制体默认>",
                    RunSessionContext.WorkshopMaxHpBonus,
                    _workshopAppliedViaAggregator ? "聚合器" : "直接写入",
                    AppliedItemStacks,
                    AppliedItemUnits));
            }

            return true;
        }

        // ── 1. 工作台生命加成 ──

        private void ApplyWorkshopMaxHpBonus()
        {
            int bonus = RunSessionContext.WorkshopMaxHpBonus;
            if (bonus <= 0)
            {
                return;
            }

            Health targetHealth = GetComponent<Health>();
            if (targetHealth == null)
            {
                JoannaPlayer player = GetComponent<JoannaPlayer>();
                targetHealth = player != null ? player.Health : null;
            }

            if (targetHealth == null)
            {
                Debug.LogWarning("[BattlePreRunLoadout] 玩家根节点上找不到 Health，工作台生命加成 " + bonus + " 无法应用。");
                return;
            }

            int baseMaxHp = targetHealth.MaxHp;
            bool fillAfterApply = targetHealth.CurrentHp >= baseMaxHp;

            PlayerStatAggregator aggregator = GetComponent<PlayerStatAggregator>();
            if (aggregator == null)
            {
                aggregator = PlayerStatAggregator.Active;
            }

            bool applied = false;
            if (aggregator != null && aggregator.isActiveAndEnabled && aggregator.IsConfigured)
            {
                _workshopModifiers = new[]
                {
                    new BuildStatModifier(BuildStatKind.MaxHp, bonus, 0f)
                };

                aggregator.RegisterSource(this, _workshopModifiers);

                // 聚合器若尚未捕获 base（base=0），重算会把上限压到 flat 值，必须识别并回滚。
                applied = targetHealth.MaxHp >= baseMaxHp + bonus;
                if (!applied)
                {
                    aggregator.UnregisterSource(this);
                    Debug.LogWarning("[BattlePreRunLoadout] PlayerStatAggregator 尚未捕获基础生命，已回滚聚合器注入并改为直接写入。");
                }
            }

            if (!applied)
            {
                targetHealth.SetMaxHp(baseMaxHp + bonus, false);
            }

            _workshopAppliedViaAggregator = applied;

            if (fillAfterApply && targetHealth.CurrentHp < targetHealth.MaxHp)
            {
                targetHealth.SetCurrentHp(targetHealth.MaxHp);
            }

            if (logLoadout)
            {
                Debug.Log(string.Format(
                    "[BattlePreRunLoadout] 工作台生命加成 +{0}：{1} → {2}（{3}）。",
                    bonus,
                    baseMaxHp,
                    targetHealth.MaxHp,
                    applied ? "聚合器" : "直接写入"));
            }
        }

        // ── 2. 技能树 ──

        /// <summary>
        /// 初始化本局技能树服务：从当前存档槽的佣兵档案读取永久解锁节点与击杀经验，
        /// 并把已解锁的属性节点注册到 PlayerStatAggregator（必须在 Q/E 配装之前完成）。
        /// 无据点载荷直启 battle.unity 时本方法不会被调用，技能树服务也不会创建，旧探针行为不变。
        /// </summary>
        private void ApplySkillTree()
        {
            string mercenaryId = RunSessionContext.ResolveActiveMercenaryId(AppServices.Save);
            PlayerSkillTreeService service = PlayerSkillTreeService.EnsureFor(this);
            if (service == null)
            {
                Debug.LogWarning("[BattlePreRunLoadout] 无法创建 PlayerSkillTreeService，技能树本次不生效。");
                return;
            }

            bool found = service.InitializeFromSave(AppServices.Save, RunSessionContext.ActiveSlotIndex, mercenaryId);

            if (logLoadout)
            {
                Debug.Log(string.Format(
                    "[BattlePreRunLoadout] 技能树已初始化：佣兵 {0}，{1}，已解锁 {2} 个节点，击杀经验 {3}，可用点数 {4}。",
                    mercenaryId,
                    found ? "存档命中" : "存档未命中（按初始节点）",
                    service.UnlockedCount,
                    service.SkillKillExp,
                    service.AvailablePoints));
            }
        }

        // ── 3. Q/E 配装 ──

        private void ApplyEquippedSkills()
        {
            PlayerSkillController skills = GetComponent<PlayerSkillController>();
            if (skills == null)
            {
                JoannaPlayer player = GetComponent<JoannaPlayer>();
                skills = player != null ? player.Skills : null;
            }

            if (skills == null)
            {
                Debug.LogWarning("[BattlePreRunLoadout] 玩家根节点上找不到 PlayerSkillController，Q/E 配装跳过。");
                return;
            }

            ApplySkillSlot(skills, SlotQ, RunSessionContext.EquippedQSkillId, true);
            ApplySkillSlot(skills, SlotE, RunSessionContext.EquippedESkillId, false);
        }

        private void ApplySkillSlot(PlayerSkillController skills, int slot, string skillId, bool isQSkill)
        {
            // task-122：空槽是合法状态。新档 Q/E 默认未装配，这里必须把预制体 Inspector 里的
            // 旧默认技能显式清掉，否则「空槽」出击仍会带着圣光斩 / 光切，解锁链条形同虚设。
            // 技能树运行期间：槽位严格由技能树决定，未解锁（或技能定义解析失败）一律清空。
            if (string.IsNullOrEmpty(skillId))
            {
                skills.ClearSlotDefinition(slot);
                return;
            }

            PlayerSkillTreeService skillTree = PlayerSkillTreeService.Active;
            bool skillTreeActive = skillTree != null && skillTree.IsInitialized;
            SkillDefinitionSO definition = BattleDefinitionLookup.FindSkill(skillId);

            if (skillTreeActive)
            {
                if (definition == null || !skillTree.IsSkillUnlocked(definition.Id))
                {
                    skills.ClearSlotDefinition(slot);
                    Debug.LogWarning(
                        "[BattlePreRunLoadout] 技能「" + skillId +
                        "」未在技能树解锁（或无法解析），槽位 " + slot + " 已清空；" +
                        "请在技能树中先解锁对应节点，再通过 TryEquipUnlockedSkill 装配。");
                    return;
                }

                skills.SetSlotDefinition(slot, definition);
            }
            else
            {
                // 兜底：无技能树服务时仍不回退预制体默认；解析不到定义就清空为空槽。
                if (definition == null)
                {
                    skills.ClearSlotDefinition(slot);
                    Debug.LogWarning("[BattlePreRunLoadout] 未找到技能定义「" + skillId + "」，槽位 " + slot + " 已清空（不回退预制体默认）。");
                    return;
                }

                skills.SetSlotDefinition(slot, definition);
            }

            if (isQSkill)
            {
                AppliedQSkillId = definition.Id;
            }
            else
            {
                AppliedESkillId = definition.Id;
            }
        }

        // ── 3. 战前补给 ──

        private void ApplyPreRunItems()
        {
            if (!RunSessionContext.HasPreRunLoadout)
            {
                return;
            }

            PlayerInventory inventory = GetComponent<PlayerInventory>();
            if (inventory == null)
            {
                JoannaPlayer player = GetComponent<JoannaPlayer>();
                inventory = player != null ? player.Inventory : null;
            }

            if (inventory == null)
            {
                Debug.LogWarning("[BattlePreRunLoadout] 玩家根节点上找不到 PlayerInventory，战前补给跳过。");
                return;
            }

            InventoryModel model = inventory.Inventory;
            if (model == null)
            {
                Debug.LogWarning("[BattlePreRunLoadout] 背包模型尚未初始化，战前补给跳过。");
                return;
            }

            List<SaveItemStack> stacks = RunSessionContext.CopyPreRunLoadoutItems();
            for (int i = 0; i < stacks.Count; i++)
            {
                SaveItemStack stack = stacks[i];
                if (stack == null || stack.IsEmpty())
                {
                    continue;
                }

                ItemDefinitionSO item = BattleDefinitionLookup.FindItem(stack.itemId);
                if (item == null)
                {
                    UnresolvedItemStacks++;
                    Debug.LogWarning("[BattlePreRunLoadout] 未找到物品定义「" + stack.itemId + "」，该堆战前补给已跳过。");
                    continue;
                }

                int requested = Mathf.Max(1, stack.count);
                int remaining;
                model.TryAddItem(item, requested, out remaining);

                int placed = requested - Mathf.Clamp(remaining, 0, requested);
                if (placed <= 0)
                {
                    Debug.LogWarning(string.Format(
                        "[BattlePreRunLoadout] 战前补给「{0}」×{1} 无法放入背包（格位 / 负重已满）。",
                        item.displayName,
                        requested));
                    continue;
                }

                AppliedItemStacks++;
                AppliedItemUnits += placed;

                if (placed < requested)
                {
                    Debug.LogWarning(string.Format(
                        "[BattlePreRunLoadout] 战前补给「{0}」只放入 {1}/{2} 件，其余因格位 / 负重不足被丢弃。",
                        item.displayName,
                        placed,
                        requested));
                }

                if (stack.placement == ItemPlacement.CarrySlot)
                {
                    TryMoveToCarrySlot(model, item);
                }
            }
        }

        /// <summary>把主背包里刚放入的该物品挪进随身补给槽（槽已占用时保持原样并告警）。</summary>
        private void TryMoveToCarrySlot(InventoryModel model, ItemDefinitionSO item)
        {
            if (model == null || item == null)
            {
                return;
            }

            if (model.QuickSlot != null)
            {
                // 随身槽已被其他补给占用：按「先到先得」保留，其余留在主背包。
                return;
            }

            for (int i = 0; i < model.Capacity; i++)
            {
                if (model.GetAnchorIndexAt(i) != i)
                {
                    continue;
                }

                InventorySlotEntry entry = model.GetSlot(i);
                if (entry == null || entry.IsEmpty || entry.Item != item)
                {
                    continue;
                }

                if (model.TryMoveToQuickSlot(i))
                {
                    return;
                }
            }

            Debug.LogWarning("[BattlePreRunLoadout] 物品「" + item.displayName + "」标记为随身补给，但挪入随身槽失败，已保留在主背包。");
        }

        // ── 4. UI 刷新 ──

        private void RefreshBattleUi()
        {
            BattlePlayerUIBridge bridge = FindObjectOfType<BattlePlayerUIBridge>();
            if (bridge == null || !bridge.isActiveAndEnabled)
            {
                return;
            }

            // 桥接内部注释保证 BindAll 可重复调用（HUD / 角色面板都按当前引用重绑）。
            bridge.BindAll();
        }
    }
}
