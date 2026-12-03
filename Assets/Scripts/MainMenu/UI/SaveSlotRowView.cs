using System;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 单个存档槽卡片的视图（运行时挂到 SlotRow-1/2/3 上，不需要改场景）。
///
/// 只做两件事：
///   1. 按子物体名字缓存控件引用（空态：+ / Text_Empty / Text_EmptyHint；
///      有档态：StateOccupied 及其内部的姓名、时长、进度、继续、删除按钮）；
///   2. 根据 SaveSlotSummary 切换显隐并刷新文本。
/// 具体“新建/继续/删除做什么”由面板通过回调注入，View 不碰存档服务。
/// </summary>
public sealed class SaveSlotRowView : MonoBehaviour
{
    private int slotIndex;
    private bool refsResolved;

    private Button plusButton;
    private Button continueButton;
    private Button deleteButton;
    private GameObject textEmpty;
    private GameObject textEmptyHint;
    private GameObject occupiedRoot;

    private Action<int> onCreate;
    private Action<int> onContinue;
    private Action<int> onDelete;

    public int SlotIndex { get { return slotIndex; } }

    /// <summary>绑定槽位下标并解析控件引用。</summary>
    public void Attach(int index)
    {
        slotIndex = index;
        EnsureRefs();
    }

    /// <summary>按摘要刷新卡片，并替换三个动作回调。</summary>
    public void Bind(SaveSlotSummary summary, Action<int> createHandler,
        Action<int> continueHandler, Action<int> deleteHandler)
    {
        EnsureRefs();
        onCreate = createHandler;
        onContinue = continueHandler;
        onDelete = deleteHandler;

        if (plusButton != null)
        {
            plusButton.onClick.RemoveAllListeners();
            plusButton.onClick.AddListener(HandleCreate);
        }
        if (continueButton != null)
        {
            continueButton.onClick.RemoveAllListeners();
            continueButton.onClick.AddListener(HandleContinue);
        }
        if (deleteButton != null)
        {
            deleteButton.onClick.RemoveAllListeners();
            deleteButton.onClick.AddListener(HandleDelete);
        }

        bool occupied = summary != null && summary.exists;
        SetActiveSafe(plusButton != null ? plusButton.gameObject : null, !occupied);
        SetActiveSafe(textEmpty, !occupied);
        SetActiveSafe(textEmptyHint, !occupied);
        SetActiveSafe(occupiedRoot, occupied);

        if (!occupied) return;

        if (summary.isCorrupt)
        {
            SetLabel("Text_Name", ConfigUITexts.Mainmenu.SaveslotCorrupted);
            SetLabel("Text_Time", ConfigUITexts.Common.PlaceholderDash);
            SetLabel("Text_Progress", ConfigUITexts.Mainmenu.SaveslotUnreadable);
            if (continueButton != null) continueButton.interactable = false;
            return;
        }

        string name = string.IsNullOrEmpty(summary.displayName)
            ? Rouge.Save.SaveConstants.DefaultDisplayName
            : summary.displayName;
        SetLabel("Text_Name", name);
        SetLabel("Text_Time", FormatPlaytime(summary.playtimeSeconds));
        SetLabel("Text_Progress", UIText.Format(ConfigUITexts.Mainmenu.SaveslotProgress, Mathf.RoundToInt(Mathf.Clamp01(summary.progress01) * 100f)));
        if (continueButton != null) continueButton.interactable = true;
    }

    private void EnsureRefs()
    {
        if (refsResolved) return;
        refsResolved = true;

        plusButton = FindButton("PlusButton");
        continueButton = FindButton("Btn_Continue");
        deleteButton = FindButton("Btn_Delete");

        Transform empty = FindDeep(transform, "Text_Empty");
        if (empty != null) textEmpty = empty.gameObject;

        Transform hint = FindDeep(transform, "Text_EmptyHint");
        if (hint != null) textEmptyHint = hint.gameObject;

        Transform occupied = FindDeep(transform, "StateOccupied");
        if (occupied != null) occupiedRoot = occupied.gameObject;
    }

    private void HandleCreate()
    {
        if (onCreate != null) onCreate(slotIndex);
    }

    private void HandleContinue()
    {
        if (onContinue != null) onContinue(slotIndex);
    }

    private void HandleDelete()
    {
        if (onDelete != null) onDelete(slotIndex);
    }

    private Button FindButton(string name)
    {
        Transform found = FindDeep(transform, name);
        return found != null ? found.GetComponent<Button>() : null;
    }

    private void SetLabel(string name, string value)
    {
        Transform found = FindDeep(transform, name);
        if (found == null) return;

        // 工程里两种文本都可能出现：优先兼容旧的 UGUI Text，再兜底 TMP。
        UnityEngine.UI.Text legacy = found.GetComponent<UnityEngine.UI.Text>();
        if (legacy != null)
        {
            legacy.text = value;
            return;
        }

        TMPro.TMP_Text tmp = found.GetComponent<TMPro.TMP_Text>();
        if (tmp != null) tmp.text = value;
    }

    private static void SetActiveSafe(GameObject target, bool active)
    {
        if (target != null) target.SetActive(active);
    }

    private static string FormatPlaytime(double seconds)
    {
        if (seconds < 0d) seconds = 0d;
        TimeSpan span = TimeSpan.FromSeconds(seconds);
        return string.Format(ConfigUITexts.Mainmenu.SaveslotPlaytime,
            (int)span.TotalHours, span.Minutes, span.Seconds);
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
