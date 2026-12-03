using System.Collections;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ErosionToastUI（侵蚀提示条）
    ///   是什么：腐化侵蚀技能槽时的短提示（「技能槽 Q · 神圣斩 已被侵蚀：「血契」（腐化 +6）」）。
    ///   怎么用：由 <c>CorruptionErosionDriver.ApplyErosion</c> 调 <see cref="ShowErosion"/>，默认 3 秒自动消隐。
    ///   约束：不新建根画布——构建器把本节点追加到主画布 LayerOverlay 同级，仅显示一个文本条。
    /// </summary>
    [AddComponentMenu("Rouge/UI/侵蚀提示条")]
    [DisallowMultipleComponent]
    public sealed class ErosionToastUI : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("显示组根节点（整体显隐）。")]
        private GameObject rootObject;

        [SerializeField]
        [Tooltip("提示文本。")]
        private TextMeshProUGUI label;

        [SerializeField]
        [Tooltip("自动消隐时长（秒，按真实时间计）。")]
        private float visibleSeconds = 3f;

        private Coroutine _routine;

        /// <summary>当前是否可见。</summary>
        public bool IsVisible { get; private set; }

        /// <summary>当前提示文案（探针断言用）。</summary>
        public string CurrentText { get; private set; }

        /// <summary>显示侵蚀提示。</summary>
        public void ShowErosion(int slot, string skillName, string affixName, string costText)
        {
            EnsureBuilt();
            string slotName = slot == 0
                ? "Q"
                : slot == 1
                    ? "E"
                    : UIText.Format(ConfigUITexts.Erosion.ExtraSlotFormat, slot);
            CurrentText = string.IsNullOrEmpty(costText)
                ? UIText.Format(ConfigUITexts.Erosion.Toast, slotName, skillName, affixName)
                : UIText.Format(ConfigUITexts.Erosion.ToastWithCost, slotName, skillName, affixName, costText);

            if (label != null)
            {
                label.text = CurrentText;
            }

            if (rootObject != null)
            {
                rootObject.SetActive(true);
            }

            IsVisible = true;
            if (_routine != null)
            {
                StopCoroutine(_routine);
            }

            _routine = StartCoroutine(HideAfterDelay());
        }

        /// <summary>立即收起（换局 / 探针清理用）。</summary>
        public void Hide()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }

            if (rootObject != null)
            {
                rootObject.SetActive(false);
            }

            IsVisible = false;
        }

        /// <summary>装配引用（构建器用；幂等）。</summary>
        public void Configure(GameObject displayRoot, TextMeshProUGUI text)
        {
            rootObject = displayRoot;
            label = text;
            Hide();
        }

        private void Awake()
        {
            EnsureBuilt();
            Hide();
        }

        private void OnDestroy()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }
        }

        private IEnumerator HideAfterDelay()
        {
            // 用真实时间：面板冻结 timeScale 时提示仍要按时消隐。
            yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, visibleSeconds));
            _routine = null;
            if (rootObject != null)
            {
                rootObject.SetActive(false);
            }

            IsVisible = false;
        }

        private void EnsureBuilt()
        {
            if (rootObject != null)
            {
                return;
            }

            rootObject = new GameObject("提示条", typeof(RectTransform));
            rootObject.transform.SetParent(transform, false);
            RectTransform rect = (RectTransform)rootObject.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1000f, 120f);
            rect.anchoredPosition = new Vector2(0f, -420f);

            GameObject textObject = new GameObject("文本", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(rootObject.transform, false);
            RectTransform textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            label = textObject.GetComponent<TextMeshProUGUI>();
            label.fontSize = 24f;
            label.color = new Color(1f, 0.78f, 0.9f, 1f);
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.enableWordWrapping = true;
            if (TMP_Settings.defaultFontAsset != null)
            {
                label.font = TMP_Settings.defaultFontAsset;
            }
        }
    }
}
