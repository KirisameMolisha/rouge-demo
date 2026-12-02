using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：HubTabRailUI（据点右侧竖向页签栏）。
    ///   是什么：仓库与商店 / 工作台 / 佣兵管理 / 疗养院 四个页签的按钮栏，
    ///           与战斗内 <c>InventoryTabRailUI</c> 同一交互模型：整行按钮 + 左侧高亮条，
    ///           当前页签用金色描亮，其余压暗。
    ///   M4 迁移：页签四由「技能装配」改为「疗养院」；旧场景里已序列化的页签文案会在
    ///           <see cref="SyncTabLabels"/> 里按 <see cref="HubTabs.GetTitle"/> 就地改写（不重建、不丢引用）。
    ///   双通道：构建器可在预制体里绑定四个按钮（<see cref="tabs"/>），
    ///           引用缺失时由 <see cref="BuildLayout"/> 用代码建出同样的结构（自动化探针可用）。
    ///   Esc：页签栏不处理 Esc，统一交给 <see cref="HubRootPanelUI"/>。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HubTabRailUI : MonoBehaviour
    {
        [Serializable]
        private sealed class TabBinding
        {
            public Button button;
            public Image background;
            public Image highlight;
            public TextMeshProUGUI label;
        }

        [Header("页签绑定（构建器绑定；留空时自动构建）")]
        [SerializeField] private TabBinding[] tabs = new TabBinding[0];

        [Tooltip("页签竖排容器；留空时自动创建。")]
        [SerializeField] private RectTransform layoutRoot;

        [Tooltip("页签文案字体；留空时自动解析（优先 cat SDF）。")]
        [SerializeField] private TMP_FontAsset fontAsset;

        [Header("配色")]
        [SerializeField] private Color railBackground = new Color(0.105f, 0.092f, 0.082f, 0.94f);
        [SerializeField] private Color tabBackground = new Color(0.152f, 0.132f, 0.112f, 1f);
        [SerializeField] private Color tabBackgroundActive = new Color(0.36f, 0.275f, 0.115f, 1f);
        [SerializeField] private Color tabLabel = new Color(0.67f, 0.645f, 0.61f, 1f);
        [SerializeField] private Color tabLabelActive = new Color(0.97f, 0.82f, 0.45f, 1f);

        [Header("行为")]
        [Tooltip("缺少页签引用时，是否在运行时用代码补建。")]
        [SerializeField] private bool autoBuildIfMissing = true;

        private Action<HubTab> boundHandler;

        /// <summary>页签点击事件（只有真正切换时才广播）。</summary>
        public event Action<HubTab> TabSelected;

        /// <summary>当前高亮页签。</summary>
        public HubTab ActiveTab { get; private set; }

        /// <summary>页签数量（探针断言用）。</summary>
        public int TabCount { get { return tabs != null ? tabs.Length : 0; } }

        /// <summary>页签按钮（探针 / 构建器用）。</summary>
        public Button GetTabButton(HubTab tab)
        {
            TabBinding binding = GetBinding(tab);
            return binding != null ? binding.button : null;
        }

        /// <summary>页签文本（探针用）。</summary>
        public TextMeshProUGUI GetTabLabel(HubTab tab)
        {
            TabBinding binding = GetBinding(tab);
            return binding != null ? binding.label : null;
        }

        private void Awake()
        {
            EnsureBuiltLayout();
            ApplyVisual();
        }

        /// <summary>缺少绑定或绑定不完整时补建页签。</summary>
        public void EnsureBuiltLayout()
        {
            if (!autoBuildIfMissing)
            {
                return;
            }

            if (tabs != null && tabs.Length == HubTabs.Count)
            {
                bool complete = true;
                for (int i = 0; i < tabs.Length; i++)
                {
                    if (tabs[i] == null || tabs[i].button == null || tabs[i].label == null)
                    {
                        complete = false;
                        break;
                    }
                }

                if (complete)
                {
                    SyncTabLabels();
                    return;
                }
            }

            BuildLayout();
        }

        /// <summary>
        /// 按 <see cref="HubTabs.GetTitle"/> 就地把已绑定页签的文案改成当前口径。
        /// 为什么需要：Hub.unity 里四个页签是构建期序列化好的（文案「佣兵与疗养院」「技能装配」），
        /// 绑定数量仍是 4，走不到 <see cref="BuildLayout"/>；只改文本可以保留按钮、高亮条与点击回调，
        /// 又不会让旧文案在 M4 版本里继续显示。
        /// </summary>
        private void SyncTabLabels()
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                TextMeshProUGUI label = tabs[i] != null ? tabs[i].label : null;
                if (label == null)
                {
                    continue;
                }

                string title = HubTabs.GetTitle((HubTab)i);
                if (!string.Equals(label.text, title, StringComparison.Ordinal))
                {
                    label.text = title;
                }
            }
        }

        /// <summary>绑定页签切换回调（单播，重复绑定会覆盖）。</summary>
        public void Bind(Action<HubTab> handler)
        {
            Unbind();
            boundHandler = handler;
            if (boundHandler != null)
            {
                TabSelected += boundHandler;
            }
        }

        /// <summary>解除绑定。</summary>
        public void Unbind()
        {
            if (boundHandler != null)
            {
                TabSelected -= boundHandler;
                boundHandler = null;
            }
        }

        /// <summary>只切换高亮，不广播事件（宿主刷新时用，避免递归）。</summary>
        public void SetActiveTab(HubTab tab)
        {
            ActiveTab = tab;
            ApplyVisual();
        }

        /// <summary>玩家点击：切换并广播。</summary>
        public void Select(HubTab tab)
        {
            if (ActiveTab == tab)
            {
                return;
            }

            ActiveTab = tab;
            ApplyVisual();

            Action<HubTab> handler = TabSelected;
            if (handler != null)
            {
                handler(tab);
            }
        }

        private void OnDestroy()
        {
            Unbind();
        }

        private void BuildLayout()
        {
            fontAsset = HubUIFactory.ResolveFont(fontAsset);

            if (layoutRoot == null)
            {
                layoutRoot = HubUIFactory.CreateRect("TabColumn", transform);
            }

            if (GetComponent<Image>() == null)
            {
                var rail = gameObject.AddComponent<Image>();
                rail.color = railBackground;
                rail.raycastTarget = false;
            }

            RectTransform column = layoutRoot;
            column.anchorMin = Vector2.zero;
            column.anchorMax = Vector2.one;
            column.offsetMin = new Vector2(10f, 10f);
            column.offsetMax = new Vector2(-10f, -10f);

            var layout = column.gameObject.GetComponent<VerticalLayoutGroup>();
            if (layout == null)
            {
                layout = column.gameObject.AddComponent<VerticalLayoutGroup>();
            }

            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childScaleWidth = false;
            layout.childScaleHeight = false;

            tabs = new TabBinding[HubTabs.Count];
            for (int i = 0; i < HubTabs.Count; i++)
            {
                HubTab tab = (HubTab)i;
                Button button = HubUIFactory.CreateButton(
                    "Tab_" + tab,
                    column,
                    HubTabs.GetTitle(tab),
                    tabBackground,
                    fontAsset,
                    out TextMeshProUGUI label,
                    HubPalette.BodySize);

                var element = button.gameObject.AddComponent<LayoutElement>();
                element.minHeight = 96f;
                element.preferredHeight = 96f;
                element.flexibleHeight = 0f;

                label.enableWordWrapping = false;

                RectTransform labelRect = label.rectTransform;
                labelRect.offsetMin = new Vector2(10f, 4f);
                labelRect.offsetMax = new Vector2(-6f, -4f);

                Image highlight = HubUIFactory.CreateImage(
                    "Highlight",
                    button.transform,
                    tabLabelActive,
                    false);
                RectTransform highlightRect = highlight.rectTransform;
                highlightRect.anchorMin = new Vector2(0f, 0f);
                highlightRect.anchorMax = new Vector2(0f, 1f);
                highlightRect.pivot = new Vector2(0f, 0.5f);
                highlightRect.offsetMin = new Vector2(0f, 4f);
                highlightRect.offsetMax = new Vector2(5f, -4f);

                int index = i;
                button.onClick.AddListener(() => Select((HubTab)index));

                tabs[i] = new TabBinding
                {
                    button = button,
                    background = button.targetGraphic as Image,
                    highlight = highlight,
                    label = label,
                };
            }

            ApplyVisual();
            HubUIFactory.ApplyFontRecursive(transform, fontAsset);
        }

        private void ApplyVisual()
        {
            if (tabs == null)
            {
                return;
            }

            for (int i = 0; i < tabs.Length; i++)
            {
                TabBinding binding = tabs[i];
                if (binding == null)
                {
                    continue;
                }

                bool active = (int)ActiveTab == i;
                if (binding.background != null)
                {
                    binding.background.color = active ? tabBackgroundActive : tabBackground;
                }

                if (binding.label != null)
                {
                    binding.label.color = active ? tabLabelActive : tabLabel;
                    binding.label.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                }

                if (binding.highlight != null)
                {
                    binding.highlight.gameObject.SetActive(active);
                }

                if (binding.button != null)
                {
                    binding.button.interactable = true;
                }
            }
        }

        private TabBinding GetBinding(HubTab tab)
        {
            if (tabs == null)
            {
                return null;
            }

            int index = (int)tab;
            if (index < 0 || index >= tabs.Length)
            {
                return null;
            }

            return tabs[index];
        }
    }
}
