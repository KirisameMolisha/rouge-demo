using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Navigation
{
    /// <summary>
    /// 2D 网格寻路契约。所有坐标均为世界坐标（Unity 单位，米）。
    /// 角色（敌人 AI、玩家自动寻路等）只依赖该接口，便于替换实现或在测试中使用假寻路器。
    /// </summary>
    public interface IPathfinder2D
    {
        /// <summary>
        /// 计算从 <paramref name="worldStart"/> 到 <paramref name="worldGoal"/> 的路径。
        /// 成功时先清空 <paramref name="outWaypoints"/>，再写入航点：
        /// 不含起点，最后一点为目标格附近的可走格中心；失败时同样会清空该列表并返回 false。
        /// </summary>
        /// <returns>找到路径返回 true；起点/终点不可达、吸附失败或地图未就绪返回 false。</returns>
        bool TryFindPath(Vector2 worldStart, Vector2 worldGoal, List<Vector2> outWaypoints);

        /// <summary>世界坐标处是否位于可行走格内（包含地图边界判断）。</summary>
        bool IsWalkable(Vector2 worldPos);
    }
}
