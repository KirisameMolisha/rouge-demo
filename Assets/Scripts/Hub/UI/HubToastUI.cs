using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubToastUI（据点轻提示条）。
    ///   是什么：据点内所有操作反馈（购买成功 / 物资不足 / 占位未开放 / 升级完成）都用这一条，
    ///           2.6 秒后自动淡出，不出弹窗、不打断操作，也不需要玩家点确定。
    ///   双通道：构建器可绑定 <see cref="panelRoot"/>/<see cref="background"/>/<see cref="messageText"/>，
    ///           缺失时 <see cref="EnsureBuiltLayout"/> 用代码构建（底部居中，860×64）。
    ///   错误态：错误背景压红、文字偏暖白，与普通提示区分。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubToastUI : MonoBehaviour
    {
        [Header("绑定（构建器绑定；留空时自动构建）")]
        [SerializeField] private RectTransform panelRoot;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private Image background;
        [SerializeField] private TextMeshProUGUI messageText;

        [Tooltip("中文 TMP 字体；留空时由 HubUIFactory 自动解析（优先 cat SDF）。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Header("配色")]
        [SerializeField] private Color normalBackground = new Color(0.118f, 0.102f, 0.086f, 0.96f);
        [SerializeField] private Color errorBackground = new Color(0.34f, 0.125f, 0.105f, 0.96f);
        [SerializeField] private Color normalTextColor = new Color(0.93f, 0.9f, 0.84f, 1f);
        [SerializeField] private Color errorTextColor = new Color(1f, 0.78f, 0.7f, 1f);

        [Header("行为")]
        [Tooltip("一条提示的停留时长（秒）。")]
        [SerializeField] private float visibleSeconds = 2.6f;

        [Tooltip("淡出时长（秒）。")]
        [SerializeField] private float fadeSeconds = 0.18f;

        [Tooltip("缺少引用时，是否在运行时用代码补建。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        private float remaining;
        private float fadeTimer;

        /// <summary>当前提示文本（探针断言用）。</summary>
        public string CurrentMessage { get; private set; }

        /// <summary>当前提示是否为错误态（探针断言用）。</summary>
        public bool IsError { get; private set; }

        /// <summary>提示是否可见（探针断言用）。</summary>
        public bool IsVisible { get; private set; }

        /// <summary>提示条根节点（探针 / 构建器用）。</summary>
        public RectTransform PanelRoot { get { return panelRoot; } }

        private void Awake()
        {
            EnsureBuiltLayout();
            HideImmediate();
        }

        /// <summary>缺少引用时补建提示条。</summary>
        public void EnsureBuiltLayout()
        {
            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
            }

            if (canvasGroup == null)
            {
                canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }

            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;

            if (panelRoot != null && background != null && messageText != null)
            {
                return;
            }

            if (!autoBuildIfMissing)
            {
                return;
            }

            if (panelRoot == null)
            {
                panelRoot = HubUIFactory.CreateAnchored(
                    "ToastPanel",
                    transform,
                    new Vector2(0.5f, 0f),
                    new Vector2(0.5f, 0f),
                    new Vector2(0f, 56f),
                    new Vector2(880f, 64f));
            }

            if (background == null)
            {
                background = panelRoot.gameObject.GetComponent<Image>();
                if (background == null)
                {
                    background = panelRoot.gameObject.AddComponent<Image>();
                }
            }

            background.color = normalBackground;
            background.raycastTarget = false;

            if (messageText == null)
            {
                messageText = HubUIFactory.CreateText(
                    "Message",
                    panelRoot,
                    string.Empty,
                    HubPalette.BodySize,
                    TextAlignmentOptions.Center,
                    normalTextColor,
                    fontAsset,
                    TextOverflowModes.Ellipsis);
            }

            RectTransform textRect = messageText.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(20f, 8f);
            textRect.offsetMax = new Vector2(-20f, -8f);

            HubUIFactory.ApplyFont(messageText, fontAsset);
        }

        /// <summary>显示一条提示（重复调用会重置计时）。</summary>
        public void Show(string message, bool isError = false)
        {
            EnsureBuiltLayout();

            CurrentMessage = message;
            IsError = isError;
            IsVisible = true;
            remaining = Mathf.Max(0.5f, visibleSeconds);
            fadeTimer = 0f;

            if (messageText != null)
            {
                messageText.text = message;
                messageText.color = isError ? errorTextColor : normalTextColor;
            }

            if (background != null)
            {
                background.color = isError ? errorBackground : normalBackground;
            }

            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1f;
            }

            if (panelRoot != null)
            {
                panelRoot.SetAsLastSibling();
                panelRoot.gameObject.SetActive(true);
            }
        }

        /// <summary>立刻隐藏（初始化 / 切页时用）。</summary>
        public void HideImmediate()
        {
            IsVisible = false;
            remaining = 0f;
            fadeTimer = 0f;

            if (canvasGroup != null)
            {
                canvasGroup.alpha = 0f;
            }

            if (panelRoot != null)
            {
                panelRoot.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (!IsVisible || canvasGroup == null)
            {
                return;
            }

            remaining -= Time.unscaledDeltaTime;
            if (remaining > 0f)
            {
                return;
            }

            fadeTimer += Time.unscaledDeltaTime;
            float fadeDuration = Mathf.Max(0.01f, fadeSeconds);
            float alpha = Mathf.Clamp01(1f - fadeTimer / fadeDuration);
            canvasGroup.alpha = alpha;

            if (alpha <= 0f)
            {
                IsVisible = false;
                if (panelRoot != null)
                {
                    panelRoot.gameObject.SetActive(false);
                }
            }
        }
    }
}
