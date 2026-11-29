using Rouge.Battle.Combat;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：PlayerHudUI（战斗左上角常驻 HUD）
    ///   是什么：显示玩家生命条 + “生命：当前 / 最大”文本、[R] 随身补给槽（图标 / 数量 / 键位），
    ///           并用一条短提示（toast）播报喝药、回血与受击结果，默认 2.5 秒后自动淡出。
    ///   约束：文本统一 TextMeshProUGUI；只订阅 Health / PlayerInventory 的事件，不修改任何战斗数值；
    ///         Bind 可重复调用（会先解绑），物体销毁时自动解绑。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerHudUI : MonoBehaviour
    {
        private const string QuickSlotKeyLabel = "[R]";
        private const string EmptyQuickSlotText = "补给槽：空";

        // 理智 / 腐化目前没有数值来源（系统在后续阶段接入），这里只放静态占位条，
        // 文案显式标注“占位”，避免读起来像已经实现了数值逻辑。
        private const string SanityPlaceholderLabel = "理智 100%（占位）";
        private const string CorruptionPlaceholderLabel = "腐化 0%（占位）";
        private const float SanityPlaceholderAmount = 1f;
        private const float CorruptionPlaceholderAmount = 0f;
        private const string AbilityQKeyLabel = "[Q]";
        private const string AbilityEKeyLabel = "[E]";

        [Header("生命")]
        [Tooltip("生命条填充图，需在检视器把 Image Type 设为 Filled、Fill Method 设为 Horizontal。")]
        [SerializeField] private Image hpFill;

        [Tooltip("生命文本，格式“生命：当前 / 最大”。")]
        [SerializeField] private TextMeshProUGUI hpText;

        [Header("随身补给槽")]
        [Tooltip("补给槽物品图标；无物品时隐藏。")]
        [SerializeField] private Image quickSlotIcon;

        [Tooltip("补给槽数量文本；无物品时显示“补给槽：空”。")]
        [SerializeField] private TextMeshProUGUI quickSlotCountText;

        [Tooltip("补给槽按键提示文本，例如“[R]”。")]
        [SerializeField] private TextMeshProUGUI quickSlotKeyText;

        [Header("理智与腐化（占位条）")]
        [Tooltip("理智占位条填充图；当前没有数值来源，固定满格，仅占位。")]
        [SerializeField] private Image sanityFill;

        [Tooltip("理智占位条文本，目前显示“理智 100%（占位）”。")]
        [SerializeField] private TextMeshProUGUI sanityText;

        [Tooltip("腐化占位条填充图；当前没有数值来源，固定 0，仅占位。")]
        [SerializeField] private Image corruptionFill;

        [Tooltip("腐化占位条文本，目前显示“腐化 0%（占位）”。")]
        [SerializeField] private TextMeshProUGUI corruptionText;

        [Header("技能槽位（占位）")]
        [Tooltip("[Q] 技能图标占位，不接技能数值。")]
        [SerializeField] private Image abilityQIcon;

        [Tooltip("[Q] 键位提示文本。")]
        [SerializeField] private TextMeshProUGUI abilityQKeyText;

        [Tooltip("[E] 技能图标占位，不接技能数值。")]
        [SerializeField] private Image abilityEIcon;

        [Tooltip("[E] 键位提示文本。")]
        [SerializeField] private TextMeshProUGUI abilityEKeyText;

        [Header("动态提示")]
        [Tooltip("喝药 / 回血 / 受击提示文本，停留 toastDuration 秒后淡出。")]
        [SerializeField] private TextMeshProUGUI toastText;

        [Header("提示时序")]
        [Tooltip("提示停留时长（秒）。")]
        [SerializeField] private float toastDuration = 2.5f;

        [Tooltip("提示淡出时长（秒），取停留时长的最后一段时间。")]
        [SerializeField] private float toastFadeDuration = 0.35f;

        private Health health;
        private PlayerInventory playerInventory;
        private bool healthBound;
        private bool inventoryBound;

        private Color toastBaseColor = Color.white;
        private bool toastColorCached;
        private float toastRemaining;
        private int hpAtLastInventoryChange = -1;

        /// <summary>当前绑定的生命组件（未绑定为 null）。</summary>
        public Health BoundHealth { get { return health; } }

        /// <summary>当前绑定的玩家背包（未绑定为 null）。</summary>
        public PlayerInventory BoundInventory { get { return playerInventory; } }

        /// <summary>提示是否仍在显示。</summary>
        public bool IsToastVisible { get { return toastRemaining > 0f; } }

        /// <summary>当前提示文案（便于自动化断言）。</summary>
        public string CurrentToast { get { return toastText != null ? toastText.text : string.Empty; } }

        /// <summary>理智占位条填充图（便于自动化断言；当前恒为满格占位）。</summary>
        public Image SanityBarFill { get { return sanityFill; } }

        /// <summary>腐化占位条填充图（便于自动化断言；当前恒为空占位）。</summary>
        public Image CorruptionBarFill { get { return corruptionFill; } }

        /// <summary>理智占位条当前文案。</summary>
        public string SanityLabel { get { return sanityText != null ? sanityText.text : string.Empty; } }

        /// <summary>腐化占位条当前文案。</summary>
        public string CorruptionLabel { get { return corruptionText != null ? corruptionText.text : string.Empty; } }

        /// <summary>[Q] 槽位键位文案（占位）。</summary>
        public string AbilityQKey { get { return abilityQKeyText != null ? abilityQKeyText.text : string.Empty; } }

        /// <summary>[E] 槽位键位文案（占位）。</summary>
        public string AbilityEKey { get { return abilityEKeyText != null ? abilityEKeyText.text : string.Empty; } }

        private void Awake()
        {
            if (hpFill != null)
            {
                hpFill.type = Image.Type.Filled;
                hpFill.fillMethod = Image.FillMethod.Horizontal;
                hpFill.fillOrigin = 0;
            }

            ConfigurePlaceholderBar(sanityFill, SanityPlaceholderAmount);
            ConfigurePlaceholderBar(corruptionFill, CorruptionPlaceholderAmount);
            RefreshPlaceholderLabels();

            CacheToastColor();
            ClearToast();

            // 初始状态：没有事件源时保留场景里作者配置的血量文本，补给槽先按“空”显示。
            RefreshQuickSlot();
        }

        private void Update()
        {
            if (toastRemaining <= 0f)
            {
                return;
            }

            toastRemaining -= Time.unscaledDeltaTime;
            if (toastRemaining <= 0f)
            {
                ClearToast();
                return;
            }

            if (toastFadeDuration > 0.0001f && toastRemaining < toastFadeDuration)
            {
                ApplyToastAlpha(toastRemaining / toastFadeDuration);
            }
        }

        private void OnDestroy()
        {
            Unbind();
        }

        private void OnValidate()
        {
            toastDuration = Mathf.Max(0.1f, toastDuration);
            toastFadeDuration = Mathf.Clamp(toastFadeDuration, 0f, toastDuration);
        }

        /// <summary>
        /// 绑定玩家生命与背包；重复绑定安全（先解绑上一次），任何参数为 null 时只绑定可用的那一半。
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
                inventoryBound = true;
            }

            hpAtLastInventoryChange = health != null ? health.CurrentHp : -1;

            RefreshHealth(health != null ? health.CurrentHp : 0, health != null ? health.MaxHp : 0);
            RefreshQuickSlot();
        }

        /// <summary>解绑当前事件源（换绑或销毁时调用）。</summary>
        public void Unbind()
        {
            if (healthBound && health != null)
            {
                health.HealthChanged -= HandleHealthChanged;
                health.Damaged -= HandleDamaged;
            }

            if (inventoryBound && playerInventory != null)
            {
                playerInventory.InventoryChanged -= HandleInventoryChanged;
                playerInventory.ConsumableUsed -= HandleConsumableUsed;
            }

            healthBound = false;
            inventoryBound = false;
            health = null;
            playerInventory = null;
        }

        /// <summary>外部直接播报一条提示（受击、剧情提示等共用同一条 toast）。</summary>
        public void ShowToast(string message)
        {
            if (toastText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            CacheToastColor();
            toastText.text = message;
            ApplyToastAlpha(1f);
            toastRemaining = Mathf.Max(0.1f, toastDuration);
        }

        private void HandleHealthChanged(int current, int max)
        {
            RefreshHealth(current, max);
        }

        private void HandleDamaged(DamageInfo damage, int actualDamage)
        {
            int shown = actualDamage > 0 ? actualDamage : damage.Amount;
            if (shown > 0)
            {
                ShowToast("受到 " + shown + " 点伤害");
            }
        }

        private void HandleInventoryChanged()
        {
            // InventoryModel 先扣数量并 NotifyChanged，再结算药效，
            // 所以这里读到的血量就是“使用前血量”，可用来判断是不是满血空喝。
            if (health != null)
            {
                hpAtLastInventoryChange = health.CurrentHp;
            }

            RefreshQuickSlot();
        }

        private void HandleConsumableUsed(ItemDefinitionSO item)
        {
            if (item == null)
            {
                return;
            }

            string displayName = ItemDisplayUtility.GetDisplayName(item);
            switch (item.effectType)
            {
                case ConsumableEffectType.HealHp:
                {
                    int healAmount = item.HealAmount > 0 ? item.HealAmount : Mathf.Max(0, item.effectValue);
                    bool wasFull = health != null && hpAtLastInventoryChange >= 0 && hpAtLastInventoryChange >= health.MaxHp;
                    if (wasFull)
                    {
                        // 满血喝药不会回血，明确提示，避免玩家以为道具没生效。
                        ShowToast("生命已满，无需使用");
                    }
                    else if (healAmount > 0)
                    {
                        ShowToast("使用 " + displayName + "：生命 +" + healAmount);
                    }
                    else
                    {
                        ShowToast("使用 " + displayName);
                    }

                    break;
                }

                case ConsumableEffectType.ReduceCorruption:
                    ShowToast("使用 " + displayName + "：腐化 -" + Mathf.Max(0, item.effectValue));
                    break;

                case ConsumableEffectType.RestoreSanity:
                    ShowToast("使用 " + displayName + "：理智 +" + Mathf.Max(0, item.effectValue));
                    break;

                case ConsumableEffectType.Lockpick:
                    ShowToast("使用 " + displayName + "：撬锁");
                    break;

                case ConsumableEffectType.SmokeBomb:
                    ShowToast("使用 " + displayName + "：烟雾");
                    break;

                default:
                    ShowToast("使用 " + displayName);
                    break;
            }
        }

        private void RefreshHealth(int current, int max)
        {
            int safeMax = Mathf.Max(1, max);
            int safeCurrent = Mathf.Clamp(current, 0, safeMax);

            if (hpFill != null)
            {
                hpFill.fillAmount = (float)safeCurrent / safeMax;
            }

            if (hpText != null)
            {
                hpText.text = "生命：" + safeCurrent + " / " + safeMax;
            }
        }

        private void RefreshQuickSlot()
        {
            ItemDefinitionSO item = null;
            int count = 0;

            if (playerInventory != null && playerInventory.Inventory != null)
            {
                InventorySlotEntry entry = playerInventory.Inventory.QuickSlot;
                if (entry != null && !entry.IsEmpty && entry.Item != null)
                {
                    item = entry.Item;
                    count = Mathf.Max(0, entry.Count);
                }
            }

            bool hasItem = item != null && count > 0;

            if (quickSlotIcon != null)
            {
                quickSlotIcon.sprite = hasItem ? item.icon : null;
                quickSlotIcon.enabled = hasItem && item.icon != null;
            }

            if (quickSlotCountText != null)
            {
                quickSlotCountText.text = hasItem ? "×" + count : EmptyQuickSlotText;
            }

            RefreshQuickSlotKey();
        }

        private void RefreshQuickSlotKey()
        {
            if (quickSlotKeyText != null)
            {
                quickSlotKeyText.text = QuickSlotKeyLabel;
            }
        }

        /// <summary>把占位条强制成 Filled/Horizontal 并写入固定占位比例（无任何数值来源）。</summary>
        private static void ConfigurePlaceholderBar(Image fill, float amount)
        {
            if (fill == null)
            {
                return;
            }

            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = Mathf.Clamp01(amount);
        }

        /// <summary>刷新理智 / 腐化 / [Q] / [E] 的占位文案（每次刷新都写成同一套静态占位文本）。</summary>
        private void RefreshPlaceholderLabels()
        {
            if (sanityText != null)
            {
                sanityText.text = SanityPlaceholderLabel;
            }

            if (corruptionText != null)
            {
                corruptionText.text = CorruptionPlaceholderLabel;
            }

            if (abilityQKeyText != null)
            {
                abilityQKeyText.text = AbilityQKeyLabel;
            }

            if (abilityEKeyText != null)
            {
                abilityEKeyText.text = AbilityEKeyLabel;
            }

            if (abilityQIcon != null)
            {
                abilityQIcon.enabled = abilityQIcon.sprite != null;
            }

            if (abilityEIcon != null)
            {
                abilityEIcon.enabled = abilityEIcon.sprite != null;
            }
        }

        private void CacheToastColor()
        {
            if (toastColorCached || toastText == null)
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

            CacheToastColor();
            Color color = toastBaseColor;
            color.a = Mathf.Clamp01(alpha);
            toastText.color = color;
        }

        private void ClearToast()
        {
            toastRemaining = 0f;
            if (toastText != null)
            {
                toastText.text = string.Empty;
            }

            ApplyToastAlpha(0f);
        }
    }
}
