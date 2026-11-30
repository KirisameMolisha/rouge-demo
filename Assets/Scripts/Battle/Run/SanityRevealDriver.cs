using System;
using System.Collections;
using System.Collections.Generic;
using Rouge.Battle.Loot;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// ▸ 模块：SanityRevealDriver（理智显隐驱动）
    ///   是什么：订阅 <see cref="RunAxesController.AxesChanged"/>，把当前理智值分发给场景内全部
    ///           <see cref="LootContainer"/>（经 <see cref="LootContainer.ApplySanityValue"/>）。
    ///   怎么用：场景里挂在管理节点上，<see cref="Configure"/> 注入轴控制器。
    ///   约束：
    ///     1. 显隐规则的真源在 <see cref="LootContainerConfigSO.ShouldRevealAtSanity"/>（默认阈值 60），
    ///        本驱动只做"分发 + 统计"，不复制阈值判断逻辑；
    ///     2. 不记录历史：切回高理智时按当前理智重算一遍，隐藏容器重新隐去并打断读条（由容器自身实现）；
    ///     3. 面板 / 容器集合变化（容器启停）时，下一次刷新自然收敛，无需重订阅。
    /// </summary>
    [AddComponentMenu("Rouge/理智/理智显隐驱动")]
    [DisallowMultipleComponent]
    public sealed class SanityRevealDriver : MonoBehaviour
    {
        private static SanityRevealDriver _active;

        /// <summary>当前场景的驱动实例（探针 / 调试用）。</summary>
        public static SanityRevealDriver Active
        {
            get { return _active; }
        }

        [Header("引用")]
        [SerializeField]
        [Tooltip("本局轴控制器（理智真源）。")]
        private RunAxesController axes;

        [Header("装配")]
        [SerializeField]
        [Tooltip("引用为空时是否在运行时自动查找（探针 / 临时场景友好）。")]
        private bool autoResolveReferences = true;

        private readonly List<LootContainer> _buffer = new List<LootContainer>(32);
        private bool _subscribed;
        private bool _hasApplied;

        /// <summary>可见容器数（含普通容器）/ 容器总数。</summary>
        public event Action<int, int> RevealRefreshed;

        /// <summary>最近一次分发用的理智值（未分发过时为 -1）。</summary>
        public int LastAppliedSanity { get; private set; }

        /// <summary>是否已经至少分发过一次。</summary>
        public bool HasApplied
        {
            get { return _hasApplied; }
        }

        /// <summary>当前可见容器数（普通容器恒可见 + 已显形的隐藏容器）。</summary>
        public int VisibleContainerCount { get; private set; }

        /// <summary>场景内容器总数。</summary>
        public int TotalContainerCount { get; private set; }

        /// <summary>隐藏容器数量。</summary>
        public int HiddenContainerCount { get; private set; }

        /// <summary>已显形的隐藏容器数量（理智显隐的直接指标）。</summary>
        public int RevealedHiddenCount { get; private set; }

        /// <summary>注入轴控制器（幂等；重复调用会重订阅）。</summary>
        public void Configure(RunAxesController axisController)
        {
            axes = axisController;
            Unsubscribe();
            EnsureSubscribed();
        }

        /// <summary>按指定理智值立即刷新一次全场景容器显隐（探针 / 存档恢复用）。</summary>
        public void RefreshNow(int sanity)
        {
            LastAppliedSanity = Mathf.Clamp(sanity, RunAxesController.AxisMin, RunAxesController.AxisMax);

            _buffer.Clear();
            _buffer.AddRange(LootContainer.All);

            int visible = 0;
            int hidden = 0;
            int revealedHidden = 0;
            for (int i = 0; i < _buffer.Count; i++)
            {
                LootContainer container = _buffer[i];
                if (container == null)
                {
                    continue;
                }

                container.ApplySanityValue(LastAppliedSanity);

                if (container.Type == ContainerType.Hidden)
                {
                    hidden++;
                    if (container.IsRevealed)
                    {
                        revealedHidden++;
                    }
                }

                if (container.IsRevealed)
                {
                    visible++;
                }
            }

            TotalContainerCount = _buffer.Count;
            VisibleContainerCount = visible;
            HiddenContainerCount = hidden;
            RevealedHiddenCount = revealedHidden;
            _hasApplied = true;

            if (RevealRefreshed != null)
            {
                RevealRefreshed(VisibleContainerCount, TotalContainerCount);
            }
        }

        private void Awake()
        {
            _active = this;
        }

        private void OnEnable()
        {
            _active = this;
            if (autoResolveReferences)
            {
                ResolveReferences();
            }

            EnsureSubscribed();
        }

        private void Start()
        {
            if (autoResolveReferences)
            {
                ResolveReferences();
            }

            EnsureSubscribed();
            RefreshNow(axes != null ? axes.Sanity : RunAxesController.DefaultSanity);
            StartCoroutine(RefreshAfterBootstrap());
        }

        private void OnDisable()
        {
            Unsubscribe();
            if (_active == this)
            {
                _active = null;
            }
        }

        private IEnumerator RefreshAfterBootstrap()
        {
            // 轴控制器可能在自身 Start 里从佣兵初始化，等一帧再校准一次。
            yield return null;
            if (axes != null)
            {
                EnsureSubscribed();
                RefreshNow(axes.Sanity);
            }
        }

        private void ResolveReferences()
        {
            if (axes == null)
            {
                axes = RunAxesController.Active;
            }

            if (axes == null)
            {
                axes = FindObjectOfType<RunAxesController>();
            }
        }

        private void EnsureSubscribed()
        {
            if (_subscribed || axes == null)
            {
                return;
            }

            axes.AxesChanged += HandleAxesChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (_subscribed && axes != null)
            {
                axes.AxesChanged -= HandleAxesChanged;
            }

            _subscribed = false;
        }

        private void HandleAxesChanged(int corruption, int sanity)
        {
            RefreshNow(sanity);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            _active = null;
        }
    }
}
