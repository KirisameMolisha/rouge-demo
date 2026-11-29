using Rouge.Core.Pooling;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：LootObjectPool（搜刮域轻量对象池门面）
    ///   是什么：给 SoundRipple / WorldLootItem 这类"频繁生成、很快消失"的短命对象提供统一复用入口。
    ///   为什么单独一层：当前工程还没有 Boot 场景与组合根，PoolService 由各系统各自 new（EnemySpawner 即如此）；
    ///                   搜刮域没有常驻 MonoBehaviour 宿主，故用静态门面懒创建一份 PoolService。
    ///   与正式架构的衔接：将来有 Boot/组合根后调用 SetPool 注入共享 PoolService 即可，调用方无需改动。
    ///   场景安全：池根物体随场景销毁后自动重建；未配置预制体时由调用方退回运行时自建 / Destroy。
    ///   注意：本类不持有任何 .prefab 引用，预制体一律由调用方（LootContainer / CorpseLootable）注入。
    /// </summary>
    public static class LootObjectPool
    {
        private const string RootObjectName = "[LootPool]";

        private static PoolService _pool;
        private static GameObject _poolRoot;
        private static bool _ownsPool;

        /// <summary>是否已经有一份可用的池（注入或懒创建）。</summary>
        public static bool IsConfigured
        {
            get { return _pool != null; }
        }

        /// <summary>当前池实例（首次访问会懒创建）。</summary>
        public static PoolService Pool
        {
            get
            {
                EnsurePool();
                return _pool;
            }
        }

        /// <summary>
        /// 由组合根 / 测试注入共享池。注入后本门面不再自建、也不再随场景重建。
        /// </summary>
        public static void SetPool(PoolService pool)
        {
            _pool = pool;
            _poolRoot = null;
            _ownsPool = false;
        }

        /// <summary>取一个实例；池不可用时返回 null，由调用方决定是否退回 Instantiate。</summary>
        public static GameObject Get(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            if (prefab == null)
            {
                return null;
            }

            EnsurePool();
            if (_pool == null)
            {
                return null;
            }

            return _pool.Get(prefab, position, rotation, parent);
        }

        /// <summary>取一个组件实例；预制体上缺组件时释放并返回 null（不抛异常）。</summary>
        public static T Get<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent = null) where T : Component
        {
            if (prefab == null)
            {
                return null;
            }

            EnsurePool();
            if (_pool == null)
            {
                return null;
            }

            GameObject instance = _pool.Get(prefab.gameObject, position, rotation, parent);
            if (instance == null)
            {
                return null;
            }

            T component = instance.GetComponent<T>();
            if (component == null)
            {
                Debug.LogWarning("[LootObjectPool] 预制体 " + prefab.name + " 上找不到组件 " + typeof(T).Name + "，已释放实例。");
                _pool.Release(instance);
                return null;
            }

            return component;
        }

        /// <summary>归还实例；池不存在时直接销毁，避免泄漏。</summary>
        public static void Release(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            if (_pool != null && _poolRoot != null && _ownsPool)
            {
                _pool.Release(instance);
                return;
            }

            if (_pool != null && !_ownsPool)
            {
                _pool.Release(instance);
                return;
            }

            Object.Destroy(instance);
        }

        /// <summary>归还组件所在实例。</summary>
        public static void Release(Component component)
        {
            if (component == null)
            {
                return;
            }

            Release(component.gameObject);
        }

        /// <summary>
        /// 场景切换后调用（可选）：自建池的根物体若已被 Unity 销毁，这里只是把失效引用清掉。
        /// 不调用也能工作，下一次访问会自动重建。
        /// </summary>
        public static void ResetForScene()
        {
            if (_ownsPool)
            {
                _pool = null;
                _poolRoot = null;
                _ownsPool = false;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            // 关闭"进入 Play 模式不重载域"时的静态残留。
            _pool = null;
            _poolRoot = null;
            _ownsPool = false;
        }

        private static void EnsurePool()
        {
            if (_pool != null)
            {
                if (!_ownsPool)
                {
                    return;
                }

                // 自建池：根物体还在就继续用，被场景销毁了就丢引用重建。
                if (_poolRoot != null)
                {
                    return;
                }

                _pool = null;
                _ownsPool = false;
            }

            _poolRoot = new GameObject(RootObjectName);
            _pool = new PoolService(_poolRoot.transform, 8, 128);
            _ownsPool = true;
        }
    }
}
