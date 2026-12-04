using System;
using System.Collections.Generic;
using UnityEngine;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Run;
using Rouge.Core.Data;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// ▸ 模块：PlayerInventory（玩家背包与拾取收集器）
    ///   是什么：持有 <see cref="InventoryModel"/>，对 UI 暴露数据与事件，对搜刮系统实现 <see cref="ILootCollector"/>。
    ///   为什么单独拆：背包本体是纯 C# 数据（InventoryModel），本组件只做「Unity 收集器适配 + 消耗品结算」，
    ///                与 JoannaPlayer 的状态机解耦，T4 的背包 / 双栏 UI 可以只依赖本组件而不碰状态机。
    ///   兜底：InventoryConfigSO 允许在预制体上留空；留空时运行时创建内存默认配置（11 格主包 / 2 安全格 /
    ///         1 随身槽 / 负重上限 10 / 70% 总重量降速线 / 0.85 倍速），避免空引用与读配置失败。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerInventory : MonoBehaviour, ILootCollector
    {
        [Header("引用（留空则自动 GetComponent / 运行时兜底）")]
        [Tooltip("背包配置；留空时运行时创建默认配置（仅内存实例，不落盘）。")]
        [SerializeField] private InventoryConfigSO config;
        [SerializeField] private Health health;

        [Header("Build 融合")]
        [Tooltip("占格 Build 家族目录；留空时回退到 BuildCatalogSO.Active（探针 / 测试注入用）。目录缺失时只做普通放置，不融合。")]
        [SerializeField] private BuildCatalogSO buildCatalog;

        [Header("双轴（腐化 / 理智）")]
        [Tooltip("腐化 / 理智双轴；留空时回退到场景内的 RunAxesController.Active（测试可用 SetRunAxesService 注入）。")]
        [SerializeField] private RunAxesController runAxes;

        private static readonly List<PlayerInventory> s_activeInventories = new List<PlayerInventory>();

        private IRunAxesService _injectedRunAxes;
        private InventoryModel _inventory;
        private bool _runtimeConfigCreated;
        private bool _fallbackConfigLogged;

        /// <summary>背包数据模型（主背包 + 贴身安全格 + 随身补给槽）；首次访问时保证已初始化。</summary>
        public InventoryModel Inventory
        {
            get
            {
                EnsureInventory();
                return _inventory;
            }
        }

        public InventoryConfigSO Config { get { return config; } }
        public Health Health { get { return health; } }
        public bool IsOverweight { get { return Inventory.IsOverweight; } }

        /// <summary>是否已达负重硬上限（总重量 ≥ 负重上限 100%），此时禁止继续拾取。</summary>
        public bool IsWeightCapped { get { return Inventory.IsWeightCapped; } }

        /// <summary>当前总重量（主背包 + 随身补给槽，单件重量 × 数量）。</summary>
        public float CurrentTotalWeight { get { return Inventory.CurrentTotalWeight; } }

        /// <summary>角色负重上限。</summary>
        public float MaxWeight { get { return Inventory.MaxWeight; } }

        /// <summary>总重量占负重上限的比例（可超过 1）。</summary>
        public float WeightRatio { get { return Inventory.WeightRatio; } }

        public int UsedSlots { get { return Inventory.UsedSlots; } }
        public int Capacity { get { return Inventory.Capacity; } }
        public int FreeSlots { get { return Inventory.FreeSlots; } }
        public float FillRatio { get { return Inventory.FillRatio; } }
        public float CurrentSpeedMultiplier { get { return Inventory.CurrentSpeedMultiplier; } }

        /// <summary>背包内容发生变化（拾取 / 移动 / 丢弃 / 使用消耗品后均会触发）。</summary>
        public event Action InventoryChanged;

        /// <summary>负重状态翻转（超过 70% 负重线时 true）；由 InventoryModel 过滤，只在翻转时触发。</summary>
        public event Action<bool> OverweightChanged;

        /// <summary>成功拾取到物品（供 HUD 飘字 / 音效使用）。</summary>
        public event Action<ItemDefinitionSO> ItemCollected;

        /// <summary>
        /// 随身槽消耗品被成功使用（数量已扣除，效果已结算）。第二参数带实际生效量，
        /// 供 HUD 区分「真正降了 N 点」与「已到永久腐化基底、无法再降」。
        /// </summary>
        public event Action<ItemDefinitionSO, ConsumableUseResult> ConsumableUsed;

        /// <summary>Build 融合成功（参数：背包内融合前的道具，融合后的高一级道具）；每次融合只触发一次。</summary>
        public event Action<ItemDefinitionSO, ItemDefinitionSO> BuildFused;

        /// <summary>当前生效的 Build 家族目录（序列化引用优先，其次 BuildCatalogSO.Active）。</summary>
        public BuildCatalogSO BuildCatalog { get { return ResolveBuildCatalog(); } }

        /// <summary>测试 / 探针注入 Build 家族目录（等价于在检视器里给 buildCatalog 拖引用）。</summary>
        public void SetBuildCatalog(BuildCatalogSO catalog)
        {
            buildCatalog = catalog;
        }

        /// <summary>
        /// 当前生效的双轴服务：测试注入 &gt; 检视器引用 &gt; 场景 <see cref="RunAxesController.Active"/> &gt; 场景内其它实现。
        /// 腐化类消耗品（净血药剂等）经此降低腐化。
        /// </summary>
        public IRunAxesService RunAxesService { get { return ResolveRunAxesService(); } }

        /// <summary>测试 / 探针注入双轴服务（等价于在检视器里给 runAxes 拖引用）。</summary>
        public void SetRunAxesService(IRunAxesService service)
        {
            _injectedRunAxes = service;
        }

        /// <summary>
        /// 按 <see cref="IInventoryService"/> 反查场景里的玩家背包。
        /// 双栏搜刮面板只持有 InventoryModel（纯 C# 数据），拿不到融合逻辑；<see cref="InventoryLootCollector"/>
        /// 用本方法把底层服务还原成 <see cref="PlayerInventory"/>，从而让 UI 拾取与容器 / 尸体 / 地面掉落走同一套规则。
        /// </summary>
        public static PlayerInventory FindFor(IInventoryService service)
        {
            if (service == null)
            {
                return null;
            }

            for (int i = s_activeInventories.Count - 1; i >= 0; i--)
            {
                PlayerInventory candidate = s_activeInventories[i];
                if (candidate == null)
                {
                    s_activeInventories.RemoveAt(i);
                    continue;
                }

                if (ReferenceEquals(candidate.Inventory, service))
                {
                    return candidate;
                }
            }

            // 兜底：EditMode 直调或绑定早于 Awake 时，注册表可能尚未覆盖到。
            PlayerInventory[] found = FindObjectsOfType<PlayerInventory>(true);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && ReferenceEquals(found[i].Inventory, service))
                {
                    return found[i];
                }
            }

            return null;
        }

        private static void RegisterActive(PlayerInventory target)
        {
            if (target == null || s_activeInventories.Contains(target))
            {
                return;
            }

            s_activeInventories.Add(target);
        }

        private static void UnregisterActive(PlayerInventory target)
        {
            if (target == null)
            {
                return;
            }

            s_activeInventories.Remove(target);
        }

        private void Awake()
        {
            if (health == null)
            {
                health = GetComponent<Health>();
            }

            EnsureInventory();
            RegisterActive(this);
        }

        private void OnDestroy()
        {
            UnregisterActive(this);

            if (_inventory != null)
            {
                _inventory.OnInventoryChanged -= HandleInventoryChanged;
                _inventory.OnOverweightChanged -= HandleOverweightChanged;
                _inventory = null;
            }

            if (_runtimeConfigCreated && config != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(config);
                }
                else
                {
                    DestroyImmediate(config);
                }

                config = null;
                _runtimeConfigCreated = false;
            }
        }

        // ───────────────────────────── 拾取（ILootCollector） ─────────────────────────────

        /// <summary>
        /// 供容器 / 尸体 / 地面掉落 / 搜刮面板调用：尽量收下 count 个，返回实际收下的数量。
        /// 融合判定先于格位 / 负重判定（GDD 3.4）：背包满但存在同族同级可升阶目标时仍能融合成功；
        /// 已满级或没有可融合目标时走普通放置，包满 / 达负重上限 100% 即拒收（收不下的部分由调用方保留在原处）。
        /// 一次 count&gt;1 的拾取按「整批结算」：先与背包内同族同级两两融合，剩余件数再两两配对升阶后递归结算，
        /// 因此「宝箱里一整叠 N 件同名 Build」被一次性收下时也会正确升阶，而不是留下 N 件同级散件（task-66）。
        /// </summary>
        public int TryCollect(ItemDefinitionSO item, int count)
        {
            if (item == null || count <= 0)
            {
                return 0;
            }

            EnsureInventory();

            return item.IsBuild ? CollectBuild(item, count, 0) : AddDirect(item, count);
        }

        /// <summary>升阶递归的安全上限（Build 只有 3 级，正常最多递归 2 层）。</summary>
        private const int MaxFusionDepth = 8;

        /// <summary>
        /// Build 拾取结算（整批）：返回实际消耗掉的 count 个拾取物。
        /// 1) 先与背包内「同家族 + 同等级」两两融合（原地升阶、不占新格位）；
        /// 2) 剩下的件数两两配对，配对成功的升一级后递归结算（可与背包内已有的高一级继续融合）；
        /// 3) 满级 / 目录缺失 / 只剩 1 件时按普通放置处理；放不下的部分不消耗，调用方据此保留原物。
        /// 注意：只有「拾取入口」会走这里；背包内部两格互拖（<see cref="InventoryModel.TryMoveOrSwap"/>）
        /// 不经过本方法，因此不会触发融合（需求：拖拽不融合）。
        /// </summary>
        private int CollectBuild(ItemDefinitionSO item, int count, int depth)
        {
            if (item == null || count <= 0)
            {
                return 0;
            }

            int fused = 0;
            while (fused < count && TryFuseBuild(item, out _))
            {
                fused++;
            }

            int remainingPicked = count - fused;
            if (remainingPicked <= 0)
            {
                return fused;
            }

            BuildCatalogSO catalog = ResolveBuildCatalog();
            ItemDefinitionSO next = catalog != null && item.CanFuseUp ? catalog.FindNextLevel(item) : null;
            if (next == null || remainingPicked < 2 || depth >= MaxFusionDepth)
            {
                return fused + AddDirect(item, remainingPicked);
            }

            // 两两配对升阶；奇数件时剩下的 1 件按原级入包。
            // 先结算配对、再放奇数散件：格位只剩 1 格时优先让配对成功（2 件原级 → 1 件高一级），装得更满。
            int pairs = remainingPicked / 2;
            int leftover = remainingPicked - pairs * 2;
            int consumedPairs = CollectBuild(next, pairs, depth + 1);

            // 部分升阶成品放不下：还原成原级散件入包，避免物品凭空消失。
            int refund = consumedPairs < pairs ? AddDirect(item, (pairs - consumedPairs) * 2) : 0;
            int leftoverAdded = leftover > 0 ? AddDirect(item, leftover) : 0;

            for (int i = 0; i < consumedPairs; i++)
            {
                BuildFused?.Invoke(item, next);
            }

            return fused + leftoverAdded + consumedPairs * 2 + refund;
        }

        /// <summary>普通放置（不做融合判定）；成功入包时触发一次 <see cref="ItemCollected"/>。</summary>
        private int AddDirect(ItemDefinitionSO item, int count)
        {
            if (item == null || count <= 0)
            {
                return 0;
            }

            int remaining;
            _inventory.TryAddItem(item, count, out remaining);
            int added = Mathf.Clamp(count - remaining, 0, count);
            if (added > 0)
            {
                ItemCollected?.Invoke(item);
            }

            return added;
        }

        /// <summary>
        /// 在背包里找「同家族 + 同等级 + 仍可升阶」的 Build，把该格原地换成目录里的下一级 SO。
        /// 成功返回 true 并输出融合后的定义、触发一次 <see cref="BuildFused"/>；
        /// 找不到目标 / 目录缺失 / 已满级 / 替换被拒时返回 false，背包不变（调用方继续走普通放置）。
        /// </summary>
        public bool TryFuseBuild(ItemDefinitionSO picked, out ItemDefinitionSO fused)
        {
            fused = null;

            if (picked == null || !picked.IsBuild)
            {
                return false;
            }

            EnsureInventory();

            BuildCatalogSO catalog = ResolveBuildCatalog();
            if (catalog == null)
            {
                return false;
            }

            for (int i = 0; i < _inventory.Capacity; i++)
            {
                InventorySlotEntry entry = _inventory.GetSlot(i);
                if (entry == null || entry.IsEmpty)
                {
                    continue;
                }

                ItemDefinitionSO target;
                if (!catalog.TryResolveFusion(picked, entry.Item, out target))
                {
                    continue;
                }

                string error;
                if (!_inventory.TryReplaceSlotItem(i, target, out error))
                {
                    continue;
                }

                fused = target;
                BuildFused?.Invoke(entry.Item, target);
                return true;
            }

            return false;
        }

        // ───────────────────────────── 随身补给槽（R 键） ─────────────────────────────

        /// <summary>
        /// 使用随身补给槽（1 格）里的消耗品：数量先扣 1，再回调 <see cref="ApplyConsumableEffect"/> 结算效果。
        /// 槽空 / 非消耗品返回 false，不产生任何资源变化。
        /// </summary>
        public bool TryUseQuickSlot()
        {
            EnsureInventory();

            ItemDefinitionSO usedItem = null;
            ConsumableUseResult result = ConsumableUseResult.None;
            bool used = _inventory.TryUseQuickSlot(item =>
            {
                usedItem = item;
                result = ApplyConsumableEffect(item);
            });

            if (used && usedItem != null)
            {
                ConsumableUsed?.Invoke(usedItem, result);
            }

            return used;
        }

        /// <summary>
        /// 结算一个消耗品效果并返回实际生效量。HealHp 与 ReduceCorruption 已正式实现，其余类型仍为占位
        /// （Placeholder）安全处理，只记录日志不抛异常。
        /// </summary>
        public ConsumableUseResult ApplyConsumableEffect(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return ConsumableUseResult.None;
            }

            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                {
                    int healAmount = Mathf.RoundToInt(item.HealAmount);
                    int applied = 0;

                    if (health != null && healAmount > 0)
                    {
                        int before = health.CurrentHp;
                        health.Heal(healAmount);
                        applied = Mathf.Max(0, health.CurrentHp - before);
                    }

                    return new ConsumableUseResult(item, item.effectType, healAmount, applied, applied > 0);
                }

                case ConsumableEffectType.ReduceCorruption:
                    return ApplyCorruptionReduction(item);

                case ConsumableEffectType.None:
                    Debug.Log("[PlayerInventory] 消耗品「" + item.displayName + "」的 effectType 为 None，仅扣除数量、无实际效果。");
                    return new ConsumableUseResult(item, item.effectType, 0, 0, false);

                default:
                    Debug.Log("[Placeholder] 消耗品「" + item.displayName + "」的效果 " + item.effectType +
                              " 尚未实现，已安全忽略（数量已按使用规则扣除 1 个）。");
                    return new ConsumableUseResult(item, item.effectType, 0, 0, false);
            }
        }

        /// <summary>
        /// 降低腐化：把配置值取负交给 <see cref="IRunAxesService.AddCorruption"/>，由服务自身收敛到
        /// [永久腐化基底, 100]，因此不会把腐化压到基底以下、也不会出现负值。
        /// 实际降幅用「调用前后差值」计算，供 HUD 提示真实生效量。
        /// </summary>
        private ConsumableUseResult ApplyCorruptionReduction(ItemDefinitionSO item)
        {
            int requested = Mathf.Max(0, item.effectValue);
            if (requested <= 0)
            {
                Debug.Log("[PlayerInventory] 消耗品「" + item.displayName + "」的 ReduceCorruption 数值为 " +
                          item.effectValue + "，视为无效配置（数量已扣除 1 个）。");
                return new ConsumableUseResult(item, item.effectType, 0, 0, false);
            }

            IRunAxesService axes = ResolveRunAxesService();
            if (axes == null)
            {
                Debug.LogWarning("[PlayerInventory] 消耗品「" + item.displayName +
                                 "」需要 IRunAxesService，但场景内未找到 RunAxesController，腐化未变化（数量已扣除 1 个）。");
                return new ConsumableUseResult(item, item.effectType, requested, 0, false);
            }

            int before = axes.Corruption;
            axes.AddCorruption(-requested);
            int applied = Mathf.Clamp(before - axes.Corruption, 0, requested);

            if (applied <= 0)
            {
                Debug.Log("[PlayerInventory] 消耗品「" + item.displayName + "」未降低腐化：当前 " + before +
                          " 已处于永久腐化基底 " + axes.PermanentCorruptionFloor + "（数量仍已扣除 1 个）。");
            }

            return new ConsumableUseResult(item, item.effectType, requested, applied, applied > 0);
        }

        // ───────────────────────────── 内部 ─────────────────────────────

        /// <summary>Build 目录解析：场景引用优先，其次静态注入（场景未接线时探针 / 测试仍可用）。</summary>
        private BuildCatalogSO ResolveBuildCatalog()
        {
            return buildCatalog != null ? buildCatalog : BuildCatalogSO.Active;
        }

        /// <summary>
        /// 双轴服务解析：测试注入 &gt; 检视器引用 &gt; <see cref="RunAxesController.Active"/> &gt; 场景内任意实现。
        /// 最后一档只在未走正常初始化流程的测试 / 探针场景里兜底，正常战斗场景命中 Active。
        /// </summary>
        private IRunAxesService ResolveRunAxesService()
        {
            if (_injectedRunAxes != null)
            {
                return _injectedRunAxes;
            }

            if (runAxes != null)
            {
                return runAxes;
            }

            if (RunAxesController.Active != null)
            {
                return RunAxesController.Active;
            }

            MonoBehaviour[] behaviours = FindObjectsOfType<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                IRunAxesService candidate = behaviours[i] as IRunAxesService;
                if (candidate != null)
                {
                    return candidate;
                }
            }

            return null;
        }

        private void EnsureInventory()
        {
            if (_inventory != null)
            {
                return;
            }

            if (config == null)
            {
                // 预制体允许留空：默认配置直接取 InventoryConfigSO 的字段默认值。
                config = ScriptableObject.CreateInstance<InventoryConfigSO>();
                config.name = "InventoryConfig（运行时默认）";
                _runtimeConfigCreated = true;

                if (!_fallbackConfigLogged)
                {
                    _fallbackConfigLogged = true;
                    Debug.Log("[PlayerInventory] 未指定 InventoryConfigSO，已使用运行时默认背包配置（11 格主包 / 2 安全格 / 1 随身槽 / 70% 负重线 / 0.85 倍速）。");
                }
            }

            _inventory = new InventoryModel(config);
            _inventory.OnInventoryChanged += HandleInventoryChanged;
            _inventory.OnOverweightChanged += HandleOverweightChanged;
            RegisterActive(this);
        }

        private void HandleInventoryChanged()
        {
            InventoryChanged?.Invoke();
        }

        private void HandleOverweightChanged(bool isOverweight)
        {
            OverweightChanged?.Invoke(isOverweight);
        }
    }
}
