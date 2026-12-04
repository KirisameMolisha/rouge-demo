using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Rouge.Hub.UI
{
    /// <summary>
    /// ▸ 模块：Hub 据点 UI 配色与字号常量。
    ///   统一暗色木质调性，与战斗内面板（PausePanelUI / InventoryPanelUI）保持同一视觉语言；
    ///   运行时自建界面没有 DarkPixelRPGUI 贴图（贴图位于 Assets/DarkPixelRPGUI 下、未进 Resources），
    ///   因此这里全部走纯色 + 描边留白的兜底方案，构建器可在预制体里换成九宫格贴图而不改脚本。
    /// </summary>
    public static class HubPalette
    {
        public static readonly Color Backdrop = new Color(0.015f, 0.02f, 0.028f, 0.93f);
        public static readonly Color Frame = new Color(0.086f, 0.075f, 0.066f, 0.98f);
        public static readonly Color Panel = new Color(0.125f, 0.108f, 0.094f, 1f);
        public static readonly Color PanelAlt = new Color(0.16f, 0.14f, 0.12f, 1f);
        public static readonly Color Row = new Color(0.175f, 0.153f, 0.129f, 1f);
        public static readonly Color RowAlt = new Color(0.148f, 0.129f, 0.109f, 1f);
        public static readonly Color RowDisabled = new Color(0.105f, 0.1f, 0.094f, 1f);
        public static readonly Color Divider = new Color(0.32f, 0.28f, 0.22f, 0.7f);

        public static readonly Color Accent = new Color(0.95f, 0.78f, 0.38f, 1f);
        public static readonly Color AccentSoft = new Color(0.78f, 0.62f, 0.3f, 1f);
        public static readonly Color Text = new Color(0.93f, 0.905f, 0.86f, 1f);
        public static readonly Color TextDim = new Color(0.67f, 0.645f, 0.61f, 1f);
        public static readonly Color TextFaint = new Color(0.47f, 0.455f, 0.435f, 1f);
        public static readonly Color Danger = new Color(0.88f, 0.4f, 0.34f, 1f);
        public static readonly Color Success = new Color(0.53f, 0.79f, 0.48f, 1f);
        public static readonly Color Warning = new Color(0.95f, 0.73f, 0.33f, 1f);

        public static readonly Color ButtonNormal = new Color(0.255f, 0.222f, 0.185f, 1f);
        public static readonly Color ButtonAccent = new Color(0.6f, 0.43f, 0.16f, 1f);
        public static readonly Color ButtonDanger = new Color(0.44f, 0.19f, 0.17f, 1f);
        public static readonly Color ButtonDisabled = new Color(0.165f, 0.155f, 0.145f, 1f);

        public const float TitleSize = 32f;
        public const float PageTitleSize = 30f;
        public const float SectionSize = 24f;
        public const float BodySize = 21f;
        public const float SmallSize = 18f;
        public const float ButtonSize = 20f;
    }

    /// <summary>
    /// ▸ 模块：Hub 据点 UI 的运行时构建工具集。
    ///   为什么存在：据点场景由后续构建器（HubSceneBuilder）预建并序列化绑定，
    ///   但自动化 PlayMode 探针与「只有脚本、没有预制体」的临时场景也需要一套可用的界面，
    ///   所以所有据点 UI 组件都遵循「序列化引用优先，缺失时用本工具集兜底构建」的双通道约定。
    ///   约定：除按钮与显式遮罩外，所有 Graphic 的 raycastTarget 均为 false，
    ///        避免历史事故里那类「透明挡板吞掉点击」的问题。
    /// </summary>
    public static class HubUIFactory
    {
        private static TMP_FontAsset cachedFont;
        private static bool fontResolved;

        // ── 字体 ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 解析中文 TMP 字体：优先使用构建器注入的字体，其次 Resources/Fonts（Player 与编辑器都可用），
        /// 再退到编辑器里的 cat SDF（Assets/Resources/Fonts/cat SDF.asset），最后才是 TMP 默认字体。
        /// </summary>
        public static TMP_FontAsset ResolveFont(TMP_FontAsset preferred)
        {
            if (preferred != null)
            {
                return preferred;
            }

            if (fontResolved && cachedFont != null)
            {
                return cachedFont;
            }

            fontResolved = true;

            TMP_FontAsset[] fonts = Resources.LoadAll<TMP_FontAsset>("Fonts");
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null && fonts[i].name.IndexOf("cat", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cachedFont = fonts[i];
                    return cachedFont;
                }
            }

#if UNITY_EDITOR
            TMP_FontAsset editorFont =
                UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Resources/Fonts/cat SDF.asset");
            if (editorFont != null)
            {
                cachedFont = editorFont;
                return cachedFont;
            }
#endif
            // 兜底：TMP 默认字体（工程内已把 TMP Settings 的默认字体与回退字体都指向 cat SDF）。
            cachedFont = TMP_Settings.defaultFontAsset;
            return cachedFont;
        }

        /// <summary>给文本套用中文字体；字体为空时保持 TMP 默认。</summary>
        public static void ApplyFont(TextMeshProUGUI text, TMP_FontAsset font)
        {
            if (text == null)
            {
                return;
            }

            TMP_FontAsset resolved = ResolveFont(font);
            if (resolved != null)
            {
                text.font = resolved;
            }
        }

        /// <summary>把整棵子树里的 TMP 文本统一切字体（构建期字体晚于布局注入时用）。</summary>
        public static void ApplyFontRecursive(Transform root, TMP_FontAsset font)
        {
            if (root == null || font == null)
            {
                return;
            }

            TextMeshProUGUI[] texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null)
                {
                    texts[i].font = font;
                }
            }
        }

        // ── 矩形 / 图片 / 文本 ────────────────────────────────────────────────

        /// <summary>创建带 RectTransform 的空节点（锚点由调用方给定，尺寸默认拉伸）。</summary>
        public static RectTransform CreateRect(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            return rect;
        }

        /// <summary>创建按边距拉伸的子节点（left/bottom/right/top 为内缩量，单位像素）。</summary>
        public static RectTransform CreateStretch(
            string name,
            Transform parent,
            float left = 0f,
            float bottom = 0f,
            float right = 0f,
            float top = 0f)
        {
            RectTransform rect = CreateRect(name, parent);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
            return rect;
        }

        /// <summary>创建按锚点定位、固定尺寸的子节点。</summary>
        public static RectTransform CreateAnchored(
            string name,
            Transform parent,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 size)
        {
            RectTransform rect = CreateRect(name, parent);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>创建纯色图片节点（默认不拦截点击）。</summary>
        public static Image CreateImage(string name, Transform parent, Color color, bool raycastTarget = false)
        {
            RectTransform rect = CreateRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        /// <summary>全屏半透明遮罩（拦截背后点击，据点面板靠它挡住场景点击）。</summary>
        public static Image CreateBackdrop(string name, Transform parent)
        {
            Image image = CreateImage(name, parent, HubPalette.Backdrop, true);
            RectTransform rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return image;
        }

        /// <summary>创建文本节点（默认拉伸锚点，调用方自行设边距）。</summary>
        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            string content,
            float fontSize,
            TextAlignmentOptions alignment,
            Color color,
            TMP_FontAsset font,
            TextOverflowModes overflow = TextOverflowModes.Overflow)
        {
            RectTransform rect = CreateRect(name, parent);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.text = content ?? string.Empty;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.enableWordWrapping = true;
            text.overflowMode = overflow;
            text.margin = Vector4.zero;
            text.richText = true;
            ApplyFont(text, font);
            return text;
        }

        /// <summary>创建带 TMP 文案的按钮；出参返回标签文本便于后续改字。</summary>
        public static Button CreateButton(
            string name,
            Transform parent,
            string label,
            Color backgroundColor,
            TMP_FontAsset font,
            out TextMeshProUGUI labelText,
            float fontSize = HubPalette.ButtonSize)
        {
            RectTransform rect = CreateRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = backgroundColor;
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.9f, 0.9f, 0.9f, 1f);
            colors.pressedColor = new Color(0.76f, 0.76f, 0.76f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            labelText = CreateText(
                "Label",
                rect,
                label ?? string.Empty,
                fontSize,
                TextAlignmentOptions.Center,
                HubPalette.Text,
                font,
                TextOverflowModes.Ellipsis);
            RectTransform labelRect = labelText.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(6f, 2f);
            labelRect.offsetMax = new Vector2(-6f, -2f);

            return button;
        }

        // ── 列表 / 行 / 滚动区 ────────────────────────────────────────────────

        /// <summary>清空子节点（延迟销毁，允许在按钮回调里安全重建列表）。</summary>
        public static void ClearChildren(Transform parent)
        {
            if (parent == null)
            {
                return;
            }

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                child.SetParent(null, false);
                Object.Destroy(child.gameObject);
            }
        }

        /// <summary>创建只竖排、按内容撑高的容器（通常作为 ScrollRect 的 content）。</summary>
        public static RectTransform CreateColumn(string name, Transform parent, int padding, float spacing)
        {
            RectTransform rect = CreateRect(name, parent);
            var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childScaleWidth = false;
            layout.childScaleHeight = false;

            var fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rect;
        }

        /// <summary>创建纵向滚动区；content 为内部竖排容器（调用方往里加行）。</summary>
        public static ScrollRect CreateScrollView(
            string name,
            Transform parent,
            TMP_FontAsset font,
            out RectTransform content,
            int padding = 6,
            float spacing = 8f)
        {
            RectTransform root = CreateRect(name, parent);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 42f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.12f;

            RectTransform viewport = CreateStretch("Viewport", root);
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportImage = viewport.gameObject.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.002f);
            viewportImage.raycastTarget = true;
            viewportImage.useSpriteMesh = false;

            content = CreateColumn("Content", viewport, padding, spacing);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            scroll.viewport = viewport;
            scroll.content = content;

            // 字体参数当前未直接使用，保留签名以便构建器后续按需扩展（例如给空列表加提示图）。
            if (font == null)
            {
                ResolveFont(null);
            }

            return scroll;
        }

        /// <summary>创建一行横向卡片（固定高度、交替底色、水平排版）。</summary>
        public static RectTransform CreateRow(
            RectTransform content,
            float height,
            bool alternate = false,
            string name = "Row")
        {
            RectTransform row = CreateRect(name, content);
            row.sizeDelta = Vector2.zero;

            var element = row.gameObject.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;

            var image = row.gameObject.AddComponent<Image>();
            image.color = alternate ? HubPalette.RowAlt : HubPalette.Row;
            image.raycastTarget = false;

            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 6, 6);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childScaleWidth = false;
            layout.childScaleHeight = false;
            return row;
        }

        /// <summary>
        /// 在行内追加一个定宽文本格；flexibleWidth&gt;0 时该格吃掉剩余宽度。
        /// minWidth 只在 flexibleWidth&gt;0 时生效，用于保证「名字」这类关键列绝不被压没。
        /// </summary>
        public static TextMeshProUGUI AddCell(
            RectTransform row,
            string name,
            string value,
            float width,
            Color color,
            TextAlignmentOptions alignment,
            TMP_FontAsset font,
            float fontSize = HubPalette.BodySize,
            float flexibleWidth = 0f,
            float minWidth = 0f)
        {
            TextMeshProUGUI text = CreateText(
                name,
                row,
                value,
                fontSize,
                alignment,
                color,
                font,
                TextOverflowModes.Ellipsis);
            text.enableWordWrapping = false;

            var element = text.gameObject.AddComponent<LayoutElement>();
            if (width > 0f)
            {
                element.minWidth = width;
                element.preferredWidth = width;
            }

            if (flexibleWidth > 0f)
            {
                element.flexibleWidth = flexibleWidth;
                element.minWidth = Mathf.Max(element.minWidth, Mathf.Max(90f, minWidth));
            }

            // TMP 在 Ellipsis 下若 rect 高度小于一行行高，会把整段文字裁成 0 个字符（整格消失）。
            // 这里按实际字体的 lineHeight / pointSize 计算安全高度（cat SDF ≈ 1.437×字号），
            // 21pt → 33px、18pt → 29px，保证名字/物品名不会因 26px 的固定高度被清零。
            float lineHeightRatio = 1.45f;
            TMP_FontAsset cellFont = text.font;
            if (cellFont != null && cellFont.faceInfo.pointSize > 0f)
            {
                lineHeightRatio = cellFont.faceInfo.lineHeight / cellFont.faceInfo.pointSize;
            }

            float cellHeight = Mathf.Max(26f, Mathf.Ceil(fontSize * lineHeightRatio) + 2f);
            element.minHeight = cellHeight;
            element.preferredHeight = cellHeight;
            return text;
        }

        /// <summary>在行内追加一个按钮（带最小尺寸约束）。</summary>
        public static Button AddRowButton(
            RectTransform row,
            string label,
            float width,
            Color backgroundColor,
            TMP_FontAsset font,
            UnityAction onClick,
            float fontSize = HubPalette.ButtonSize,
            float height = 38f)
        {
            Button button = CreateButton(
                (label ?? "Btn") + "Button",
                row,
                label,
                backgroundColor,
                font,
                out TextMeshProUGUI _,
                fontSize);

            var element = button.gameObject.AddComponent<LayoutElement>();
            element.minWidth = width;
            element.preferredWidth = width;
            element.minHeight = height;
            element.preferredHeight = height;

            if (onClick != null)
            {
                button.onClick.AddListener(onClick);
            }

            return button;
        }

        /// <summary>创建一个分组标题行（无底色，标题 + 右侧操作按钮）。</summary>
        public static RectTransform CreateSectionHeader(
            RectTransform content,
            string title,
            out TextMeshProUGUI titleText)
        {
            RectTransform row = CreateRect("Section", content);
            row.sizeDelta = Vector2.zero;
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.minHeight = 50f;
            element.preferredHeight = 50f;
            element.flexibleHeight = 0f;

            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(4, 4, 6, 2);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            titleText = CreateText(
                "Title",
                row,
                title,
                HubPalette.SectionSize,
                TextAlignmentOptions.Left,
                HubPalette.Accent,
                null,
                TextOverflowModes.Ellipsis);
            titleText.enableWordWrapping = false;
            var titleElement = titleText.gameObject.AddComponent<LayoutElement>();
            titleElement.flexibleWidth = 1f;
            // 标题 24pt 的行高约 34.5px，若沿用 30px 会被 TMP 的 Ellipsis 垂直裁剪清零。
            titleElement.minHeight = 37f;
            titleElement.preferredHeight = 37f;

            return row;
        }

        /// <summary>创建一行纯文本提示（空列表占位 / 说明）。</summary>
        public static TextMeshProUGUI CreateHint(
            RectTransform content,
            string message,
            TMP_FontAsset font,
            Color? color = null,
            float height = 46f,
            float fontSize = HubPalette.BodySize)
        {
            TextMeshProUGUI text = CreateText(
                "Hint",
                content,
                message,
                fontSize,
                TextAlignmentOptions.Left,
                color ?? HubPalette.TextFaint,
                font);
            var element = text.gameObject.AddComponent<LayoutElement>();
            // 至少保证一行完整行高，避免 Ellipsis 垂直溢出把提示文字整段清零。
            float safeHeight = Mathf.Max(height, fontSize * 1.45f + 2f);
            element.minHeight = safeHeight;
            element.preferredHeight = safeHeight;
            element.flexibleHeight = 0f;
            return text;
        }

        /// <summary>创建一个占满剩余高度的弹性空节点（把下方元素推到底部）。</summary>
        public static RectTransform CreateFlexibleSpacer(Transform parent, float minHeight = 12f)
        {
            RectTransform rect = CreateRect("Spacer", parent);
            var element = rect.gameObject.AddComponent<LayoutElement>();
            element.minHeight = minHeight;
            element.flexibleHeight = 1f;
            return rect;
        }

        /// <summary>创建一条细分隔线。</summary>
        public static Image CreateDivider(Transform parent, float thickness = 2f)
        {
            Image image = CreateImage("Divider", parent, HubPalette.Divider, false);
            var element = image.gameObject.AddComponent<LayoutElement>();
            element.minHeight = thickness;
            element.preferredHeight = thickness;
            element.flexibleHeight = 0f;
            return image;
        }

        /// <summary>把文本挂进竖排容器并给固定高度。</summary>
        public static TextMeshProUGUI AddColumnText(
            RectTransform column,
            string name,
            string value,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment,
            TMP_FontAsset font,
            float height,
            bool wrap = true)
        {
            TextMeshProUGUI text = CreateText(name, column, value, fontSize, alignment, color, font);
            text.enableWordWrapping = wrap;
            var element = text.gameObject.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
            return text;
        }

        /// <summary>设置文本；null 安全。</summary>
        public static void SetText(TextMeshProUGUI text, string value)
        {
            if (text != null)
            {
                text.text = value ?? string.Empty;
            }
        }

        /// <summary>百分比文案（0.05 → "+5%"），避免依赖区域文化设置。</summary>
        public static string Percent(float ratio, bool withSign = true)
        {
            int percent = Mathf.RoundToInt(ratio * 100f);
            return withSign && percent > 0 ? "+" + percent + "%" : percent + "%";
        }
    }
}
