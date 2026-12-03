using UnityEngine;
using UnityEngine.Tilemaps;

namespace Rouge.Battle.Map
{
    /// <summary>
    /// Marshland 地面 / 墙体 / 装饰瓦片集合。
    /// 场景构建器从这里取变体数组做确定性随机铺装，避免把几十个瓦片资产路径散落在代码里。
    /// </summary>
    [CreateAssetMenu(fileName = "MarshlandTileSet", menuName = "Rouge/Map/Marshland Tile Set")]
    public sealed class MarshlandTileSetSO : ScriptableObject
    {
        [Header("A 区：安全草地")]
        public TileBase[] safeGround;

        [Header("B 区：污染沼泽")]
        public TileBase[] pollutedGround;

        [Header("A/B 过渡：暗泥")]
        public TileBase[] mudGround;

        [Header("小径：苔藓砖")]
        public TileBase[] pathMoss;

        [Header("墙体：石砌")]
        public TileBase[] wallStone;

        [Header("墙体：红砖（检验点）")]
        public TileBase[] wallBrick;

        [Header("地面装饰（无碰撞）")]
        public TileBase[] decor;

        public bool IsValid
        {
            get
            {
                return safeGround != null && safeGround.Length > 0
                    && pollutedGround != null && pollutedGround.Length > 0
                    && wallStone != null && wallStone.Length > 0;
            }
        }
    }
}
