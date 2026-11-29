using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Rouge.Core.Pooling;
using Rouge.Battle.Combat;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人刷出/回收门面：PoolService + prefab + 生成点 + 延迟补刷。
    /// 不参与敌人 AI/死亡表现。
    ///
    /// Phase 2.2 Task B 扩展（供 CheckpointRoom / ExtractionPoint 对接）：
    /// · <see cref="SetRespawnEnabled"/>：关闭死后自动补刷（检验点清场、撤离高压刷怪）；
    /// · <see cref="SpawnWave(int)"/>：一次刷一波并返回实例列表（可超过 maxAlive）；
    /// · <see cref="SpawnAtPosition"/> / <see cref="SpawnPrefabAt"/>：在指定世界坐标刷怪。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemySpawner : MonoBehaviour
    {
        [Header("刷怪")]
        [SerializeField] private GameObject enemyPrefab;
        [SerializeField] private Transform[] spawnPoints;
        [SerializeField] private int maxAlive = 3;
        [SerializeField] private float respawnDelay = 2f;
        [SerializeField] private bool spawnOnStart = true;

        [Tooltip("死亡回池后是否自动补刷。检验点 / 撤离刷怪可运行时调用 SetRespawnEnabled(false) 关闭。")]
        [SerializeField] private bool respawnEnabled = true;

        private readonly List<GameObject> _active = new List<GameObject>();
        private PoolService _pool;
        private Coroutine _respawnRoutine;
        private int _nextSpawnIndex;

        /// <summary>当前场景中已刷出的敌人数量（含 SpawnWave 多刷的实例，已剔除被外部销毁的空引用）。</summary>
        public int ActiveCount
        {
            get
            {
                PruneInactive();
                return _active.Count;
            }
        }

        /// <summary>自动补刷的上限（SpawnWave / SpawnAtPosition 不受该上限限制）。</summary>
        public int MaxAlive { get { return Mathf.Max(1, maxAlive); } }

        /// <summary>是否允许死亡后自动补刷。</summary>
        public bool RespawnEnabled { get { return respawnEnabled; } }

        /// <summary>默认敌人预制体。</summary>
        public GameObject EnemyPrefab { get { return enemyPrefab; } }

        /// <summary>当前场景中已刷出的敌人列表（只读视图，含 SpawnWave 的实例）。</summary>
        public IReadOnlyList<GameObject> ActiveEnemies
        {
            get
            {
                PruneInactive();
                return _active;
            }
        }

        private void Awake()
        {
            // 池容量按 maxAlive 计算，并为 SpawnWave 的多刷预留空间；释放超过池上限的实例时
            // ObjectPool 会自动销毁，不会泄漏。
            _pool = new PoolService(transform, Mathf.Max(1, maxAlive), Mathf.Max(8, maxAlive * 4));
        }

        private void Start()
        {
            if (enemyPrefab == null)
            {
                Debug.LogWarning("EnemySpawner 未配置 enemyPrefab。", this);
                return;
            }

            _pool.Prewarm(enemyPrefab, maxAlive);

            if (spawnOnStart)
            {
                for (int i = 0; i < maxAlive; i++)
                {
                    SpawnAt(i);
                }
            }
        }

        public void Configure(GameObject prefab, Transform[] points, int aliveCount)
        {
            enemyPrefab = prefab;
            spawnPoints = points;
            maxAlive = Mathf.Max(1, aliveCount);
        }

        /// <summary>
        /// 开启 / 关闭“死亡后自动补刷”。默认 true（保持旧行为）。
        /// 关闭时会立即取消尚未执行的补刷协程；重新开启时若场上不足 maxAlive 会恢复补刷。
        /// 注意：关闭只影响“自动补刷”，显式调用 SpawnWave / SpawnAtPosition 仍然有效。
        /// </summary>
        public void SetRespawnEnabled(bool enabled)
        {
            respawnEnabled = enabled;

            if (!enabled)
            {
                if (_respawnRoutine != null)
                {
                    StopCoroutine(_respawnRoutine);
                    _respawnRoutine = null;
                }

                return;
            }

            TryScheduleRespawn();
        }

        public GameObject SpawnAt(int index)
        {
            Vector3 position;
            if (spawnPoints != null && spawnPoints.Length > 0)
            {
                Transform point = spawnPoints[index % spawnPoints.Length];
                position = point != null ? point.position : transform.position;
            }
            else
            {
                position = transform.position + new Vector3(index * 1.6f, 0f, 0f);
            }

            return Spawn(position);
        }

        /// <summary>常规刷怪：受 maxAlive 限制，满员返回 null。</summary>
        public GameObject Spawn(Vector3 position)
        {
            return SpawnInternal(enemyPrefab, position, true);
        }

        /// <summary>
        /// 在指定世界坐标刷出敌人（不受 maxAlive 限制），供撤离点 / 剧情 / 测试直接定点刷怪。
        /// <paramref name="prefabOverride"/> 为 null 时使用默认 enemyPrefab。
        /// </summary>
        public GameObject SpawnAtPosition(Vector3 position, GameObject prefabOverride = null)
        {
            GameObject prefab = prefabOverride != null ? prefabOverride : enemyPrefab;
            return SpawnInternal(prefab, position, false);
        }

        /// <summary><see cref="SpawnAtPosition"/> 的参数顺序重载（返回“指定预制体 → 指定坐标”的调用风格）。</summary>
        public GameObject SpawnPrefabAt(GameObject prefabOverride, Vector2 worldPos)
        {
            return SpawnAtPosition(worldPos, prefabOverride);
        }

        /// <summary>
        /// 从 spawnPoints（或自身位置）连刷一波敌人，返回本波实际生成的实例列表。
        /// 不受 maxAlive 限制（检验点守敌 / 撤离追击怪需要高压数量），池不足时会按需扩容。
        /// 生成失败（预制体缺失 / 池异常）的实例会被跳过，返回列表可能少于 count。
        /// </summary>
        public IReadOnlyList<GameObject> SpawnWave(int count)
        {
            return SpawnWaveInternal(enemyPrefab, count, null);
        }

        /// <summary>
        /// 连刷一波敌人；<paramref name="chaseTarget"/> 非 null 时对每个实例调用
        /// <see cref="EnemyBrain.ForceChaseTarget(Transform)"/>，开局直接追击目标（撤离点高压怪）。
        /// </summary>
        public IReadOnlyList<GameObject> SpawnWave(int count, Transform chaseTarget)
        {
            return SpawnWaveInternal(enemyPrefab, count, chaseTarget);
        }

        /// <summary>
        /// 指定预制体连刷一波（例如污染怪 Necro）；<paramref name="prefabOverride"/> 为 null 时退回默认敌人。
        /// 与 <see cref="SpawnWave(int)"/> 一样不受 maxAlive 限制。
        /// </summary>
        public IReadOnlyList<GameObject> SpawnPrefabWave(GameObject prefabOverride, int count, Transform chaseTarget = null)
        {
            return SpawnWaveInternal(prefabOverride != null ? prefabOverride : enemyPrefab, count, chaseTarget);
        }

        private IReadOnlyList<GameObject> SpawnWaveInternal(GameObject prefab, int count, Transform chaseTarget)
        {
            List<GameObject> spawned = new List<GameObject>(Mathf.Max(0, count));
            if (count <= 0 || prefab == null || _pool == null)
            {
                return spawned;
            }

            int pointCount = spawnPoints != null ? spawnPoints.Length : 0;
            int startIndex = _nextSpawnIndex;

            for (int i = 0; i < count; i++)
            {
                Vector3 position = pointCount > 0
                    ? ResolveSpawnPosition(startIndex + i)
                    : transform.position + new Vector3(i * 1.6f, 0f, 0f);

                GameObject instance = SpawnInternal(prefab, position, false);
                if (instance == null)
                {
                    continue;
                }

                if (chaseTarget != null)
                {
                    EnemyBrain brain = instance.GetComponent<EnemyBrain>();
                    if (brain != null)
                    {
                        brain.ForceChaseTarget(chaseTarget);
                    }
                }

                spawned.Add(instance);
            }

            if (pointCount > 0)
            {
                _nextSpawnIndex = (startIndex + Mathf.Max(1, spawned.Count)) % pointCount;
            }

            return spawned;
        }

        public void Release(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            _active.Remove(instance);

            if (_pool != null)
            {
                _pool.Release(instance);
            }
            else
            {
                instance.SetActive(false);
            }

            TryScheduleRespawn();
        }

        private GameObject SpawnInternal(GameObject prefab, Vector3 position, bool enforceMaxAlive)
        {
            if (prefab == null || _pool == null)
            {
                return null;
            }

            PruneInactive();

            if (enforceMaxAlive && _active.Count >= MaxAlive)
            {
                return null;
            }

            GameObject instance = _pool.Get(prefab, position, Quaternion.identity, transform);
            if (instance == null)
            {
                return null;
            }

            Health health = instance.GetComponent<Health>();
            if (health != null)
            {
                // 对象池复用：这是“重新刷出”的唯一合法回血点；脱战返回不经过这里。
                health.ResetHealth();
            }

            EnemyBrain brain = instance.GetComponent<EnemyBrain>();
            if (brain != null)
            {
                brain.Initialize(this);
                brain.ResetForSpawn();
            }

            EnemyDeath death = instance.GetComponent<EnemyDeath>();
            if (death != null)
            {
                death.Initialize(this);
                death.ResetForSpawn();
            }

            _active.Add(instance);
            return instance;
        }

        private Vector3 ResolveSpawnPosition(int index)
        {
            if (spawnPoints == null || spawnPoints.Length == 0)
            {
                return transform.position;
            }

            int count = spawnPoints.Length;
            int wrapped = ((index % count) + count) % count;
            Transform point = spawnPoints[wrapped];
            return point != null ? point.position : transform.position;
        }

        private void TryScheduleRespawn()
        {
            if (!respawnEnabled || !isActiveAndEnabled || _pool == null)
            {
                return;
            }

            if (_active.Count >= MaxAlive || _respawnRoutine != null)
            {
                return;
            }

            _respawnRoutine = StartCoroutine(RespawnAfterDelay());
        }

        private IEnumerator RespawnAfterDelay()
        {
            if (respawnDelay > 0f)
            {
                yield return new WaitForSeconds(respawnDelay);
            }

            _respawnRoutine = null;

            if (!respawnEnabled || !isActiveAndEnabled)
            {
                yield break;
            }

            if (_active.Count < MaxAlive)
            {
                SpawnAt(FindFreeSpawnIndex());
            }

            // 一次只补一个（维持旧节奏）；若仍缺员则继续排下一次补刷。
            TryScheduleRespawn();
        }

        private int FindFreeSpawnIndex()
        {
            if (spawnPoints == null || spawnPoints.Length == 0)
            {
                return 0;
            }

            for (int i = 0; i < spawnPoints.Length; i++)
            {
                Transform point = spawnPoints[i];
                if (point == null)
                {
                    continue;
                }

                bool occupied = false;
                for (int j = 0; j < _active.Count; j++)
                {
                    GameObject active = _active[j];
                    if (active == null)
                    {
                        continue;
                    }

                    if (((Vector2)(active.transform.position - point.position)).sqrMagnitude < 0.25f)
                    {
                        occupied = true;
                        break;
                    }
                }

                if (!occupied)
                {
                    _nextSpawnIndex = (i + 1) % spawnPoints.Length;
                    return i;
                }
            }

            int fallback = _nextSpawnIndex % spawnPoints.Length;
            _nextSpawnIndex = (fallback + 1) % spawnPoints.Length;
            return fallback;
        }

        /// <summary>剔除被外部销毁（场景卸载 / 手动 Destroy）的实例，避免 ActiveCount 与补刷上限失真。</summary>
        private void PruneInactive()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i] == null)
                {
                    _active.RemoveAt(i);
                }
            }
        }

        private void OnDestroy()
        {
            if (_pool != null)
            {
                _pool.Dispose();
                _pool = null;
            }
        }
    }
}
