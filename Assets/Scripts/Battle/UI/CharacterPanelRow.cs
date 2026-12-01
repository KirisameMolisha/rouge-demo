using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：CharacterPanelRow（角色面板/列表的一行条目）
    ///   是什么：一行「标题 + 次要说明 + 右侧徽标 + 左侧色条」，鼠标悬停时仅做自身高亮（不再弹文本浮窗）。
    ///   怎么用：由面板自建（无模板时程序化生成），或场景里放一个禁用模板、由面板 Instantiate。
    ///   约束：行本身不持有业务数据，只负责把文案显示出来并做悬停高亮。
    ///   备注：必须独立成文件且文件名与类名一致；否则 Unity 生成不了 MonoScript 资产，
    ///         场景/预制体里序列化的组件会退化成 missing script（m_Script: fileID 0）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterPanelRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Image accentBar;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text detailText;
        [SerializeField] private TMP_Text badgeText;

        private CharacterPanelUI owner;
        private bool hovered;
        private bool visible = true;
        private string title = string.Empty;
        private string detail = string.Empty;
        private string badge = string.Empty;
        private string tooltipBody = string.Empty;
        private Color accent = Color.white;

        public string Title { get { return title; } }

        public string Detail { get { return detail; } }

        public string Badge { get { return badge; } }

        public string TooltipBody { get { return tooltipBody; } }

        public bool IsVisible { get { return visible; } }

        public bool IsHovered { get { return hovered; } }

        public RectTransform RectTransform { get { return (RectTransform)transform; } }

        /// <summary>接线：只覆盖非空参数，方便模板克隆后复用原有引用。</summary>
        public void Configure(
            CharacterPanelUI targetOwner,
            Image targetBackground,
            Image targetAccentBar,
            TMP_Text targetTitleText,
            TMP_Text targetDetailText,
            TMP_Text targetBadgeText)
        {
            if (targetOwner != null) owner = targetOwner;
            if (targetBackground != null) background = targetBackground;
            if (targetAccentBar != null) accentBar = targetAccentBar;
            if (targetTitleText != null) titleText = targetTitleText;
            if (targetDetailText != null) detailText = targetDetailText;
            if (targetBadgeText != null) badgeText = targetBadgeText;

            if (background != null)
            {
                background.raycastTarget = true;
                if (owner != null) background.color = owner.RowNormalColor;
            }

            if (accentBar != null) accentBar.raycastTarget = false;
            if (titleText != null) titleText.raycastTarget = false;
            if (detailText != null) detailText.raycastTarget = false;
            if (badgeText != null) badgeText.raycastTarget = false;
        }

        public void SetContent(string rowTitle, string rowDetail, string rowBadge, string rowTooltip, Color accentColor)
        {
            string nextTitle = rowTitle ?? string.Empty;
            string nextDetail = rowDetail ?? string.Empty;
            string nextBadge = rowBadge ?? string.Empty;
            string nextTooltip = rowTooltip ?? string.Empty;

            // 只在内容变化时写 TMP：面板打开期间每 ~0.15 秒刷新一次，重复赋值会白白触发文本重建与重排。
            if (titleText != null && !string.Equals(title, nextTitle)) titleText.text = nextTitle;
            if (detailText != null && !string.Equals(detail, nextDetail)) detailText.text = nextDetail;
            if (badgeText != null && !string.Equals(badge, nextBadge)) badgeText.text = nextBadge;
            if (accentBar != null && accent != accentColor) accentBar.color = accentColor;

            title = nextTitle;
            detail = nextDetail;
            badge = nextBadge;
            tooltipBody = nextTooltip;
            accent = accentColor;
        }

        public void SetVisible(bool isVisible)
        {
            visible = isVisible;
            if (gameObject.activeSelf != isVisible) gameObject.SetActive(isVisible);
        }

        public void SetHovered(bool isHovered)
        {
            hovered = isHovered;
            if (background == null) return;

            Color target = isHovered && owner != null ? owner.RowHoverColor : owner != null ? owner.RowNormalColor : background.color;
            background.color = new Color(target.r, target.g, target.b, target.a);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!visible) return;
            SetHovered(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            SetHovered(false);
        }

        private void OnDisable()
        {
            if (!hovered) return;
            hovered = false;
        }
    }
}
