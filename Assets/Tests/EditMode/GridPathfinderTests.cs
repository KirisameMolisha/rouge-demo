using System;
using System.Collections.Generic;
using NUnit.Framework;
using Rouge.Battle.Navigation;
using UnityEngine;

namespace Rouge.Tests
{
    /// <summary>
    /// GridNavMap / GridPathfinderCore 的 EditMode 单元测试。
    ///
    /// 全部用例通过 <see cref="GridNavMap.InitializeGridForTests"/> 注入纯网格，不创建物理碰撞体、
    /// 不依赖场景，覆盖：无障碍直线与斜线平滑、L/U 型墙体绕行、禁止斜穿墙角、
    /// 动态关门阻断与开门恢复、不可达、起终点吸附、4 向模式与坐标换算。
    /// </summary>
    [TestFixture]
    public sealed class GridPathfinderTests
    {
        private const float CellSize = 0.5f;
        private const float Tolerance = 0.0001f;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Vector2> _waypoints = new List<Vector2>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
            _waypoints.Clear();
        }

        // ───────────────────────────── 基础寻路 ─────────────────────────────

        [Test]
        public void TryFindPath_OpenGrid_ReturnsSmoothedStraightPath()
        {
            GridNavMap map = CreateMap(11, 5);
            GridPathfinderCore pathfinder = CreatePathfinder(map);

            Assert.IsTrue(
                pathfinder.TryFindPath(Center(map, 1, 2), Center(map, 9, 2), _waypoints),
                "无障碍直线应能找到路径。");
            Assert.AreEqual(1, _waypoints.Count, "共线路径应被视线抽稀为单个航点。");
            AssertVector(Center(map, 9, 2), _waypoints[0]);
        }

        [Test]
        public void TryFindPath_OpenGrid_DiagonalRoute_IsSmoothed()
        {
            GridNavMap map = CreateMap(9, 7);
            GridPathfinderCore pathfinder = CreatePathfinder(map);

            Assert.IsTrue(
                pathfinder.TryFindPath(Center(map, 1, 1), Center(map, 7, 5), _waypoints),
                "开阔区域的斜向路径应能找到。");
            Assert.AreEqual(1, _waypoints.Count, "无遮挡斜线应被抽稀为单个航点。");
            AssertVector(Center(map, 7, 5), _waypoints[_waypoints.Count - 1]);
        }

        [Test]
        public void TryFindPath_StartEqualsGoal_ReturnsTrueWithoutWaypoints()
        {
            GridNavMap map = CreateMap(5, 5);
            GridPathfinderCore pathfinder = CreatePathfinder(map);

            Assert.IsTrue(
                pathfinder.TryFindPath(Center(map, 2, 2), Center(map, 2, 2) + new Vector2(0.1f, 0f), _waypoints),
                "起终点同格应直接返回成功。");
            Assert.AreEqual(0, _waypoints.Count);
        }

        // ───────────────────────────── 墙体绕行 ─────────────────────────────

        [Test]
        public void TryFindPath_LShapedWall_DetoursAroundCorner()
        {
            // 竖墙 x=3（y 0..5）+ 横墙 y=5（x 3..5）：从右下角无法直接向东，只能翻到 y=6 后再下来。
            GridNavMap map = CreateMap(9, 9, (x, y) =>
            {
                bool vertical = x == 3 && y <= 5;
                bool horizontal = y == 5 && x >= 3 && x <= 5;
                return !vertical && !horizontal;
            });
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            Vector2 start = Center(map, 1, 1);
            Vector2 goal = Center(map, 6, 2);

            Assert.IsTrue(pathfinder.TryFindPath(start, goal, _waypoints), "L 型墙体应能绕行。");
            Assert.Greater(_waypoints.Count, 1, "绕行路径不应只有一个航点。");
            AssertPathIsWalkable(map, start, _waypoints);
            AssertPathReachesAbove(map, start, _waypoints, Center(map, 0, 5).y, "路径必须从 L 型墙体上方绕过。");
        }

        [Test]
        public void TryFindPath_UShapedWall_EscapesThroughTopOpening()
        {
            // U 型墙：左 x=2、右 x=7（y 1..6），底 y=1（x 2..7），顶部留口。
            GridNavMap map = CreateMap(11, 9, (x, y) =>
            {
                bool left = x == 2 && y >= 1 && y <= 6;
                bool right = x == 7 && y >= 1 && y <= 6;
                bool bottom = y == 1 && x >= 2 && x <= 7;
                return !left && !right && !bottom;
            });
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            Vector2 start = Center(map, 4, 3);
            Vector2 goal = Center(map, 9, 3);

            Assert.IsTrue(pathfinder.TryFindPath(start, goal, _waypoints), "U 型墙内部应能从上端出口离开。");
            Assert.Greater(_waypoints.Count, 1);
            AssertPathIsWalkable(map, start, _waypoints);
            AssertPathReachesAbove(map, start, _waypoints, Center(map, 0, 6).y, "路径必须翻过 U 型墙顶部。");
        }

        [Test]
        public void TryFindPath_DiagonalMove_DoesNotCutBlockedCorner()
        {
            // (1,0) 是墙：从 (0,0) 斜向 (1,1) 会切开墙角，必须绕 (0,1)。
            GridNavMap map = CreateMap(5, 5, (x, y) => !(x == 1 && y == 0));
            GridPathfinderCore pathfinder = CreatePathfinder(map);

            Assert.IsTrue(
                pathfinder.TryFindPath(Center(map, 0, 0), Center(map, 1, 1), _waypoints),
                "墙角两侧仍有通路。");
            Assert.AreEqual(2, _waypoints.Count, "应保留拐点 (0,1) 再抵达目标。");
            AssertVector(Center(map, 0, 1), _waypoints[0]);
            AssertVector(Center(map, 1, 1), _waypoints[1]);
        }

        // ───────────────────────────── 动态门 ─────────────────────────────

        [Test]
        public void TryFindPath_DynamicDoor_ClosedBlocksAndOpenRestores()
        {
            // 竖墙 x=4 只留 (4,2) 一个门洞，关门后左右完全不通。
            GridNavMap map = CreateMap(9, 5, (x, y) => x != 4 || y == 2);
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            Vector2 start = Center(map, 1, 2);
            Vector2 goal = Center(map, 7, 2);
            Bounds doorBounds = CellBounds(map, 4, 2);

            Assert.IsTrue(pathfinder.TryFindPath(start, goal, _waypoints), "开门状态下应能穿过门洞。");
            int openWaypointCount = _waypoints.Count;

            map.SetDynamicBlocked(doorBounds, true);
            map.RefreshBounds(doorBounds); // 模拟门碰撞体启用后的局部刷新（注入模式走动态阻挡层）。
            Assert.IsFalse(pathfinder.TryFindPath(start, goal, _waypoints), "关门后走廊应被完全阻断。");
            Assert.AreEqual(0, _waypoints.Count, "失败时应清空输出列表。");

            map.SetDynamicBlocked(doorBounds, false);
            map.RefreshBounds(doorBounds); // 模拟门碰撞体禁用后的局部刷新。
            Assert.IsTrue(pathfinder.TryFindPath(start, goal, _waypoints), "开门后应恢复通行。");
            Assert.AreEqual(openWaypointCount, _waypoints.Count);
            AssertPathIsWalkable(map, start, _waypoints);
        }

        [Test]
        public void TryFindPath_Unreachable_ReturnsFalseAndClearsWaypoints()
        {
            // 完整竖墙 x=4，任何门洞也没有。
            GridNavMap map = CreateMap(9, 5, (x, y) => x != 4);
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            _waypoints.Add(new Vector2(99f, 99f));

            Assert.IsFalse(
                pathfinder.TryFindPath(Center(map, 1, 2), Center(map, 7, 2), _waypoints),
                "被完整墙体隔断时应返回 false。");
            Assert.AreEqual(0, _waypoints.Count, "失败时应清空调用方预填的航点。");
        }

        // ───────────────────────────── 吸附与最近格 ─────────────────────────────

        [Test]
        public void TryFindPath_StartInsideWall_SnapsToNearestWalkableCell()
        {
            GridNavMap map = CreateMap(7, 7, (x, y) => !(x == 3 && y == 3));
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            Vector2 blockedStart = Center(map, 3, 3);
            Vector2 goal = Center(map, 6, 6);

            Assert.IsTrue(map.TryFindNearestWalkableCell(new Vector2Int(3, 3), 4, out Vector2Int snappedStart));
            Assert.IsTrue(pathfinder.TryFindPath(blockedStart, goal, _waypoints), "起点在墙内时应吸附后继续寻路。");
            AssertVector(goal, _waypoints[_waypoints.Count - 1]);
            AssertPathIsWalkable(map, map.CellToWorld(snappedStart), _waypoints);
        }

        [Test]
        public void TryFindPath_GoalInsideWall_SnapsToNearestWalkableCell()
        {
            GridNavMap map = CreateMap(7, 7, (x, y) => !(x == 3 && y == 3));
            GridPathfinderCore pathfinder = CreatePathfinder(map);
            Vector2 start = Center(map, 0, 0);
            Vector2 blockedGoal = Center(map, 3, 3);

            Assert.IsTrue(map.TryFindNearestWalkableCell(new Vector2Int(3, 3), 4, out Vector2Int snappedGoal));
            Assert.IsTrue(pathfinder.TryFindPath(start, blockedGoal, _waypoints), "终点在墙内时应吸附到最近可走格。");
            AssertVector(map.CellToWorld(snappedGoal), _waypoints[_waypoints.Count - 1]);
            AssertPathIsWalkable(map, start, _waypoints);
        }

        [Test]
        public void TryFindNearestWalkableCell_ReturnsClosestAndRespectsRadius()
        {
            GridNavMap map = CreateMap(5, 5, (x, y) => !(x == 2 && y == 2));

            Assert.IsTrue(map.TryFindNearestWalkableCell(new Vector2Int(2, 2), 2, out Vector2Int nearest));
            Assert.IsTrue(map.IsCellWalkable(nearest.x, nearest.y));
            int dx = nearest.x - 2;
            int dy = nearest.y - 2;
            Assert.AreEqual(1, dx * dx + dy * dy, "最近可走格应紧贴墙格。");

            Assert.IsFalse(
                map.TryFindNearestWalkableCell(new Vector2Int(-10, -10), 1, out _),
                "半径内没有可走格时应返回 false。");
        }

        // ───────────────────────────── 4 向与坐标 ─────────────────────────────

        [Test]
        public void TryFindPath_FourDirectionMode_ProducesAxisAlignedSegments()
        {
            GridNavMap map = CreateMap(7, 7);
            GridPathfinderCore pathfinder = CreatePathfinder(map, allowDiagonal: false);
            Vector2 start = Center(map, 1, 1);
            Vector2 goal = Center(map, 5, 4);

            Assert.IsTrue(pathfinder.TryFindPath(start, goal, _waypoints), "4 向模式在开阔地应能找到路径。");
            Assert.GreaterOrEqual(_waypoints.Count, 2, "4 向路径至少需要一个拐点。");
            AssertVector(goal, _waypoints[_waypoints.Count - 1]);

            Vector2 previous = start;
            for (int i = 0; i < _waypoints.Count; i++)
            {
                Vector2 current = _waypoints[i];
                bool axisAligned = Mathf.Abs(current.x - previous.x) < Tolerance ||
                                   Mathf.Abs(current.y - previous.y) < Tolerance;
                Assert.IsTrue(axisAligned, $"4 向模式航点段 {i} 必须同轴，实际 {previous} → {current}。");
                previous = current;
            }
        }

        [Test]
        public void GridNavMap_WorldCellConversion_RoundTrips()
        {
            GridNavMap map = CreateMap(4, 3);

            Assert.AreEqual(4, map.Width);
            Assert.AreEqual(3, map.Height);
            Assert.AreEqual(CellSize, map.CellSize, Tolerance);

            Vector2 center = map.CellToWorld(new Vector2Int(2, 1));
            Assert.AreEqual(1.25f, center.x, Tolerance);
            Assert.AreEqual(0.75f, center.y, Tolerance);
            Assert.AreEqual(new Vector2Int(2, 1), map.WorldToCell(center));
            Assert.IsTrue(map.IsWalkable(center));
            Assert.IsFalse(map.IsWalkable(new Vector2(-0.01f, -0.01f)), "地图外应视为不可走。");
        }

        // ───────────────────────────── 测试辅助 ─────────────────────────────

        private GridNavMap CreateMap(int width, int height, Func<int, int, bool> isWalkable = null, float cellSize = CellSize)
        {
            GameObject gameObject = new GameObject("GridNavMap_Test");
            _created.Add(gameObject);
            GridNavMap map = gameObject.AddComponent<GridNavMap>();

            bool[,] walkableGrid = new bool[width, height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    walkableGrid[x, y] = isWalkable == null || isWalkable(x, y);
                }
            }

            Bounds bounds = new Bounds(
                new Vector3(width * cellSize * 0.5f, height * cellSize * 0.5f, 0f),
                new Vector3(width * cellSize, height * cellSize, 0f));
            map.InitializeGridForTests(bounds, cellSize, walkableGrid);
            return map;
        }

        private static GridPathfinderCore CreatePathfinder(
            GridNavMap map,
            bool allowDiagonal = true,
            int maxSnapRadius = 4,
            bool smoothPath = true)
        {
            return new GridPathfinderCore(map, allowDiagonal, maxSnapRadius, smoothPath);
        }

        private static Vector2 Center(GridNavMap map, int x, int y)
        {
            return map.CellToWorld(new Vector2Int(x, y));
        }

        private static Bounds CellBounds(GridNavMap map, int x, int y)
        {
            Vector2 center = Center(map, x, y);
            return new Bounds(new Vector3(center.x, center.y, 0f), new Vector3(map.CellSize, map.CellSize, 0f));
        }

        private static void AssertVector(Vector2 expected, Vector2 actual, string message = null)
        {
            Assert.Less(
                Vector2.Distance(expected, actual),
                0.001f,
                message ?? $"期望 {expected}，实际 {actual}。");
        }

        private static IEnumerable<Vector2> EnumeratePathPoints(GridNavMap map, Vector2 start, List<Vector2> waypoints)
        {
            Vector2 previous = start;
            yield return previous;

            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector2 target = waypoints[i];
                float distance = Vector2.Distance(previous, target);
                int steps = Mathf.Max(1, Mathf.CeilToInt(distance / (map.CellSize * 0.1f)));
                for (int s = 1; s <= steps; s++)
                {
                    yield return Vector2.Lerp(previous, target, s / (float)steps);
                }

                previous = target;
            }
        }

        private static void AssertPathIsWalkable(GridNavMap map, Vector2 start, List<Vector2> waypoints)
        {
            foreach (Vector2 point in EnumeratePathPoints(map, start, waypoints))
            {
                Assert.IsTrue(map.IsWalkable(point), $"路径在 {point} 处穿过了不可走格。");
            }
        }

        private static void AssertPathReachesAbove(
            GridNavMap map,
            Vector2 start,
            List<Vector2> waypoints,
            float minY,
            string message)
        {
            float maxY = float.MinValue;
            foreach (Vector2 point in EnumeratePathPoints(map, start, waypoints))
            {
                maxY = Mathf.Max(maxY, point.y);
            }

            Assert.Greater(maxY, minY, message);
        }
    }
}
