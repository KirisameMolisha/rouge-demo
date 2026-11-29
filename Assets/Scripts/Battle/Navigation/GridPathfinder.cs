using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Navigation
{
    /// <summary>
    /// 网格 A* 寻路核心（纯 C#，不依赖场景，可被 EditMode 测试直接实例化）。
    ///
    /// 特性：
    /// - 4 向 / 8 向可配置；8 向时禁止斜穿墙角（对角移动要求两个相邻正交格都可走）。
    /// - 复用评分数组、访问版本号数组、路径列表与二叉堆，稳定后单次寻路不产生新分配。
    /// - 起点/终点不可走时按 <see cref="MaxSnapRadius"/> 做最近可走格吸附。
    /// - 默认对航点做视线（Line-of-Sight）抽稀；4 向模式下只合并同轴线段，避免平滑出斜向移动。
    /// </summary>
    public sealed class GridPathfinderCore : IPathfinder2D
    {
        private const float Sqrt2 = 1.41421356f;

        private const byte StateNone = 0;
        private const byte StateOpen = 1;
        private const byte StateClosed = 2;

        // 前 4 个为正交方向，后 4 个为对角方向。
        private static readonly int[] NeighborOffsetX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] NeighborOffsetY = { 0, 0, 1, -1, 1, -1, 1, -1 };

        private readonly List<int> _openHeap = new List<int>(64);
        private readonly List<int> _pathCells = new List<int>(64);

        private GridNavMap _map;
        private float[] _gScore;
        private float[] _hScore;
        private float[] _fScore;
        private int[] _cameFrom;
        private int[] _visitVersion;
        private byte[] _state;
        private int _bufferCount;
        private int _queryVersion;

        public GridPathfinderCore(GridNavMap map, bool allowDiagonal = true, int maxSnapRadius = 4, bool smoothPath = true)
        {
            _map = map;
            AllowDiagonal = allowDiagonal;
            MaxSnapRadius = Mathf.Max(0, maxSnapRadius);
            SmoothPath = smoothPath;
        }

        /// <summary>绑定的地图；为空时每次查询回退到 <see cref="GridNavMap.Active"/>。</summary>
        public GridNavMap Map
        {
            get => _map;
            set => _map = value;
        }

        /// <summary>是否允许对角移动（8 向）。</summary>
        public bool AllowDiagonal { get; set; }

        /// <summary>起点/终点不可走时的最大吸附半径（格，切比雪夫距离）。</summary>
        public int MaxSnapRadius { get; set; }

        /// <summary>是否对输出航点做视线抽稀。</summary>
        public bool SmoothPath { get; set; }

        /// <summary>最近一次查询扩展的节点数（诊断用）。</summary>
        public int LastExpandedNodes { get; private set; }

        /// <inheritdoc />
        public bool TryFindPath(Vector2 worldStart, Vector2 worldGoal, List<Vector2> outWaypoints)
        {
            if (outWaypoints == null)
            {
                throw new ArgumentNullException(nameof(outWaypoints));
            }

            outWaypoints.Clear();
            LastExpandedNodes = 0;

            GridNavMap map = _map != null ? _map : GridNavMap.Active;
            if (map == null || !map.IsReady)
            {
                return false;
            }

            int width = map.Width;
            int height = map.Height;
            EnsureBuffers(width * height);

            Vector2Int startCell = map.WorldToCell(worldStart);
            Vector2Int goalCell = map.WorldToCell(worldGoal);

            if (!map.IsCellWalkable(startCell.x, startCell.y))
            {
                if (!map.TryFindNearestWalkableCell(startCell, MaxSnapRadius, out startCell))
                {
                    return false;
                }
            }

            if (!map.IsCellWalkable(goalCell.x, goalCell.y))
            {
                if (!map.TryFindNearestWalkableCell(goalCell, MaxSnapRadius, out goalCell))
                {
                    return false;
                }
            }

            if (startCell == goalCell)
            {
                // 已经在目标格内，无需移动。
                return true;
            }

            BeginQuery();

            int startIndex = startCell.y * width + startCell.x;
            int goalIndex = goalCell.y * width + goalCell.x;

            EnsureVisited(startIndex);
            _gScore[startIndex] = 0f;
            _hScore[startIndex] = Heuristic(startCell.x, startCell.y, goalCell.x, goalCell.y);
            _fScore[startIndex] = _hScore[startIndex];
            _cameFrom[startIndex] = -1;
            _state[startIndex] = StateOpen;
            _openHeap.Clear();
            Push(startIndex);

            bool found = false;
            while (_openHeap.Count > 0)
            {
                int current = Pop();
                if (_state[current] == StateClosed)
                {
                    // 同一个格子因评分下降被重复入堆，旧条目直接丢弃。
                    continue;
                }

                if (current == goalIndex)
                {
                    found = true;
                    break;
                }

                _state[current] = StateClosed;
                LastExpandedNodes++;

                int currentX = current % width;
                int currentY = current / width;
                int neighborCount = AllowDiagonal ? 8 : 4;

                for (int n = 0; n < neighborCount; n++)
                {
                    int nextX = currentX + NeighborOffsetX[n];
                    int nextY = currentY + NeighborOffsetY[n];
                    if (nextX < 0 || nextY < 0 || nextX >= width || nextY >= height)
                    {
                        continue;
                    }

                    if (!map.IsCellWalkable(nextX, nextY))
                    {
                        continue;
                    }

                    bool diagonal = n >= 4;
                    if (diagonal)
                    {
                        // 禁止斜穿墙角：两侧正交格都必须可走。
                        if (!map.IsCellWalkable(currentX + NeighborOffsetX[n], currentY) ||
                            !map.IsCellWalkable(currentX, currentY + NeighborOffsetY[n]))
                        {
                            continue;
                        }
                    }

                    int nextIndex = nextY * width + nextX;
                    EnsureVisited(nextIndex);
                    if (_state[nextIndex] == StateClosed)
                    {
                        continue;
                    }

                    float tentativeG = _gScore[current] + (diagonal ? Sqrt2 : 1f);
                    if (tentativeG >= _gScore[nextIndex])
                    {
                        continue;
                    }

                    _cameFrom[nextIndex] = current;
                    _gScore[nextIndex] = tentativeG;
                    _hScore[nextIndex] = Heuristic(nextX, nextY, goalCell.x, goalCell.y);
                    _fScore[nextIndex] = tentativeG + _hScore[nextIndex];
                    _state[nextIndex] = StateOpen;
                    Push(nextIndex);
                }
            }

            if (!found)
            {
                return false;
            }

            if (!ReconstructPath(startIndex, goalIndex))
            {
                return false;
            }

            EmitWaypoints(map, width, outWaypoints);
            return true;
        }

        /// <inheritdoc />
        public bool IsWalkable(Vector2 worldPos)
        {
            GridNavMap map = _map != null ? _map : GridNavMap.Active;
            return map != null && map.IsWalkable(worldPos);
        }

        private void BeginQuery()
        {
            _queryVersion++;
            if (_queryVersion <= 0)
            {
                // int 溢出后重置版本数组，避免旧访问标记误判。
                Array.Clear(_visitVersion, 0, _visitVersion.Length);
                _queryVersion = 1;
            }
        }

        /// <summary>首次访问时惰性初始化评分（用版本号代替每次清空数组）。</summary>
        private void EnsureVisited(int index)
        {
            if (_visitVersion[index] == _queryVersion)
            {
                return;
            }

            _visitVersion[index] = _queryVersion;
            _state[index] = StateNone;
            _gScore[index] = float.PositiveInfinity;
            _hScore[index] = 0f;
            _fScore[index] = float.PositiveInfinity;
            _cameFrom[index] = -1;
        }

        private float Heuristic(int x, int y, int goalX, int goalY)
        {
            float dx = Mathf.Abs(x - goalX);
            float dy = Mathf.Abs(y - goalY);
            if (!AllowDiagonal)
            {
                return dx + dy;
            }

            // 八方向 octile 距离：正交代价 1，对角代价 √2。
            return dx + dy + (Sqrt2 - 2f) * Mathf.Min(dx, dy);
        }

        private void EnsureBuffers(int count)
        {
            if (_bufferCount == count)
            {
                return;
            }

            _bufferCount = count;
            _gScore = new float[count];
            _hScore = new float[count];
            _fScore = new float[count];
            _cameFrom = new int[count];
            _visitVersion = new int[count];
            _state = new byte[count];
            _queryVersion = 0;
            _openHeap.Clear();
        }

        /// <summary>从目标回溯到起点，结果按「目标 → 起点」存入 <see cref="_pathCells"/>。</summary>
        private bool ReconstructPath(int startIndex, int goalIndex)
        {
            _pathCells.Clear();
            int current = goalIndex;
            while (current != -1)
            {
                _pathCells.Add(current);
                if (current == startIndex)
                {
                    return true;
                }

                current = _cameFrom[current];
            }

            _pathCells.Clear();
            return false;
        }

        private void EmitWaypoints(GridNavMap map, int width, List<Vector2> outWaypoints)
        {
            int count = _pathCells.Count;
            if (count <= 1)
            {
                return;
            }

            if (!SmoothPath)
            {
                // _pathCells 为「目标 → 起点」，倒序输出跳过起点。
                for (int i = count - 2; i >= 0; i--)
                {
                    outWaypoints.Add(map.CellToWorld(IndexToCell(_pathCells[i], width)));
                }

                return;
            }

            int anchor = count - 1; // 当前已确认的锚点（起点一侧）
            while (anchor > 0)
            {
                int bestProbe = anchor - 1;
                for (int probe = 0; probe < anchor; probe++)
                {
                    Vector2Int from = IndexToCell(_pathCells[anchor], width);
                    Vector2Int to = IndexToCell(_pathCells[probe], width);
                    if (HasLineOfSight(map, from.x, from.y, to.x, to.y))
                    {
                        bestProbe = probe;
                        break;
                    }
                }

                Vector2Int waypointCell = IndexToCell(_pathCells[bestProbe], width);
                outWaypoints.Add(map.CellToWorld(waypointCell));
                anchor = bestProbe;
            }
        }

        /// <summary>
        /// 网格视线检测：Bresenham 步进逐格检查可走性；对角步要求两个相邻正交格可走。
        /// 4 向模式下仅允许同轴视线，保证平滑后的航点段仍是正交移动。
        /// </summary>
        private bool HasLineOfSight(GridNavMap map, int x0, int y0, int x1, int y1)
        {
            int deltaX = Mathf.Abs(x1 - x0);
            int deltaY = Mathf.Abs(y1 - y0);
            if (!AllowDiagonal && deltaX != 0 && deltaY != 0)
            {
                return false;
            }

            int stepX = x0 < x1 ? 1 : -1;
            int stepY = y0 < y1 ? 1 : -1;
            int x = x0;
            int y = y0;
            int error = deltaX - deltaY;

            while (true)
            {
                if (!map.IsCellWalkable(x, y))
                {
                    return false;
                }

                if (x == x1 && y == y1)
                {
                    return true;
                }

                int doubleError = error * 2;
                bool movedX = false;
                bool movedY = false;
                if (doubleError > -deltaY)
                {
                    error -= deltaY;
                    x += stepX;
                    movedX = true;
                }

                if (doubleError < deltaX)
                {
                    error += deltaX;
                    y += stepY;
                    movedY = true;
                }

                if (movedX && movedY)
                {
                    // 检查刚跨过的墙角两侧（用 step 反推旧坐标）。
                    if (!map.IsCellWalkable(x, y - stepY) || !map.IsCellWalkable(x - stepX, y))
                    {
                        return false;
                    }
                }
            }
        }

        private static Vector2Int IndexToCell(int index, int width)
        {
            return new Vector2Int(index % width, index / width);
        }

        private void Push(int cell)
        {
            _openHeap.Add(cell);
            int index = _openHeap.Count - 1;
            while (index > 0)
            {
                int parent = (index - 1) >> 1;
                if (!Less(_openHeap[index], _openHeap[parent]))
                {
                    break;
                }

                SwapHeap(index, parent);
                index = parent;
            }
        }

        private int Pop()
        {
            int result = _openHeap[0];
            int lastIndex = _openHeap.Count - 1;
            _openHeap[0] = _openHeap[lastIndex];
            _openHeap.RemoveAt(lastIndex);

            int index = 0;
            while (true)
            {
                int left = index * 2 + 1;
                int right = left + 1;
                int smallest = index;

                if (left < _openHeap.Count && Less(_openHeap[left], _openHeap[smallest]))
                {
                    smallest = left;
                }

                if (right < _openHeap.Count && Less(_openHeap[right], _openHeap[smallest]))
                {
                    smallest = right;
                }

                if (smallest == index)
                {
                    break;
                }

                SwapHeap(index, smallest);
                index = smallest;
            }

            return result;
        }

        private bool Less(int a, int b)
        {
            if (_fScore[a] < _fScore[b])
            {
                return true;
            }

            if (_fScore[a] > _fScore[b])
            {
                return false;
            }

            if (_hScore[a] < _hScore[b])
            {
                return true;
            }

            if (_hScore[a] > _hScore[b])
            {
                return false;
            }

            return a < b;
        }

        private void SwapHeap(int a, int b)
        {
            int temp = _openHeap[a];
            _openHeap[a] = _openHeap[b];
            _openHeap[b] = temp;
        }
    }

    /// <summary>
    /// 场景组件封装：为敌人 AI / 玩家自动寻路提供 <see cref="IPathfinder2D"/>。
    /// 实际计算委托给 <see cref="GridPathfinderCore"/>，组件只负责解析地图引用。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GridPathfinder : MonoBehaviour, IPathfinder2D
    {
        [Header("地图")]
        [Tooltip("导航地图；留空时回退到场景中的 GridNavMap.Active。")]
        [SerializeField] private GridNavMap navMap;

        [Header("寻路参数")]
        [Tooltip("允许 8 向移动（关闭则仅 4 向）。")]
        [SerializeField] private bool allowDiagonal = true;

        [Tooltip("起点/终点不可走时的最大吸附半径（格）。")]
        [SerializeField, Range(0, 8)] private int maxSnapRadius = 4;

        [Tooltip("对输出航点做视线抽稀。")]
        [SerializeField] private bool smoothPath = true;

        private GridPathfinderCore _core;

        /// <summary>延迟创建的纯 C# 寻路核心，便于外部调整参数或做诊断。</summary>
        public GridPathfinderCore Core
        {
            get
            {
                if (_core == null)
                {
                    _core = new GridPathfinderCore(ResolveMap(), allowDiagonal, maxSnapRadius, smoothPath);
                }

                return _core;
            }
        }

        /// <summary>绑定的导航地图；赋值会重建内核。</summary>
        public GridNavMap Map
        {
            get => navMap;
            set
            {
                navMap = value;
                _core = null;
            }
        }

        public bool AllowDiagonal
        {
            get => allowDiagonal;
            set
            {
                allowDiagonal = value;
                if (_core != null)
                {
                    _core.AllowDiagonal = value;
                }
            }
        }

        public int MaxSnapRadius
        {
            get => maxSnapRadius;
            set
            {
                maxSnapRadius = Mathf.Max(0, value);
                if (_core != null)
                {
                    _core.MaxSnapRadius = maxSnapRadius;
                }
            }
        }

        public bool SmoothPath
        {
            get => smoothPath;
            set
            {
                smoothPath = value;
                if (_core != null)
                {
                    _core.SmoothPath = value;
                }
            }
        }

        /// <summary>编程式配置（例如敌人生成时注入共享地图）。</summary>
        public void Configure(GridNavMap map, bool diagonal = true, int snapRadius = 4, bool smooth = true)
        {
            navMap = map;
            allowDiagonal = diagonal;
            maxSnapRadius = Mathf.Max(0, snapRadius);
            smoothPath = smooth;
            _core = new GridPathfinderCore(ResolveMap(), allowDiagonal, maxSnapRadius, smoothPath);
        }

        /// <inheritdoc />
        public bool TryFindPath(Vector2 worldStart, Vector2 worldGoal, List<Vector2> outWaypoints)
        {
            return Core.TryFindPath(worldStart, worldGoal, outWaypoints);
        }

        /// <inheritdoc />
        public bool IsWalkable(Vector2 worldPos)
        {
            return Core.IsWalkable(worldPos);
        }

        private GridNavMap ResolveMap()
        {
            return navMap != null ? navMap : GridNavMap.Active;
        }
    }
}
