using System;
using System.Collections.Generic;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// 单局终局仲裁与落盘。
    ///
    /// 仲裁优先级（从高到低）：
    /// 真死亡（血量归零） &gt; 篡夺（腐化满值） &gt; 疯狂（理智归零） &gt; 撤离。
    ///
    /// 同帧规则：
    /// · 血量归零会立即结算，保证“先扣理智/腐化、后扣血量”时真死亡仍然胜出；
    /// · 软死亡（疯狂/篡夺）先标记待决，由 <see cref="LateUpdate"/> 或显式
    ///   <see cref="EvaluateAndSettleIfNeeded"/> 在帧尾统一收口，给同帧后到的真死亡留出覆盖窗口；
    /// · 一旦 <see cref="IsSettled"/> 为 true，任何再次触发都不再落盘、不再派发事件。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RunOutcomeArbitrator : MonoBehaviour
    {
        /// <summary>当前场景中的终局仲裁器；不存在时为 null。</summary>
        public static RunOutcomeArbitrator Active { get; private set; }

        [Header("帧尾自动收口软死亡")]
        [SerializeField] private bool autoSettleOnLateUpdate = true;

        private ISaveService _saveService;
        private IInventoryService _inventoryService;
        private Health _health;
        private IRunAxesService _axesService;

        private bool _settled;
        private bool _settleInProgress;

        private bool _pendingDeath;
        private RunEndReason _pendingDeathReason = RunEndReason.TrueDeath;

        private bool _pendingExtraction;
        private RunEndReason _pendingExtractionReason = RunEndReason.ExtractedNormal;

        private bool _hasSessionBaseline;
        private string _baselineMercenaryId;
        private int _baselineSlotIndex = -1;
        private int _baselineExperience;
        private int _baselineLevel = 1;

        private RunEndReport _lastReport;

        /// <summary>是否已经完成结算并落盘；完成后永久锁定。</summary>
        public bool IsSettled { get { return _settled; } }

        /// <summary>最近一次结算报告。</summary>
        public RunEndReport LastReport { get { return _lastReport; } }

        /// <summary>当前待决的结局（尚未结算时非 null）；死亡优先于撤离。</summary>
        public RunEndReason? PendingOutcome
        {
            get
            {
                if (_settled)
                {
                    return null;
                }

                if (_pendingDeath)
                {
                    return _pendingDeathReason;
                }

                if (_pendingExtraction)
                {
                    return _pendingExtractionReason;
                }

                return null;
            }
        }

        /// <summary>结算完成且存档已尝试写入后触发；每次出战只会触发一次。</summary>
        public event Action<RunEndReport> RunEnded;

        private void Awake()
        {
            if (Active != null && Active != this)
            {
                Debug.LogWarning(
                    "[RunOutcomeArbitrator] 场景中存在多个终局仲裁器，已禁用重复实例：" + name,
                    this);
                enabled = false;
                return;
            }

            Active = this;
            BindSceneReferences();
        }

        private void Start()
        {
            if (_health == null || _axesService == null)
            {
                Unbind();
                ResolveSceneReferences();
                Subscribe();
            }
            else
            {
                ResolveSceneReferences();
            }

            if (!_hasSessionBaseline)
            {
                CaptureSessionBaseline();
            }
        }

        private void LateUpdate()
        {
            if (!autoSettleOnLateUpdate || _settled || _settleInProgress)
            {
                return;
            }

            if (_pendingDeath || _pendingExtraction)
            {
                EvaluateAndSettleIfNeeded();
            }
        }

        private void OnDestroy()
        {
            Unbind();
            if (Active == this)
            {
                Active = null;
            }
        }

        /// <summary>
        /// 注入依赖，便于 EditMode 单测隔离临时存档目录、真实背包模型与手动血条。
        /// 未注入的依赖会在场景中自动查找。
        /// </summary>
        public void Configure(
            ISaveService saveService,
            IInventoryService inventoryService,
            Health health,
            IRunAxesService axesService)
        {
            Unbind();
            _saveService = saveService;
            _inventoryService = inventoryService;
            _health = health;
            _axesService = axesService;
            Subscribe();
        }

        /// <summary>
        /// 主动结算：优先消耗待决死亡（TrueDeath &gt; Usurped &gt; Insane），其次待决撤离。
        /// 未满足结算条件时返回 false。
        /// </summary>
        public bool EvaluateAndSettleIfNeeded()
        {
            if (_settled || _settleInProgress)
            {
                return false;
            }

            RunEndReason? outcome = null;
            if (_pendingDeath)
            {
                outcome = _pendingDeathReason;
            }
            else if (_pendingExtraction)
            {
                outcome = _pendingExtractionReason;
            }

            if (!outcome.HasValue)
            {
                return false;
            }

            Settle(outcome.Value);
            return true;
        }

        /// <summary>
        /// 由撤离点调用：请求以常规/快速撤离结束本局。
        /// 若同帧已存在待决死亡，则拒绝撤离并等待死亡结算。
        /// </summary>
        public bool TryFinishByExtraction(bool isQuickExtraction)
        {
            if (_settled || _settleInProgress)
            {
                return false;
            }

            if (_pendingDeath)
            {
                return false;
            }

            _pendingExtraction = true;
            _pendingExtractionReason = isQuickExtraction
                ? RunEndReason.ExtractedQuick
                : RunEndReason.ExtractedNormal;

            // 自动帧尾收口时先只登记请求，给同帧后到的真死亡留出覆盖窗口。
            if (!autoSettleOnLateUpdate)
            {
                return EvaluateAndSettleIfNeeded();
            }

            return true;
        }

        /// <summary>
        /// 由暂停菜单的「放弃撤离」调用：测试与试玩阶段的快速离场入口 —— 主动结束本局，
        /// 并按失败丢包逻辑结算（返回据点），不改变任何撤离、终局与存档规则。
        ///
        /// 结算口径（与 <see cref="RunEndReason.Abandoned"/> 的注释一致）：
        ///   · 随身补给槽 + 主背包全部物品计入 lost，不写入据点仓库
        ///     —— 快速离场同样执行失败口径，本局资源不会带回据点；
        ///   · 佣兵保持 <see cref="MercenaryStatus.Available"/>，经验/等级回退到出战前 baseline，
        ///     本局经验不结算（gainedExpApplied = 0）；
        ///   · 当前腐化/理智写入存档，清空当局快照，随后触发 <see cref="RunEnded"/>。
        ///
        /// 同帧已有待决死亡或撤离请求时拒绝放弃：死亡优先级更高，已完成的撤离也应照常生效，
        /// 避免玩家用「放弃撤离」覆盖一次本可成功的撤离。
        /// </summary>
        /// <param name="report">结算报告；未执行结算（已结算 / 有待决结局）时为 null。</param>
        /// <returns>是否真的按“放弃撤离”完成了结算。</returns>
        public bool NotifyAbandoned(out RunEndReport report)
        {
            report = null;

            if (_settled || _settleInProgress)
            {
                report = _lastReport;
                return false;
            }

            if (_pendingDeath || _pendingExtraction)
            {
                return false;
            }

            Settle(RunEndReason.Abandoned);
            report = _lastReport;
            return true;
        }

        /// <summary>无参重载：只关心是否结算成功时使用。</summary>
        public bool NotifyAbandoned()
        {
            RunEndReport ignored;
            return NotifyAbandoned(out ignored);
        }

        /// <summary>在出战开始时快照佣兵的原始经验/等级，供疯狂/篡夺回退使用。</summary>
        public void CaptureSessionBaseline()
        {
            _hasSessionBaseline = false;
            _baselineMercenaryId = null;
            _baselineSlotIndex = -1;

            ISaveService save = ResolveSaveService();
            if (save == null)
            {
                return;
            }

            int slotIndex = RunSessionContext.ActiveSlotIndex;
            SaveSlotData slotData;
            SaveError error;
            string message;
            if (!save.TryLoadSlot(slotIndex, out slotData, out error, out message)
                || slotData == null
                || slotData.hub == null)
            {
                return;
            }

            string mercenaryId = RunSessionContext.ResolveActiveMercenaryId(save);
            SaveMercenary mercenary = slotData.hub.FindMercenary(mercenaryId);
            if (mercenary == null)
            {
                return;
            }

            _hasSessionBaseline = true;
            _baselineMercenaryId = mercenary.id;
            _baselineSlotIndex = slotIndex;
            _baselineExperience = Mathf.Max(0, mercenary.experience);
            _baselineLevel = Mathf.Max(1, mercenary.level);
        }

        private void BindSceneReferences()
        {
            Unbind();
            ResolveSceneReferences();
            Subscribe();
        }

        private void ResolveSceneReferences()
        {
            if (_inventoryService == null)
            {
                PlayerInventory playerInventory = FindObjectOfType<PlayerInventory>();
                if (playerInventory != null)
                {
                    _inventoryService = playerInventory.Inventory;
                }
            }

            if (_inventoryService == null)
            {
                JoannaPlayer bagOwner = FindObjectOfType<JoannaPlayer>();
                if (bagOwner != null && bagOwner.Bag != null)
                {
                    _inventoryService = bagOwner.Bag;
                }
            }

            if (_health == null)
            {
                JoannaPlayer player = FindObjectOfType<JoannaPlayer>();
                if (player != null)
                {
                    _health = player.Health;
                }
                else
                {
                    _health = FindObjectOfType<Health>();
                }
            }

            if (_axesService == null)
            {
                RunAxesController axes = FindObjectOfType<RunAxesController>();
                if (axes != null)
                {
                    _axesService = axes;
                }
            }
        }

        private void Subscribe()
        {
            if (_health != null)
            {
                _health.Died += OnHealthDied;
            }

            if (_axesService != null)
            {
                _axesService.SanityReachedZero += OnSanityReachedZero;
                _axesService.CorruptionReachedFull += OnCorruptionReachedFull;
            }
        }

        private void Unbind()
        {
            if (_health != null)
            {
                _health.Died -= OnHealthDied;
            }

            if (_axesService != null)
            {
                _axesService.SanityReachedZero -= OnSanityReachedZero;
                _axesService.CorruptionReachedFull -= OnCorruptionReachedFull;
            }

            _inventoryService = null;
            _health = null;
            _axesService = null;
        }

        private void OnHealthDied(DeathCause cause)
        {
            if (_settled || _settleInProgress)
            {
                return;
            }

            // 腐化满值导致的死亡按重度软死亡（篡夺）处理；其余血量归零一律真死亡。
            RunEndReason reason = cause == DeathCause.CorruptionFull
                ? RunEndReason.Usurped
                : RunEndReason.TrueDeath;

            PromotePendingDeath(reason);
            EvaluateAndSettleIfNeeded();
        }

        private void OnSanityReachedZero()
        {
            if (_settled || _settleInProgress)
            {
                return;
            }

            PromotePendingDeath(RunEndReason.Insane);
        }

        private void OnCorruptionReachedFull()
        {
            if (_settled || _settleInProgress)
            {
                return;
            }

            PromotePendingDeath(RunEndReason.Usurped);
        }

        private void PromotePendingDeath(RunEndReason reason)
        {
            if (_settled || !IsDeathReason(reason))
            {
                return;
            }

            if (!_pendingDeath || DeathPriority(reason) > DeathPriority(_pendingDeathReason))
            {
                _pendingDeath = true;
                _pendingDeathReason = reason;
            }
        }

        private void Settle(RunEndReason reason)
        {
            if (_settled)
            {
                return;
            }

            _settled = true;
            _settleInProgress = true;
            _pendingDeath = false;
            _pendingExtraction = false;

            RunEndReport report;
            try
            {
                report = SettleCore(reason);
            }
            catch (Exception exception)
            {
                Debug.LogError("[RunOutcomeArbitrator] 结算异常：" + exception);
                report = BuildFailureReport(reason, exception);
            }
            finally
            {
                _settleInProgress = false;
                _pendingDeath = false;
                _pendingExtraction = false;
            }

            _lastReport = report;
            RaiseRunEnded(report);
        }

        private RunEndReport SettleCore(RunEndReason reason)
        {
            ISaveService saveService = ResolveSaveService();
            int slotIndex = RunSessionContext.ActiveSlotIndex;
            string mercenaryId = RunSessionContext.ActiveMercenaryId;

            int corruption = 0;
            int sanity = RunAxesController.DefaultSanity;
            int gainedExp = 0;
            int axesFloor = 0;
            if (_axesService != null)
            {
                corruption = Mathf.Clamp(_axesService.Corruption, 0, RunAxesController.AxisMax);
                sanity = Mathf.Clamp(_axesService.Sanity, 0, RunAxesController.AxisMax);
                gainedExp = Mathf.Max(0, _axesService.GainedExp);
                axesFloor = Mathf.Clamp(_axesService.PermanentCorruptionFloor, 0, RunAxesController.AxisMax);
            }

            int safeSlotCount = _inventoryService != null
                ? Mathf.Max(0, _inventoryService.SafeSlotCount)
                : 0;

            bool usedInventoryService = _inventoryService != null;
            List<SaveItemStack> exported = ExportCurrentItems(null, safeSlotCount);

            SaveSlotData slotData = null;
            SaveError loadError = SaveError.None;
            string loadMessage = null;
            if (saveService != null)
            {
                if (saveService.TryLoadSlot(slotIndex, out slotData, out loadError, out loadMessage)
                    && slotData != null)
                {
                    if (!RunSessionContext.HasExplicitMercenaryId)
                    {
                        mercenaryId = ResolveMercenaryIdFromSlot(slotData, mercenaryId);
                    }
                }
                else
                {
                    slotData = SaveSlotData.CreateNew(string.Format("自动存档 {0}", slotIndex + 1));
                    if (!string.IsNullOrEmpty(loadMessage))
                    {
                        Debug.LogWarning(
                            "[RunOutcomeArbitrator] 读取存档失败（" + loadError + "），已创建临时槽位数据：" + loadMessage);
                    }
                }
            }
            else
            {
                slotData = SaveSlotData.CreateNew(string.Format("自动存档 {0}", slotIndex + 1));
            }

            EnsureSlotCollections(slotData);

            if (string.IsNullOrEmpty(mercenaryId))
            {
                mercenaryId = RunSessionContext.ActiveMercenaryId;
            }

            if (!usedInventoryService
                && exported.Count == 0
                && slotData.run != null
                && slotData.run.inventory != null
                && slotData.run.inventory.Count > 0)
            {
                exported = ExportSnapshotItems(slotData.run.inventory);
            }

            var extracted = new List<SaveItemStack>();
            var lost = new List<SaveItemStack>();
            ClassifyItems(reason, exported, extracted, lost, safeSlotCount);

            SaveMercenary mercenary = FindOrCreateMercenary(slotData, mercenaryId);
            bool useCapturedBaseline = _hasSessionBaseline
                && _baselineSlotIndex == slotIndex
                && string.Equals(_baselineMercenaryId, mercenary.id, StringComparison.Ordinal);
            int baselineExperience = useCapturedBaseline
                ? _baselineExperience
                : Mathf.Max(0, mercenary.experience);
            int baselineLevel = useCapturedBaseline
                ? _baselineLevel
                : Mathf.Max(1, mercenary.level);

            int gainedExpApplied = ApplyMercenaryOutcome(
                reason,
                mercenary,
                baselineExperience,
                baselineLevel,
                corruption,
                sanity,
                axesFloor,
                gainedExp);

            // M5：技能树是永久成长，任何结局（含真死 / 疯狂 / 篡夺）都把本局解锁与击杀经验写回佣兵档案。
            // 必须在 SaveSlot（line 591）之前写，SaveSlot 会先 Clone 再落盘。
            ApplySkillTreeOutcome(mercenary, slotIndex);

            // v3 修复：其他正在疗养的佣兵，每完成一局结算就消耗 1 局疗养时长，归零后恢复可用。
            // 本局出战佣兵自己的 recoveryRunsRemaining 由 ApplyMercenaryOutcome 的结局分支管理，
            // 因此这里显式跳过它，避免在结算时把所有疗养计数错误清零。
            TickRecoveringMercenaries(slotData.hub, mercenary.id);

            // M7：真死亡 = 永久丧失（GDD 3.6）。结算时直接从名册移除并转移出战位；
            // 招募兜底仍由 HubDataService.EnsureDebtEmergencyRecruit 负责（有流动资产时只提示手动招募，
            // 只有破产才计入欠债），因此结算阶段不主动贷款、也不自动招募。
            if (reason == RunEndReason.TrueDeath)
            {
                RemovePermanentlyLostMercenary(slotData.hub, mercenary);
            }

            if (reason == RunEndReason.ExtractedNormal || reason == RunEndReason.ExtractedQuick)
            {
                for (int i = 0; i < extracted.Count; i++)
                {
                    slotData.hub.warehouseItems.Add(ToWarehouseStack(extracted[i]));
                }
            }

            // 战前预装补给只服务本局：本局结束（撤离/死亡/放弃）后必须清空仓库侧副本，
            // 否则下一局会重复带入同一批消耗品。未接入战斗背包服务的旧流程不做清理，避免误删。
            if (usedInventoryService && slotData.hub.preRunLoadoutItems != null)
            {
                slotData.hub.preRunLoadoutItems.Clear();
            }

            slotData.run.corruption = corruption;
            slotData.run.sanity = sanity;
            slotData.run.corruptionStage = SaveRunSnapshot.ResolveCorruptionStage(corruption);
            ClearRunSnapshot(slotData);

            bool saveSucceeded = false;
            string saveMessage = null;
            if (saveService != null)
            {
                SaveOperationResult result = saveService.SaveSlot(slotIndex, slotData);
                saveSucceeded = result.Success;
                if (!result.Success)
                {
                    saveMessage = result.Message;
                }
            }
            else
            {
                saveMessage = "未找到存档服务，本局结果未写入。";
            }

            if (_inventoryService != null)
            {
                try
                {
                    _inventoryService.ClearAll();
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[RunOutcomeArbitrator] 清空本局背包失败：" + exception.Message);
                }
            }

            if (!saveSucceeded && string.IsNullOrEmpty(saveMessage))
            {
                saveMessage = "存档写入失败，请检查存档目录。";
            }
            else if (!saveSucceeded)
            {
                saveMessage = "存档写入失败，请检查存档目录。" + " " + saveMessage;
            }

            string summary = BuildSummary(
                reason,
                extracted.Count,
                lost.Count,
                mercenaryId,
                gainedExpApplied,
                saveSucceeded,
                saveMessage);

            return new RunEndReport(
                reason,
                slotIndex,
                mercenaryId,
                extracted,
                lost,
                corruption,
                sanity,
                gainedExpApplied,
                saveSucceeded,
                summary);
        }

        private RunEndReport BuildFailureReport(RunEndReason reason, Exception exception)
        {
            int corruption = _axesService != null ? _axesService.Corruption : 0;
            int sanity = _axesService != null ? _axesService.Sanity : RunAxesController.DefaultSanity;
            string summary = string.Format(
                "结算时发生异常：{0}。本局结果可能未写入存档。",
                exception != null ? exception.Message : "未知错误");

            return new RunEndReport(
                reason,
                RunSessionContext.ActiveSlotIndex,
                RunSessionContext.ActiveMercenaryId,
                null,
                null,
                corruption,
                sanity,
                0,
                false,
                summary);
        }

        private ISaveService ResolveSaveService()
        {
            if (_saveService != null)
            {
                return _saveService;
            }

            try
            {
                return AppServices.Save;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private List<SaveItemStack> ExportCurrentItems(SaveSlotData slotData, int safeSlotCount)
        {
            if (_inventoryService != null)
            {
                try
                {
                    List<InventoryItemRecord> records = _inventoryService.ExportItems();
                    if (records != null && records.Count > 0)
                    {
                        return ConvertRecords(records, safeSlotCount);
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[RunOutcomeArbitrator] 导出本局背包失败：" + exception.Message);
                }

                return new List<SaveItemStack>();
            }

            if (slotData != null && slotData.run != null && slotData.run.inventory != null)
            {
                return ExportSnapshotItems(slotData.run.inventory);
            }

            return new List<SaveItemStack>();
        }

        private static List<SaveItemStack> ConvertRecords(List<InventoryItemRecord> records, int safeSlotCount)
        {
            var result = new List<SaveItemStack>(records.Count);
            for (int i = 0; i < records.Count; i++)
            {
                InventoryItemRecord record = records[i];
                if (record == null || string.IsNullOrEmpty(record.itemId) || record.count <= 0)
                {
                    continue;
                }

                ItemPlacement placement = ResolvePlacement(record, safeSlotCount);
                result.Add(SaveItemStack.Create(record.itemId, record.count, record.slotIndex, placement));
            }

            return result;
        }

        /// <summary>
        /// 放置语义收敛：优先使用 <see cref="InventoryItemRecord.placement"/> 显式值，
        /// 其次按「随身槽标记 / 主背包安全格区间」兼容推导。
        ///
        /// · 存档 v3 起 InventoryModel.ExportItems() 会写入真实 placement：
        ///   随身槽 → CarrySlot、安全格 → SafePocket、普通主包 → Backpack；
        /// · 旧调用 / 旧测试若只用 (itemId, count, slotIndex, isQuickSlot) 构造记录，
        ///   placement 默认为 Backpack，这里仍按 slotIndex 落在安全格区间时识别为 SafePocket，
        ///   保证与 v2 行为一致；一旦显式标注为 SafePocket 则不再依赖 slotIndex 猜测。
        /// </summary>
        private static ItemPlacement ResolvePlacement(InventoryItemRecord record, int safeSlotCount)
        {
            if (record == null)
            {
                return ItemPlacement.Backpack;
            }

            if (record.placement == ItemPlacement.SafePocket)
            {
                return ItemPlacement.SafePocket;
            }

            if (record.isQuickSlot)
            {
                return ItemPlacement.CarrySlot;
            }

            if (record.placement == ItemPlacement.CarrySlot)
            {
                return ItemPlacement.CarrySlot;
            }

            // 兼容旧构造：未显式标注 placement 时，按锚点是否落在贴身安全格推导。
            if (record.slotIndex >= 0 && record.slotIndex < safeSlotCount)
            {
                return ItemPlacement.SafePocket;
            }

            return ItemPlacement.Backpack;
        }

        private static List<SaveItemStack> ExportSnapshotItems(IList<SaveItemStack> source)
        {
            var result = new List<SaveItemStack>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                SaveItemStack stack = source[i];
                if (stack != null && !stack.IsEmpty())
                {
                    result.Add(stack.Clone());
                }
            }

            return result;
        }

        private static void ClassifyItems(
            RunEndReason reason,
            List<SaveItemStack> exported,
            List<SaveItemStack> extracted,
            List<SaveItemStack> lost,
            int safeSlotCount)
        {
            for (int i = 0; i < exported.Count; i++)
            {
                SaveItemStack stack = exported[i];
                if (stack == null || stack.IsEmpty())
                {
                    continue;
                }

                if (reason == RunEndReason.ExtractedNormal)
                {
                    extracted.Add(stack);
                    continue;
                }

                if (reason == RunEndReason.ExtractedQuick)
                {
                    // placement 是导出时写下的“实际放置语义”，优先级高于 slotIndex：
                    // 已经离开安全格的道具即便 slotIndex 仍是旧值也不会被误判成安全格物品。
                    bool isSafe = stack.placement == ItemPlacement.SafePocket;
                    if (isSafe)
                    {
                        extracted.Add(stack);
                    }
                    else
                    {
                        lost.Add(stack);
                    }

                    continue;
                }

                lost.Add(stack);
            }
        }

        /// <summary>
        /// M5：把本局技能树状态写回佣兵档案。技能树是永久成长，任何结局（含真死）都保留解锁与击杀经验。
        /// 优先取仍在场的服务；玩家对象已销毁时回退到服务维护的静态快照；
        /// 两者都拿不到时（无据点载荷直启战斗 / 从未初始化技能树）不动存档，避免把旧档清空。
        /// </summary>
        private static void ApplySkillTreeOutcome(SaveMercenary mercenary, int slotIndex)
        {
            if (mercenary == null)
            {
                return;
            }

            List<string> unlockedNodeIds;
            int skillKillExp;
            PlayerSkillTreeService service = PlayerSkillTreeService.Active;
            if (service != null
                && service.IsInitialized
                && string.Equals(service.MercenaryId, mercenary.id, StringComparison.Ordinal))
            {
                service.ExportState(out unlockedNodeIds, out skillKillExp);
            }
            else if (!PlayerSkillTreeService.TryGetLastKnownState(
                         mercenary.id,
                         slotIndex,
                         out unlockedNodeIds,
                         out skillKillExp))
            {
                return;
            }

            mercenary.unlockedSkillNodeIds = unlockedNodeIds;
            mercenary.skillKillExp = Mathf.Max(0, skillKillExp);
        }

        private static int ApplyMercenaryOutcome(
            RunEndReason reason,
            SaveMercenary mercenary,
            int baselineExperience,
            int baselineLevel,
            int corruption,
            int sanity,
            int axesFloor,
            int gainedExp)
        {
            if (mercenary == null)
            {
                return 0;
            }

            switch (reason)
            {
                case RunEndReason.ExtractedNormal:
                case RunEndReason.ExtractedQuick:
                    mercenary.status = MercenaryStatus.Available;
                    mercenary.experience = Mathf.Max(0, baselineExperience + gainedExp);
                    mercenary.level = Mathf.Max(1, baselineLevel);
                    mercenary.corruption = Mathf.Clamp(corruption, 0, 100);
                    mercenary.sanity = Mathf.Clamp(sanity, 0, 100);
                    mercenary.recoveryRunsRemaining = 0;
                    mercenary.permanentCorruptionFloor = Mathf.Clamp(
                        mercenary.permanentCorruptionFloor,
                        0,
                        mercenary.corruption);
                    return gainedExp;

                case RunEndReason.Abandoned:
                    // 主动放弃（测试/试玩快速离场）：佣兵安全归队，但本局经验不结算（回到出战前 baseline）。
                    mercenary.status = MercenaryStatus.Available;
                    mercenary.experience = Mathf.Max(0, baselineExperience);
                    mercenary.level = Mathf.Max(1, baselineLevel);
                    mercenary.corruption = Mathf.Clamp(corruption, 0, 100);
                    mercenary.sanity = Mathf.Clamp(sanity, 0, 100);
                    mercenary.recoveryRunsRemaining = 0;
                    mercenary.permanentCorruptionFloor = Mathf.Clamp(
                        mercenary.permanentCorruptionFloor,
                        0,
                        mercenary.corruption);
                    return 0;

                case RunEndReason.TrueDeath:
                    mercenary.status = MercenaryStatus.Dead;
                    mercenary.experience = 0;
                    mercenary.level = 1;
                    mercenary.corruption = 0;
                    mercenary.sanity = 100;
                    mercenary.permanentCorruptionFloor = 0;
                    mercenary.recoveryRunsRemaining = 0;
                    return 0;

                case RunEndReason.Insane:
                    mercenary.status = MercenaryStatus.Insane;
                    mercenary.experience = Mathf.Max(0, baselineExperience);
                    mercenary.level = Mathf.Max(1, baselineLevel);
                    mercenary.corruption = Mathf.Clamp(corruption, 0, 100);
                    mercenary.sanity = 0;
                    mercenary.recoveryRunsRemaining = 0;
                    mercenary.permanentCorruptionFloor = Mathf.Clamp(
                        axesFloor,
                        0,
                        mercenary.corruption);
                    return 0;

                case RunEndReason.Usurped:
                    int oldFloor = Mathf.Clamp(mercenary.permanentCorruptionFloor, 0, 100);
                    mercenary.status = MercenaryStatus.Usurped;
                    mercenary.experience = Mathf.Max(0, baselineExperience);
                    mercenary.level = Mathf.Max(1, baselineLevel);
                    mercenary.corruption = 100;
                    mercenary.sanity = Mathf.Clamp(sanity, 0, 100);
                    mercenary.recoveryRunsRemaining = 0;
                    int baseFloor = Mathf.Max(oldFloor, Mathf.Clamp(axesFloor, 0, 100));
                    mercenary.permanentCorruptionFloor = Mathf.Min(50, baseFloor + 15);
                    return 0;

                default:
                    return 0;
            }
        }

        private static SaveMercenary FindOrCreateMercenary(SaveSlotData slotData, string mercenaryId)
        {
            EnsureSlotCollections(slotData);

            SaveMercenary mercenary = slotData.hub.FindMercenary(mercenaryId);
            if (mercenary != null)
            {
                return mercenary;
            }

            string displayName = string.Equals(
                mercenaryId,
                RunSessionContext.DefaultMercenaryId,
                StringComparison.Ordinal)
                ? "乔安娜"
                : SaveConstants.DefaultMercenaryName;

            mercenary = SaveMercenary.Create(mercenaryId, displayName);
            mercenary.status = MercenaryStatus.Available;
            slotData.hub.mercenaries.Add(mercenary);
            return mercenary;
        }

        /// <summary>
        /// M7：真死亡永久丧失。从名册删除该佣兵；若该佣兵正占着出战位，
        /// 改派给首个可出战佣兵，没有可出战者时清空出战位，交给 Hub 侧的应急招募兜底。
        /// </summary>
        private static void RemovePermanentlyLostMercenary(SaveHubSnapshot hub, SaveMercenary mercenary)
        {
            if (hub == null || mercenary == null)
            {
                return;
            }

            if (hub.mercenaries != null)
            {
                for (int i = hub.mercenaries.Count - 1; i >= 0; i--)
                {
                    SaveMercenary candidate = hub.mercenaries[i];
                    if (candidate == null || string.Equals(candidate.id, mercenary.id, StringComparison.Ordinal))
                    {
                        hub.mercenaries.RemoveAt(i);
                    }
                }
            }

            if (!string.Equals(hub.activeMercenaryId, mercenary.id, StringComparison.Ordinal))
            {
                return;
            }

            hub.activeMercenaryId = string.Empty;
            if (hub.mercenaries == null)
            {
                return;
            }

            for (int i = 0; i < hub.mercenaries.Count; i++)
            {
                SaveMercenary candidate = hub.mercenaries[i];
                if (candidate != null && candidate.CanDeploy())
                {
                    hub.activeMercenaryId = candidate.id;
                    return;
                }
            }
        }

        private static string ResolveMercenaryIdFromSlot(SaveSlotData slotData, string fallback)
        {
            if (RunSessionContext.HasExplicitMercenaryId && !string.IsNullOrEmpty(fallback))
            {
                return fallback;
            }

            if (slotData != null && slotData.hub != null && slotData.hub.mercenaries != null)
            {
                // v3：据点记录优先（玩家在据点面板选的出战佣兵），失效才回退首名可出战佣兵。
                SaveMercenary active = slotData.hub.FindMercenary(slotData.hub.activeMercenaryId);
                if (active != null && active.CanDeploy())
                {
                    return active.id;
                }

                for (int i = 0; i < slotData.hub.mercenaries.Count; i++)
                {
                    SaveMercenary mercenary = slotData.hub.mercenaries[i];
                    if (mercenary != null && mercenary.CanDeploy())
                    {
                        return mercenary.id;
                    }
                }

                if (slotData.hub.mercenaries.Count > 0 && slotData.hub.mercenaries[0] != null)
                {
                    return slotData.hub.mercenaries[0].id;
                }
            }

            return string.IsNullOrEmpty(fallback)
                ? RunSessionContext.DefaultMercenaryId
                : fallback;
        }

        private static void EnsureSlotCollections(SaveSlotData slotData)
        {
            if (slotData == null)
            {
                return;
            }

            if (slotData.run == null)
            {
                slotData.run = new SaveRunSnapshot();
            }

            if (slotData.run.inventory == null)
            {
                slotData.run.inventory = new List<SaveItemStack>();
            }

            if (slotData.run.openedContainerIds == null)
            {
                slotData.run.openedContainerIds = new List<string>();
            }

            if (slotData.run.brokenContainerIds == null)
            {
                slotData.run.brokenContainerIds = new List<string>();
            }

            if (slotData.hub == null)
            {
                slotData.hub = new SaveHubSnapshot();
            }

            if (slotData.hub.warehouseItems == null)
            {
                slotData.hub.warehouseItems = new List<SaveItemStack>();
            }

            if (slotData.hub.mercenaries == null)
            {
                slotData.hub.mercenaries = new List<SaveMercenary>();
            }

            if (slotData.hub.workshopUpgrades == null)
            {
                slotData.hub.workshopUpgrades = new List<SaveWorkshopUpgrade>();
            }

            if (slotData.hub.warehouseItems == null)
            {
                slotData.hub.warehouseItems = new List<SaveItemStack>();
            }

            if (slotData.hub.preRunLoadoutItems == null)
            {
                slotData.hub.preRunLoadoutItems = new List<SaveItemStack>();
            }
        }

        /// <summary>
        /// 疗养倒计时：每完成一局结算，其他处于 Recovering 的佣兵 recoveryRunsRemaining -1；
        /// 归零当次结算后恢复 Available。返回本次恢复可用的人数。
        /// 本局出战佣兵（deployedMercenaryId）的计数由结局分支单独管理，这里跳过。
        /// </summary>
        private static int TickRecoveringMercenaries(SaveHubSnapshot hub, string deployedMercenaryId)
        {
            if (hub == null || hub.mercenaries == null)
            {
                return 0;
            }

            int recovered = 0;
            for (int i = 0; i < hub.mercenaries.Count; i++)
            {
                SaveMercenary mercenary = hub.mercenaries[i];
                if (mercenary == null
                    || mercenary.status != MercenaryStatus.Recovering
                    || string.Equals(mercenary.id, deployedMercenaryId, StringComparison.Ordinal))
                {
                    continue;
                }

                mercenary.recoveryRunsRemaining = Mathf.Max(0, mercenary.recoveryRunsRemaining - 1);
                if (mercenary.recoveryRunsRemaining > 0)
                {
                    continue;
                }

                mercenary.status = MercenaryStatus.Available;
                recovered++;
            }

            return recovered;
        }

        private static void ClearRunSnapshot(SaveSlotData slotData)
        {
            slotData.run.inventory.Clear();
            slotData.run.openedContainerIds.Clear();
            slotData.run.brokenContainerIds.Clear();
        }

        private static SaveItemStack ToWarehouseStack(SaveItemStack stack)
        {
            SaveItemStack copy = stack.Clone();
            copy.slotIndex = -1;
            // 仓库没有“安全格/随身槽”概念，统一规范成普通主背包放置，避免残留本局放置语义。
            copy.placement = ItemPlacement.Backpack;
            return copy;
        }

        private static bool IsDeathReason(RunEndReason reason)
        {
            return reason == RunEndReason.TrueDeath
                || reason == RunEndReason.Insane
                || reason == RunEndReason.Usurped;
        }

        private static int DeathPriority(RunEndReason reason)
        {
            switch (reason)
            {
                case RunEndReason.TrueDeath:
                    return 3;
                case RunEndReason.Usurped:
                    return 2;
                case RunEndReason.Insane:
                    return 1;
                default:
                    return 0;
            }
        }

        private void RaiseRunEnded(RunEndReport report)
        {
            Action<RunEndReport> handler = RunEnded;
            if (handler == null)
            {
                return;
            }

            Delegate[] invocationList = handler.GetInvocationList();
            for (int i = 0; i < invocationList.Length; i++)
            {
                try
                {
                    ((Action<RunEndReport>)invocationList[i])(report);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }

        private static string BuildSummary(
            RunEndReason reason,
            int extractedCount,
            int lostCount,
            string mercenaryId,
            int gainedExpApplied,
            bool saveSucceeded,
            string saveMessage)
        {
            string body;
            switch (reason)
            {
                case RunEndReason.ExtractedNormal:
                    body = string.Format("常规撤离成功：带出 {0} 件物品，佣兵 {1} 已归队。", extractedCount, mercenaryId);
                    break;
                case RunEndReason.ExtractedQuick:
                    body = string.Format(
                        "快速撤离成功：仅安全格带出 {0} 件物品，损失 {1} 件。",
                        extractedCount,
                        lostCount);
                    break;
                case RunEndReason.TrueDeath:
                    body = string.Format("真死亡：本次出战物品全部丢失（{0} 件），经验与等级清零。", lostCount);
                    break;
                case RunEndReason.Insane:
                    body = string.Format("疯狂：理智归零，本局经验作废，损失 {0} 件物品。", lostCount);
                    break;
                case RunEndReason.Usurped:
                    body = string.Format("篡夺：腐化满值，永久腐化基底抬升，损失 {0} 件物品。", lostCount);
                    break;
                case RunEndReason.Abandoned:
                    body = string.Format(
                        "放弃撤离（快速离场）：主动结束本局，背包与随身补给中的 {0} 件物品按失败结算丢失；佣兵已安全归队，本局经验不结算。",
                        lostCount);
                    break;
                default:
                    body = "本局已结束。";
                    break;
            }

            if (gainedExpApplied > 0)
            {
                body += string.Format(" 本局结算经验 +{0}。", gainedExpApplied);
            }

            if (!saveSucceeded)
            {
                body += string.IsNullOrEmpty(saveMessage)
                    ? " 存档写入失败，请检查存档目录。"
                    : " " + saveMessage;
            }

            return body;
        }
    }
}
