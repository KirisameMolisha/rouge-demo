using System;
using UnityEngine;

namespace Rouge.Battle.Navigation
{
    /// <summary>
    /// 2D 网格导航地图：把世界边界按 <see cref="cellSize"/> 离散为方格，
    /// 通过 <see cref="obstacleMask"/> 上的 Collider2D 采样可行走性。
    ///
    /// 采样两层数据：
    /// <list type="bullet">
    /// <item>基础层（<see cref="_baseWalkable"/>）：由静态墙体（含 TilemapCollider2D）烘焙；
    /// 动态门开关后可对门所在 <see cref="Bounds"/> 调用 <see cref="RefreshBounds"/> 局部重采样。</item>
    /// <item>动态阻挡层（<see cref="_dynamicBlocked"/>）：脚本可显式标记某片区域不可走
    /// （如没有物理碰撞体、纯逻辑开合的门），<see cref="RefreshBounds"/> 不会清除该层。</item>
    /// </list>
    ///
    /// 索引约定：<c>index = y * Width + x</c>，x 对应世界 X，y 对应世界 Y；
    /// 格 (x, y) 的世界中心由 <see cref="CellToWorld"/> 给出。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GridNavMap : MonoBehaviour
    {
        private const float MinCellSize = 0.05f;

        private static readonly Color BoundsGizmoColor = new Color(0.2f, 0.9f, 1f, 0.6f);
        private static readonly Color BlockedGizmoColor = new Color(1f, 0.25f, 0.2f, 0.35f);

        [Header("网格边界")]
        [Tooltip("世界坐标下的导航范围（z 分量不参与计算）；建议覆盖整张战斗地图。")]
        [SerializeField] private Bounds worldBounds = new Bounds(Vector3.zero, new Vector3(20f, 20f, 0f));

        [Header("采样参数")]
        [Tooltip("单格边长（米），默认 0.5。")]
        [SerializeField] private float cellSize = 0.5f;

        [Tooltip("参与烘焙的障碍层：静态墙体（包括 TilemapCollider2D）与动态门的碰撞体都应放在这些层。")]
        [SerializeField] private LayerMask obstacleMask = 1 << 0;

        [Tooltip("角色半径（米），用于圆形间隙检测，避免贴墙过近的格子被判定为可走。")]
        [SerializeField] private float agentRadius = 0.22f;

        [Tooltip("Awake 时若已配置有效边界则自动烘焙一次。")]
        [SerializeField] private bool autoRebuildOnAwake = true;

        private bool[] _baseWalkable;
        private bool[] _walkable;
        private bool[] _dynamicBlocked;
        private int _width;
        private int _height;
        private int _bufferWidth = -1;
        private int _bufferHeight = -1;
        private bool _usesInjectedGrid;

        /// <summary>当前场景注册的导航地图；由 Awake/OnEnable 注册，OnDisable/OnDestroy 注销自身。</summary>
        public static GridNavMap Active { get; private set; }

        /// <summary>导航范围的世界包围盒（只读拷贝）。</summary>
        public Bounds WorldBounds => worldBounds;

        /// <summary>单格边长（米）。</summary>
        public float CellSize => cellSize;

        /// <summary>角色半径（米）。</summary>
        public float AgentRadius => agentRadius;

        /// <summary>参与烘焙的障碍层。</summary>
        public LayerMask ObstacleMask => obstacleMask;

        /// <summary>网格宽度（X 方向格数）。</summary>
        public int Width => _width;

        /// <summary>网格高度（Y 方向格数）。</summary>
        public int Height => _height;

        /// <summary>网格总格数。</summary>
        public int CellCount => _width * _height;

        /// <summary>可行走性版本号；每次重建/局部刷新/动态阻挡变化时自增，可用于诊断或缓存失效。</summary>
        public int Version { get; private set; }

        /// <summary>网格是否已烘焙且尺寸有效。</summary>
        public bool IsReady => _walkable != null && _width > 0 && _height > 0 && _walkable.Length == _width * _height;

        private void Awake()
        {
            Active = this;
            if (autoRebuildOnAwake && HasValidBounds())
            {
                RebuildGrid();
            }
        }

        private void OnEnable()
        {
            Active = this;
        }

        private void OnDisable()
        {
            if (Active == this)
            {
                Active = null;
            }
        }

        private void OnDestroy()
        {
            if (Active == this)
            {
                Active = null;
            }
        }

        /// <summary>
        /// 全量烘焙：按 <see cref="worldBounds"/> 与 <see cref="cellSize"/> 重建网格，
        /// 并对每个格子用 <see cref="agentRadius"/> 做圆形间隙检测 + 整格盒检测。
        /// 若当前处于 <see cref="InitializeGridForTests"/> 注入模式，则只重新组合注入的静态网格与动态阻挡层。
        /// </summary>
        public void RebuildGrid()
        {
            if (!HasValidBounds())
            {
                _walkable = null;
                return;
            }

            cellSize = Mathf.Max(MinCellSize, cellSize);

            if (!_usesInjectedGrid)
            {
                _width = Mathf.Max(1, Mathf.CeilToInt(worldBounds.size.x / cellSize));
                _height = Mathf.Max(1, Mathf.CeilToInt(worldBounds.size.y / cellSize));
                EnsureBuffers(_width, _height);

                // 门/墙的碰撞体可能在本帧刚启用或移动过，先同步 Transform 再查询。
                Physics2D.SyncTransforms();
                for (int y = 0; y < _height; y++)
                {
                    for (int x = 0; x < _width; x++)
                    {
                        _baseWalkable[y * _width + x] = SampleCellWalkable(CellToWorld(new Vector2Int(x, y)));
                    }
                }
            }
            else
            {
                EnsureBuffers(_width, _height);
            }

            ComposeWalkable();
            Version++;
        }

        /// <summary>
        /// 局部刷新：重新采样与 <paramref name="region"/> 相交的格子（用于封闭检验点开关门）。
        /// 调用前若刚启用/禁用了碰撞体，本方法内部会先执行 <see cref="Physics2D.SyncTransforms"/>，保证同帧生效。
        /// 注入测试网格模式下不查询物理，只重新组合已有静态层与动态阻挡层。
        /// </summary>
        public void RefreshBounds(Bounds region)
        {
            if (!IsReady)
            {
                RebuildGrid();
                return;
            }

            if (!TryGetCellRange(region, out int minX, out int minY, out int maxX, out int maxY))
            {
                return;
            }

            if (!_usesInjectedGrid)
            {
                Physics2D.SyncTransforms();
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        int index = y * _width + x;
                        _baseWalkable[index] = SampleCellWalkable(CellToWorld(new Vector2Int(x, y)));
                    }
                }
            }

            ComposeRange(minX, minY, maxX, maxY);
            Version++;
        }

        /// <summary>
        /// 把与 <paramref name="region"/> 相交的所有格子设为动态阻挡/解除动态阻挡。
        /// 动态阻挡优先于基础层：即使基础层可走，被标记后也不可走；<see cref="RefreshBounds"/> 不会清除它。
        /// 适用于纯逻辑开合门，或给 EditMode 测试模拟关门。
        /// </summary>
        public void SetDynamicBlocked(Bounds region, bool blocked)
        {
            if (!IsReady)
            {
                return;
            }

            if (!TryGetCellRange(region, out int minX, out int minY, out int maxX, out int maxY))
            {
                return;
            }

            SetDynamicBlockedRange(minX, minY, maxX, maxY, blocked);
        }

        /// <summary>把单个格子设为动态阻挡/解除动态阻挡。</summary>
        public void SetDynamicBlocked(int cellX, int cellY, bool blocked)
        {
            if (!IsReady || !IsCellInBounds(cellX, cellY))
            {
                return;
            }

            SetDynamicBlockedRange(cellX, cellY, cellX, cellY, blocked);
        }

        /// <summary>清除全部动态阻挡（不会改变静态墙体烘焙结果）。</summary>
        public void ClearDynamicBlockers()
        {
            if (!IsReady)
            {
                return;
            }

            Array.Clear(_dynamicBlocked, 0, _dynamicBlocked.Length);
            ComposeWalkable();
            Version++;
        }

        /// <summary>世界坐标 → 格子坐标（可能越界，调用方需自行判断）。</summary>
        public Vector2Int WorldToCell(Vector2 worldPos)
        {
            float inverse = cellSize > 0f ? 1f / cellSize : 0f;
            return new Vector2Int(
                Mathf.FloorToInt((worldPos.x - worldBounds.min.x) * inverse),
                Mathf.FloorToInt((worldPos.y - worldBounds.min.y) * inverse));
        }

        /// <summary>格子坐标 → 该格中心的世界坐标。</summary>
        public Vector2 CellToWorld(Vector2Int cell)
        {
            return new Vector2(
                worldBounds.min.x + (cell.x + 0.5f) * cellSize,
                worldBounds.min.y + (cell.y + 0.5f) * cellSize);
        }

        /// <summary>格子是否在地图范围内且当前可行走。</summary>
        public bool IsCellWalkable(int x, int y)
        {
            if (!IsReady || x < 0 || y < 0 || x >= _width || y >= _height)
            {
                return false;
            }

            return _walkable[y * _width + x];
        }

        /// <summary>世界坐标是否位于可行走格内（地图外返回 false）。</summary>
        public bool IsWalkable(Vector2 worldPos)
        {
            if (!IsReady)
            {
                return false;
            }

            Vector2Int cell = WorldToCell(worldPos);
            return IsCellWalkable(cell.x, cell.y);
        }

        /// <summary>
        /// 以 <paramref name="origin"/> 为中心、最多 <paramref name="maxRadius"/> 格（切比雪夫距离）搜索最近的可走格。
        /// 用于起点/终点落在墙内时的吸附；返回按实际距离平方最小、同距离取扫描序第一个的格子。
        /// </summary>
        public bool TryFindNearestWalkableCell(Vector2Int origin, int maxRadius, out Vector2Int result)
        {
            result = origin;
            if (!IsReady)
            {
                return false;
            }

            maxRadius = Mathf.Max(0, maxRadius);
            bool found = false;
            float bestDistanceSqr = float.MaxValue;

            for (int radius = 0; radius <= maxRadius; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius)
                        {
                            continue;
                        }

                        int x = origin.x + dx;
                        int y = origin.y + dy;
                        if (!IsCellWalkable(x, y))
                        {
                            continue;
                        }

                        float distanceSqr = dx * dx + dy * dy;
                        if (distanceSqr < bestDistanceSqr)
                        {
                            bestDistanceSqr = distanceSqr;
                            result = new Vector2Int(x, y);
                            found = true;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// 编程式初始化（供 EditMode 单元测试或运行时程序化生成地图使用）：
        /// 直接注入 <paramref name="walkableGrid"/>（索引 [x, y]，true 为可走），不依赖物理场景。
        /// 之后 <see cref="RebuildGrid"/> / <see cref="RefreshBounds"/> 都不会再查询物理；
        /// 动态门开合请使用 <see cref="SetDynamicBlocked(Bounds, bool)"/>。
        /// </summary>
        /// <param name="bounds">网格覆盖的世界范围。</param>
        /// <param name="gridCellSize">单格边长（米）。</param>
        /// <param name="walkableGrid">静态可行走矩阵，索引 [x, y]。</param>
        public void InitializeGridForTests(Bounds bounds, float gridCellSize, bool[,] walkableGrid)
        {
            if (walkableGrid == null)
            {
                throw new ArgumentNullException(nameof(walkableGrid));
            }

            int width = walkableGrid.GetLength(0);
            int height = walkableGrid.GetLength(1);
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentException("可行走矩阵至少需要 1×1。", nameof(walkableGrid));
            }

            worldBounds = bounds;
            cellSize = Mathf.Max(MinCellSize, gridCellSize);
            _width = width;
            _height = height;
            _usesInjectedGrid = true;
            _bufferWidth = -1;
            _bufferHeight = -1;
            EnsureBuffers(width, height);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    _baseWalkable[y * width + x] = walkableGrid[x, y];
                }
            }

            Array.Clear(_dynamicBlocked, 0, _dynamicBlocked.Length);
            ComposeWalkable();
            Version++;
        }

        private bool HasValidBounds()
        {
            Vector3 size = worldBounds.size;
            return size.x > 0.0001f && size.y > 0.0001f && cellSize > 0.0001f;
        }

        private void EnsureBuffers(int width, int height)
        {
            int count = width * height;
            if (_baseWalkable != null && _bufferWidth == width && _bufferHeight == height)
            {
                return;
            }

            _baseWalkable = new bool[count];
            _dynamicBlocked = new bool[count];
            _walkable = new bool[count];
            _bufferWidth = width;
            _bufferHeight = height;
        }

        /// <summary>单格采样：圆形（角色半径）判间隙 + 内缩盒判整格占用，避免漏检贴边墙体。</summary>
        private bool SampleCellWalkable(Vector2 center)
        {
            float radius = Mathf.Max(0.001f, agentRadius);
            if (Physics2D.OverlapCircle(center, radius, obstacleMask) != null)
            {
                return false;
            }

            // 盒检测略微内缩，避免相邻格共享边界时被误判（Tilemap 墙体边缘正好落在格线上）。
            float boxSize = Mathf.Max(0.01f, cellSize - 0.02f);
            return Physics2D.OverlapBox(center, new Vector2(boxSize, boxSize), 0f, obstacleMask) == null;
        }

        private bool IsCellInBounds(int x, int y)
        {
            return x >= 0 && y >= 0 && x < _width && y < _height;
        }

        private void ComposeWalkable()
        {
            if (_walkable == null)
            {
                return;
            }

            for (int i = 0; i < _walkable.Length; i++)
            {
                _walkable[i] = _baseWalkable[i] && !_dynamicBlocked[i];
            }
        }

        private void ComposeRange(int minX, int minY, int maxX, int maxY)
        {
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int index = y * _width + x;
                    _walkable[index] = _baseWalkable[index] && !_dynamicBlocked[index];
                }
            }
        }

        private void SetDynamicBlockedRange(int minX, int minY, int maxX, int maxY, bool blocked)
        {
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int index = y * _width + x;
                    _dynamicBlocked[index] = blocked;
                    _walkable[index] = _baseWalkable[index] && !blocked;
                }
            }

            Version++;
        }

        /// <summary>
        /// 求与区域相交的格子索引范围（含端点）；区域完全在网格外时返回 false。
        /// 使用半开区间语义：区域上边界正好落在格线上时不会误吞下一格。
        /// </summary>
        private bool TryGetCellRange(Bounds region, out int minX, out int minY, out int maxX, out int maxY)
        {
            float inverse = 1f / cellSize;
            minX = Mathf.FloorToInt((region.min.x - worldBounds.min.x) * inverse);
            minY = Mathf.FloorToInt((region.min.y - worldBounds.min.y) * inverse);
            maxX = Mathf.FloorToInt((region.max.x - worldBounds.min.x) * inverse - 0.0001f);
            maxY = Mathf.FloorToInt((region.max.y - worldBounds.min.y) * inverse - 0.0001f);

            // 宽度/高度可忽略的区域（退化包围盒）至少包含 min 所在的一格。
            if (maxX < minX)
            {
                maxX = minX;
            }

            if (maxY < minY)
            {
                maxY = minY;
            }

            minX = Mathf.Max(0, minX);
            minY = Mathf.Max(0, minY);
            maxX = Mathf.Min(_width - 1, maxX);
            maxY = Mathf.Min(_height - 1, maxY);

            return maxX >= minX && maxY >= minY;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = BoundsGizmoColor;
            Gizmos.DrawWireCube(worldBounds.center, worldBounds.size);

            if (_walkable == null || _width * _height > 4096)
            {
                return;
            }

            Vector3 size = new Vector3(cellSize * 0.9f, cellSize * 0.9f, 0f);
            Gizmos.color = BlockedGizmoColor;
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    if (_walkable[y * _width + x])
                    {
                        continue;
                    }

                    Vector2 center = CellToWorld(new Vector2Int(x, y));
                    Gizmos.DrawCube(new Vector3(center.x, center.y, 0f), size);
                }
            }
        }
    }
}
