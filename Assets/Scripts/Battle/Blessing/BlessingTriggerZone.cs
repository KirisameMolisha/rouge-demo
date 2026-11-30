using Rouge.Battle.Player;
using UnityEngine;

namespace Rouge.Battle.Blessing
{
    /// <summary>
    /// ▸ 模块：BlessingTriggerZone（赐福触发区）
    ///   是什么：挂在带 BoxCollider2D 的触发器上，玩家进入时向 <see cref="BlessingRunState.Active"/>
    ///           请求一次赐福三选一。
    ///   怎么用：场景构建器把它放在赐福区入口，并用 segmentIndex 标记区域编号；
    ///           oneShotPerRun 默认 true，每个区域每局只触发一次。
    ///   约束：本组件只负责“触发请求”，不直接改属性、不拉黑任何赐福；
    ///         弹窗与暂停逻辑由 BattleBlessingCoordinator / BattlePlayerUIBridge 处理。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class BlessingTriggerZone : MonoBehaviour
    {
        [Tooltip("区域编号：0 为进场赐福，1/2 为场景赐福区；仅用于表现与调试。")]
        [SerializeField] private int segmentIndex = 1;

        [Tooltip("每个区域每局只触发一次；关闭后每次重新进入都可能再次请求（仍受每局总次数上限约束）。")]
        [SerializeField] private bool oneShotPerRun = true;

        [Tooltip("请求失败时输出警告（达到每局上限属于正常情况，不输出）。")]
        [SerializeField] private bool logWhenOfferUnavailable = true;

        private bool _fired;

        /// <summary>区域编号。</summary>
        public int SegmentIndex
        {
            get { return segmentIndex; }
        }

        /// <summary>本区域本局是否已触发过。</summary>
        public bool HasFired
        {
            get { return _fired; }
        }

        /// <summary>测试 / 场景构建器注入区域编号与是否每局一次。</summary>
        public void Configure(int segmentIndex, bool oneShotPerRun = true)
        {
            this.segmentIndex = segmentIndex;
            this.oneShotPerRun = oneShotPerRun;
        }

        /// <summary>允许本区域再次触发（新一局复用同一场景对象时调用）。</summary>
        public void ResetZone()
        {
            _fired = false;
        }

        private void Awake()
        {
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            if (box != null)
            {
                box.isTrigger = true;
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (_fired || other == null)
            {
                return;
            }

            JoannaPlayer player = other.GetComponentInParent<JoannaPlayer>();
            if (player == null)
            {
                return;
            }

            BlessingRunState state = BlessingRunState.Active;
            if (state == null)
            {
                // 状态尚未就绪时不消耗本区域，等玩家再次进入或状态生成后重试。
                return;
            }

            string reason;
            bool presented = state.RequestOffer(segmentIndex, out reason);
            if (oneShotPerRun)
            {
                _fired = true;
            }

            if (!presented
                && logWhenOfferUnavailable
                && !string.IsNullOrEmpty(reason)
                && !reason.Contains("上限"))
            {
                Debug.LogWarning("[赐福区] 区域 " + segmentIndex + " 触发失败：" + reason);
            }
        }
    }
}
