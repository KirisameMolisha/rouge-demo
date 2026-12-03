using System;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 单局双风险轴控制器：腐化（0~100，受永久腐化下限约束）与理智（0~100），
    /// 并累积本局经验。场景内唯一实例通过 <see cref="Active"/> 暴露给其它系统。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RunAxesController : MonoBehaviour, IRunAxesService
    {
        public const int AxisMin = ConfigConstants.Run.AxisMin;
        public const int AxisMax = ConfigConstants.Run.AxisMax;
        public const int DefaultSanity = ConfigConstants.Run.DefaultSanity;

        /// <summary>当前场景中的双轴控制器；不存在时为 null。</summary>
        public static RunAxesController Active { get; private set; }

        [Header("初始值（未从出战佣兵初始化时使用）")]
        [SerializeField] private int startingCorruption = 0;
        [SerializeField] [Range(AxisMin, AxisMax)] private int startingSanity = DefaultSanity;

        [Header("场景启动时自动从出战存档初始化")]
        [SerializeField] private bool autoInitializeFromActiveSession = true;

        private int _corruption;
        private int _sanity = DefaultSanity;
        private int _gainedExp;
        private int _permanentCorruptionFloor;
        private bool _initialized;

        /// <inheritdoc />
        public int Corruption { get { return _corruption; } }

        /// <inheritdoc />
        public int Sanity { get { return _sanity; } }

        /// <inheritdoc />
        public int GainedExp { get { return _gainedExp; } }

        /// <inheritdoc />
        public int PermanentCorruptionFloor { get { return _permanentCorruptionFloor; } }

        /// <summary>是否已从佣兵或默认值完成初始化。</summary>
        public bool IsInitialized { get { return _initialized; } }

        /// <summary>腐化是否已满。</summary>
        public bool IsCorruptionFull { get { return _corruption >= AxisMax; } }

        /// <summary>理智是否已归零。</summary>
        public bool IsInsane { get { return _sanity <= AxisMin; } }

        /// <inheritdoc />
        public event Action<int, int> AxesChanged;

        /// <inheritdoc />
        public event Action CorruptionReachedFull;

        /// <inheritdoc />
        public event Action SanityReachedZero;

        /// <summary>本局经验累积变化时触发。</summary>
        public event Action<int> ExperienceChanged;

        private void Awake()
        {
            Active = this;
        }

        private void Start()
        {
            if (!autoInitializeFromActiveSession || _initialized)
            {
                return;
            }

            try
            {
                if (!RunSessionContext.HasExplicitMercenaryId)
                {
                    RunSessionContext.InvalidateCache();
                }

                ISaveService save = AppServices.Save;
                SaveSlotData data;
                SaveError error;
                string message;
                if (save == null
                    || !save.TryLoadSlot(RunSessionContext.ActiveSlotIndex, out data, out error, out message)
                    || data == null
                    || data.hub == null)
                {
                    return;
                }

                string mercenaryId = RunSessionContext.ResolveActiveMercenaryId(save);
                SaveMercenary mercenary = data.hub.FindMercenary(mercenaryId);
                if (mercenary != null)
                {
                    InitializeFromMercenary(mercenary);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[RunAxesController] 自动初始化出战双轴失败：" + exception.Message);
            }
        }

        private void OnDestroy()
        {
            if (Active == this)
            {
                Active = null;
            }
        }

        /// <summary>用出战佣兵的存档数据初始化双轴与永久腐化下限，并清空本局经验。</summary>
        public void InitializeFromMercenary(SaveMercenary mercenary)
        {
            if (mercenary == null)
            {
                return;
            }

            _permanentCorruptionFloor = Mathf.Clamp(mercenary.permanentCorruptionFloor, AxisMin, AxisMax);
            _corruption = Mathf.Clamp(mercenary.corruption, _permanentCorruptionFloor, AxisMax);
            _sanity = Mathf.Clamp(mercenary.sanity, AxisMin, AxisMax);
            _gainedExp = 0;
            _initialized = true;

            RaiseAxesChanged();
            RaiseExperienceChanged();
        }

        /// <summary>增加腐化（负数为降低），结果收敛到 [PermanentCorruptionFloor, 100]。</summary>
        public void AddCorruption(int delta)
        {
            if (delta == 0)
            {
                return;
            }

            int previous = _corruption;
            _corruption = Mathf.Clamp(previous + delta, _permanentCorruptionFloor, AxisMax);
            if (_corruption == previous)
            {
                return;
            }

            RaiseAxesChanged();

            if (previous < AxisMax && _corruption >= AxisMax)
            {
                Action handler = CorruptionReachedFull;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        /// <summary>增加理智（负数为降低），结果收敛到 [0, 100]。</summary>
        public void AddSanity(int delta)
        {
            if (delta == 0)
            {
                return;
            }

            int previous = _sanity;
            _sanity = Mathf.Clamp(previous + delta, AxisMin, AxisMax);
            if (_sanity == previous)
            {
                return;
            }

            RaiseAxesChanged();

            if (previous > AxisMin && _sanity <= AxisMin)
            {
                Action handler = SanityReachedZero;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        /// <summary>累计本局经验；非正数会被忽略。</summary>
        public void AddExperience(int amount)
        {
            if (amount <= 0)
            {
                return;
            }

            _gainedExp += amount;
            RaiseExperienceChanged();
        }

        /// <summary>直接设置永久腐化下限，并把当前腐化抬到下限之上。</summary>
        public void SetPermanentCorruptionFloor(int floor)
        {
            _permanentCorruptionFloor = Mathf.Clamp(floor, AxisMin, AxisMax);
            if (_corruption < _permanentCorruptionFloor)
            {
                int previous = _corruption;
                _corruption = _permanentCorruptionFloor;
                RaiseAxesChanged();

                if (previous < AxisMax && _corruption >= AxisMax)
                {
                    Action handler = CorruptionReachedFull;
                    if (handler != null)
                    {
                        handler();
                    }
                }
            }
        }

        /// <summary>恢复到组件上配置的初始值（不影响永久腐化下限）。</summary>
        public void ResetToDefaults()
        {
            _permanentCorruptionFloor = AxisMin;
            _corruption = Mathf.Clamp(startingCorruption, _permanentCorruptionFloor, AxisMax);
            _sanity = Mathf.Clamp(startingSanity, AxisMin, AxisMax);
            _gainedExp = 0;
            _initialized = true;

            RaiseAxesChanged();
            RaiseExperienceChanged();
        }

        private void RaiseAxesChanged()
        {
            Action<int, int> handler = AxesChanged;
            if (handler != null)
            {
                handler(_corruption, _sanity);
            }
        }

        private void RaiseExperienceChanged()
        {
            Action<int> handler = ExperienceChanged;
            if (handler != null)
            {
                handler(_gainedExp);
            }
        }
    }
}
