using Rouge.Battle.Loot;
using Rouge.Core.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：InteractionProgressUI（交互按键提示 + 读条进度）
    ///   是什么：跟随可交互物体（LootContainer / CorpseLootable / 其他 IInteractable）显示的
    ///           “[F] 打开普通容器”提示与进度条（Image.fillAmount 0~1）。
    ///   两种驱动方式：
    ///     1) 自动跟踪：<see cref="Track(GameObject)"/> 后每帧读取 <see cref="IInteractable.InteractPrompt"/>
    ///        与 <see cref="IInteractionProgressSource.InteractProgress"/>/IsInteracting；
    ///     2) 手动：由玩家控制器直接调用 <see cref="ShowPrompt(string,float)"/> / <see cref="Hide"/>。
    ///   约束：不读取 Input（按键文案来自 InteractPrompt）；世界→屏幕用相机换算，Overlay 画布相机传 null。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InteractionProgressUI : MonoBehaviour
    {
        [Header("根节点")]
        [Tooltip("整条提示的根节点；留空使用本物体。")]
        [SerializeField] private GameObject root;

        [Header("文本")]
        [Tooltip("交互提示文本，例如“[F] 打开普通容器”。")]
        [SerializeField] private TextMeshProUGUI promptText;

        [Tooltip("读条百分比文本（可选）。")]
        [SerializeField] private TextMeshProUGUI progressText;

        [Tooltip("当 InteractPrompt 为空时使用的兜底文案。")]
        [SerializeField] private string fallbackPrompt = ConfigUITexts.Interaction.FallbackPrompt;

        [Tooltip("提示未自带按键前缀时自动补的前缀。")]
        [SerializeField] private string promptPrefix = "[F] ";

        [Header("进度条")]
        [Tooltip("进度条根节点，未交互时隐藏。")]
        [SerializeField] private GameObject progressRoot;

        [Tooltip("进度条填充图，需在检视器把 Image Type 设为 Filled。")]
        [SerializeField] private Image progressFill;

        [Header("跟随")]
        [Tooltip("世界坐标锚点相对物体原点的偏移。")]
        [SerializeField] private Vector3 worldOffset = new Vector3(0f, 1.1f, 0f);

        [Tooltip("屏幕像素偏移。")]
        [SerializeField] private Vector2 screenOffset = new Vector2(0f, 24f);

        [Tooltip("贴边留白。")]
        [SerializeField] private float screenPadding = 12f;

        [Header("颜色")]
        [SerializeField] private Color promptColor = new Color(1f, 0.92f, 0.72f, 1f);
        [SerializeField] private Color progressColor = new Color(0.45f, 0.9f, 0.55f, 1f);

        private IInteractable interactable;
        private IInteractionProgressSource progressSource;
        private Transform worldAnchor;
        private RectTransform rect;
        private RectTransform parentRect;
        private Camera cachedWorldCamera;
        private Camera cachedCanvasCamera;
        private Canvas cachedCanvas;
        private bool canvasCameraResolved;

        private bool manualMode;
        private string manualPrompt = string.Empty;
        private float manualProgress = -1f;
        private Vector2 lastScreenPoint;

        // 兜底填充贴图：UnityEngine.UI.Image 在 activeSprite == null 时会退回普通矩形绘制，
        // 完全不理会 type=Filled / fillAmount —— 这正是「只有数字在动、进度条本体不动」的根因。
        // 预制体里已经指了条状贴图时不会用到它；一旦贴图丢失（构建脚本漏配 / 资源被删）也不会再退化成满格。
        private Sprite runtimeFillSprite;

        /// <summary>当前是否显示。</summary>
        public bool IsVisible { get { return root != null && root.activeSelf; } }

        /// <summary>当前跟踪的可交互对象。</summary>
        public IInteractable Interactable { get { return interactable; } }

        private void Awake()
        {
            rect = transform as RectTransform;
            if (rect != null)
            {
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                parentRect = rect.parent as RectTransform;
            }

            if (root == null)
            {
                root = gameObject;
            }

            if (promptText != null)
            {
                promptText.color = promptColor;
            }

            if (progressFill != null)
            {
                progressFill.color = progressColor;
                EnsureFillSprite();
                progressFill.type = Image.Type.Filled;
                progressFill.fillMethod = Image.FillMethod.Horizontal;
                progressFill.fillOrigin = 0;
                progressFill.fillAmount = 0f;
            }

            // 不能在 Awake 里无条件 Hide()：Track/ShowPrompt 会通过 SetActive(true) 首次触发 Awake，
            // 那时已经设置了跟踪目标或手动文案，必须保持可见。
            if (interactable == null && progressSource == null && !manualMode)
            {
                Hide();
            }
        }

        private void Update()
        {
            if (manualMode)
            {
                return;
            }

            if (interactable == null && progressSource == null)
            {
                Hide();
                return;
            }

            if (IsDestroyed(interactable) || IsDestroyed(progressSource))
            {
                Untrack();
                Hide();
                return;
            }

            RefreshFromTargets();

            if (worldAnchor != null)
            {
                UpdateWorldPosition();
            }
            else
            {
                Hide();
            }
        }

        /// <summary>跟踪一个可交互对象（自动识别 IInteractable / IInteractionProgressSource）。</summary>
        public void Track(GameObject target)
        {
            if (target == null)
            {
                Untrack();
                Hide();
                return;
            }

            worldAnchor = target.transform;
            interactable = FindInterface<IInteractable>(target);
            progressSource = FindInterface<IInteractionProgressSource>(target);
            manualMode = false;
            ShowRoot();
        }

        /// <summary>直接绑定接口（适合玩家控制器在检测到最近交互物时调用）。</summary>
        public void Bind(IInteractable target, IInteractionProgressSource source = null)
        {
            interactable = target;
            progressSource = source != null ? source : target as IInteractionProgressSource;
            worldAnchor = (target as Component) != null ? ((Component)target).transform : null;
            manualMode = false;
            ShowRoot();
        }

        /// <summary>停止跟踪。</summary>
        public void Untrack()
        {
            interactable = null;
            progressSource = null;
            worldAnchor = null;
        }

        /// <summary>手动显示提示；progress01 小于 0 时只显示按键提示。</summary>
        public void ShowPrompt(string prompt, float progress01 = -1f)
        {
            manualMode = true;
            manualPrompt = string.IsNullOrEmpty(prompt) ? fallbackPrompt : prompt;
            manualProgress = progress01;
            ShowRoot();
            ApplyText(manualPrompt, manualProgress);
        }

        /// <summary>手动更新读条（不改文案）。</summary>
        public void SetProgress(float progress01)
        {
            manualMode = true;
            manualProgress = progress01;
            ApplyProgress(progress01);
        }

        /// <summary>隐藏提示（手动模式也会退出）。</summary>
        public void Hide()
        {
            manualMode = false;
            manualPrompt = string.Empty;
            manualProgress = -1f;
            if (root != null && root.activeSelf)
            {
                root.SetActive(false);
            }
        }

        private void ShowRoot()
        {
            if (root != null && !root.activeSelf)
            {
                root.SetActive(true);
            }
        }

        private void RefreshFromTargets()
        {
            string prompt = interactable != null ? interactable.InteractPrompt : null;
            if (string.IsNullOrEmpty(prompt))
            {
                prompt = fallbackPrompt;
            }

            bool interacting = progressSource != null && progressSource.IsInteracting;
            float progress = interacting ? Mathf.Clamp01(progressSource.InteractProgress) : -1f;

            bool canInteract = interactable == null || interactable.CanInteract;
            if (!canInteract && !interacting)
            {
                Hide();
                return;
            }

            ShowRoot();
            ApplyText(prompt, progress);
        }

        private void ApplyText(string prompt, float progress01)
        {
            if (promptText != null)
            {
                promptText.text = FormatPrompt(prompt);
            }

            ApplyProgress(progress01);
        }

        private void ApplyProgress(float progress01)
        {
            bool show = progress01 >= 0f;
            if (progressRoot != null && progressRoot.activeSelf != show)
            {
                progressRoot.SetActive(show);
            }

            if (progressFill != null)
            {
                // 每帧兜底：一旦贴图被清空 / Image 类型被换掉，Filled 会被静默忽略、条体直接画满，
                // 所以这里重新校正贴图与填充模式，保证 fillAmount 一定生效。
                EnsureFillSprite();
                if (progressFill.type != Image.Type.Filled)
                {
                    progressFill.type = Image.Type.Filled;
                }

                if (progressFill.fillMethod != Image.FillMethod.Horizontal)
                {
                    progressFill.fillMethod = Image.FillMethod.Horizontal;
                }

                if (progressFill.fillOrigin != 0)
                {
                    progressFill.fillOrigin = 0;
                }

                progressFill.fillAmount = show ? Mathf.Clamp01(progress01) : 0f;
            }

            if (progressText != null)
            {
                progressText.text = show
                    ? UIText.Format(
                        ConfigUITexts.Common.PercentFormat,
                        Mathf.RoundToInt(Mathf.Clamp01(progress01) * 100f))
                    : string.Empty;
                if (progressText.gameObject.activeSelf != show)
                {
                    progressText.gameObject.SetActive(show);
                }
            }
        }

        /// <summary>
        /// 保证填充图一定有 sprite：Image 无 sprite 时不会走 Filled 分支，
        /// 进度条会一直是满格（只剩数字在变）。缺图时用内置白图生成一个 1×1 纯色 sprite 兜底。
        /// </summary>
        private void EnsureFillSprite()
        {
            if (progressFill == null || progressFill.sprite != null)
            {
                return;
            }

            if (runtimeFillSprite == null)
            {
                Texture2D white = Texture2D.whiteTexture;
                if (white == null)
                {
                    return;
                }

                runtimeFillSprite = Sprite.Create(white, new Rect(0f, 0f, white.width, white.height),
                    new Vector2(0.5f, 0.5f), 100f);
                runtimeFillSprite.name = "InteractionProgressFill_Runtime";
            }

            progressFill.sprite = runtimeFillSprite;
        }

        private string FormatPrompt(string prompt)
        {
            if (string.IsNullOrEmpty(prompt))
            {
                return fallbackPrompt;
            }

            if (prompt.StartsWith("["))
            {
                return prompt;
            }

            return string.IsNullOrEmpty(promptPrefix)
                ? UIText.Format(ConfigUITexts.Interaction.PromptPrefix, prompt)
                : promptPrefix + prompt;
        }

        private void UpdateWorldPosition()
        {
            // 世界→屏幕始终用世界相机（Camera.main），与画布渲染模式无关。
            Camera worldCamera = ResolveWorldCamera();
            Vector3 world = worldAnchor.position + worldOffset;
            Vector3 projected = worldCamera != null ? worldCamera.WorldToScreenPoint(world) : world;

            // 锚点跑到相机背后时投影会翻转，直接隐藏，避免提示被甩到屏幕另一侧。
            if (worldCamera != null && projected.z < 0f)
            {
                Hide();
                return;
            }

            Vector2 screen = projected;
            lastScreenPoint = screen;

            if (rect == null)
            {
                return;
            }

            if (parentRect == null)
            {
                parentRect = rect.parent as RectTransform;
            }

            if (parentRect == null)
            {
                rect.position = screen;
                return;
            }

            // 屏幕→画布局部：ScreenSpaceOverlay 下必须传 null，否则相机参与反算会让提示偏到左下角。
            Camera canvasCamera = ResolveCanvasCamera();
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screen, canvasCamera, out local))
            {
                return;
            }

            local += screenOffset;

            // 把提示自身的半宽高计入留白：边界要退让 halfSize，整条提示才不会出画或压边。
            Rect area = parentRect.rect;
            Vector2 half = GetVisualHalfSize(parentRect);
            float pad = Mathf.Max(0f, screenPadding);
            float minX = area.xMin + pad + half.x;
            float maxX = area.xMax - pad - half.x;
            float minY = area.yMin + pad + half.y;
            float maxY = area.yMax - pad - half.y;

            // 可用空间比提示还小时退化成居中，避免 Mathf.Clamp 在 min > max 时把提示推到角落。
            local.x = minX <= maxX ? Mathf.Clamp(local.x, minX, maxX) : (area.xMin + area.xMax) * 0.5f;
            local.y = minY <= maxY ? Mathf.Clamp(local.y, minY, maxY) : (area.yMin + area.yMax) * 0.5f;

            // local 以父节点 pivot 为原点，anchoredPosition 以锚点为原点，两者相差锚点参考位置。
            rect.anchoredPosition = local - GetAnchorReference(area);
        }

        /// <summary>世界→屏幕换算用的相机：始终取世界相机，不随画布渲染模式切换。</summary>
        private Camera ResolveWorldCamera()
        {
            if (cachedWorldCamera != null)
            {
                return cachedWorldCamera;
            }

            if (cachedCanvas == null)
            {
                cachedCanvas = GetComponentInParent<Canvas>();
            }

            cachedWorldCamera = Camera.main;
            if (cachedWorldCamera == null && cachedCanvas != null && cachedCanvas.rootCanvas != null)
            {
                // 没有 MainCamera 标签时退回画布渲染相机，至少还能算出屏幕坐标。
                cachedWorldCamera = cachedCanvas.rootCanvas.worldCamera;
            }

            return cachedWorldCamera;
        }

        /// <summary>屏幕→画布局部换算用的相机：ScreenSpaceOverlay 必须为 null，其余用画布渲染相机。</summary>
        private Camera ResolveCanvasCamera()
        {
            if (canvasCameraResolved)
            {
                return cachedCanvasCamera;
            }

            if (cachedCanvas == null)
            {
                cachedCanvas = GetComponentInParent<Canvas>();
            }

            Canvas rootCanvas = cachedCanvas != null ? cachedCanvas.rootCanvas : null;
            if (rootCanvas == null || rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                cachedCanvasCamera = null;
            }
            else
            {
                cachedCanvasCamera = rootCanvas.worldCamera;
            }

            canvasCameraResolved = true;
            return cachedCanvasCamera;
        }

        /// <summary>取提示视觉根的半宽高（父节点局部单位），用于把整条提示限制在屏幕内。</summary>
        private Vector2 GetVisualHalfSize(RectTransform targetParent)
        {
            RectTransform visual = root != null ? root.transform as RectTransform : null;
            if (visual == null)
            {
                visual = rect;
            }

            if (visual == null)
            {
                return Vector2.zero;
            }

            Vector2 size = visual.rect.size;
            if (size.x <= 0.01f || size.y <= 0.01f)
            {
                // 视觉根还没完成布局（首帧）时用自身尺寸兜底。
                size = rect != null ? rect.rect.size : size;
            }

            if (targetParent == null || targetParent == visual)
            {
                return new Vector2(Mathf.Abs(size.x), Mathf.Abs(size.y)) * 0.5f;
            }

            // 视觉根与父节点缩放不同时折算到父节点局部单位，否则留白会失效。
            Vector3 visualLossy = visual.lossyScale;
            Vector3 parentLossy = targetParent.lossyScale;
            float scaleX = Mathf.Abs(parentLossy.x) > 0.0001f ? Mathf.Abs(visualLossy.x) / Mathf.Abs(parentLossy.x) : 1f;
            float scaleY = Mathf.Abs(parentLossy.y) > 0.0001f ? Mathf.Abs(visualLossy.y) / Mathf.Abs(parentLossy.y) : 1f;
            return new Vector2(Mathf.Abs(size.x * scaleX), Mathf.Abs(size.y * scaleY)) * 0.5f;
        }

        /// <summary>锚点在父节点局部坐标系中的位置（anchoredPosition 的原点）。</summary>
        private Vector2 GetAnchorReference(Rect area)
        {
            if (rect == null)
            {
                return Vector2.zero;
            }

            Vector2 anchor = rect.anchorMin;
            return new Vector2(area.xMin + anchor.x * area.width, area.yMin + anchor.y * area.height);
        }

        private static T FindInterface<T>(GameObject target) where T : class
        {
            MonoBehaviour[] behaviours = target.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                T found = behaviours[i] as T;
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static bool IsDestroyed(object target)
        {
            if (target == null || !(target is UnityEngine.Object))
            {
                return false;
            }

            UnityEngine.Object unityObject = (UnityEngine.Object)target;
            return !ReferenceEquals(unityObject, null) && unityObject == null;
        }
    }
}

