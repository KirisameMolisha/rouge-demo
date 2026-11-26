using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace Rouge.Core.Pooling
{
    /// <summary>
    /// 基于 UnityEngine.Pool.ObjectPool&lt;GameObject&gt; 的通用对象池门面。
    /// 以 prefab 为 key 懒创建池；池内对象自动 SetActive、回池时挂到根节点，
    /// 通过 instanceId → pool 映射保证 Release 不需要调用方记住来源池。
    /// </summary>
    public sealed class PoolService : IDisposable
    {
        private readonly Dictionary<int, ObjectPool<GameObject>> _pools =
            new Dictionary<int, ObjectPool<GameObject>>();

        private readonly Dictionary<int, ObjectPool<GameObject>> _instancePools =
            new Dictionary<int, ObjectPool<GameObject>>();

        private readonly Transform _root;
        private readonly int _defaultCapacity;
        private readonly int _maxSize;
        private bool _disposed;

        public PoolService(Transform root = null, int defaultCapacity = 16, int maxSize = 256)
        {
            _root = root;
            _defaultCapacity = Mathf.Max(1, defaultCapacity);
            _maxSize = Mathf.Max(_defaultCapacity, maxSize);
        }

        public GameObject Get(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            if (prefab == null)
            {
                throw new ArgumentNullException("prefab");
            }

            ObjectPool<GameObject> pool = GetOrCreatePool(prefab);
            GameObject instance = pool.Get();
            if (instance == null)
            {
                throw new InvalidOperationException("PoolService 无法创建实例：" + prefab.name);
            }

            _instancePools[instance.GetInstanceID()] = pool;
            Transform instanceTransform = instance.transform;
            instanceTransform.SetParent(parent != null ? parent : _root, false);
            instanceTransform.position = position;
            instanceTransform.rotation = rotation;
            return instance;
        }

        public T Get<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent = null)
            where T : Component
        {
            if (prefab == null)
            {
                throw new ArgumentNullException("prefab");
            }

            GameObject instance = Get(prefab.gameObject, position, rotation, parent);
            T component = instance.GetComponent<T>();
            if (component == null)
            {
                Release(instance);
                throw new InvalidOperationException("预制体缺少组件 " + typeof(T).Name + "：" + prefab.name);
            }

            return component;
        }

        public void Release(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            int instanceId = instance.GetInstanceID();
            ObjectPool<GameObject> pool;
            if (!_instancePools.TryGetValue(instanceId, out pool))
            {
                Debug.LogWarning("PoolService.Release 收到非本池对象，已忽略：" + instance.name, instance);
                return;
            }

            _instancePools.Remove(instanceId);
            pool.Release(instance);
        }

        public void Release(Component component)
        {
            if (component != null)
            {
                Release(component.gameObject);
            }
        }

        /// <summary>预热：先创建 count 个实例再立即回池，避免首次战斗 Instantiate 峰值。</summary>
        public void Prewarm(GameObject prefab, int count)
        {
            if (prefab == null || count <= 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                GameObject instance = Get(prefab, Vector3.zero, Quaternion.identity);
                Release(instance);
            }
        }

        private ObjectPool<GameObject> GetOrCreatePool(GameObject prefab)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("PoolService");
            }

            int prefabId = prefab.GetInstanceID();
            ObjectPool<GameObject> pool;
            if (_pools.TryGetValue(prefabId, out pool))
            {
                return pool;
            }

            pool = new ObjectPool<GameObject>(
                createFunc: () =>
                {
                    GameObject instance = _root != null
                        ? UnityEngine.Object.Instantiate(prefab, _root)
                        : UnityEngine.Object.Instantiate(prefab);
                    instance.name = prefab.name;
                    return instance;
                },
                actionOnGet: instance => instance.SetActive(true),
                actionOnRelease: instance =>
                {
                    instance.SetActive(false);
                    instance.transform.SetParent(_root, false);
                },
                actionOnDestroy: instance =>
                {
                    if (instance == null)
                    {
                        return;
                    }

                    _instancePools.Remove(instance.GetInstanceID());
                    UnityEngine.Object.Destroy(instance);
                },
                collectionCheck: true,
                defaultCapacity: _defaultCapacity,
                maxSize: _maxSize);

            _pools[prefabId] = pool;
            return pool;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (ObjectPool<GameObject> pool in _pools.Values)
            {
                pool.Dispose();
            }

            _pools.Clear();
            _instancePools.Clear();
        }
    }
}
