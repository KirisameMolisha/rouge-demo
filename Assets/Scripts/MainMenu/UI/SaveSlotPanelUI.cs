using System;
using System.Collections;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using Rouge.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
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
    /// M4-Wave1-B1：读档继续（以及新建存档成功后的自动进入）时，把「存档槽位 + 据点出战佣兵」
    /// 写入 RunSessionContext，随后加载据点场景。
    ///
    /// 数据流：主菜单只负责「选中哪个槽 + 哪个佣兵」；据点侧 HubSceneController 读取
    /// <see cref="RunSessionContext.ActiveSlotIndex"/> 自行 LoadSlot + EnsureSeeded，
    /// 下潜时再由 HubDataService.PrepareDeployment 补齐 Q/E、工作台加成与预装补给。
    /// </summary>
    private void HandleContinueRequested(int slotIndex, SaveSlotData data)
    {
        string mercenaryId = ResolveLaunchMercenaryId(data);
        RunSessionContext.SetActiveSession(slotIndex, mercenaryId);

        Debug.Log(string.Format(
            "[SaveSlotPanelUI] 进入据点：存档槽 {0}，出战佣兵 {1}，目标场景 {2}。",
            slotIndex,
            mercenaryId,
            RunSessionContext.HubSceneName));

        LoadSceneOrLog(RunSessionContext.HubSceneName);
    }

    /// <summary>
    /// 解析进入据点时应带上的出战佣兵：优先存档记录的 activeMercenaryId（必须可出战），
    /// 其次首名可出战佣兵；都没有时回退默认佣兵（据点 EnsureSeeded 会补建 Starter）。
    /// </summary>
    private static string ResolveLaunchMercenaryId(SaveSlotData data)
    {
        SaveHubSnapshot hub = data != null ? data.hub : null;
        if (hub != null)
        {
            if (!string.IsNullOrEmpty(hub.activeMercenaryId))
            {
                SaveMercenary active = hub.FindMercenary(hub.activeMercenaryId);
                if (active != null && active.CanDeploy())
                {
                    return active.id;
                }
            }

            if (hub.mercenaries != null)
            {
                for (int i = 0; i < hub.mercenaries.Count; i++)
                {
                    SaveMercenary candidate = hub.mercenaries[i];
                    if (candidate != null && candidate.CanDeploy())
                    {
                        return candidate.id;
                    }
                }
            }
        }

        return SaveConstants.DefaultStarterMercenaryId;
    }

    /// <summary>
    /// 直接加载据点场景（M4 契约场景名固定为 "Hub"）。
    /// 未加入 Build Settings 时 Unity 会拒绝加载：这里先给出明确告警，再照常发起加载，
    /// 不做任何「静默回退主菜单」的兜底，避免掩盖接线缺失。
    /// </summary>
    private static void LoadSceneOrLog(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            Debug.LogError("[SaveSlotPanelUI] 目标场景名为空，无法进入据点。");
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogWarning("[SaveSlotPanelUI] 场景「" + sceneName + "」尚未加入 Build Settings，"
                             + "本次加载会失败；请把据点场景加入 Build Settings。");
        }

        try
        {
            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        }
        catch (Exception exception)
        {
            Debug.LogError("[SaveSlotPanelUI] 场景「" + sceneName + "」加载失败：请确认该场景已加入 Build Settings。");
            Debug.LogException(exception);
        }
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
        if (!result.Success)
        {
            ShowToast(UIText.Format(ConfigUITexts.Mainmenu.SaveslotCreateFailed, result.Message));
            return;
        }

        ShowToast(UIText.Format(ConfigUITexts.Mainmenu.SaveslotCreated, slotIndex + 1));

        // M4-Wave1-B1：新建存档 = 开始新游戏，走与「继续」相同的读档 → 写入会话 → 进入据点流程。
        presenter.RequestContinue(slotIndex);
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
            ShowToast(direct.Success ? ConfigUITexts.Mainmenu.SaveslotDeleted : UIText.Format(ConfigUITexts.Mainmenu.SaveslotDeleteFailed, direct.Message));
            return;
        }

        pendingDeleteSlot = slotIndex;

        if (confirmTitle != null) confirmTitle.text = ConfigUITexts.Mainmenu.SaveslotDeleteTitle;
        if (confirmMessage != null)
        {
            confirmMessage.text = UIText.Format(ConfigUITexts.Mainmenu.SaveslotDeleteConfirm, slotIndex + 1);
        }

        confirmPopup.SetActive(true);
    }

    private void OnConfirmDelete()
    {
        if (pendingDeleteSlot >= 0 && presenter != null)
        {
            SaveOperationResult result = presenter.DeleteSlot(pendingDeleteSlot);
            ShowToast(result.Success ? ConfigUITexts.Mainmenu.SaveslotDeleted : UIText.Format(ConfigUITexts.Mainmenu.SaveslotDeleteFailed, result.Message));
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
