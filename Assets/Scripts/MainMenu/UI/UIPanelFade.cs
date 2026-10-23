using System.Collections;
using UnityEngine;

/// <summary>
/// 面板的淡入 / 淡出（挂在面板根物体上，需要 CanvasGroup）。
///
/// 用法：
///   panel.Show();   // 淡入并显示
///   panel.Hide();   // 淡出后自动隐藏（SetActive(false)）
///
/// 为什么用 CanvasGroup 而不是直接改 Image 的 alpha：
/// 面板下面有很多子物体，逐个改 alpha 很麻烦；CanvasGroup.alpha 会
/// 一次性影响整个子树，而且还能用 interactable / blocksRaycasts
/// 统一控制"这一组 UI 能不能点"。
///
/// 动画期间 interactable = false、blocksRaycasts = true：
/// 既挡住了重复点击，又让点击落在面板上而不是穿透到后面的按钮。
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class UIPanelFade : MonoBehaviour
{
    [Tooltip("淡入/淡出时长（秒），建议 0.12 ~ 0.25")]
    [SerializeField] private float fadeDuration = 0.16f;

    private CanvasGroup group;

    /// <summary>正在跑的协程；不为空表示动画进行中。</summary>
    private Coroutine routine;

    /// <summary>逻辑上的开合状态（动画结束时才真正切换 active）。</summary>
    private bool isOpen;

    /// <summary>动画是否正在进行中（外部可以用来判断"现在别响应点击"）。</summary>
    public bool IsAnimating { get { return routine != null; } }

    /// <summary>面板当前是否处于打开（含正在打开）状态。</summary>
    public bool IsOpen { get { return isOpen; } }

    private void Awake()
    {
        EnsureGroup();

        // 场景里默认是隐藏状态。但如果这次 Awake 是被 Show() 主动激活触发的，
        // isOpen 已经是 true，状态由 Show() 设置好了，这里不能覆盖。
        if (isOpen) return;

        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
    }

    /// <summary>取 CanvasGroup，没有就补一个（未激活的物体上也能取/加）。</summary>
    private CanvasGroup EnsureGroup()
    {
        if (group != null) return group;

        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
        return group;
    }

    /// <summary>淡入并显示面板。</summary>
    public void Show()
    {
        // 已经打开或正在打开：直接忽略，防止连点导致动画叠加
        if (isOpen) return;

        isOpen = true;

        // 必须先归零：CanvasGroup 默认 alpha 是 1，
        // 不归零的话第一次打开会"啪"地直接出现，看不到淡入
        EnsureGroup().alpha = 0f;

        gameObject.SetActive(true);
        StartFade(true);
    }

    /// <summary>淡出并隐藏面板。</summary>
    public void Hide()
    {
        // 已经关闭或正在关闭：忽略
        if (!isOpen) return;

        isOpen = false;

        // 物体本来就没激活（比如还没打开过），不用播动画
        if (!gameObject.activeInHierarchy) return;

        StartFade(false);
    }

    /// <summary>切换：打开着就关，关着就开。</summary>
    public void Toggle()
    {
        if (isOpen) Hide();
        else Show();
    }

    /// <summary>启动淡入/淡出协程；正在跑的先停掉，保证同一时刻只有一段动画。</summary>
    private void StartFade(bool show)
    {
        if (routine != null) StopCoroutine(routine);
        routine = StartCoroutine(show ? FadeIn() : FadeOut());
    }

    private IEnumerator FadeIn()
    {
        // 动画期间：挡住点击（blocksRaycasts = true），但不响应（interactable = false）
        group.blocksRaycasts = true;
        group.interactable = false;

        float start = group.alpha;
        float t = 0f;

        while (t < fadeDuration)
        {
            // 用 unscaledDeltaTime：即使游戏暂停（Time.timeScale = 0）UI 动画也能播
            t += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(start, 1f, Mathf.Clamp01(t / fadeDuration));
            yield return null;
        }

        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;
        routine = null;
    }

    private IEnumerator FadeOut()
    {
        group.blocksRaycasts = true;
        group.interactable = false;

        float start = group.alpha;
        float t = 0f;

        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(start, 0f, Mathf.Clamp01(t / fadeDuration));
            yield return null;
        }

        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
        routine = null;

        // 淡出结束后才真正隐藏，避免残留一个"看不见但能点"的透明面板
        gameObject.SetActive(false);
    }
}
