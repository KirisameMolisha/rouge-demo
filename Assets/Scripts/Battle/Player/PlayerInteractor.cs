using System;
using UnityEngine;
using Rouge.Battle.Loot;

namespace Rouge.Battle.Player
{
    /// <summary>
    /// ▸ 模块：PlayerInteractor（玩家交互会话）
    ///   是什么：附近可交互物探测 + F 键/长按读条会话 + 开箱后的 UI 事件广播。
    ///   为什么单独拆：读条推进与打断规则都封装在 Loot 侧的 <see cref="InteractionChannel"/>；
    ///                本组件只做「选目标 → 起读条 → 每帧推进 → 结束/取消」的会话管理，
    ///                进入/退出 <see cref="JoannaState.Interact"/> 状态由 JoannaPlayer 的状态机负责，避免双向耦合。
    ///   打断规则（GDD 3.1）：位移 / 受击 / 主动取消立即打断，不消耗任何资源；
    ///                       这里的移动判定同时有两条：PlayerInteractor 侧由 JoannaPlayer 检查输入主动调 CancelInteraction，
    ///                       容器侧 InteractionChannel 还会用位移容差（默认 0.12m）做安全网。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerInteractor : MonoBehaviour
    {
        [Header("探测")]
        [Tooltip("自动搜索附近可交互物的半径（米）。")]
        [SerializeField] private float interactRadius = 1.8f;

        [Header("调试")]
        [Tooltip("勾选后在 Console 打印交互开始 / 完成 / 取消的原因。")]
        [SerializeField] private bool logInteraction;

        private IInteractable _nearest;
        private IInteractable _active;
        private float _elapsed;
        private float _duration;
        private float _lastReportedProgress;

        /// <summary>搜索半径（米）。</summary>
        public float InteractRadius
        {
            get { return interactRadius; }
            set { interactRadius = Mathf.Max(0.1f, value); }
        }

        /// <summary>当前最近的可交互物（可能为 null；读条期间锁定为目标本身）。</summary>
        public IInteractable CurrentNearestInteractable { get { return _nearest; } }

        /// <summary>正在读条的目标（null = 未在读条）。</summary>
        public IInteractable ActiveInteractable { get { return _active; } }

        /// <summary>是否正在读条。</summary>
        public bool IsInteracting { get { return _active != null; } }

        /// <summary>本次读条总时长（秒）；0 表示瞬时交互。</summary>
        public float InteractDuration { get { return _duration; } }

        /// <summary>本次读条已进行时长（秒）。</summary>
        public float InteractElapsed { get { return _elapsed; } }

        /// <summary>当前读条进度 0~1（优先取目标自身的进度源，保证与容器读条完全一致）。</summary>
        public float InteractProgress
        {
            get
            {
                if (_active == null)
                {
                    return 0f;
                }

                if (!IsAlive(_active))
                {
                    return 0f;
                }

                IInteractionProgressSource source = _active as IInteractionProgressSource;
                if (source != null)
                {
                    return Mathf.Clamp01(source.InteractProgress);
                }

                return _duration > 0f ? Mathf.Clamp01(_elapsed / _duration) : 0f;
            }
        }

        /// <summary>最近可交互物的交互提示（例如「按 F 搜刮」，供 T4 的 HUD 直接显示）。</summary>
        public string CurrentPrompt
        {
            get { return IsAlive(_nearest) ? _nearest.InteractPrompt : string.Empty; }
        }

        /// <summary>附近可交互物变化（null = 离开范围）。T4 据此显示 / 隐藏「[F] 搜刮…」提示。</summary>
        public event Action<IInteractable> NearestInteractableChanged;

        /// <summary>开始读条。</summary>
        public event Action<IInteractable> InteractionStarted;

        /// <summary>读条完成（目标内部已完成开箱 / 拾取结算）。</summary>
        public event Action<IInteractable> InteractionCompleted;

        /// <summary>读条被打断（移动 / 受击 / 主动取消 / 目标失效），不消耗任何资源。</summary>
        public event Action<IInteractable> InteractionCanceled;

        /// <summary>读条进度变化 0~1（读条开始、推进、完成 / 取消时触发）。</summary>
        public event Action<float> InteractProgressChanged;

        /// <summary>
        /// 容器开盖完成且【开盖结算后仍有剩余战利品】时触发 → T4 打开左右双栏搜刮面板。
        /// 说明：LootContainer 的 autoCollectOnOpen 是私有字段（Loot 目录不在本任务写域，未改动），
        ///       因此这里用「结算后 Contents 仍非空」作为等价判据：
        ///       未开启自动全拾取（走双栏 UI）或自动拾取但背包已满，都会命中本事件。
        /// </summary>
        public event Action<LootContainer> LootContainerOpened;

        /// <summary>尸体搜刮完成且仍有剩余战利品时触发（语义同 <see cref="LootContainerOpened"/>）。</summary>
        public event Action<CorpseLootable> CorpseLootCompleted;

        private void OnDisable()
        {
            CancelInteraction();
            if (_nearest != null)
            {
                _nearest = null;
                NearestInteractableChanged?.Invoke(null);
            }
        }

        // ───────────────────────────── 目标探测 ─────────────────────────────

        /// <summary>刷新最近可交互物；读条期间保持锁定，避免提示在目标之间跳动。</summary>
        public void RefreshNearest()
        {
            if (_active != null)
            {
                return;
            }

            IInteractable found = LootInteractables.FindNearest(transform.position, interactRadius, gameObject);
            if (!IsAlive(found))
            {
                found = null;
            }

            if (ReferenceEquals(found, _nearest))
            {
                return;
            }

            _nearest = found;
            NearestInteractableChanged?.Invoke(_nearest);
        }

        // ───────────────────────────── 读条会话 ─────────────────────────────

        /// <summary>对当前最近的可交互物发起交互；成功返回 true（调用方据此切换到 Interact 状态）。</summary>
        public bool TryBeginNearestInteraction()
        {
            if (_active != null)
            {
                return false;
            }

            // 一次按键期间目标可能刚被采集 / 摧毁，先按最新状态兜底刷新一次。
            if (!IsAlive(_nearest) || !_nearest.CanInteract)
            {
                RefreshNearest();
            }

            if (!IsAlive(_nearest) || !_nearest.CanInteract)
            {
                return false;
            }

            return BeginInteraction(_nearest);
        }

        /// <summary>对指定目标发起交互；目标不可交互或目标内部拒绝（如掉落物走 UI 面板）时返回 false。</summary>
        public bool BeginInteraction(IInteractable target)
        {
            if (!IsAlive(target) || !target.CanInteract)
            {
                return false;
            }

            if (_active != null)
            {
                CancelInteraction();
            }

            if (!target.BeginInteract(gameObject))
            {
                return false;
            }

            _active = target;
            _nearest = target;
            _elapsed = 0f;
            _duration = Mathf.Max(0f, target.InteractDuration);
            _lastReportedProgress = InteractProgress;

            if (logInteraction)
            {
                Debug.Log("[PlayerInteractor] 开始交互：" + Describe(target) + "，读条 " + _duration.ToString("0.00") + "s。");
            }

            InteractionStarted?.Invoke(target);
            InteractProgressChanged?.Invoke(_lastReportedProgress);
            return true;
        }

        /// <summary>
        /// 推进读条：完成返回 true；读条中被受击 / 位移超容差等内部原因打断时返回 false 且
        /// <see cref="IsInteracting"/> 变为 false，调用方需据此退出 Interact 状态。
        /// </summary>
        public bool TickInteraction(float deltaTime)
        {
            if (_active == null)
            {
                return false;
            }

            float step = Mathf.Max(0f, deltaTime);
            IInteractable target = _active;

            if (!IsAlive(target))
            {
                FinishInteraction(false);
                return false;
            }

            _elapsed += step;
            bool completed = target.TickInteract(step);

            if (completed)
            {
                FinishInteraction(true);
                return true;
            }

            // 目标内部通道被打断时 TickInteract 返回 false 但 IsInteracting 已为 false。
            IInteractionProgressSource progressSource = target as IInteractionProgressSource;
            if (progressSource != null && !progressSource.IsInteracting)
            {
                FinishInteraction(false);
                return false;
            }

            float progress = InteractProgress;
            if (Mathf.Abs(progress - _lastReportedProgress) >= 0.001f)
            {
                _lastReportedProgress = progress;
                InteractProgressChanged?.Invoke(progress);
            }

            return false;
        }

        /// <summary>主动取消读条（不消耗资源，可重复调用）。</summary>
        public void CancelInteraction()
        {
            if (_active == null)
            {
                return;
            }

            FinishInteraction(false);
        }

        // ───────────────────────────── 内部 ─────────────────────────────

        private void FinishInteraction(bool completed)
        {
            IInteractable target = _active;
            _active = null;
            _elapsed = 0f;
            _duration = 0f;

            if (IsAlive(target))
            {
                if (!completed)
                {
                    // 正常完成后目标的通道已经收尾；这里只处理打断路径，CancelInteract 可重复调用。
                    target.CancelInteract();
                }
            }

            if (completed)
            {
                if (logInteraction)
                {
                    Debug.Log("[PlayerInteractor] 交互完成：" + Describe(target));
                }

                _lastReportedProgress = 1f;
                InteractProgressChanged?.Invoke(1f);
                InteractionCompleted?.Invoke(target);
                RaiseLootPanelEvents(target);
            }
            else
            {
                if (logInteraction)
                {
                    Debug.Log("[PlayerInteractor] 交互取消：" + Describe(target));
                }

                _lastReportedProgress = 0f;
                InteractProgressChanged?.Invoke(0f);
                InteractionCanceled?.Invoke(target);
            }
        }

        /// <summary>
        /// 开箱 / 搜尸完成后，若仍有剩余战利品则广播给 T4 打开双栏面板。
        /// 必须在 TickInteract 返回 true 之后调用：LootContainer 的 Opened 事件早于自动拾取，
        /// 在 Opened 回调里读 Contents 会误判（详见 LootContainer.CompleteOpening）。
        /// </summary>
        private void RaiseLootPanelEvents(IInteractable target)
        {
            LootContainer container = target as LootContainer;
            if (container != null && container.Contents != null && container.Contents.Count > 0)
            {
                LootContainerOpened?.Invoke(container);
            }

            CorpseLootable corpse = target as CorpseLootable;
            if (corpse != null && corpse.Contents != null && corpse.Contents.Count > 0)
            {
                CorpseLootCompleted?.Invoke(corpse);
            }
        }

        /// <summary>接口引用可能指向已销毁的 MonoBehaviour，不能直接用 != null 判断。</summary>
        private static bool IsAlive(IInteractable target)
        {
            if (target == null)
            {
                return false;
            }

            UnityEngine.Object unityObject = target as UnityEngine.Object;
            if (ReferenceEquals(unityObject, null))
            {
                return true;
            }

            return unityObject != null;
        }

        private static string Describe(IInteractable target)
        {
            if (target == null)
            {
                return "<null>";
            }

            Component component = target as Component;
            return component != null ? component.name + "(" + target.GetType().Name + ")" : target.GetType().Name;
        }
    }
}
