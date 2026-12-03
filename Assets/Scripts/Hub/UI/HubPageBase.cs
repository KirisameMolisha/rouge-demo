using System;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubPageBase（据点页签页面基类）。
    ///   统一负责三件事：
    ///   1) 页面骨架：标题 + 右下角副标题 + 可滚动内容区（顶栏与页签栏由 <see cref="HubRootPanelUI"/> 负责，这里不重复）；
    ///   2) 刷新节奏：<see cref="Refresh"/> 由宿主在数据变化（HubDataService.Changed）或页签切换时调用，
    ///      子类约定「先 ResetContent() 再重建行」——行数少（<=60），重建比增量同步更不容易出错；
    ///   3) 依赖出口：Service / Catalog / Toast / Confirm / Font 全部来自 <see cref="IHubPanelHost"/>，
    ///      页面组件本身不持有 HubDataService 字段，便于探针用假宿主替换。
    ///   双通道：构建器可绑定 contentRoot/titleText/subtitleText；缺失时 EnsureBuiltLayout() 代码补建。
    /// </summary>
    public abstract class HubPageBase : MonoBehaviour
    {
        [Header("页面绑定（构建器绑定；留空时自动构建）")]
        [Tooltip("页面内容容器；留空时自动创建一个铺满本节点的容器。")]
        [SerializeField] protected RectTransform contentRoot;

        [Tooltip("页面标题；留空时按页签自动生成。")]
        [SerializeField] protected TextMeshProUGUI titleText;

        [Tooltip("页面副标题（右侧灰色小字，显示关键数字）；留空时自动生成。")]
        [SerializeField] protected TextMeshProUGUI subtitleText;

        [Tooltip("中文 TMP 字体；留空时自动解析（优先 cat SDF）。")]
        [SerializeField] protected TMP_FontAsset fontAsset;

        [Header("行为")]
        [Tooltip("缺少引用时，是否在运行时用代码补建页面骨架。")]
        [SerializeField] protected bool autoBuildIfMissing = true;

        protected IHubPanelHost Host;
        protected ScrollRect Scroll;
        protected RectTransform Content;
        protected TMP_FontAsset Font;

        /// <summary>本页对应的页签。</summary>
        public abstract HubTab Tab { get; }

        /// <summary>骨架是否已构建（探针断言用）。</summary>
        public bool IsBuilt { get; private set; }

        /// <summary>是否已被宿主注入（探针断言用）。</summary>
        public bool IsBound { get { return Host != null; } }

        /// <summary>内容滚动容器（探针用）。</summary>
        public RectTransform ContentRoot { get { return Content; } }

        /// <summary>页面标题文本（探针用）。</summary>
        public TextMeshProUGUI TitleText { get { return titleText; } }

        /// <summary>页面副标题文本（探针用）。</summary>
        public TextMeshProUGUI SubtitleText { get { return subtitleText; } }

        /// <summary>宿主注入入口；重复调用幂等。</summary>
        public void Initialize(IHubPanelHost host, TMP_FontAsset font)
        {
            Host = host;
            if (font != null)
            {
                fontAsset = font;
            }

            EnsureBuiltLayout();
            Refresh();
        }

        /// <summary>构建页面骨架（幂等）。</summary>
        public void EnsureBuiltLayout()
        {
            if (IsBuilt)
            {
                return;
            }

            Font = HubUIFactory.ResolveFont(fontAsset);
            if (fontAsset == null)
            {
                // 解析到的兜底字体回写到字段，保证后续 CreateText(..., fontAsset) 命中同一字体。
                fontAsset = Font;
            }

            if (!autoBuildIfMissing && contentRoot == null)
            {
                Debug.LogWarning(
                    "[HubUI] 页面 " + GetType().Name + " 未绑定 contentRoot，且关闭了自动构建，已跳过骨架创建。",
                    this);
                return;
            }

            BuildScaffold();
            IsBuilt = true;
        }

        /// <summary>
        /// 按当前服务数据重建页面内容（宿主在数据变化 / 页签切换时调用）。
        /// 这里统一做两件收尾：确保骨架存在、重建后补齐中文字体（行是每次新建的，字体不会自动继承）。
        /// </summary>
        public void Refresh()
        {
            if (!IsBuilt)
            {
                EnsureBuiltLayout();
            }

            RefreshCore();
            HubUIFactory.ApplyFontRecursive(transform, fontAsset);
        }

        /// <summary>子类实现的具体刷新逻辑（清空内容区 + 重建行）。</summary>
        protected abstract void RefreshCore();

        /// <summary>构建骨架：标题行 + 滚动内容区，然后交给子类填充正文。</summary>
        protected virtual void BuildScaffold()
        {
            if (contentRoot == null)
            {
                contentRoot = HubUIFactory.CreateStretch("PageContent", transform);
            }

            RectTransform header = HubUIFactory.CreateRect("PageHeader", contentRoot);
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, 62f);
            header.anchoredPosition = Vector2.zero;

            if (titleText == null)
            {
                titleText = HubUIFactory.CreateText(
                    "PageTitle",
                    header,
                    HubTabs.GetTitle(Tab),
                    HubPalette.PageTitleSize,
                    TextAlignmentOptions.Left,
                    HubPalette.Accent,
                    fontAsset);
            }

            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 0f);
            titleRect.anchorMax = new Vector2(0f, 1f);
            titleRect.pivot = new Vector2(0f, 0.5f);
            titleRect.anchoredPosition = new Vector2(0f, 0f);
            titleRect.sizeDelta = new Vector2(520f, 0f);

            if (subtitleText == null)
            {
                subtitleText = HubUIFactory.CreateText(
                    "PageSubtitle",
                    header,
                    string.Empty,
                    HubPalette.SmallSize,
                    TextAlignmentOptions.Right,
                    HubPalette.TextDim,
                    fontAsset,
                    TextOverflowModes.Ellipsis);
            }

            RectTransform subtitleRect = subtitleText.rectTransform;
            subtitleRect.anchorMin = new Vector2(1f, 0f);
            subtitleRect.anchorMax = new Vector2(1f, 1f);
            subtitleRect.pivot = new Vector2(1f, 0.5f);
            subtitleRect.anchoredPosition = new Vector2(0f, 0f);
            subtitleRect.sizeDelta = new Vector2(660f, 0f);

            Scroll = HubUIFactory.CreateScrollView("PageScroll", contentRoot, fontAsset, out Content, 6, 8f);
            RectTransform scrollRect = (RectTransform)Scroll.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.pivot = new Vector2(0.5f, 0.5f);
            scrollRect.offsetMin = new Vector2(0f, 0f);
            scrollRect.offsetMax = new Vector2(0f, -66f);

            BuildBodyContent();
            OnContentBuilt();

            HubUIFactory.ApplyFontRecursive(transform, fontAsset);
        }

        /// <summary>子类在此构建「静态骨架」（例如固定标题栏）。Refresh 会清空 Content，因此不要把静态元素放进来。</summary>
        protected virtual void BuildBodyContent()
        {
        }

        /// <summary>骨架构建完成钩子（可在此绑定按钮）。</summary>
        protected virtual void OnContentBuilt()
        {
        }

        /// <summary>清空内容区（重建前必须调用）。</summary>
        protected void ResetContent()
        {
            if (Content != null)
            {
                HubUIFactory.ClearChildren(Content);
            }
        }

        /// <summary>服务是否可用；不可用时在内容区显示「载入中」并返回 false。</summary>
        protected bool EnsureService()
        {
            if (Content == null)
            {
                // 构建器可能只绑定了部分引用：内容区缺失时再尝试补建一次，避免空引用把整页刷新打断。
                EnsureBuiltLayout();
                if (Content == null)
                {
                    return false;
                }
            }

            if (Host != null && Host.Service != null)
            {
                return true;
            }

            ResetContent();
            HubUIFactory.CreateHint(Content, ConfigUITexts.Hub.PageDataNotLoaded, fontAsset, HubPalette.TextDim, 60f);
            return false;
        }

        /// <summary>取服务的便捷入口（可能为 null）。</summary>
        protected Rouge.Hub.Services.HubDataService Data
        {
            get { return Host != null ? Host.Service : null; }
        }

        /// <summary>内容目录（可能为 null）。</summary>
        protected HubContentCatalog Catalog
        {
            get { return Host != null ? Host.Catalog : null; }
        }

        /// <summary>弹轻提示。</summary>
        protected void Toast(string message, bool isError = false)
        {
            if (Host != null)
            {
                Host.ShowToast(message, isError);
            }
        }

        /// <summary>弹二次确认。</summary>
        protected void Confirm(
            string title,
            string body,
            string confirmLabel,
            string cancelLabel,
            Action onConfirm,
            Action onCancel = null)
        {
            if (Host != null)
            {
                Host.ShowConfirm(title, body, confirmLabel, cancelLabel, onConfirm, onCancel);
            }
        }

        /// <summary>请求宿主刷新全部页签（数值变化后调用）。</summary>
        protected void RequestRefresh()
        {
            if (Host != null)
            {
                Host.RequestRefresh();
            }
        }

        protected void SetTitle(string title)
        {
            if (titleText != null)
            {
                titleText.text = title;
            }
        }

        protected void SetSubtitle(string text)
        {
            if (subtitleText != null)
            {
                subtitleText.text = text ?? string.Empty;
            }
        }

        /// <summary>物品中文名（目录缺失时回退 id）。</summary>
        protected string ItemName(string itemId)
        {
            return Catalog != null ? Catalog.GetItemName(itemId) : itemId;
        }

        /// <summary>技能中文名（目录缺失时回退 id）。</summary>
        protected string SkillName(string skillId)
        {
            return Catalog != null ? Catalog.GetSkillName(skillId) : skillId;
        }
    }
}
