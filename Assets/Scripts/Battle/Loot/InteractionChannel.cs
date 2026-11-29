using System;
using Rouge.Battle.Combat;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>读条推进结果。</summary>
    public enum InteractTickResult
    {
        /// <summary>当前没有在交互。</summary>
        None = 0,

        /// <summary>读条进行中。</summary>
        Running = 1,

        /// <summary>读条完成（调用方执行开箱 / 拾取）。</summary>
        Completed = 2,

        /// <summary>被受击 / 移动 / 主动取消打断。</summary>
        Canceled = 3
    }

    /// <summary>
    /// ▸ 模块：InteractionChannel（通用交互读条状态机）
    ///   是什么：把"开始读条 → 每帧推进 → 受击打断 / 位移打断 / 主动取消 → 完成"这段逻辑收进一个可复用类，
    ///           搜刮容器、敌人尸体、地面掉落三处共用，避免三份重复代码。
    ///   打断规则（GDD 3.1）：读条期间受击立即中断；主动移动 / 攻击 / 取消立即中断；打断不消耗任何资源。
    ///   注意：主动移动打断由 T3 玩家侧显式调用 <see cref="Cancel"/>；这里的位移超容差只是安全网
    ///         （例如被撞开、被击退），不能替代输入侧的主动取消。
    /// </summary>
    public sealed class InteractionChannel
    {
        private readonly MonoBehaviour _host;
        private readonly float _defaultMoveTolerance;

        private float _duration;
        private float _elapsed;
        private float _moveTolerance;
        private Health _interactorHealth;
        private bool _running;

        /// <summary>构造一个读条通道。</summary>
        /// <param name="host">宿主组件（用于判断宿主是否被销毁）。</param>
        /// <param name="moveTolerance">允许的位移容差（米），超过即视为"移动打断"。</param>
        public InteractionChannel(MonoBehaviour host, float moveTolerance = 0.1f)
        {
            _host = host;
            _defaultMoveTolerance = Mathf.Max(0.01f, moveTolerance);
            _moveTolerance = _defaultMoveTolerance;
        }

        /// <summary>本次交互需要的读条时长（秒）；0 表示瞬时完成。</summary>
        public float Duration
        {
            get { return _duration; }
            set { _duration = Mathf.Max(0f, value); }
        }

        /// <summary>已读条时长（秒）。</summary>
        public float Elapsed
        {
            get { return _elapsed; }
        }

        /// <summary>0~1 的读条进度。</summary>
        public float Progress
        {
            get
            {
                if (_duration <= 0f)
                {
                    return _running ? 1f : 0f;
                }

                return Mathf.Clamp01(_elapsed / _duration);
            }
        }

        /// <summary>是否正在读条。</summary>
        public bool IsRunning
        {
            get { return _running; }
        }

        /// <summary>当前交互者（未读条时为 null）。</summary>
        public GameObject Interactor { get; private set; }

        /// <summary>开始读条时交互者所在位置（位移打断基准）。</summary>
        public Vector2 AnchorPosition { get; private set; }

        /// <summary>允许的位移容差（米）。</summary>
        public float MoveTolerance
        {
            get { return _moveTolerance; }
            set { _moveTolerance = Mathf.Max(0.01f, value); }
        }

        /// <summary>进度变化（0~1）。</summary>
        public event Action<float> ProgressChanged;

        /// <summary>开始读条。</summary>
        public event Action<GameObject> Started;

        /// <summary>读条完成。</summary>
        public event Action Completed;

        /// <summary>读条被打断（参数为原因：受击 / 移动 / 主动取消 / …）。</summary>
        public event Action<string> Canceled;

        /// <summary>开始读条；交互者为空时返回 false。</summary>
        public bool Begin(GameObject interactor)
        {
            if (interactor == null)
            {
                return false;
            }

            if (_running)
            {
                Cancel("重新开始");
            }

            Interactor = interactor;
            AnchorPosition = interactor.transform.position;
            _elapsed = 0f;
            _running = true;
            _moveTolerance = _defaultMoveTolerance;
            BindInteractorHealth(interactor);
            Started?.Invoke(interactor);
            ProgressChanged?.Invoke(Progress);
            return true;
        }

        /// <summary>推进读条；返回本次推进的结果。</summary>
        public InteractTickResult Tick(float deltaTime)
        {
            if (!_running)
            {
                return InteractTickResult.None;
            }

            if (_host == null)
            {
                Cancel("宿主失效");
                return InteractTickResult.Canceled;
            }

            if (Interactor == null)
            {
                Cancel("交互者失效");
                return InteractTickResult.Canceled;
            }

            if (_interactorHealth != null && _interactorHealth.IsDead)
            {
                Cancel("交互者死亡");
                return InteractTickResult.Canceled;
            }

            if (Vector2.Distance(Interactor.transform.position, AnchorPosition) > _moveTolerance)
            {
                Cancel("移动");
                return InteractTickResult.Canceled;
            }

            _elapsed += Mathf.Max(0f, deltaTime);
            if (_duration <= 0f || _elapsed >= _duration)
            {
                Complete();
                return InteractTickResult.Completed;
            }

            ProgressChanged?.Invoke(Progress);
            return InteractTickResult.Running;
        }

        /// <summary>主动取消（不消耗资源，可重复调用）。</summary>
        public void Cancel(string reason)
        {
            if (!_running)
            {
                return;
            }

            _running = false;
            UnbindInteractorHealth();
            string finalReason = string.IsNullOrEmpty(reason) ? "取消" : reason;
            // 先广播再清空交互者：订阅方（UI / 反馈）可能需要知道是谁被打断。
            Canceled?.Invoke(finalReason);
            Interactor = null;
        }

        private void Complete()
        {
            _running = false;
            _elapsed = Mathf.Max(_elapsed, _duration);
            UnbindInteractorHealth();
            ProgressChanged?.Invoke(1f);
            Completed?.Invoke();
            Interactor = null;
        }

        private void BindInteractorHealth(GameObject interactor)
        {
            UnbindInteractorHealth();
            _interactorHealth = LootInteractorUtility.FindHealth(interactor);
            if (_interactorHealth != null)
            {
                _interactorHealth.Damaged += OnInteractorDamaged;
            }
        }

        private void UnbindInteractorHealth()
        {
            if (_interactorHealth != null)
            {
                _interactorHealth.Damaged -= OnInteractorDamaged;
                _interactorHealth = null;
            }
        }

        private void OnInteractorDamaged(DamageInfo damage, int appliedDamage)
        {
            Cancel("受击");
        }
    }
}
