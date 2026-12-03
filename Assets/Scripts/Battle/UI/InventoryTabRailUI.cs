using System;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>背包全屏页的三个页签：主背包网格 / 真技能树页 / 角色详情。</summary>
    public enum InventoryTab
    {
        /// <summary>主背包网格（默认页）。</summary>
        Backpack = 0,

        /// <summary>局内真技能树页（17 节点 / 22 连线，数值见 SkillTreeCatalog）。</summary>
        SkillTree = 1,

        /// <summary>角色详情页（原独立角色面板并入：六属性 + 双轴 + 赐福 / 侵蚀 / 突变）。</summary>
        Character = 2
    }

    /// <summary>
    /// ▸ 模块：InventoryTabRailUI（背包页右轨页签：背包 / 技能树 / 角色详情）
    ///   是什么：贴在 1920×1080 画布右轨的 169×85 三格竖排页签，点击切换背包页的内容区，
    ///           只负责“选中态 + 广播选择”，具体显示哪一页由 <see cref="InventoryPanelUI"/> 决定。
    ///   约束：不持有任何背包数据；不读键盘（B / C 开关由 <see cref="BattlePlayerUIBridge"/> 广播，
    ///         Esc 由 UIPanel 统一处理后再交给 <see cref="InventoryPanelUI.HandleBack"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InventoryTabRailUI : MonoBehaviour
    {
        [Header("页签：背包")]
        [Tooltip("背包页签按钮。")]
        [SerializeField] private Button backpackTab;

        [Tooltip("背包页签选中高亮底图；未选中时整体隐藏。")]
        [SerializeField] private Image backpackHighlight;

        [Tooltip("背包页签文字。")]
        [SerializeField] private TextMeshProUGUI backpackLabel;

        [Header("页签：技能树")]
        [Tooltip("技能树页签按钮。")]
        [SerializeField] private Button skillTreeTab;

        [Tooltip("技能树页签选中高亮底图；未选中时整体隐藏。")]
        [SerializeField] private Image skillTreeHighlight;

        [Tooltip("技能树页签文字。")]
        [SerializeField] private TextMeshProUGUI skillTreeLabel;

        [Header("页签：角色详情")]
        [Tooltip("角色详情页签按钮。")]
        [SerializeField] private Button characterTab;

        [Tooltip("角色详情页签选中高亮底图；未选中时整体隐藏。")]
        [SerializeField] private Image characterHighlight;

        [Tooltip("角色详情页签文字。")]
        [SerializeField] private TextMeshProUGUI characterLabel;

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

        /// <summary>角色详情页签按钮（供探针点击）。</summary>
        public Button CharacterButton { get { return characterTab; } }

        /// <summary>背包页签文字（供探针断言）。</summary>
        public string BackpackLabel { get { return backpackLabel != null ? backpackLabel.text : string.Empty; } }

        /// <summary>技能树页签文字（供探针断言）。</summary>
        public string SkillTreeLabel { get { return skillTreeLabel != null ? skillTreeLabel.text : string.Empty; } }

        /// <summary>角色详情页签文字（供探针断言）。</summary>
        public string CharacterLabel { get { return characterLabel != null ? characterLabel.text : string.Empty; } }

        /// <summary>页签对应的面板标题（背包面板标题与页签文字共用同一份口径）。</summary>
        public static string GetTabTitle(InventoryTab tab)
        {
            switch (tab)
            {
                case InventoryTab.SkillTree:
                    return ConfigUITexts.Inventory.TabSkilltree;
                case InventoryTab.Character:
                    return ConfigUITexts.Inventory.TabCharacter;
                default:
                    return ConfigUITexts.Inventory.TabBackpack;
            }
        }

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

            if (characterTab != null)
            {
                characterTab.onClick.AddListener(HandleCharacterClicked);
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

            if (characterTab != null)
            {
                characterTab.onClick.RemoveListener(HandleCharacterClicked);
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

        private void HandleCharacterClicked()
        {
            Select(InventoryTab.Character);
        }

        private void ApplyVisual()
        {
            bool backpack = activeTab == InventoryTab.Backpack;
            bool skillTree = activeTab == InventoryTab.SkillTree;
            bool character = activeTab == InventoryTab.Character;

            if (backpackHighlight != null)
            {
                backpackHighlight.enabled = backpack;
            }

            if (skillTreeHighlight != null)
            {
                skillTreeHighlight.enabled = skillTree;
            }

            if (characterHighlight != null)
            {
                characterHighlight.enabled = character;
            }

            if (backpackLabel != null)
            {
                backpackLabel.color = backpack ? activeLabelColor : inactiveLabelColor;
            }

            if (skillTreeLabel != null)
            {
                skillTreeLabel.color = skillTree ? activeLabelColor : inactiveLabelColor;
            }

            if (characterLabel != null)
            {
                characterLabel.color = character ? activeLabelColor : inactiveLabelColor;
            }
        }
    }
}
