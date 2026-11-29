using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// ▸ 模块：LootInteractables（可交互物注册表）
    ///   是什么：所有 <see cref="IInteractable"/> 在 OnEnable 时登记、OnDisable 时注销，给 T3 的玩家交互系统
    ///           一个不依赖物理层配置的查找入口（配置好 "Interactable" 层的项目也可以继续用 Physics2D 检测）。
    ///   用法（T3）：
    ///     <c>IInteractable current = LootInteractables.FindNearest(transform.position, 1.8f, gameObject);</c>
    ///   过滤：已经不可交互（<see cref="IInteractable.CanInteract"/> == false）、已销毁的组件会被跳过。
    ///   线程：只在主线程调用。
    /// </summary>
    public static class LootInteractables
    {
        private static readonly List<IInteractable> Registered = new List<IInteractable>(32);
        private static readonly List<IInteractable> TempBuffer = new List<IInteractable>(32);
        private static float _nextCleanupTime;

        /// <summary>当前登记数量（调试用，可能包含已销毁条目）。</summary>
        public static int Count
        {
            get { return Registered.Count; }
        }

        /// <summary>登记一个可交互物（重复调用安全）。</summary>
        public static void Register(IInteractable interactable)
        {
            if (interactable == null)
            {
                return;
            }

            if (!Registered.Contains(interactable))
            {
                Registered.Add(interactable);
            }
        }

        /// <summary>注销一个可交互物。</summary>
        public static void Unregister(IInteractable interactable)
        {
            if (interactable == null)
            {
                return;
            }

            Registered.Remove(interactable);
        }

        /// <summary>找范围内最近的可交互物；找不到返回 null。</summary>
        /// <param name="position">查询中心（通常是玩家位置）。</param>
        /// <param name="maxDistance">最大距离（米）。</param>
        /// <param name="interactor">交互者自身（会被排除，避免搜到自己身上的组件），可为 null。</param>
        public static IInteractable FindNearest(Vector2 position, float maxDistance, GameObject interactor = null)
        {
            CleanupIfNeeded();

            IInteractable best = null;
            float bestDistance = Mathf.Max(0.01f, maxDistance);
            float bestSqr = bestDistance * bestDistance;

            for (int i = 0; i < Registered.Count; i++)
            {
                IInteractable candidate = Registered[i];
                if (!IsUsable(candidate, interactor))
                {
                    continue;
                }

                float sqr = (candidate.InteractPosition - position).sqrMagnitude;
                if (sqr > bestSqr)
                {
                    continue;
                }

                bestSqr = sqr;
                bestDistance = Mathf.Sqrt(sqr);
                best = candidate;
            }

            return best;
        }

        /// <summary>收集范围内所有可交互物（按距离从近到远写入 results），返回数量。</summary>
        public static int CollectInRange(Vector2 position, float maxDistance, List<IInteractable> results, GameObject interactor = null)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            CleanupIfNeeded();

            float maxSqr = Mathf.Max(0.01f, maxDistance);
            maxSqr *= maxSqr;

            TempBuffer.Clear();
            for (int i = 0; i < Registered.Count; i++)
            {
                IInteractable candidate = Registered[i];
                if (!IsUsable(candidate, interactor))
                {
                    continue;
                }

                if ((candidate.InteractPosition - position).sqrMagnitude > maxSqr)
                {
                    continue;
                }

                TempBuffer.Add(candidate);
            }

            TempBuffer.Sort((a, b) =>
                (a.InteractPosition - position).sqrMagnitude.CompareTo((b.InteractPosition - position).sqrMagnitude));

            for (int i = 0; i < TempBuffer.Count; i++)
            {
                results.Add(TempBuffer[i]);
            }

            TempBuffer.Clear();
            return results.Count;
        }

        /// <summary>清空注册表（换场景 / 换局时调用，可选）。</summary>
        public static void Clear()
        {
            Registered.Clear();
            TempBuffer.Clear();
        }

        private static bool IsUsable(IInteractable candidate, GameObject interactor)
        {
            if (candidate == null)
            {
                return false;
            }

            MonoBehaviour behaviour = candidate as MonoBehaviour;
            if (behaviour == null)
            {
                return false;
            }

            if (interactor != null && behaviour.gameObject == interactor)
            {
                return false;
            }

            return candidate.CanInteract;
        }

        private static void CleanupIfNeeded()
        {
            if (Time.unscaledTime < _nextCleanupTime)
            {
                return;
            }

            _nextCleanupTime = Time.unscaledTime + 5f;
            for (int i = Registered.Count - 1; i >= 0; i--)
            {
                IInteractable entry = Registered[i];
                MonoBehaviour behaviour = entry as MonoBehaviour;
                if (behaviour == null)
                {
                    Registered.RemoveAt(i);
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            Registered.Clear();
            TempBuffer.Clear();
            _nextCleanupTime = 0f;
        }
    }
}
