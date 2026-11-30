using System.Collections;
using Rouge.Battle.Run;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 存档槽面板逻辑（挂在 SaveSlotPanel 物体上）。
///
/// Phase 1.2 接入：
///   · 每次打开读取三槽摘要，切换空态（+ / 提示文本）与有档态（StateOccupied）；
///   · 「+」新建存档、「继续游戏」读档（本阶段只发事件/提示，不切场景）、
///     「删除存档」走场景内已有的 ConfirmPopup 二次确认；
///   · 面板显隐、Esc 返回统一交给 UIPanel/UIRouter。
/// </summary>
public class SaveSlotPanelUI : UIPanel
{
    [Header("控件引用（从层级窗口把物体拖进下面的框）")]

    [Tooltip("面板的关闭按钮：拖带 Button 组件的物体（右上角的 CloseButton）")]
    [SerializeField] private Button closeButton;

    [Header("存档数据（留空自动按名字查找）")]
    [Tooltip("三张槽位卡片的父物体（SlotList）")]
    [SerializeField] private Transform slotList;

    [Tooltip("删除确认弹窗（ConfirmPopup），留空自动查找")]
    [SerializeField] private GameObject confirmPopup;

    [Tooltip("可选提示文本；场景里没有就只打日志")]
    [SerializeField] private Text toastText;

    [Tooltip("提示文本停留秒数")]
    [SerializeField] private float toastDuration = 1.4f;

    private SaveSlotListPresenter presenter;
    private readonly SaveSlotRowView[] rows = new SaveSlotRowView[SaveConstants.SlotCount];

    private Button confirmButton;
    private Button cancelButton;
    private Text confirmMessage;
    private Text confirmTitle;
    private int pendingDeleteSlot = -1;

    private Coroutine toastRoutine;

    protected override UIPanelId DefaultPanelId
    {
        get { return UIPanelId.SaveSlots; }
    }

    /// <summary>与设置面板同组互斥：打开存档槽会自动关掉设置面板，反之亦然。</summary>
    protected override UIPanelGroup DefaultPanelGroup
    {
        get { return UIPanelGroup.MainMenuModal; }
    }

    protected override void OnInitialize()
    {
        ResolveRefs();

        if (closeButton != null)
        {
            closeButton.onClick.AddListener(Close);
        }
        else
        {
            Debug.LogWarning("[SaveSlotPanelUI] 关闭按钮引用未拖入：面板将只能用 Esc 关闭");
        }

        ResolveRows();
        ResolveConfirmPopup();

        presenter = new SaveSlotListPresenter(AppServices.Save);
        presenter.Bind(this);
        presenter.ContinueRequested += HandleContinueRequested;
    }

    /// <summary>
    /// Phase 2.2：读档继续时把槽位写入 RunSessionContext，供战斗场景读取存档与佣兵。
    /// 本阶段仍不直接切场景，保持 Phase 1.2 的主菜单流程不变。
    /// </summary>
    private void HandleContinueRequested(int slotIndex, SaveSlotData data)
    {
        RunSessionContext.SetActiveSession(slotIndex, null);
        Debug.Log("[SaveSlotPanelUI] 继续游戏：已记录存档槽位 " + slotIndex);
    }

    protected override void OnDestroy()
    {
        if (presenter != null)
        {
            presenter.ContinueRequested -= HandleContinueRequested;
        }

        base.OnDestroy();
    }

    protected override void OnWillShow()
    {
        HideConfirm();
        if (presenter != null) presenter.Refresh();
    }

    protected override void OnWillHide()
    {
        HideConfirm();

        if (toastRoutine != null)
        {
            StopCoroutine(toastRoutine);
            toastRoutine = null;
        }

        if (toastText != null) toastText.gameObject.SetActive(false);
    }

    protected override bool HandleBack()
    {
        // 删除确认弹窗优先消费 Esc
        if (confirmPopup != null && confirmPopup.activeSelf)
        {
            HideConfirm();
            return true;
        }

        return false;
    }

    /// <summary>按三槽摘要刷新所有卡片（由 Presenter 调用）。</summary>
    public void RenderSlots(System.Collections.Generic.IReadOnlyList<SaveSlotSummary> summaries)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] == null) continue;

            SaveSlotSummary summary = summaries != null && i < summaries.Count
                ? summaries[i]
                : SaveSlotSummary.Empty(i);
            rows[i].Bind(summary, OnCreateSlot, OnContinueSlot, OnDeleteSlot);
        }
    }

    /// <summary>显示一行提示（无 toastText 时退回日志）。也供 Presenter 调用。</summary>
    public void ShowToast(string message)
    {
        if (toastText == null || !gameObject.activeInHierarchy)
        {
            Debug.Log("[SaveSlotPanel] " + message);
            return;
        }

        toastText.text = message;
        toastText.gameObject.SetActive(true);

        if (toastRoutine != null) StopCoroutine(toastRoutine);
        toastRoutine = StartCoroutine(ToastRoutine());
    }

    private void OnCreateSlot(int slotIndex)
    {
        if (presenter == null) return;

        SaveOperationResult result = presenter.CreateSlot(slotIndex);
        ShowToast(result.Success
            ? "已创建第 " + (slotIndex + 1) + " 个存档"
            : "创建失败：" + result.Message);
    }

    private void OnContinueSlot(int slotIndex)
    {
        if (presenter != null) presenter.RequestContinue(slotIndex);
    }

    private void OnDeleteSlot(int slotIndex)
    {
        if (presenter == null) return;

        if (confirmPopup == null)
        {
            // 场景里没有确认弹窗时退化为一键删除，保证流程可用
            SaveOperationResult direct = presenter.DeleteSlot(slotIndex);
            ShowToast(direct.Success ? "已删除存档" : "删除失败：" + direct.Message);
            return;
        }

        pendingDeleteSlot = slotIndex;

        if (confirmTitle != null) confirmTitle.text = "删除存档";
        if (confirmMessage != null)
        {
            confirmMessage.text = "确定删除第 " + (slotIndex + 1) + " 个槽位的存档吗？删除后不可恢复。";
        }

        confirmPopup.SetActive(true);
    }

    private void OnConfirmDelete()
    {
        if (pendingDeleteSlot >= 0 && presenter != null)
        {
            SaveOperationResult result = presenter.DeleteSlot(pendingDeleteSlot);
            ShowToast(result.Success ? "已删除存档" : "删除失败：" + result.Message);
        }

        HideConfirm();
    }

    private void HideConfirm()
    {
        pendingDeleteSlot = -1;
        if (confirmPopup != null) confirmPopup.SetActive(false);
    }

    private IEnumerator ToastRoutine()
    {
        Color baseColor = toastText.color;
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, toastDuration - 0.4f));

        float elapsed = 0f;
        while (elapsed < 0.4f)
        {
            elapsed += Time.unscaledDeltaTime;
            Color c = baseColor;
            c.a = baseColor.a * (1f - elapsed / 0.4f);
            toastText.color = c;
            yield return null;
        }

        toastText.color = baseColor;
        toastText.gameObject.SetActive(false);
        toastRoutine = null;
    }

    // ---------- 引用兜底 ----------

    private void ResolveRefs()
    {
        if (closeButton == null)
        {
            foreach (Button b in GetComponentsInChildren<Button>(true))
            {
                if (b.gameObject.name == "CloseButton") { closeButton = b; break; }
            }
        }

        if (slotList == null)
        {
            Transform found = FindDeep(transform, "SlotList");
            if (found != null) slotList = found;
        }

        if (confirmPopup == null)
        {
            Transform found = FindDeep(transform, "ConfirmPopup");
            if (found != null) confirmPopup = found.gameObject;
        }

        if (toastText == null) toastText = FindText("Text_Toast");
    }

    private void ResolveRows()
    {
        if (slotList == null)
        {
            Debug.LogWarning("[SaveSlotPanelUI] 未找到 SlotList，三槽卡片无法刷新");
            return;
        }

        for (int i = 0; i < rows.Length; i++)
        {
            Transform row = FindDeep(slotList, "SlotRow-" + (i + 1));
            if (row == null && i < slotList.childCount) row = slotList.GetChild(i);
            if (row == null)
            {
                Debug.LogWarning("[SaveSlotPanelUI] 未找到第 " + (i + 1) + " 个槽位卡片");
                continue;
            }

            SaveSlotRowView view = row.GetComponent<SaveSlotRowView>();
            if (view == null) view = row.gameObject.AddComponent<SaveSlotRowView>();
            view.Attach(i);
            rows[i] = view;
        }
    }

    private void ResolveConfirmPopup()
    {
        if (confirmPopup == null) return;

        Transform confirm = FindDeep(confirmPopup.transform, "Btn_Confirm");
        if (confirm != null) confirmButton = confirm.GetComponent<Button>();

        Transform cancel = FindDeep(confirmPopup.transform, "Btn_Cancel");
        if (cancel != null) cancelButton = cancel.GetComponent<Button>();

        Transform message = FindDeep(confirmPopup.transform, "Text_Message");
        if (message != null) confirmMessage = message.GetComponent<Text>();

        Transform title = FindDeep(confirmPopup.transform, "Text_Title");
        if (title != null) confirmTitle = title.GetComponent<Text>();

        if (confirmButton != null)
        {
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(OnConfirmDelete);
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(HideConfirm);
        }

        confirmPopup.SetActive(false);
    }

    private Text FindText(string name)
    {
        foreach (Text t in GetComponentsInChildren<Text>(true))
        {
            if (t.gameObject.name == name) return t;
        }
        return null;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindDeep(root.GetChild(i), name);
            if (found != null) return found;
        }

        return null;
    }
}
