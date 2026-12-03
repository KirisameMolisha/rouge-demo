using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Map
{
    /// <summary>地图区域。用于把同一份布局数据按 A 区 / B 区 / 检验点房分组，方便后续按区域做密度或风格调整。</summary>
    public enum MapRegion
    {
        OuterSafe = 0,
        Polluted = 1,
        Checkpoint = 2,
    }

    /// <summary>
    /// Marshland 战斗地图的树木与装饰物布局（数据驱动）。
    /// 场景构建器只负责按本资产实例化预制体，不再硬编码任何树的坐标；
    /// 美术与关卡同学可以直接在 Inspector 中微调位置 / 缩放 / 翻转。
    /// </summary>
    [CreateAssetMenu(fileName = "MapPropLayout", menuName = "Rouge/Map/Marshland Prop Layout")]
    public sealed class MapPropLayoutSO : ScriptableObject
    {
        [Serializable]
        public sealed class TreeEntry
        {
            [Tooltip("稳定 ID，用于日志与排查")]
            public string id;

            [Tooltip("树预制体（含 SpriteRenderer / YSort / 树干底座碰撞）")]
            public GameObject prefab;

            [Tooltip("树根（树干底部）世界坐标")]
            public Vector2 position;

            public MapRegion region;

            [Min(0.1f)] public float scale = 1f;
            public bool flipX;

            [Tooltip("排序微调：在同 Y 时让某些树更靠前/后")]
            public int sortingOrderBias;
        }

        [Serializable]
        public sealed class PropEntry
        {
            [Tooltip("稳定 ID，用于日志与排查")]
            public string id;

            [Tooltip("装饰预制体（默认无碰撞，只参与 Y 排序）")]
            public GameObject prefab;

            [Tooltip("装饰物底部中心世界坐标")]
            public Vector2 position;

            public MapRegion region;

            [Min(0.1f)] public float scale = 1f;
            public bool flipX;

            [Tooltip("排序微调：用于压在草地上的小花/碎石等扁平装饰")]
            public int sortingOrderBias;
        }

        [Header("树木（阻挡）")]
        public List<TreeEntry> trees = new List<TreeEntry>();

        [Header("装饰物（不阻挡）")]
        public List<PropEntry> props = new List<PropEntry>();

        /// <summary>统计用：树数量。</summary>
        public int TreeCount => trees == null ? 0 : trees.Count;

        /// <summary>统计用：装饰数量。</summary>
        public int PropCount => props == null ? 0 : props.Count;
    }
}
