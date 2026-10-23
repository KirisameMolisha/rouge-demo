using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 按钮的悬停 / 按下视觉反馈（挂在带 Image + Button 的物体上）。
///
/// 表现：
/// 1. 鼠标移入 → 轻微放大 + 提亮（悬停高亮）；
/// 2. 鼠标按下 → 缩小 + 变暗，并可选换成"按下态"贴图；
/// 3. 移出 → 平滑回到原始状态。
///
/// 注意：使用本脚本时请把 Button 的 Transition 设为 None，
/// 否则 Unity 内置的 ColorTint 会和这里的变色互相覆盖，出现闪烁。
///
/// 实现原理：
/// 实现 IPointerEnterHandler 等接口后，EventSystem 在鼠标事件发生时
/// 会自动调用对应的 OnPointerXxx 方法，我们只需要在里面记录"状态"，
/// 真正的插值放在 Update 里做，这样过渡才是平滑的。
/// </summary>
[DisallowMultipleComponent]
public class UIButtonFeedback : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler,
    IPointerDownHandler, IPointerUpHandler
{
    [Header("缩放倍率")]
    [Tooltip("鼠标悬停时的放大倍率，1 = 不缩放")]
    [SerializeField] private float hoverScale = 1.05f;

    [Tooltip("按下时的缩小倍率，1 = 不缩放")]
    [SerializeField] private float pressScale = 0.94f;

    [Header("过渡速度")]
    [Tooltip("数值越大，缩放/变色跟随得越快")]
    [SerializeField] private float lerpSpeed = 18f;

    [Header("明暗变化")]
    [Tooltip("悬停时的亮度倍率，> 1 变亮")]
    [SerializeField] private float hoverBrightness = 1.18f;

    [Tooltip("按下时的亮度倍率，< 1 变暗")]
    [SerializeField] private float pressBrightness = 0.86f;

    [Header("按下态贴图（留空则只变色，不换图）")]
    [SerializeField] private Sprite pressedSprite;

    /// <summary>用来变色的 Image（没有 Image 时只做缩放）。</summary>
    private Image targetImage;

    /// <summary>做缩放用的 RectTransform。</summary>
    private RectTransform rect;

    /// <summary>物体原本的缩放，所有缩放都相对它计算，避免多次叠加。</summary>
    private Vector3 baseScale = Vector3.one;

    /// <summary>物体原本的颜色，悬停/按下的颜色都由它乘系数得到。</summary>
    private Color baseColor = Color.white;

    /// <summary>贴图在正常状态下的样子，抬起鼠标时换回去。</summary>
    private Sprite normalSprite;

    private bool hovering;
    private bool pressing;

    private void Awake()
    {
        rect = transform as RectTransform;
        targetImage = GetComponent<Image>();

        if (rect != null) baseScale = rect.localScale;

        if (targetImage != null)
        {
            baseColor = targetImage.color;
            normalSprite = targetImage.sprite;
        }
    }

    /// <summary>每帧把当前外观朝"目标外观"插值，得到平滑过渡。</summary>
    private void Update()
    {
        // 指数衰减插值：与帧率无关，dt 越大走得越远，最终收敛到目标值
        float k = 1f - Mathf.Exp(-lerpSpeed * Time.unscaledDeltaTime);

        if (rect != null)
        {
            float targetScale = pressing ? pressScale : (hovering ? hoverScale : 1f);
            rect.localScale = Vector3.Lerp(rect.localScale, baseScale * targetScale, k);
        }

        if (targetImage != null)
        {
            float brightness = pressing ? pressBrightness : (hovering ? hoverBrightness : 1f);
            Color want = new Color(
                baseColor.r * brightness,
                baseColor.g * brightness,
                baseColor.b * brightness,
                baseColor.a);
            targetImage.color = Color.Lerp(targetImage.color, want, k);
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovering = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hovering = false;
        pressing = false;
        RestoreSprite();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        // 只响应鼠标左键
        if (eventData.button != PointerEventData.InputButton.Left) return;

        pressing = true;

        if (targetImage != null && pressedSprite != null)
        {
            // 第一次按下时才记录"正常态贴图"：贴图可能被别的脚本（如 ResolutionOption）改过，
            // 不能在 Awake 里缓存，否则抬起鼠标会把选中态贴图覆盖掉
            if (normalSprite == null) normalSprite = targetImage.sprite;
            targetImage.sprite = pressedSprite;
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        pressing = false;
        RestoreSprite();
    }

    /// <summary>把贴图换回正常状态（没配置按下态贴图时什么也不做，避免和别的脚本抢贴图）。</summary>
    private void RestoreSprite()
    {
        if (pressedSprite == null) return;
        if (targetImage != null && normalSprite != null)
        {
            targetImage.sprite = normalSprite;
        }
    }

    /// <summary>物体被禁用时复位，避免下次启用时残留放大状态。</summary>
    private void OnDisable()
    {
        hovering = false;
        pressing = false;
        if (rect != null) rect.localScale = baseScale;
        if (targetImage != null)
        {
            targetImage.color = baseColor;
            RestoreSprite();
        }
    }
}
