using UnityEngine;

namespace Rouge.Core.Data
{
    /// <summary>
    /// 背包全局配置（GDD 3.2 / 5.2 的“落地参数”集中在这里，方便据点扩容后换资产）。
    ///
    /// 默认值即 Demo 基准：主背包 11 格、前 2 格为贴身安全格、1 个随身补给槽、
    /// 角色负重上限 10；主背包 + 随身补给槽的总重量超过上限 70% 时移速降为 85%，
    /// 总重量达到上限 100% 时禁止继续拾取（不自动替换）。
    /// </summary>
    [CreateAssetMenu(fileName = "InventoryConfig", menuName = "Rouge/数据/背包配置")]
    public sealed class InventoryConfigSO : ScriptableObject
    {
        [Header("主背包")]
        [Tooltip("主背包逻辑格位总数（Demo 默认 11；3×3 排版：中栏 2 安全格 + 右栏 9 普通格）。")]
        [Min(1)]
        public int mainCapacity = 11;

        [Tooltip("主背包前 N 格为贴身安全格。快速撤离只保留安全格内的整件物品。")]
        [Min(0)]
        public int safeSlotCount = 2;

        [Header("随身补给槽")]
        [Tooltip("随身补给槽数量（GDD 为 1~2，Demo 默认 1）。当前 InventoryModel 固定实现 1 格，字段预留给后续扩展。")]
        [Min(1)]
        public int quickSlotCount = 1;

        [Header("负重与降速")]
        [Tooltip("角色负重上限。主背包 + 随身补给槽内的物品总重量达到该值时禁止继续拾取。")]
        [Min(0.1f)]
        public float maxWeight = 10f;

        [Tooltip("总重量比例超过该值时触发降速（0.7 = 超过负重上限的 70%）。" +
                 "计重范围为主背包 + 随身补给槽，与占格数无关。")]
        [Range(0f, 1f)]
        public float overweightRatio = 0.7f;

        [Tooltip("超重时的移动速度倍率（0.85 = 移速降低 15%）。")]
        [Range(0.05f, 1f)]
        public float overweightSpeedMultiplier = 0.85f;

        /// <summary>实际主背包容量（至少 1）。</summary>
        public int MainCapacity { get { return Mathf.Max(1, mainCapacity); } }

        /// <summary>实际安全格数量（收敛到 0 ~ MainCapacity）。</summary>
        public int SafeSlotCount { get { return Mathf.Clamp(safeSlotCount, 0, MainCapacity); } }

        /// <summary>配置的随身补给槽数量（当前模型固定只使用 1 格）。</summary>
        public int QuickSlotCount { get { return Mathf.Max(1, quickSlotCount); } }

        /// <summary>实际角色负重上限（至少 0.1）。</summary>
        public float MaxWeight { get { return Mathf.Max(0.1f, maxWeight); } }

        /// <summary>实际超重阈值比例（0~1）。达到该比例即降速，达到 100% 禁止拾取。</summary>
        public float OverweightRatio { get { return Mathf.Clamp01(overweightRatio); } }

        /// <summary>实际超重移速倍率（0.05~1）。</summary>
        public float OverweightSpeedMultiplier
        {
            get { return Mathf.Clamp(overweightSpeedMultiplier, 0.05f, 1f); }
        }

        private void OnValidate()
        {
            mainCapacity = Mathf.Max(1, mainCapacity);
            safeSlotCount = Mathf.Clamp(safeSlotCount, 0, mainCapacity);
            quickSlotCount = Mathf.Max(1, quickSlotCount);
            maxWeight = Mathf.Max(0.1f, maxWeight);
            overweightRatio = Mathf.Clamp01(overweightRatio);
            overweightSpeedMultiplier = Mathf.Clamp(overweightSpeedMultiplier, 0.05f, 1f);
        }
    }
}
