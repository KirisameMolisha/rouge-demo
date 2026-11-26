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

        private readonly List<GameObject> _active = new List<GameObject>();
        private PoolService _pool;
        private Coroutine _respawnRoutine;
        private int _nextSpawnIndex;

        public int ActiveCount { get { return _active.Count; } }
        public int MaxAlive { get { return maxAlive; } }

        private void Awake()
        {
            _pool = new PoolService(transform, Mathf.Max(1, maxAlive), Mathf.Max(4, maxAlive * 2));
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

        public GameObject Spawn(Vector3 position)
        {
            if (enemyPrefab == null || _active.Count >= maxAlive)
            {
                return null;
            }

            GameObject instance = _pool.Get(enemyPrefab, position, Quaternion.identity, transform);
            if (instance == null)
            {
                return null;
            }

            Health health = instance.GetComponent<Health>();
            if (health != null)
            {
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

        public void Release(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            _active.Remove(instance);
            _pool.Release(instance);

            if (isActiveAndEnabled && _active.Count < maxAlive)
            {
                if (_respawnRoutine == null)
                {
                    _respawnRoutine = StartCoroutine(RespawnAfterDelay());
                }
            }
        }

        private IEnumerator RespawnAfterDelay()
        {
            if (respawnDelay > 0f)
            {
                yield return new WaitForSeconds(respawnDelay);
            }

            _respawnRoutine = null;

            if (_active.Count < maxAlive)
            {
                SpawnAt(FindFreeSpawnIndex());
            }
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
