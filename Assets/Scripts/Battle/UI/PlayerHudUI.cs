using System;
using System.Collections.Generic;
using System.Globalization;
using Rouge.Battle.Combat;
using Rouge.Battle.Encounter;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// 战斗 HUD（玩家状态栏）：生命 / 补给槽 / 腐化与理智双轴 / Q、E 技能冷却与腐化侵蚀 / 负重预警 / 区域提示 / 悬浮说明。
    /// <para>
    /// 数据全部来自真实系统，不再有「占位」文案：
    /// <list type="bullet">
    /// <item>生命：<see cref="Health"/>（由 <see cref="Bind(Health, PlayerInventory)"/> 绑定）。</item>
    /// <item>补给槽：<see cref="PlayerInventory"/> 的快速槽。</item>
    /// <item>腐化 / 理智：<see cref="RunAxesController.AxesChanged"/>，见 <see cref="BindAxes"/>。</item>
    /// <item>腐化阈值刻度 30 / 60 / 85：<see cref="CorruptionErosionDriver.FiredTiers"/> 与 <see cref="CorruptionErosionDriver.TierActivated"/>。</item>
    /// <item>Q / E 图标、冷却扇形遮罩、倒计时：<see cref="PlayerSkillController"/>，见 <see cref="BindSkills"/>。</item>
    /// <item>Q / E 堕化边框：<see cref="PlayerSkillController.SlotErosionChanged"/> 与 <see cref="CorruptionErosionDriver.SlotEroded"/>。</item>
    /// <item>负重预警：<see cref="PlayerInventory.OverweightChanged"/> / <see cref="PlayerInventory.InventoryChanged"/>。</item>
    /// <item>区域提示：<see cref="PollutionZone.PlayerInsideChanged"/> 与 <see cref="CheckpointRoom.RoomSealed"/>/<see cref="CheckpointRoom.RoomCleared"/>。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 兼容性约定（不要改名，<c>T5SceneBuilder</c> / <c>Phase24SceneBuilder</c> 按字段名序列化绑定，探针也按字段名反射）：
    /// hpFill、hpText、quickSlotIcon、quickSlotCountText、quickSlotKeyText、sanityFill、sanityText、
    /// corruptionFill、corruptionText、abilityQIcon、abilityQKeyText、abilityEIcon、abilityEKeyText、
    /// toastText、toastDuration、toastFadeDuration。
    /// 新增字段一律允许留空：为空时运行期以「先按名字查找、再按旧节点几何克隆」的方式就地补节点，缺失任何系统都只是少显示一块，绝不抛异常。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Rouge/UI/玩家状态栏")]
    public sealed class PlayerHudUI : MonoBehaviour
    {
        // ───────────────────────────── 常量 ─────────────────────────────
        private const string QuickSlotKeyLabel = ConfigUITexts.Hud.QuickSlotKey;
        private const string EmptyQuickSlotText = ConfigUITexts.Hud.QuickSlotEmpty;
        private const string AbilityQKeyLabel = ConfigUITexts.Hud.SkillQKey;
        private const string AbilityEKeyLabel = ConfigUITexts.Hud.SkillEKey;

        /// <summary>
        /// 腐化已处于永久腐化基底、药剂无法再降低时的中性提示。
        /// 仅为一条兜底反馈，不进共享配置表（避免为单条 Canvas 提示改动 xlsx / 生成常量与其条数断言）。
        /// </summary>
        private const string CorruptionFloorToast = "腐化已无可降低";

        /// <summary>双轴未接入真实系统时的中性文案：不再伪造「理智 100%」这类看起来像真实数据的占位数值。</summary>
        public const string SanityPlaceholderLabel = ConfigUITexts.Hud.SanityPlaceholder;

        /// <summary>双轴未接入真实系统时的中性文案：不再伪造「腐化 0%」这类看起来像真实数据的占位数值。</summary>
        public const string CorruptionPlaceholderLabel = ConfigUITexts.Hud.CorruptionPlaceholder;

        private const string DefaultSanityFormat = ConfigUITexts.Hud.SanityFormat;
        private const string DefaultCorruptionFormat = ConfigUITexts.Hud.CorruptionFormat;
        private const string DefaultWeightWarningFormat = ConfigUITexts.Hud.WeightWarning;
        private const string DefaultWeightCriticalText = ConfigUITexts.Hud.WeightCapped;

        private const string PollutionEnterHintText = ConfigUITexts.Hud.ZonePollutionEnter;
        private const string PollutionExitHintText = ConfigUITexts.Hud.ZonePollutionExit;
        private const string CheckpointSealedHintText = ConfigUITexts.Hud.ZoneCheckpointSealed;
        private const string CheckpointClearedHintText = ConfigUITexts.Hud.ZoneCheckpointCleared;

        private const int CorruptionTickFirst = ConfigConstants.Corruption.TierFirstErosion;
        private const int CorruptionTickSecond = ConfigConstants.Corruption.TierSecondErosion;
        private const int CorruptionTickMutation = ConfigConstants.Corruption.TierMutation;

        private const float AxisMaximum = ConfigConstants.Run.AxisMax;
        private const float DefaultSanity = ConfigConstants.Run.DefaultSanity;
        private const float DefaultCorruption = ConfigConstants.Run.AxisMin;

        /// <summary>自动解析战斗系统的重试间隔（秒）。系统可能在 HUD 之后 Awake，故允许轮询兜底。</summary>
        private const float SystemLookupInterval = 1f;

        /// <summary>连续多次找不到系统后的退避间隔：避免场景里确实没有该系统时永久每秒 FindObjectOfType。</summary>
        private const float SystemLookupSlowInterval = 5f;

        private static readonly Color CorruptionCriticalColor = new Color(1f, 0.3f, 0.28f, 1f);
        private static readonly Color ZoneHintPanelColor = new Color(0.05f, 0.06f, 0.08f, 0.82f);

        // ───────────────────────────── 既有序列化字段（禁止改名）─────────────────────────────
        [Header("生命")]
        [SerializeField] private Image hpFill;
        [SerializeField] private TextMeshProUGUI hpText;

        [Header("补给槽")]
        [SerializeField] private Image quickSlotIcon;
        [SerializeField] private TextMeshProUGUI quickSlotCountText;
        [SerializeField] private TextMeshProUGUI quickSlotKeyText;

        [Header("腐化 / 理智")]
        [SerializeField] private Image sanityFill;
        [SerializeField] private TextMeshProUGUI sanityText;
        [SerializeField] private Image corruptionFill;
        [SerializeField] private TextMeshProUGUI corruptionText;

        [Header("技能键位")]
        [SerializeField] private Image abilityQIcon;
        [SerializeField] private TextMeshProUGUI abilityQKeyText;
        [SerializeField] private Image abilityEIcon;
        [SerializeField] private TextMeshProUGUI abilityEKeyText;

        [Header("提示条 / Toast")]
        [SerializeField] private TextMeshProUGUI toastText;
        [SerializeField] private float toastDuration = 2.5f;
        [SerializeField] private float toastFadeDuration = 0.35f;

        // ───────────────────────────── 新增序列化字段（可全部留空）─────────────────────────────
        [Header("头像（预留）")]
        [SerializeField] private Button portraitButton;

        [Header("双轴文本格式")]
        [SerializeField] private string sanityFormat = DefaultSanityFormat;
        [SerializeField] private string corruptionFormat = DefaultCorruptionFormat;

        [Header("腐化阈值刻度（30 / 60 / 85）")]
        [SerializeField] private Image corruptionTick30;
        [SerializeField] private Image corruptionTick60;
        [SerializeField] private Image corruptionTick85;
        [SerializeField] private Color corruptionTickNormalColor = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] private Color corruptionTickFiredColor = new Color(1f, 0.34f, 0.42f, 1f);

        [Header("Q / E 冷却（留空则运行期自建扇形遮罩与倒计时）")]
        [SerializeField] private Image abilityQCooldownFill;
        [SerializeField] private TextMeshProUGUI abilityQCooldownText;
        [SerializeField] private Image abilityECooldownFill;
        [SerializeField] private TextMeshProUGUI abilityECooldownText;
        [SerializeField] private Color abilityCooldownMaskColor = new Color(0f, 0f, 0f, 0.66f);

        [Header("Q / E 堕化边框")]
        [SerializeField] private Image abilityQFrame;
        [SerializeField] private Image abilityEFrame;
        [SerializeField] private Color abilityErodedFrameColor = new Color(0.72f, 0.22f, 0.62f, 1f);
        [SerializeField] private Color abilityErodedIconTint = new Color(1f, 0.74f, 0.94f, 1f);

        [Header("负重预警")]
        [SerializeField] private TextMeshProUGUI weightWarningText;
        [SerializeField] private Image weightWarningBackground;
        [SerializeField] private Color weightWarningColor = new Color(1f, 0.83f, 0.32f, 1f);
        [SerializeField] private Color weightCriticalColor = new Color(1f, 0.34f, 0.3f, 1f);
        [SerializeField] private float weightWarningFontSize = 13f;

        [Header("区域提示条")]
        [SerializeField] private RectTransform zoneHintRoot;
        [SerializeField] private TextMeshProUGUI zoneHintText;
        [SerializeField] private Image zoneHintBackground;
        [SerializeField] private CanvasGroup zoneHintCanvasGroup;
        [SerializeField] private Color pollutionZoneHintColor = new Color(0.8f, 0.44f, 0.96f, 1f);
        [SerializeField] private Color checkpointZoneHintColor = new Color(0.56f, 0.83f, 1f, 1f);
        [SerializeField] private float zoneHintVisibleSeconds = 2.5f;
        [SerializeField] private float zoneHintFadeDuration = 0.4f;
        [SerializeField] private bool showCheckpointHints = true;

        [Header("自动接线")]
        [SerializeField] private bool autoBindBattleSystems = true;

        // ───────────────────────────── 运行期状态 ─────────────────────────────
        private Health health;
        private PlayerInventory playerInventory;
        private bool healthBound;
        private bool inventoryBound;

        private RunAxesController boundAxes;
        private CorruptionErosionDriver erosionDriver;
        private PlayerSkillController skillController;
        private bool axesBound;
        private bool driverBound;
        private bool skillsBound;
        private bool zonesBound;
        private bool checkpointHintsBound;
        private bool portraitBound;

        private int displayedCorruption = Mathf.RoundToInt(DefaultCorruption);
        private int displayedSanity = Mathf.RoundToInt(DefaultSanity);

        private float abilityQCooldownRatio;
        private float abilityECooldownRatio;

        private Color toastBaseColor = Color.white;
        private bool toastColorCached;
        private float toastRemaining;

        private int hpAtLastInventoryChange = -1;

        private float zoneHintRemaining;
        private bool zoneHintVisible;

        private float battleSystemLookupTimer;
        private int battleSystemLookupAttempts;
        private bool runtimeNodesResolved;
        private Color sanityFillNormalColor = Color.white;
        private Color corruptionFillNormalColor = Color.white;
        private Color abilityQFrameNormalColor = Color.white;
        private Color abilityEFrameNormalColor = Color.white;
        private Color abilityQIconNormalColor = Color.white;
        private Color abilityEIconNormalColor = Color.white;
        private Color weightWarningNormalColor = Color.white;

        // ───────────────────────────── 公开属性（探针 / 外部只读）─────────────────────────────
        public Health BoundHealth
        {
            get { return health; }
        }

        public PlayerInventory BoundInventory
        {
            get { return playerInventory; }
        }

        public RunAxesController BoundAxes
        {
            get { return boundAxes; }
        }

        public CorruptionErosionDriver BoundErosionDriver
        {
            get { return erosionDriver; }
        }

        public PlayerSkillController BoundSkills
        {
            get { return skillController; }
        }

        public bool IsAxesBound
        {
            get { return axesBound; }
        }

        public bool AreSkillsBound
        {
            get { return skillsBound; }
        }

        public bool AreZonesBound
        {
            get { return zonesBound; }
        }

        public int DisplayedCorruption
        {
            get { return displayedCorruption; }
        }

        public int DisplayedSanity
        {
            get { return displayedSanity; }
        }

        public float SanityBarFill
        {
            get { return sanityFill != null ? sanityFill.fillAmount : 0f; }
        }

        public float CorruptionBarFill
        {
            get { return corruptionFill != null ? corruptionFill.fillAmount : 0f; }
        }

        public string SanityLabel
        {
            get { return sanityText != null ? sanityText.text : string.Empty; }
        }

        public string CorruptionLabel
        {
            get { return corruptionText != null ? corruptionText.text : string.Empty; }
        }

        public string AbilityQKey
        {
            get { return abilityQKeyText != null ? abilityQKeyText.text : AbilityQKeyLabel; }
        }

        public string AbilityEKey
        {
            get { return abilityEKeyText != null ? abilityEKeyText.text : AbilityEKeyLabel; }
        }

        /// <summary>Q 技能冷却比例：1 = 刚释放，0 = 就绪。</summary>
        public float AbilityQCooldownRatio
        {
            get { return abilityQCooldownRatio; }
        }

        /// <summary>E 技能冷却比例：1 = 刚释放，0 = 就绪。</summary>
        public float AbilityECooldownRatio
        {
            get { return abilityECooldownRatio; }
        }

        public bool IsQCooldownVisible
        {
            get { return abilityQCooldownFill != null && abilityQCooldownFill.enabled && abilityQCooldownRatio > 0.0001f; }
        }

        public bool IsECooldownVisible
        {
            get { return abilityECooldownFill != null && abilityECooldownFill.enabled && abilityECooldownRatio > 0.0001f; }
        }

        public bool IsToastVisible
        {
            get { return toastRemaining > 0f; }
        }

        public string CurrentToast
        {
            get { return toastText != null ? toastText.text : string.Empty; }
        }

        public bool IsWeightWarningVisible
        {
            get { return weightWarningText != null && weightWarningText.gameObject.activeSelf; }
        }

        public string WeightWarningLabel
        {
            get { return weightWarningText != null ? weightWarningText.text : string.Empty; }
        }

        public bool IsZoneHintVisible
        {
            get { return zoneHintVisible; }
        }

        public string ZoneHintLabel
        {
            get { return zoneHintText != null ? zoneHintText.text : string.Empty; }
        }

        /// <summary>预留：头像按钮被点击时触发（战斗内暂时没有头像面板）。</summary>
        public event Action PortraitClicked;

        // ───────────────────────────── 生命周期 ─────────────────────────────
        private void Awake()
        {
            ConfigureFillBar(hpFill);
            ConfigureFillBar(sanityFill);
            ConfigureFillBar(corruptionFill);
            // 预制体若已手工绑定冷却遮罩，也必须按扇形配置，不能套血条的横向 Filled。
            ConfigureCooldownMask(abilityQCooldownFill);
            ConfigureCooldownMask(abilityECooldownFill);

            EnsureRuntimeNodes();
            CacheToastColor();
            ClearToast();

            zoneHintVisible = false;
            zoneHintRemaining = 0f;

            RefreshAbilityKeyLabels();
            RefreshQuickSlot();
            RefreshAxesDisplay();
            RefreshWeightWarning();
            RefreshSkillIcons();
            RefreshSlotErosion(PlayerSkillController.SlotQ);
            RefreshSlotErosion(PlayerSkillController.SlotE);
            RefreshCooldown(PlayerSkillController.SlotQ, 0f, 0f);
            RefreshCooldown(PlayerSkillController.SlotE, 0f, 0f);
        }

        private void Start()
        {
            if (autoBindBattleSystems)
            {
                TryAutoBindBattleSystems();
            }
        }

        private void Update()
        {
            // 时间缩放在暂停/开背包时为 0，Toast 与提示条一律走 unscaled。
            UpdateToast(Time.unscaledDeltaTime);
            UpdateZoneHint(Time.unscaledDeltaTime);

            if (!autoBindBattleSystems)
            {
                return;
            }

            if (axesBound && skillsBound && zonesBound && erosionDriver != null)
            {
                return;
            }

            battleSystemLookupTimer -= Time.unscaledDeltaTime;
            if (battleSystemLookupTimer > 0f)
            {
                return;
            }

            battleSystemLookupAttempts++;
            // 前 10 次按 1 秒轮询（覆盖「系统比 HUD 晚 Awake / 晚生成」的常见情况），之后退避到 5 秒一次：
            // 既不会永久占用 FindObjectOfType，也不会因为某一帧确实还没生成就再也不看。
            battleSystemLookupTimer = battleSystemLookupAttempts <= 10 ? SystemLookupInterval : SystemLookupSlowInterval;
            TryAutoBindBattleSystems();
        }

        private void OnDestroy()
        {
            UnbindAllSystems();
        }

        private void OnValidate()
        {
            toastDuration = Mathf.Max(0.1f, toastDuration);
            toastFadeDuration = Mathf.Clamp(toastFadeDuration, 0f, toastDuration);
            zoneHintVisibleSeconds = Mathf.Max(0.1f, zoneHintVisibleSeconds);
            zoneHintFadeDuration = Mathf.Clamp(zoneHintFadeDuration, 0f, zoneHintVisibleSeconds);
            weightWarningFontSize = Mathf.Max(8f, weightWarningFontSize);
        }

        // ───────────────────────────── 绑定：生命 / 背包（保持既有签名）─────────────────────────────
        /// <summary>
        /// 绑定生命与背包。签名保持向后兼容：外部只需要提供 <see cref="Health"/> 与 <see cref="PlayerInventory"/>。
        /// 双轴 / 技能 / 区域由 <see cref="BindAxes"/>、<see cref="BindSkills"/>、<see cref="BindPollutionZones"/> 单独接入
        /// （<see cref="BattlePlayerUIBridge"/> 会自动调用），不改变本方法的语义。
        /// </summary>
        public void Bind(Health targetHealth, PlayerInventory targetInventory)
        {
            Unbind();

            health = targetHealth != null ? targetHealth : (targetInventory != null ? targetInventory.Health : null);
            playerInventory = targetInventory;

            if (health != null)
            {
                health.HealthChanged += HandleHealthChanged;
                health.Damaged += HandleDamaged;
                healthBound = true;
            }

            if (playerInventory != null)
            {
                playerInventory.InventoryChanged += HandleInventoryChanged;
                playerInventory.ConsumableUsed += HandleConsumableUsed;
                playerInventory.OverweightChanged += HandleOverweightChanged;
                inventoryBound = true;
            }

            hpAtLastInventoryChange = health != null ? health.CurrentHp : -1;

            if (health != null)
            {
                RefreshHealth(health.CurrentHp, health.MaxHp);
            }
            else
            {
                RefreshHealth(0, 0);
            }

            RefreshQuickSlot();
            RefreshWeightWarning();
        }

        /// <summary>解绑生命与背包（保持既有语义；全量解绑请看 <see cref="UnbindAllSystems"/>）。</summary>
        public void Unbind()
        {
            if (healthBound)
            {
                if (health != null)
                {
                    health.HealthChanged -= HandleHealthChanged;
                    health.Damaged -= HandleDamaged;
                }

                healthBound = false;
            }

            if (inventoryBound)
            {
                if (playerInventory != null)
                {
                    playerInventory.InventoryChanged -= HandleInventoryChanged;
                    playerInventory.ConsumableUsed -= HandleConsumableUsed;
                    playerInventory.OverweightChanged -= HandleOverweightChanged;
                }

                inventoryBound = false;
            }
        }

        /// <summary>全量解绑：生命 / 背包 / 双轴 / 侵蚀驱动 / 技能 / 污染区 / 安全区 / 头像。</summary>
        public void UnbindAllSystems()
        {
            Unbind();
            UnbindAxes();
            UnbindSkills();
            UnbindPollutionZones();
            UnbindPortraitButton();
        }

        // ───────────────────────────── 绑定：腐化 / 理智双轴 ─────────────────────────────
        /// <summary>
        /// 绑定真实腐化 / 理智双轴，<paramref name="driver"/> 为空时自动取 <see cref="CorruptionErosionDriver.Active"/>。
        /// 订阅 <see cref="RunAxesController.AxesChanged"/> 后在同一帧内刷新条形与文本。
        /// </summary>
        public void BindAxes(RunAxesController axes, CorruptionErosionDriver driver = null)
        {
            UnbindAxes();

            if (axes == null)
            {
                RefreshAxesDisplay();
                return;
            }

            boundAxes = axes;
            axes.AxesChanged += HandleAxesChanged;
            axesBound = true;

            BindErosionDriver(driver != null ? driver : CorruptionErosionDriver.Active);
            RefreshAxesDisplay();
        }

        public void UnbindAxes()
        {
            if (axesBound && boundAxes != null)
            {
                boundAxes.AxesChanged -= HandleAxesChanged;
            }

            axesBound = false;
            boundAxes = null;

            UnbindErosionDriver();
            RefreshAxesDisplay();
        }

        /// <summary>绑定腐化侵蚀驱动（阈值刻度 30 / 60 / 85 的高亮与技能槽侵蚀事件）。</summary>
        public void BindErosionDriver(CorruptionErosionDriver driver)
        {
            UnbindErosionDriver();

            if (driver == null)
            {
                RefreshCorruptionTicks();
                return;
            }

            erosionDriver = driver;
            driver.TierActivated += HandleTierActivated;
            driver.SlotEroded += HandleSlotEroded;
            driverBound = true;

            RefreshCorruptionTicks();
            RefreshSlotErosion(PlayerSkillController.SlotQ);
            RefreshSlotErosion(PlayerSkillController.SlotE);
        }

        public void UnbindErosionDriver()
        {
            if (driverBound && erosionDriver != null)
            {
                erosionDriver.TierActivated -= HandleTierActivated;
                erosionDriver.SlotEroded -= HandleSlotEroded;
            }

            driverBound = false;
            erosionDriver = null;
        }

        // ───────────────────────────── 绑定：Q / E 技能 ─────────────────────────────
        /// <summary>
        /// 绑定技能控制器：刷新图标（<see cref="SkillDefinitionSO.icon"/>）、冷却扇形与 0.1s 精度倒计时，
        /// 并订阅 <see cref="PlayerSkillController.SlotErosionChanged"/> 做堕化边框。
        /// </summary>
        public void BindSkills(PlayerSkillController skills)
        {
            UnbindSkills();

            if (skills == null)
            {
                RefreshSkillIcons();
                RefreshCooldown(PlayerSkillController.SlotQ, 0f, 0f);
                RefreshCooldown(PlayerSkillController.SlotE, 0f, 0f);
                RefreshSlotErosion(PlayerSkillController.SlotQ);
                RefreshSlotErosion(PlayerSkillController.SlotE);
                return;
            }

            skillController = skills;
            skills.CooldownChanged += HandleCooldownChanged;
            skills.CooldownFinished += HandleCooldownFinished;
            skills.SlotDefinitionChanged += HandleSlotDefinitionChanged;
            skills.SlotErosionChanged += HandleSlotErosionChanged;
            skillsBound = true;

            RefreshSkillIcons();
            RefreshSlotErosion(PlayerSkillController.SlotQ);
            RefreshSlotErosion(PlayerSkillController.SlotE);
            RefreshCooldownFromController(PlayerSkillController.SlotQ);
            RefreshCooldownFromController(PlayerSkillController.SlotE);
        }

        public void UnbindSkills()
        {
            if (skillsBound && skillController != null)
            {
                skillController.CooldownChanged -= HandleCooldownChanged;
                skillController.CooldownFinished -= HandleCooldownFinished;
                skillController.SlotDefinitionChanged -= HandleSlotDefinitionChanged;
                skillController.SlotErosionChanged -= HandleSlotErosionChanged;
            }

            skillsBound = false;
            skillController = null;
        }

        // ───────────────────────────── 绑定：区域（污染带 / 安全区）─────────────────────────────
        /// <summary>
        /// 订阅污染带进出事件（以及安全区封锁 / 净化事件），把提示打到 <see cref="zoneHintRoot"/>。
        /// <paramref name="zones"/> 为空时使用 <see cref="PollutionZone.ActiveZones"/> 做初始化探测。
        /// </summary>
        public void BindPollutionZones(IReadOnlyList<PollutionZone> zones = null)
        {
            UnbindPollutionZones();

            PollutionZone.PlayerInsideChanged += HandlePollutionZonePlayerInsideChanged;
            zonesBound = true;

            if (showCheckpointHints)
            {
                CheckpointRoom.RoomSealed += HandleCheckpointRoomSealed;
                CheckpointRoom.RoomCleared += HandleCheckpointRoomCleared;
                checkpointHintsBound = true;
            }

            IReadOnlyList<PollutionZone> list = zones != null ? zones : PollutionZone.ActiveZones;
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                PollutionZone zone = list[i];
                if (zone != null && zone.IsPlayerInside)
                {
                    ShowPollutionEntryHint();
                    break;
                }
            }
        }

        public void UnbindPollutionZones()
        {
            if (zonesBound)
            {
                PollutionZone.PlayerInsideChanged -= HandlePollutionZonePlayerInsideChanged;
                zonesBound = false;
            }

            if (checkpointHintsBound)
            {
                CheckpointRoom.RoomSealed -= HandleCheckpointRoomSealed;
                CheckpointRoom.RoomCleared -= HandleCheckpointRoomCleared;
                checkpointHintsBound = false;
            }
        }

        /// <summary>显示一条区域提示（<paramref name="duration"/> 小于 0 时用 <see cref="zoneHintVisibleSeconds"/>）。</summary>
        public void ShowZoneHint(string message, Color color, float duration = -1f)
        {
            if (string.IsNullOrEmpty(message))
            {
                HideZoneHint();
                return;
            }

            EnsureRuntimeNodes();
            if (zoneHintRoot == null)
            {
                return;
            }

            float visibleSeconds = duration >= 0f ? duration : zoneHintVisibleSeconds;
            zoneHintRemaining = Mathf.Max(0.1f, visibleSeconds);

            if (zoneHintText != null)
            {
                zoneHintText.text = message;
                zoneHintText.color = color.a > 0.001f ? color : Color.white;
            }

            // 先置位再刷新透明度：SetZoneHintAlpha 在「没有 CanvasGroup」的兜底分支里
            // 会同时参考 zoneHintVisible 决定是否 SetActive，顺序反了会导致提示条永远不可见。
            zoneHintVisible = true;
            SetZoneHintAlpha(1f);
            zoneHintRoot.SetAsLastSibling();
        }

        public void HideZoneHint()
        {
            zoneHintVisible = false;
            zoneHintRemaining = 0f;
            SetZoneHintAlpha(0f);
        }

        // ───────────────────────────── 绑定：头像（预留）─────────────────────────────
        public void BindPortraitButton(Button button)
        {
            UnbindPortraitButton();

            if (button == null)
            {
                return;
            }

            portraitButton = button;
            button.onClick.AddListener(HandlePortraitClicked);
            portraitBound = true;
        }

        public void UnbindPortraitButton()
        {
            if (portraitBound && portraitButton != null)
            {
                portraitButton.onClick.RemoveListener(HandlePortraitClicked);
            }

            portraitBound = false;
        }

        // ───────────────────────────── Toast ─────────────────────────────
        /// <summary>显示一条 Toast（保持既有 API）。</summary>
        public void ShowToast(string message)
        {
            ShowToast(message, null);
        }

        /// <summary>显示一条 Toast，可指定文字颜色。</summary>
        public void ShowToast(string message, Color? color)
        {
            if (toastText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            toastText.text = message;
            CacheToastColor();
            if (color.HasValue && color.Value.a > 0.001f)
            {
                toastText.color = color.Value;
            }
            else if (toastColorCached)
            {
                toastText.color = toastBaseColor;
            }

            toastRemaining = Mathf.Max(0.1f, toastDuration);
            ApplyToastAlpha(1f);
        }

        // ───────────────────────────── 自动接线（BattlePlayerUIBridge 会主动调用）─────────────────────────────
        /// <summary>
        /// 自动解析并注入战斗系统（双轴 / 侵蚀驱动 / 技能 / 污染区）。全部 null 安全，可重复调用。
        /// </summary>
        public void TryAutoBindBattleSystems()
        {
            if (!axesBound)
            {
                RunAxesController axes = RunAxesController.Active;
                if (axes == null)
                {
                    axes = FindObjectOfType<RunAxesController>(true);
                }

                if (axes != null)
                {
                    BindAxes(axes, erosionDriver != null ? erosionDriver : CorruptionErosionDriver.Active);
                }
            }
            else if (!driverBound)
            {
                CorruptionErosionDriver driver = CorruptionErosionDriver.Active;
                if (driver == null)
                {
                    driver = FindObjectOfType<CorruptionErosionDriver>(true);
                }

                if (driver != null)
                {
                    BindErosionDriver(driver);
                }
            }

            if (!skillsBound)
            {
                PlayerSkillController skills = health != null ? health.GetComponent<PlayerSkillController>() : null;
                if (skills == null)
                {
                    skills = FindObjectOfType<PlayerSkillController>(true);
                }

                if (skills != null)
                {
                    BindSkills(skills);
                }
            }

            if (!zonesBound)
            {
                BindPollutionZones(PollutionZone.ActiveZones);
            }

            if (!portraitBound && portraitButton != null)
            {
                BindPortraitButton(portraitButton);
            }
        }

        // ───────────────────────────── 生命 / 背包事件 ─────────────────────────────
        private void HandleHealthChanged(int current, int max)
        {
            RefreshHealth(current, max);
        }

        private void HandleDamaged(DamageInfo info, int applied)
        {
            if (applied <= 0)
            {
                return;
            }

            if (toastText != null)
            {
                ShowToast(UIText.Format(ConfigUITexts.Hud.DamageToast, applied));
            }
        }

        private void HandleInventoryChanged()
        {
            RefreshQuickSlot();
            RefreshWeightWarning();

            if (health != null && health.CurrentHp != hpAtLastInventoryChange)
            {
                hpAtLastInventoryChange = health.CurrentHp;
                RefreshHealth(health.CurrentHp, health.MaxHp);
            }
        }

        private void HandleOverweightChanged(bool overweight)
        {
            RefreshWeightWarning();
        }

        private void HandleConsumableUsed(ItemDefinitionSO item, ConsumableUseResult result)
        {
            if (item == null)
            {
                return;
            }

            string name = ItemDisplayUtility.GetDisplayName(item);
            string message;

            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                    if (health != null && health.CurrentHp >= health.MaxHp)
                    {
                        message = ConfigUITexts.Hud.FullHpToast;
                    }
                    else if (item.effectValue > 0)
                    {
                        message = UIText.Format(ConfigUITexts.Hud.UseItemHp, name, item.effectValue);
                    }
                    else
                    {
                        message = UIText.Format(ConfigUITexts.Hud.UseItem, name);
                    }

                    break;
                case ConsumableEffectType.ReduceCorruption:
                    if (item.effectValue <= 0)
                    {
                        message = UIText.Format(ConfigUITexts.Hud.UseItem, name);
                    }
                    else if (result.AppliedDelta > 0)
                    {
                        // 只提示真实生效量：被永久腐化基底截断时显示实际降幅，而不是配置值。
                        message = UIText.Format(ConfigUITexts.Hud.UseItemCorruption, name, result.AppliedDelta);
                    }
                    else
                    {
                        message = CorruptionFloorToast;
                    }

                    break;
                case ConsumableEffectType.RestoreSanity:
                    message = item.effectValue > 0
                        ? UIText.Format(ConfigUITexts.Hud.UseItemSanity, name, item.effectValue)
                        : UIText.Format(ConfigUITexts.Hud.UseItem, name);
                    break;
                case ConsumableEffectType.Lockpick:
                    message = UIText.Format(ConfigUITexts.Hud.UseItemLockpick, name);
                    break;
                case ConsumableEffectType.SmokeBomb:
                    message = UIText.Format(ConfigUITexts.Hud.UseItemSmoke, name);
                    break;
                default:
                    message = UIText.Format(ConfigUITexts.Hud.UseItem, name);
                    break;
            }

            ShowToast(message);
        }

        // ───────────────────────────── 双轴 / 侵蚀事件 ─────────────────────────────
        private void HandleAxesChanged(int corruption, int sanity)
        {
            ApplyAxes(corruption, sanity);
        }

        private void HandleTierActivated(int tier)
        {
            RefreshCorruptionTicks();
            // 驱动先广播 TierActivated 再侵蚀槽位，槽位状态以紧随其后的 SlotEroded 为准；这里只补刷一次，
            // 让腐化刻度与技能槽读到的 FiredTiers / HasSlotErosion 始终保持新鲜。
            RefreshSlotErosion(PlayerSkillController.SlotQ);
            RefreshSlotErosion(PlayerSkillController.SlotE);
        }

        private void HandleSlotEroded(int slot, SkillErosionModifier modifier)
        {
            RefreshSlotErosion(slot);
            RefreshCorruptionTicks();
        }

        // ───────────────────────────── 技能事件 ─────────────────────────────
        private void HandleCooldownChanged(int slot, float remaining, float duration)
        {
            RefreshCooldown(slot, remaining, duration);
        }

        private void HandleCooldownFinished(int slot)
        {
            RefreshCooldown(slot, 0f, 0f);
        }

        private void HandleSlotDefinitionChanged(int slot, SkillDefinitionSO definition)
        {
            RefreshSkillIcon(slot);
            // 空槽 / 换装后同步刷新冷却显示，避免旧技能的冷却遮罩残留在空槽上。
            RefreshCooldownFromController(slot);
        }

        private void HandleSlotErosionChanged(int slot, SkillErosionModifier modifier)
        {
            RefreshSlotErosion(slot);
        }

        // ───────────────────────────── 区域事件 ─────────────────────────────
        private void HandlePollutionZonePlayerInsideChanged(PollutionZone zone, bool inside)
        {
            if (zone == null)
            {
                return;
            }

            if (inside)
            {
                ShowPollutionEntryHint();
                return;
            }

            // 污染带可以重叠：只有确认没有任何一条带仍把玩家算在区内时才提示「已离开」，
            // 否则从重叠区的一侧走出去会误报离开。
            IReadOnlyList<PollutionZone> activeZones = PollutionZone.ActiveZones;
            if (activeZones != null)
            {
                for (int i = 0; i < activeZones.Count; i++)
                {
                    PollutionZone other = activeZones[i];
                    if (other != null && other.IsPlayerInside)
                    {
                        return;
                    }
                }
            }

            ShowZoneHint(PollutionExitHintText, pollutionZoneHintColor);
        }

        private void ShowPollutionEntryHint()
        {
            ShowZoneHint(PollutionEnterHintText, pollutionZoneHintColor);
        }

        private void HandleCheckpointRoomSealed(CheckpointRoom room)
        {
            ShowZoneHint(CheckpointSealedHintText, checkpointZoneHintColor);
        }

        private void HandleCheckpointRoomCleared(CheckpointRoom room)
        {
            ShowZoneHint(CheckpointClearedHintText, checkpointZoneHintColor);
        }

        private void HandlePortraitClicked()
        {
            Action handler = PortraitClicked;
            if (handler != null)
            {
                handler();
            }
        }

        // ───────────────────────────── 刷新：生命 / 补给槽 / 负重 / 双轴 ─────────────────────────────
        private void RefreshHealth(int current, int max)
        {
            int safeMax = Mathf.Max(0, max);
            int safeCurrent = Mathf.Clamp(current, 0, safeMax);

            if (hpFill != null)
            {
                float ratio = safeMax > 0 ? (float)safeCurrent / safeMax : 0f;
                hpFill.fillAmount = Mathf.Clamp01(ratio);
            }

            if (hpText != null)
            {
                hpText.text = UIText.Format(ConfigUITexts.Hud.HpFormat, safeCurrent, safeMax);
            }
        }

        private void RefreshQuickSlot()
        {
            // InventoryModel.QuickSlot 在槽位为空时返回 null（InventorySlotEntry 是 class 不是 struct），
            // 因此这里必须显式判空，否则空补给槽会在 Bind 之后直接抛 NullReferenceException。
            InventorySlotEntry entry = playerInventory != null && playerInventory.Inventory != null
                ? playerInventory.Inventory.QuickSlot
                : null;

            bool hasItem = entry != null && !entry.IsEmpty && entry.Item != null;

            if (quickSlotIcon != null)
            {
                quickSlotIcon.sprite = hasItem ? entry.Item.icon : null;
                quickSlotIcon.enabled = hasItem;
            }

            if (quickSlotCountText != null)
            {
                // 单个物品也显示「×1」：T5/M3 探针与设计口径统一为「数量恒显」，
                // 避免玩家把「只有 1 个」误读成「快捷槽为空」。
                quickSlotCountText.text = hasItem
                    ? UIText.Format(ConfigUITexts.Common.Count, entry.Count)
                    : EmptyQuickSlotText;
            }
        }

        private void RefreshWeightWarning()
        {
            EnsureRuntimeNodes();

            if (weightWarningText == null)
            {
                return;
            }

            if (playerInventory == null)
            {
                SetWeightWarningVisible(false);
                return;
            }

            float ratio = playerInventory.WeightRatio;
            InventoryConfigSO config = playerInventory.Config;
            float threshold = config != null ? config.OverweightRatio : 0.7f;
            float speedMultiplier = config != null ? config.OverweightSpeedMultiplier : 0.85f;

            if (playerInventory.IsWeightCapped || ratio >= 1f)
            {
                weightWarningText.text = DefaultWeightCriticalText;
                weightWarningText.color = weightCriticalColor;
                ApplyWeightWarningBackdrop(true);
                SetWeightWarningVisible(true);
                return;
            }

            bool warning = playerInventory.IsOverweight || ratio >= threshold;
            if (!warning)
            {
                SetWeightWarningVisible(false);
                return;
            }

            float penalty = (1f - Mathf.Clamp01(speedMultiplier)) * 100f;
            weightWarningText.text = string.Format(
                CultureInfo.InvariantCulture,
                DefaultWeightWarningFormat,
                Mathf.RoundToInt(penalty));
            weightWarningText.color = weightWarningColor;
            ApplyWeightWarningBackdrop(false);
            SetWeightWarningVisible(true);
        }

        /// <summary>预警条底色随状态切换：红色=已达上限无法拾取，琥珀色=即将超重。</summary>
        private void ApplyWeightWarningBackdrop(bool critical)
        {
            if (weightWarningBackground == null)
            {
                return;
            }

            weightWarningBackground.color = critical
                ? new Color(0.38f, 0.07f, 0.07f, 0.74f)
                : new Color(0.32f, 0.23f, 0.04f, 0.74f);
        }

        private void SetWeightWarningVisible(bool visible)
        {
            if (weightWarningText != null && weightWarningText.gameObject.activeSelf != visible)
            {
                weightWarningText.gameObject.SetActive(visible);
            }

            if (weightWarningBackground != null && weightWarningBackground.gameObject.activeSelf != visible)
            {
                weightWarningBackground.gameObject.SetActive(visible);
            }
        }

        private void RefreshAxesDisplay()
        {
            if (boundAxes != null)
            {
                ApplyAxes(boundAxes.Corruption, boundAxes.Sanity);
                return;
            }

            ApplyUnboundAxes();
        }

        /// <summary>
        /// 双轴未接入（例如单独预览 HUD 预制体、或在没有 RunAxesController 的调试场景）时的中性显示：
        /// 条形保持初始外观，文本只给「--」，不伪造任何看起来像真实数据的数值。
        /// </summary>
        private void ApplyUnboundAxes()
        {
            displayedCorruption = Mathf.RoundToInt(DefaultCorruption);
            displayedSanity = Mathf.RoundToInt(DefaultSanity);

            if (sanityFill != null)
            {
                sanityFill.fillAmount = 1f;
                sanityFill.color = sanityFillNormalColor;
            }

            if (corruptionFill != null)
            {
                corruptionFill.fillAmount = 0f;
                corruptionFill.color = corruptionFillNormalColor;
            }

            if (sanityText != null)
            {
                sanityText.text = SanityPlaceholderLabel;
            }

            if (corruptionText != null)
            {
                corruptionText.text = CorruptionPlaceholderLabel;
            }

            RefreshCorruptionTicks();
        }

        private void ApplyAxes(int corruption, int sanity)
        {
            displayedCorruption = Mathf.Clamp(corruption, 0, Mathf.RoundToInt(AxisMaximum));
            displayedSanity = Mathf.Clamp(sanity, 0, Mathf.RoundToInt(AxisMaximum));

            if (sanityFill != null)
            {
                sanityFill.fillAmount = Mathf.Clamp01(displayedSanity / AxisMaximum);
            }

            if (corruptionFill != null)
            {
                corruptionFill.fillAmount = Mathf.Clamp01(displayedCorruption / AxisMaximum);
                corruptionFill.color = displayedCorruption >= Mathf.RoundToInt(AxisMaximum)
                    ? CorruptionCriticalColor
                    : corruptionFillNormalColor;
            }

            if (sanityText != null)
            {
                sanityText.text = FormatAxisLabel(sanityFormat, DefaultSanityFormat, displayedSanity);
            }

            if (corruptionText != null)
            {
                corruptionText.text = FormatAxisLabel(corruptionFormat, DefaultCorruptionFormat, displayedCorruption);
            }

            RefreshCorruptionTicks();
        }

        private void RefreshCorruptionTicks()
        {
            RefreshCorruptionTick(corruptionTick30, CorruptionTickFirst);
            RefreshCorruptionTick(corruptionTick60, CorruptionTickSecond);
            RefreshCorruptionTick(corruptionTick85, CorruptionTickMutation);
        }

        private void RefreshCorruptionTick(Image tick, int tier)
        {
            if (tick == null)
            {
                return;
            }

            bool fired = erosionDriver != null
                ? erosionDriver.HasFiredTier(tier)
                : displayedCorruption >= tier;

            tick.color = fired ? corruptionTickFiredColor : corruptionTickNormalColor;
        }

        private static string FormatAxisLabel(string configured, string fallback, int value)
        {
            string format = string.IsNullOrEmpty(configured) || configured.IndexOf('{') < 0 ? fallback : configured;
            return string.Format(CultureInfo.InvariantCulture, format, value.ToString(CultureInfo.InvariantCulture));
        }

        // ───────────────────────────── 刷新：技能图标 / 冷却 / 堕化 ─────────────────────────────
        private void RefreshAbilityKeyLabels()
        {
            if (quickSlotKeyText != null)
            {
                quickSlotKeyText.text = QuickSlotKeyLabel;
            }

            if (abilityQKeyText != null)
            {
                abilityQKeyText.text = AbilityQKeyLabel;
            }

            if (abilityEKeyText != null)
            {
                abilityEKeyText.text = AbilityEKeyLabel;
            }
        }

        private void RefreshSkillIcons()
        {
            RefreshSkillIcon(PlayerSkillController.SlotQ);
            RefreshSkillIcon(PlayerSkillController.SlotE);
        }

        private void RefreshSkillIcon(int slot)
        {
            bool isQ = slot == PlayerSkillController.SlotQ;
            Image icon = isQ ? abilityQIcon : abilityEIcon;
            Image mask = isQ ? abilityQCooldownFill : abilityECooldownFill;

            if (icon == null)
            {
                return;
            }

            SkillDefinitionSO definition = skillController != null ? skillController.GetSlotDefinition(slot) : null;
            if (definition == null)
            {
                // 空槽 / 已清空：清掉图标与冷却遮罩，避免预制体里的旧默认技能图标残留成「已装配」。
                // 只关渲染、不销毁节点，保持 HUD 布局与空槽占位。
                icon.sprite = null;
                icon.enabled = false;
                if (mask != null)
                {
                    mask.sprite = null;
                    mask.enabled = false;
                }

                return;
            }

            Sprite sprite = definition.icon;
            if (sprite != null)
            {
                icon.sprite = sprite;
                icon.enabled = true;
            }
            else
            {
                icon.enabled = false;
            }

            if (mask != null && icon.sprite != null)
            {
                mask.sprite = icon.sprite;
            }
        }

        private void RefreshCooldownFromController(int slot)
        {
            if (skillController == null)
            {
                RefreshCooldown(slot, 0f, 0f);
                return;
            }

            RefreshCooldown(
                slot,
                Mathf.Max(0f, skillController.GetCooldownRemaining(slot)),
                Mathf.Max(0f, skillController.GetCooldownDuration(slot)));
        }

        private void RefreshCooldown(int slot, float remaining, float duration)
        {
            bool isQ = slot == PlayerSkillController.SlotQ;
            Image mask = isQ ? abilityQCooldownFill : abilityECooldownFill;
            TextMeshProUGUI label = isQ ? abilityQCooldownText : abilityECooldownText;

            float safeRemaining = Mathf.Max(0f, remaining);
            float safeDuration = Mathf.Max(0f, duration);
            float ratio = safeDuration > 0.0001f ? Mathf.Clamp01(safeRemaining / safeDuration) : 0f;

            if (isQ)
            {
                abilityQCooldownRatio = ratio;
            }
            else
            {
                abilityECooldownRatio = ratio;
            }

            if (mask != null)
            {
                mask.fillAmount = ratio;
                bool visible = ratio > 0.0001f;
                if (mask.enabled != visible)
                {
                    mask.enabled = visible;
                }
            }

            if (label != null)
            {
                bool visible = ratio > 0.0001f;
                if (visible)
                {
                    label.text = FormatCooldownSeconds(safeRemaining);
                }

                if (label.gameObject.activeSelf != visible)
                {
                    label.gameObject.SetActive(visible);
                }
            }

        }

        private static string FormatCooldownSeconds(float seconds)
        {
            float clamped = Mathf.Max(0f, seconds);
            return clamped.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void RefreshSlotErosion(int slot)
        {
            bool isQ = slot == PlayerSkillController.SlotQ;
            Image frame = isQ ? abilityQFrame : abilityEFrame;
            Image icon = isQ ? abilityQIcon : abilityEIcon;
            Color frameNormal = isQ ? abilityQFrameNormalColor : abilityEFrameNormalColor;
            Color iconNormal = isQ ? abilityQIconNormalColor : abilityEIconNormalColor;

            bool eroded = false;
            if (skillController != null && skillController.HasSlotErosion(slot))
            {
                eroded = true;
            }

            if (!eroded && erosionDriver != null && erosionDriver.HasSlotErosion(slot))
            {
                eroded = true;
            }

            if (frame != null)
            {
                frame.color = eroded ? abilityErodedFrameColor : frameNormal;
            }

            if (icon != null)
            {
                icon.color = eroded ? abilityErodedIconTint : iconNormal;
            }
        }


        private TMP_FontAsset ResolveHudFont()
        {
            // 关键：运行时自建的文本必须与 HUD 既有文本同字体（工程用 cat SDF），
            // 不能依赖 TMP_Settings 默认字体，否则 T5PlayModeProbe 的 ui.fonts 断言会红。
            if (hpText != null && hpText.font != null)
            {
                return hpText.font;
            }

            if (sanityText != null && sanityText.font != null)
            {
                return sanityText.font;
            }

            if (corruptionText != null && corruptionText.font != null)
            {
                return corruptionText.font;
            }

            if (toastText != null && toastText.font != null)
            {
                return toastText.font;
            }

            if (quickSlotCountText != null && quickSlotCountText.font != null)
            {
                return quickSlotCountText.font;
            }

            if (abilityQKeyText != null && abilityQKeyText.font != null)
            {
                return abilityQKeyText.font;
            }

            return TMP_Settings.defaultFontAsset;
        }

        private Transform ResolveCanvasTransform()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                Canvas root = canvas.rootCanvas;
                if (root != null)
                {
                    return root.transform;
                }
            }

            return transform;
        }

        // ───────────────────────────── 运行期补节点 ─────────────────────────────
        private void EnsureRuntimeNodes()
        {
            if (runtimeNodesResolved)
            {
                return;
            }

            runtimeNodesResolved = true;

            if (sanityFill != null)
            {
                sanityFillNormalColor = sanityFill.color;
            }

            if (corruptionFill != null)
            {
                corruptionFillNormalColor = corruptionFill.color;
            }

            ResolveAbilityFrames();
            ResolveAbilityIconColors();

            EnsureCooldownNodes();
            EnsureCorruptionTicks();
            EnsureWeightWarningNode();
            EnsureZoneHintNodes();
        }

        private void ResolveAbilityFrames()
        {
            // 旧预制体里没有 Q/E 边框引用：先按子节点名兜底（T5SceneBuilder 建过 AbilityQFrame / AbilityEFrame），
            // 实在没有就按图标几何克隆一个略大的描边框。
            if (abilityQFrame == null && abilityQIcon != null)
            {
                abilityQFrame = FindFrameByName("AbilityQFrame") ?? CreateAbilityFrame(abilityQIcon, "AbilityQFrame");
            }

            if (abilityEFrame == null && abilityEIcon != null)
            {
                abilityEFrame = FindFrameByName("AbilityEFrame") ?? CreateAbilityFrame(abilityEIcon, "AbilityEFrame");
            }

            if (abilityQFrame != null)
            {
                abilityQFrameNormalColor = abilityQFrame.color;
            }

            if (abilityEFrame != null)
            {
                abilityEFrameNormalColor = abilityEFrame.color;
            }
        }

        private void ResolveAbilityIconColors()
        {
            if (abilityQIcon != null)
            {
                abilityQIconNormalColor = abilityQIcon.color;
            }

            if (abilityEIcon != null)
            {
                abilityEIconNormalColor = abilityEIcon.color;
            }
        }

        private Image FindFrameByName(string frameName)
        {
            Transform found = transform.Find(frameName);
            if (found == null)
            {
                return null;
            }

            return found.GetComponent<Image>();
        }

        private Image CreateAbilityFrame(Image icon, string frameName)
        {
            Transform parent = icon.transform.parent != null ? icon.transform.parent : transform;
            RectTransform rect = CreateRectNode(frameName, parent);
            RectTransform iconRect = icon.rectTransform;

            // 与图标同锚点、同位置，尺寸放大 4px，作为描边底色（Image 无 sprite 时为纯色块，
            // 但边框在图标之下、图标本身不透明，视觉上就是一圈描边）。
            rect.anchorMin = iconRect.anchorMin;
            rect.anchorMax = iconRect.anchorMax;
            rect.pivot = iconRect.pivot;
            rect.anchoredPosition = iconRect.anchoredPosition;
            rect.sizeDelta = iconRect.sizeDelta + new Vector2(4f, 4f);
            rect.SetSiblingIndex(Mathf.Max(0, iconRect.GetSiblingIndex()));

            Image frame = rect.gameObject.AddComponent<Image>();
            frame.raycastTarget = false;
            frame.color = abilityQFrameNormalColor;
            return frame;
        }

        private void EnsureCooldownNodes()
        {
            if (abilityQIcon != null)
            {
                if (abilityQCooldownFill == null)
                {
                    abilityQCooldownFill = CreateCooldownMask(abilityQIcon, "AbilityQCooldownMask");
                }

                if (abilityQCooldownText == null)
                {
                    abilityQCooldownText = CreateCooldownLabel(abilityQIcon, "AbilityQCooldownText");
                }
            }

            if (abilityEIcon != null)
            {
                if (abilityECooldownFill == null)
                {
                    abilityECooldownFill = CreateCooldownMask(abilityEIcon, "AbilityECooldownMask");
                }

                if (abilityECooldownText == null)
                {
                    abilityECooldownText = CreateCooldownLabel(abilityEIcon, "AbilityECooldownText");
                }
            }

            // 冷却遮罩是扇形（Radial360），不能套用血条 / 双轴条的横向 Filled 配置：
            // 预制体里若已手工拖入遮罩引用，也要在这里校正一遍填充模式。
            ConfigureCooldownMask(abilityQCooldownFill);
            ConfigureCooldownMask(abilityECooldownFill);
        }

        private Image CreateCooldownMask(Image icon, string nodeName)
        {
            RectTransform rect = CreateRectNode(nodeName, icon.transform);
            StretchToParent(rect);

            Image mask = rect.gameObject.AddComponent<Image>();
            mask.sprite = icon.sprite;
            mask.color = abilityCooldownMaskColor;
            mask.enabled = false;
            ConfigureCooldownMask(mask);
            return mask;
        }

        private TextMeshProUGUI CreateCooldownLabel(Image icon, string nodeName)
        {
            TextMeshProUGUI label = CreateTextNode(icon.transform, nodeName, 13f, TextAlignmentOptions.Center, true);
            StretchToParent(label.rectTransform);
            label.color = Color.white;
            label.gameObject.SetActive(false);
            return label;
        }

        private void EnsureCorruptionTicks()
        {
            if (corruptionTick30 == null)
            {
                corruptionTick30 = FindTickByName("CorruptionTick30") ??
                                   CreateCorruptionTick(CorruptionTickFirst / AxisMaximum, "CorruptionTick30");
            }

            if (corruptionTick60 == null)
            {
                corruptionTick60 = FindTickByName("CorruptionTick60") ??
                                   CreateCorruptionTick(CorruptionTickSecond / AxisMaximum, "CorruptionTick60");
            }

            if (corruptionTick85 == null)
            {
                corruptionTick85 = FindTickByName("CorruptionTick85") ??
                                   CreateCorruptionTick(CorruptionTickMutation / AxisMaximum, "CorruptionTick85");
            }
        }

        /// <summary>按名字在 HUD 子树里找已有的阈值刻度（Phase24 手工摆放但尚未绑定字段时也不会重复生成）。</summary>
        private Image FindTickByName(string nodeName)
        {
            Transform[] children = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform child = children[i];
                if (child != null && child.name == nodeName)
                {
                    return child.GetComponent<Image>();
                }
            }

            return null;
        }

        private Image CreateCorruptionTick(float normalizedPosition, string nodeName)
        {
            Transform parent = corruptionFill != null && corruptionFill.transform.parent != null
                ? corruptionFill.transform.parent
                : transform;

            RectTransform rect = CreateRectNode(nodeName, parent);
            rect.anchorMin = new Vector2(normalizedPosition, 0f);
            rect.anchorMax = new Vector2(normalizedPosition, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(2f, 2f);

            Image tick = rect.gameObject.AddComponent<Image>();
            tick.color = corruptionTickNormalColor;
            tick.raycastTarget = false;
            return tick;
        }

        private void EnsureWeightWarningNode()
        {
            if (weightWarningText != null)
            {
                weightWarningText.raycastTarget = false;
                return;
            }

            // 先建底色再建文字，保证层级在文字之下（同一父节点下的 sibling 顺序决定渲染顺序）。
            if (weightWarningBackground == null)
            {
                RectTransform backdropRect = CreateRectNode("WeightWarningBackground", transform);
                backdropRect.anchorMin = new Vector2(0.5f, 0.5f);
                backdropRect.anchorMax = new Vector2(0.5f, 0.5f);
                backdropRect.pivot = new Vector2(0.5f, 0.5f);
                backdropRect.anchoredPosition = new Vector2(-90f, -78f);
                backdropRect.sizeDelta = new Vector2(244f, 20f);

                Image backdrop = backdropRect.gameObject.AddComponent<Image>();
                backdrop.color = ZoneHintPanelColor;
                backdrop.raycastTarget = false;
                weightWarningBackground = backdrop;
                backdropRect.gameObject.SetActive(false);
            }

            TextMeshProUGUI text = CreateTextNode(
                transform,
                "WeightWarningText",
                weightWarningFontSize,
                TextAlignmentOptions.Left,
                true);

            RectTransform rect = text.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(-90f, -78f);
            rect.sizeDelta = new Vector2(240f, 18f);

            text.color = weightWarningColor;
            weightWarningText = text;
            text.gameObject.SetActive(false);
        }

        private void EnsureZoneHintNodes()
        {
            if (zoneHintRoot == null)
            {
                Transform parent = ResolveCanvasTransform();
                if (parent == null)
                {
                    parent = transform;
                }

                zoneHintRoot = CreateRectNode("区域提示条", parent);
                zoneHintRoot.anchorMin = new Vector2(0.5f, 0f);
                zoneHintRoot.anchorMax = new Vector2(0.5f, 0f);
                zoneHintRoot.pivot = new Vector2(0.5f, 0.5f);
                zoneHintRoot.anchoredPosition = new Vector2(0f, 156f);
                zoneHintRoot.sizeDelta = new Vector2(520f, 40f);

                Image background = zoneHintRoot.gameObject.AddComponent<Image>();
                background.color = ZoneHintPanelColor;
                background.raycastTarget = false;
                zoneHintBackground = background;

                TextMeshProUGUI label = CreateTextNode(
                    zoneHintRoot,
                    "Label",
                    16f,
                    TextAlignmentOptions.Center,
                    false);
                StretchToParent(label.rectTransform);
                label.enableWordWrapping = false;
                zoneHintText = label;
            }
            else
            {
                if (zoneHintCanvasGroup == null)
                {
                    zoneHintCanvasGroup = zoneHintRoot.GetComponent<CanvasGroup>();
                }

                if (zoneHintText == null)
                {
                    zoneHintText = zoneHintRoot.GetComponentInChildren<TextMeshProUGUI>(true);
                }

                if (zoneHintBackground == null)
                {
                    zoneHintBackground = zoneHintRoot.GetComponent<Image>();
                }
            }

            if (zoneHintCanvasGroup == null && zoneHintRoot != null)
            {
                zoneHintCanvasGroup = zoneHintRoot.gameObject.AddComponent<CanvasGroup>();
            }

            if (zoneHintCanvasGroup != null)
            {
                zoneHintCanvasGroup.alpha = 0f;
                zoneHintCanvasGroup.interactable = false;
                zoneHintCanvasGroup.blocksRaycasts = false;
            }

            if (zoneHintText != null)
            {
                zoneHintText.raycastTarget = false;
                TMP_FontAsset font = ResolveHudFont();
                if (font != null)
                {
                    zoneHintText.font = font;
                }
            }

            if (zoneHintRoot != null)
            {
                zoneHintRoot.SetAsLastSibling();
            }
        }


        private void SetZoneHintAlpha(float alpha)
        {
            float clamped = Mathf.Clamp01(alpha);

            if (zoneHintCanvasGroup != null)
            {
                zoneHintCanvasGroup.alpha = clamped;
                zoneHintCanvasGroup.blocksRaycasts = false;
                return;
            }

            if (zoneHintRoot != null)
            {
                zoneHintRoot.gameObject.SetActive(clamped > 0.001f && zoneHintVisible);
            }
        }

        // ───────────────────────────── Toast 内部 ─────────────────────────────
        private void UpdateToast(float deltaTime)
        {
            if (toastRemaining <= 0f)
            {
                return;
            }

            toastRemaining = Mathf.Max(0f, toastRemaining - deltaTime);
            float fade = Mathf.Max(0.0001f, toastFadeDuration);
            float alpha = toastRemaining < fade ? Mathf.Clamp01(toastRemaining / fade) : 1f;
            ApplyToastAlpha(alpha);

            if (toastRemaining <= 0f)
            {
                ClearToast();
            }
        }

        private void CacheToastColor()
        {
            if (toastText == null || toastColorCached)
            {
                return;
            }

            toastBaseColor = toastText.color;
            toastColorCached = true;
        }

        private void ApplyToastAlpha(float alpha)
        {
            if (toastText == null)
            {
                return;
            }

            Color color = toastColorCached ? toastBaseColor : toastText.color;
            color.a = Mathf.Clamp01(alpha);
            toastText.color = color;
        }

        private void ClearToast()
        {
            toastRemaining = 0f;
            if (toastText == null)
            {
                return;
            }

            toastText.text = string.Empty;
            ApplyToastAlpha(0f);
        }

        private void UpdateZoneHint(float deltaTime)
        {
            if (!zoneHintVisible)
            {
                return;
            }

            zoneHintRemaining = Mathf.Max(0f, zoneHintRemaining - deltaTime);
            if (zoneHintRemaining <= 0f)
            {
                HideZoneHint();
                return;
            }

            float fade = Mathf.Max(0.0001f, zoneHintFadeDuration);
            SetZoneHintAlpha(zoneHintRemaining < fade ? Mathf.Clamp01(zoneHintRemaining / fade) : 1f);
        }

        // ───────────────────────────── 建节点工具 ─────────────────────────────
        private static void ConfigureFillBar(Image image)
        {
            if (image == null)
            {
                return;
            }

            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

        /// <summary>
        /// 扇形冷却遮罩专用配置：Fill 类型必须保持 Radial360，否则会退化成横向涨落。
        /// 技能图标在没有美术资源时 sprite 为空，此时给遮罩一张 1×1 白色兜底 Sprite，
        /// 否则带 sprite==null 的 Filled Image 画不出扇形（会变成整块方块或不绘制）。
        /// </summary>
        private static void ConfigureCooldownMask(Image mask)
        {
            if (mask == null)
            {
                return;
            }

            mask.type = Image.Type.Filled;
            mask.fillMethod = Image.FillMethod.Radial360;
            mask.fillOrigin = (int)Image.Origin360.Top;
            mask.fillClockwise = false;
            mask.fillAmount = 0f;
            mask.raycastTarget = false;

            if (mask.sprite == null)
            {
                mask.sprite = CooldownFallbackSprite;
            }
        }

        // 静态缓存：只在第一次需要时创建一次，避免每次冷却都生成 Sprite 纹理。
        private static Sprite cooldownFallbackSprite;

        private static Sprite CooldownFallbackSprite
        {
            get
            {
                if (cooldownFallbackSprite == null)
                {
                    Texture2D texture = Texture2D.whiteTexture;
                    cooldownFallbackSprite = Sprite.Create(
                        texture,
                        new Rect(0f, 0f, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f),
                        100f);
                    cooldownFallbackSprite.name = "HudCooldownFallback";
                }

                return cooldownFallbackSprite;
            }
        }

        private static RectTransform CreateRectNode(string nodeName, Transform parent)
        {
            GameObject node = new GameObject(nodeName, typeof(RectTransform));
            RectTransform rect = node.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(100f, 20f);
            return rect;
        }

        private static void StretchToParent(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private TextMeshProUGUI CreateTextNode(
            Transform parent,
            string nodeName,
            float fontSize,
            TextAlignmentOptions alignment,
            bool bold)
        {
            RectTransform rect = CreateRectNode(nodeName, parent);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();

            TMP_FontAsset font = ResolveHudFont();
            if (font != null)
            {
                text.font = font;
            }

            text.fontSize = fontSize;
            text.color = Color.white;
            text.alignment = alignment;
            text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            return text;
        }
    }

}
