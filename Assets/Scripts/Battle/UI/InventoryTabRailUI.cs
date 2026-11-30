using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>背包全屏页的两个页签：主背包网格 / 局内技能树占位页。</summary>
    public enum InventoryTab
    {
        /// <summary>主背包网格（默认页）。</summary>
        Backpack = 0,

        /// <summary>局内技能树占位页（数值后续阶段接入）。</summary>
        SkillTree = 1
    }

    /// <summary>
    /// ▸ 模块：InventoryTabRailUI（背包页右轨页签：u4 背包 / u5 技能树）
    ///   是什么：贴在 1920×1080 画布右轨的 169×85 两格竖排页签，点击切换背包页的左右内容区，
    ///           只负责“选中态 + 广播选择”，具体显示哪一页由 <see cref="InventoryPanelUI"/> 决定。
    ///   约束：不持有任何背包数据；不读键盘（B 开关由玩家控制器/桥接广播，Esc 由 UIPanel 统一处理）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InventoryTabRailUI : MonoBehaviour
    {
        [Header("页签：背包（u4）")]
        [Tooltip("背包页签按钮。")]
        [SerializeField] private Button backpackTab;

        [Tooltip("背包页签选中高亮底图；未选中时整体隐藏。")]
        [SerializeField] private Image backpackHighlight;

        [Tooltip("背包页签文字。")]
        [SerializeField] private TextMeshProUGUI backpackLabel;

        [Header("页签：技能树（u5）")]
        [Tooltip("技能树页签按钮。")]
        [SerializeField] private Button skillTreeTab;

        [Tooltip("技能树页签选中高亮底图；未选中时整体隐藏。")]
        [SerializeField] private Image skillTreeHighlight;

        [Tooltip("技能树页签文字。")]
        [SerializeField] private TextMeshProUGUI skillTreeLabel;

        [Header("配色")]
        [Tooltip("选中页签的文字颜色。")]
        [SerializeField] private Color activeLabelColor = new Color(1f, 0.9f, 0.55f, 1f);

        [Tooltip("未选中页签的文字颜色。")]
        [SerializeField] private Color inactiveLabelColor = new Color(0.72f, 0.72f, 0.78f, 1f);

        private Action<InventoryTab> selectionHandler;
        private InventoryTab activeTab = InventoryTab.Backpack;
        private bool wired;

        /// <summary>页签被点击（参数为新的目标页）。</summary>
        public event Action<InventoryTab> TabSelected;

        /// <summary>当前选中页。</summary>
        public InventoryTab ActiveTab { get { return activeTab; } }

        /// <summary>背包页签按钮（供探针点击）。</summary>
        public Button BackpackButton { get { return backpackTab; } }

        /// <summary>技能树页签按钮（供探针点击）。</summary>
        public Button SkillTreeButton { get { return skillTreeTab; } }

        /// <summary>背包页签文字（供探针断言）。</summary>
        public string BackpackLabel { get { return backpackLabel != null ? backpackLabel.text : string.Empty; } }

        /// <summary>技能树页签文字（供探针断言）。</summary>
        public string SkillTreeLabel { get { return skillTreeLabel != null ? skillTreeLabel.text : string.Empty; } }

        private void Awake()
        {
            EnsureWired();
            ApplyVisual();
        }

        private void OnDestroy()
        {
            Unwire();
        }

        /// <summary>注册页签选择回调（面板注入，可重复调用）。</summary>
        public void Bind(Action<InventoryTab> onTabSelected)
        {
            selectionHandler = onTabSelected;
        }

        /// <summary>设置当前选中页（不触发回调），并刷新选中态视觉。</summary>
        public void SetActiveTab(InventoryTab tab)
        {
            activeTab = tab;
            ApplyVisual();
        }

        /// <summary>模拟点击（探针与外部按钮可直接调用）：切换并广播。</summary>
        public void Select(InventoryTab tab)
        {
            bool changed = activeTab != tab;
            activeTab = tab;
            ApplyVisual();
            if (changed)
            {
                TabSelected?.Invoke(tab);
                if (selectionHandler != null)
                {
                    selectionHandler(tab);
                }
            }
        }

        private void EnsureWired()
        {
            if (wired)
            {
                return;
            }

            if (backpackTab != null)
            {
                backpackTab.onClick.AddListener(HandleBackpackClicked);
            }

            if (skillTreeTab != null)
            {
                skillTreeTab.onClick.AddListener(HandleSkillTreeClicked);
            }

            wired = true;
        }

        private void Unwire()
        {
            if (!wired)
            {
                return;
            }

            if (backpackTab != null)
            {
                backpackTab.onClick.RemoveListener(HandleBackpackClicked);
            }

            if (skillTreeTab != null)
            {
                skillTreeTab.onClick.RemoveListener(HandleSkillTreeClicked);
            }

            wired = false;
        }

        private void HandleBackpackClicked()
        {
            Select(InventoryTab.Backpack);
        }

        private void HandleSkillTreeClicked()
        {
            Select(InventoryTab.SkillTree);
        }

        private void ApplyVisual()
        {
            bool backpack = activeTab == InventoryTab.Backpack;

            if (backpackHighlight != null)
            {
                backpackHighlight.enabled = backpack;
            }

            if (skillTreeHighlight != null)
            {
                skillTreeHighlight.enabled = !backpack;
            }

            if (backpackLabel != null)
            {
                backpackLabel.color = backpack ? activeLabelColor : inactiveLabelColor;
            }

            if (skillTreeLabel != null)
            {
                skillTreeLabel.color = backpack ? inactiveLabelColor : activeLabelColor;
            }
        }
    }
}
