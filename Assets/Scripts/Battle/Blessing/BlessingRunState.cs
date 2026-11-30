using System;
using System.Collections.Generic;
using Rouge.Battle.Build;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Blessing
{
    /// <summary>
    /// 一次赐福三选一的内容：来自哪个区域，以及恰好 3 张候选。
    /// </summary>
    public readonly struct BlessingOffer
    {
        /// <summary>触发本次赐福的区域编号（0 为进场赐福，1/2 为场景赐福区）。</summary>
        public readonly int SegmentIndex;

        /// <summary>候选条目；正常情况下长度为 3。</summary>
        public readonly BlessingDefinitionSO[] Options;

        public BlessingOffer(int segmentIndex, BlessingDefinitionSO[] options)
        {
            SegmentIndex = segmentIndex;
            Options = options;
        }

        /// <summary>是否包含可用候选。</summary>
        public bool IsValid
        {
            get { return Options != null && Options.Length > 0 && Options[0] != null; }
        }
    }

    /// <summary>
    /// ▸ 模块：BlessingRunState（本局赐福状态）
    ///   是什么：管理本局赐福三选一的请求、待处理弹窗、已接受列表与每局次数上限；
    ///           接受时把效果注册到 PlayerStatAggregator，邪神赐福额外增加腐化。
    ///   怎么用：场景内唯一实例通过 <see cref="Active"/> 暴露；赐福区 / 进场协调器调
    ///           <see cref="RequestOffer"/>，UI 调 <see cref="Accept"/> / <see cref="RejectAll"/>。
    ///   约束（用户 m03844 拍板）：
    ///     · 全拒只关闭当次、本区域不补发，**不把候选列入排除集**；本局后续区域仍可重新抽到；
    ///     · 只有已接受条目的 ID 会进入 excludedIds，避免同一赐福重复提供；
    ///     · 效果数值只来自 <see cref="BlessingDefinitionSO.modifiers"/>，本类不写死任何数值。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlessingRunState : MonoBehaviour
    {
        /// <summary>当前场景中的赐福状态；不存在时为 null。</summary>
        public static BlessingRunState Active { get; private set; }

        [Header("数据")]
        [Tooltip("本局赐福池；留空时由进场协调器 / 场景构建器注入。")]
        [SerializeField] private BlessingPoolSO pool;

        [Tooltip("未显式注入双轴服务时，自动读取场景内的 RunAxesController。")]
        [SerializeField] private bool autoResolveSceneReferences = true;

        [Header("随机")]
        [Tooltip("随机种子；SetRandomSeed / ResetRunState 会用它重建随机源，便于复现。")]
        [SerializeField] private int randomSeed = 20261130;

        private IRunAxesService _axes;
        private System.Random _rng;
        private readonly List<BlessingDefinitionSO> _accepted = new List<BlessingDefinitionSO>();
        private readonly HashSet<string> _acceptedIds = new HashSet<string>();
        private readonly List<string> _rejectedIds = new List<string>();
        private readonly List<BlessingDefinitionSO> _optionScratch = new List<BlessingDefinitionSO>(3);
        private BlessingOffer _pendingOffer;
        private bool _hasPendingOffer;
        private int _offersPresented;

        /// <summary>本次三选一呈现时触发（UI 据此弹出面板）。</summary>
        public event Action<BlessingOffer> OfferPresented;

        /// <summary>本次三选一结束时触发；参数为被接受的赐福，全部拒绝时为 null。</summary>
        public event Action<BlessingDefinitionSO> OfferResolved;

        /// <summary>当前赐福池。</summary>
        public BlessingPoolSO Pool
        {
            get { return pool; }
        }

        /// <summary>已接受赐福（按接受顺序）。</summary>
        public IReadOnlyList<BlessingDefinitionSO> Accepted
        {
            get { return _accepted; }
        }

        /// <summary>
        /// 历史拒绝过的 ID（仅记录，**不参与排除**；用于统计与调试）。
        /// 用户 m03844 拍板：全拒不拉黑，因此本集合不会传给 TryBuildOffer。
        /// </summary>
        public IReadOnlyList<string> RejectedIds
        {
            get { return _rejectedIds; }
        }

        /// <summary>是否存在待处理的赐福三选一。</summary>
        public bool HasPendingOffer
        {
            get { return _hasPendingOffer; }
        }

        /// <summary>当前待处理的三选一；无待处理时为 default。</summary>
        public BlessingOffer PendingOffer
        {
            get { return _pendingOffer; }
        }

        /// <summary>本局已成功弹出的三选一次数。</summary>
        public int OfferCount
        {
            get { return _offersPresented; }
        }

        /// <summary>本局三选一上限（来自池配置）。</summary>
        public int MaxOffersPerRun
        {
            get { return pool != null ? Mathf.Max(1, pool.maxOffersPerRun) : 0; }
        }

        /// <summary>本局三选一次数是否已达上限。</summary>
        public bool IsExhausted
        {
            get { return pool != null && _offersPresented >= MaxOffersPerRun; }
        }

        /// <summary>本局当前理智（无场景双轴时为默认理智）。</summary>
        public int CurrentSanity
        {
            get
            {
                IRunAxesService axes = ResolveAxes();
                return axes != null ? axes.Sanity : RunAxesController.DefaultSanity;
            }
        }

        private void Awake()
        {
            Active = this;
            EnsureRandom();
        }

        private void OnDestroy()
        {
            UnregisterAcceptedSources();
            if (Active == this)
            {
                Active = null;
            }
        }

        /// <summary>
        /// 测试 / 场景构建器注入：绑定赐福池与双轴服务，并重置本局状态。
        /// </summary>
        public void Configure(BlessingPoolSO blessingPool, IRunAxesService axes = null)
        {
            pool = blessingPool;
            _axes = axes;
            ResetRunState();
        }

        /// <summary>重建随机源，便于探针用固定种子复现抽选结果。</summary>
        public void SetRandomSeed(int seed)
        {
            randomSeed = seed;
            _rng = new System.Random(seed);
        }

        /// <summary>
        /// 请求弹出一次三选一。成功后置为待处理并通过 <see cref="OfferPresented"/> 通知 UI。
        /// 同一时间只允许一个待处理弹窗；达到每局上限后返回 false。
        /// </summary>
        /// <param name="segmentIndex">区域编号（用于表现 / 调试）。</param>
        /// <param name="reason">失败原因；成功时为 null。</param>
        public bool RequestOffer(int segmentIndex, out string reason)
        {
            reason = null;
            if (_hasPendingOffer)
            {
                reason = "当前已有待处理的赐福三选一";
                return false;
            }

            BlessingPoolSO resolvedPool = pool;
            if (resolvedPool == null)
            {
                reason = "未配置赐福池";
                return false;
            }

            int maxOffers = Mathf.Max(1, resolvedPool.maxOffersPerRun);
            if (_offersPresented >= maxOffers)
            {
                reason = "本局赐福次数已达上限（" + maxOffers + " 次）";
                return false;
            }

            IRunAxesService axes = ResolveAxes();
            int sanity = axes != null ? axes.Sanity : RunAxesController.DefaultSanity;
            string buildReason;
            if (!resolvedPool.TryBuildOffer(sanity, _acceptedIds, EnsureRandom(), _optionScratch, out buildReason))
            {
                reason = buildReason;
                return false;
            }

            BlessingDefinitionSO[] options = _optionScratch.ToArray();
            _pendingOffer = new BlessingOffer(segmentIndex, options);
            _hasPendingOffer = true;
            _offersPresented++;

            Action<BlessingOffer> handler = OfferPresented;
            if (handler != null)
            {
                handler(_pendingOffer);
            }

            return true;
        }

        /// <summary>
        /// 接受当前待处理三选一中的第 index 张（0 基）。成功时应用效果并触发 OfferResolved。
        /// </summary>
        public bool Accept(int index)
        {
            if (!_hasPendingOffer)
            {
                return false;
            }

            BlessingDefinitionSO[] options = _pendingOffer.Options;
            if (options == null || index < 0 || index >= options.Length)
            {
                return false;
            }

            BlessingDefinitionSO blessing = options[index];
            if (blessing == null || _acceptedIds.Contains(blessing.Id))
            {
                return false;
            }

            _hasPendingOffer = false;
            _pendingOffer = default(BlessingOffer);

            _accepted.Add(blessing);
            _acceptedIds.Add(blessing.Id);
            ApplyBlessing(blessing);

            Action<BlessingDefinitionSO> handler = OfferResolved;
            if (handler != null)
            {
                handler(blessing);
            }

            return true;
        }

        /// <summary>
        /// 全部拒绝：关闭当次弹窗并清空待处理状态，本区域不补发。
        /// 只把候选写入 <see cref="RejectedIds"/> 作为历史记录，**不拉黑**、不进入后续排除集。
        /// </summary>
        public bool RejectAll()
        {
            if (!_hasPendingOffer)
            {
                return false;
            }

            BlessingDefinitionSO[] options = _pendingOffer.Options;
            if (options != null)
            {
                for (int i = 0; i < options.Length; i++)
                {
                    BlessingDefinitionSO blessing = options[i];
                    if (blessing == null || string.IsNullOrEmpty(blessing.Id))
                    {
                        continue;
                    }

                    if (!_rejectedIds.Contains(blessing.Id))
                    {
                        _rejectedIds.Add(blessing.Id);
                    }
                }
            }

            _hasPendingOffer = false;
            _pendingOffer = default(BlessingOffer);

            Action<BlessingDefinitionSO> handler = OfferResolved;
            if (handler != null)
            {
                handler(null);
            }

            return true;
        }

        /// <summary>重置本局状态（新一局 / 探针重跑）：清空接受、拒绝记录与次数计数，并重置随机源。</summary>
        public void ResetRunState()
        {
            UnregisterAcceptedSources();
            _accepted.Clear();
            _acceptedIds.Clear();
            _rejectedIds.Clear();
            _optionScratch.Clear();
            _hasPendingOffer = false;
            _pendingOffer = default(BlessingOffer);
            _offersPresented = 0;
            _rng = new System.Random(randomSeed);
        }

        private void ApplyBlessing(BlessingDefinitionSO blessing)
        {
            PlayerStatAggregator aggregator = PlayerStatAggregator.Active;
            BuildStatModifier[] modifiers = blessing.Modifiers;
            if (aggregator != null && modifiers.Length > 0)
            {
                aggregator.RegisterSource(blessing, modifiers);
            }

            if (blessing.IsEvilPantheon && blessing.CorruptionGain > 0)
            {
                IRunAxesService axes = ResolveAxes();
                if (axes != null)
                {
                    axes.AddCorruption(blessing.CorruptionGain);
                }
                else
                {
                    Debug.LogWarning("[赐福] 邪神赐福「" + blessing.DisplayName + "」缺少双轴服务，腐化代价未写入。");
                }
            }
        }

        private void UnregisterAcceptedSources()
        {
            if (_accepted.Count == 0)
            {
                return;
            }

            PlayerStatAggregator aggregator = PlayerStatAggregator.Active;
            if (aggregator == null)
            {
                return;
            }

            for (int i = 0; i < _accepted.Count; i++)
            {
                if (_accepted[i] != null)
                {
                    aggregator.UnregisterSource(_accepted[i]);
                }
            }
        }

        private IRunAxesService ResolveAxes()
        {
            if (_axes != null)
            {
                return _axes;
            }

            if (!autoResolveSceneReferences)
            {
                return null;
            }

            RunAxesController controller = RunAxesController.Active;
            return controller != null ? (IRunAxesService)controller : null;
        }

        private System.Random EnsureRandom()
        {
            if (_rng == null)
            {
                _rng = new System.Random(randomSeed);
            }

            return _rng;
        }
    }
}
