using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：SkillTreePlaceholderUI（局内技能树占位页）
    ///   是什么：背包页右轨点 u5 后替换主背包网格显示的内容区，含 3 条职业分支 × 2 个节点骨架、
    ///           右侧技能描述检视区、剩余技能点与「加点」按钮占位。
    ///   约束：本阶段只做骨架与交互占位，**不含任何技能数值、不含加点逻辑**；
    ///         节点按钮只切换描述文本，加点按钮只播报“待后续阶段接入”。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkillTreePlaceholderUI : MonoBehaviour
    {
        /// <summary>占位声明文案（所有交互都复用它，避免看起来像已接入数值）。</summary>
        public const string PlaceholderNotice = "技能树数值待后续阶段接入，当前为占位页。";

        /// <summary>加点按钮被点击时的提示。</summary>
        public const string AddPointNotice = "占位：加点与技能数值将在后续阶段接入，当前不可加点。";

        /// <summary>剩余技能点文案前缀。</summary>
        public const string PointsPrefix = "剩余技能点：";

        private static readonly string[] NodeNames =
        {
            "铁卫 · 重击强化",
            "铁卫 · 格挡精通",
            "游侠 · 疾行",
            "游侠 · 弱点洞察",
            "秘术 · 腐化抗性",
            "秘术 · 理智回响"
        };

        private static readonly string[] NodeDescriptions =
        {
            "铁卫分支的第一个节点：强化近战重击的伤害构成与击退表现。",
            "铁卫分支的进阶节点：提升格挡窗口与格挡后的反击收益。",
            "游侠分支的起手节点：提升短距离位移的机动性。",
            "游侠分支的进阶节点：强化对弱点部位的伤害加成。",
            "秘术分支的起手节点：提高对腐化的抗性。",
            "秘术分支的进阶节点：在理智受损后提供恢复途径。"
        };

        [Header("标题与技能点")]
        [Tooltip("页面标题文本，默认“技能树（占位）”。")]
        [SerializeField] private TextMeshProUGUI titleText;

        [Tooltip("剩余技能点文本；本阶段固定 0 点占位。")]
        [SerializeField] private TextMeshProUGUI pointsText;

        [Header("节点骨架")]
        [Tooltip("职业技能树节点按钮（3 条分支 × 2 个节点，序号与下方描述表一一对应）。")]
        [SerializeField] private Button[] nodeButtons;

        [Tooltip("节点按钮内的文字（可选，仅用于显示节点名）。")]
        [SerializeField] private TextMeshProUGUI[] nodeLabels;

        [Header("描述检视区")]
        [Tooltip("技能名文本。")]
        [SerializeField] private TextMeshProUGUI descriptionTitleText;

        [Tooltip("技能描述文本（含“待后续阶段接入”声明）。")]
        [SerializeField] private TextMeshProUGUI descriptionText;

        [Tooltip("占位声明文本。")]
        [SerializeField] private TextMeshProUGUI noticeText;

        [Header("加点占位")]
        [Tooltip("加点按钮；本阶段只播报提示，不改任何数值。")]
        [SerializeField] private Button addPointButton;

        [Tooltip("加点按钮文字。")]
        [SerializeField] private TextMeshProUGUI addPointLabel;

        [Tooltip("技能点数量占位文本（结合 PointsPrefix 显示）。")]
        [SerializeField] private TextMeshProUGUI pointsHintText;

        private int selectedNodeIndex;
        private bool wired;

        /// <summary>节点数量（探针断言用）。</summary>
        public int NodeCount { get { return nodeButtons != null ? nodeButtons.Length : 0; } }

        /// <summary>当前选中的节点序号。</summary>
        public int SelectedNodeIndex { get { return selectedNodeIndex; } }

        /// <summary>当前检视区技能名。</summary>
        public string CurrentNodeName
        {
            get { return descriptionTitleText != null ? descriptionTitleText.text : string.Empty; }
        }

        /// <summary>当前检视区技能描述。</summary>
        public string CurrentNodeDescription
        {
            get { return descriptionText != null ? descriptionText.text : string.Empty; }
        }

        /// <summary>加点按钮（探针点击用）。</summary>
        public Button AddPointButton { get { return addPointButton; } }

        /// <summary>剩余技能点文案（探针断言用）。</summary>
        public string PointsLabel { get { return pointsText != null ? pointsText.text : string.Empty; } }

        /// <summary>提示区当前文案（探针断言用）。</summary>
        public string NoticeLabel { get { return noticeText != null ? noticeText.text : string.Empty; } }

        private void Awake()
        {
            EnsureWired();
            RefreshStaticLabels();
            SelectNode(0);
        }

        private void OnEnable()
        {
            EnsureWired();
            SelectNode(selectedNodeIndex);
        }

        private void OnDestroy()
        {
            Unwire();
        }

        /// <summary>选中某个节点：只切换描述区文本，不改任何数值。</summary>
        public void SelectNode(int index)
        {
            int count = NodeCount;
            if (count <= 0)
            {
                return;
            }

            selectedNodeIndex = Mathf.Clamp(index, 0, count - 1);

            if (descriptionTitleText != null)
            {
                descriptionTitleText.text = NodeNames.Length > selectedNodeIndex
                    ? NodeNames[selectedNodeIndex]
                    : "技能节点 " + (selectedNodeIndex + 1);
            }

            if (descriptionText != null)
            {
                string body = NodeDescriptions.Length > selectedNodeIndex
                    ? NodeDescriptions[selectedNodeIndex]
                    : "该节点的具体效果尚未定义。";
                descriptionText.text = body + "\n" + PlaceholderNotice;
            }

            if (noticeText != null)
            {
                noticeText.text = PlaceholderNotice;
            }
        }

        /// <summary>模拟点击加点按钮：只播报占位提示。</summary>
        public void RequestAddPoint()
        {
            if (noticeText != null)
            {
                noticeText.text = AddPointNotice;
            }
        }

        private void EnsureWired()
        {
            if (wired)
            {
                return;
            }

            int count = NodeCount;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                if (nodeButtons[i] != null)
                {
                    nodeButtons[i].onClick.AddListener(delegate { SelectNode(index); });
                }
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.AddListener(RequestAddPoint);
            }

            wired = true;
        }

        private void Unwire()
        {
            if (!wired)
            {
                return;
            }

            int count = NodeCount;
            for (int i = 0; i < count; i++)
            {
                if (nodeButtons[i] != null)
                {
                    nodeButtons[i].onClick.RemoveAllListeners();
                }
            }

            if (addPointButton != null)
            {
                addPointButton.onClick.RemoveAllListeners();
            }

            wired = false;
        }

        private void RefreshStaticLabels()
        {
            if (titleText != null && string.IsNullOrEmpty(titleText.text))
            {
                titleText.text = "技能树（占位）";
            }

            if (pointsText != null)
            {
                pointsText.text = PointsPrefix + "0（占位）";
            }

            if (pointsHintText != null)
            {
                pointsHintText.text = "本阶段不结算技能点，加点按钮仅占位。";
            }

            if (addPointLabel != null && string.IsNullOrEmpty(addPointLabel.text))
            {
                addPointLabel.text = "加点";
            }

            int count = NodeCount;
            for (int i = 0; i < count; i++)
            {
                if (nodeLabels == null || i >= nodeLabels.Length || nodeLabels[i] == null)
                {
                    continue;
                }

                nodeLabels[i].text = NodeNames.Length > i ? NodeNames[i] : "节点 " + (i + 1);
            }
        }
    }
}
