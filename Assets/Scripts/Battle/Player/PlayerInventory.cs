using System;
using UnityEngine;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Core.Data;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// ▸ 模块：PlayerInventory（玩家背包与拾取收集器）
    ///   是什么：持有 <see cref="InventoryModel"/>，对 UI 暴露数据与事件，对搜刮系统实现 <see cref="ILootCollector"/>。
    ///   为什么单独拆：背包本体是纯 C# 数据（InventoryModel），本组件只做「Unity 收集器适配 + 消耗品结算」，
    ///                与 JoannaPlayer 的状态机解耦，T4 的背包 / 双栏 UI 可以只依赖本组件而不碰状态机。
    ///   兜底：InventoryConfigSO 允许在预制体上留空；留空时运行时创建内存默认配置（6 格主包 / 2 安全格 /
    ///         1 随身槽 / 负重上限 10 / 70% 总重量降速线 / 0.85 倍速），避免空引用与读配置失败。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerInventory : MonoBehaviour, ILootCollector
    {
        [Header("引用（留空则自动 GetComponent / 运行时兜底）")]
        [Tooltip("背包配置；留空时运行时创建默认配置（仅内存实例，不落盘）。")]
        [SerializeField] private InventoryConfigSO config;
        [SerializeField] private Health health;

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

        /// <summary>随身槽消耗品被成功使用（数量已扣除，效果已结算）。</summary>
        public event Action<ItemDefinitionSO> ConsumableUsed;

        private void Awake()
        {
            if (health == null)
            {
                health = GetComponent<Health>();
            }

            EnsureInventory();
        }

        private void OnDestroy()
        {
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
        /// 供容器 / 尸体 / 地面掉落调用：尽量收下 count 个，返回实际收下的数量。
        /// 包满或总重量达负重上限 100% 时不自动替换（GDD 3.1）：收不下的部分由调用方保留在原处。
        /// </summary>
        public int TryCollect(ItemDefinitionSO item, int count)
        {
            if (item == null || count <= 0)
            {
                return 0;
            }

            EnsureInventory();

            int remaining;
            _inventory.TryAddItem(item, count, out remaining);
            int collected = Mathf.Clamp(count - remaining, 0, count);
            if (collected > 0)
            {
                ItemCollected?.Invoke(item);
            }

            return collected;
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
            bool used = _inventory.TryUseQuickSlot(item =>
            {
                usedItem = item;
                ApplyConsumableEffect(item);
            });

            if (used && usedItem != null)
            {
                ConsumableUsed?.Invoke(usedItem);
            }

            return used;
        }

        /// <summary>
        /// 结算一个消耗品效果。目前只正式实现 HealHp；其余类型为占位（Placeholder）安全处理，
        /// 只记录日志不抛异常，等后续系统（腐化 / 理智 / 撬锁 / 烟雾弹）落地后再替换。
        /// </summary>
        public void ApplyConsumableEffect(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return;
            }

            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                {
                    int healAmount = Mathf.RoundToInt(item.HealAmount);
                    if (health != null && healAmount > 0)
                    {
                        health.Heal(healAmount);
                    }

                    break;
                }

                case ConsumableEffectType.None:
                    Debug.Log("[PlayerInventory] 消耗品「" + item.displayName + "」的 effectType 为 None，仅扣除数量、无实际效果。");
                    break;

                default:
                    Debug.Log("[Placeholder] 消耗品「" + item.displayName + "」的效果 " + item.effectType +
                              " 尚未实现，已安全忽略（数量已按使用规则扣除 1 个）。");
                    break;
            }
        }

        // ───────────────────────────── 内部 ─────────────────────────────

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
                    Debug.Log("[PlayerInventory] 未指定 InventoryConfigSO，已使用运行时默认背包配置（6 格主包 / 2 安全格 / 1 随身槽 / 70% 负重线 / 0.85 倍速）。");
                }
            }

            _inventory = new InventoryModel(config);
            _inventory.OnInventoryChanged += HandleInventoryChanged;
            _inventory.OnOverweightChanged += HandleOverweightChanged;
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
