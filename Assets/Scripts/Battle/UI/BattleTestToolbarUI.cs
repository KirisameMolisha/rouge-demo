using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：BattleTestToolbarUI（battle_test 专用测试工具条）
    ///   是什么：只在 battle_test 场景使用的调试面板——一键改腐化 / 理智、召唤骷髅兵、清空场上敌人。
    ///   怎么用：挂在「测试工具条画布」（独立根 Canvas，sortingOrder=260）上，场景生成器写入绑定；
    ///           进入运行模式后自动搭建界面，默认展开，点标题栏「收起 / 展开」可折叠。
    ///   管什么：只调 RunAxesController 的公开数值接口 + EnemySpawner 的公开生成接口，不写任何战斗规则。
    ///   不管什么：不改正式场景、不改正式配置；不修改 RunAxesController / EnemySpawner 源码。
    ///   注意：指针停在工具条上时会临时禁用玩家的「攻击」输入动作，避免点按钮穿透触发攻击，
    ///         移开后恢复；工具条本身带 GraphicRaycaster，配合场景内「UI事件系统」拦截点击。
    /// </summary>
    [AddComponentMenu("Rouge/UI/battle_test 测试工具条")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-1000)]
    public sealed class BattleTestToolbarUI : MonoBehaviour
    {
        private const float HeaderHeight = 36f;
        private const float StatusRefreshInterval = 0.3f;

        [Header("绑定（由 BattleTestSceneBuilder 写入）")]
        [SerializeField]
        [Tooltip("双轴控制器（腐化 / 理智）。")]
        private RunAxesController axes;

        [SerializeField]
        [Tooltip("玩家（用于取召唤位置与攻击输入）。")]
        private JoannaPlayer player;

        [SerializeField]
        [Tooltip("召唤用的骷髅兵预制体（SkeletonEnemy.prefab）。")]
        private GameObject skeletonPrefab;

        [SerializeField]
        [Tooltip("召唤优先使用的刷怪器（外围巡逻刷怪器）。")]
        private EnemySpawner spawner;

        [SerializeField]
        [Tooltip("中文字体（cat SDF）。")]
        private TMP_FontAsset font;

        [Header("布局")]
        [SerializeField]
        [Tooltip("根画布排序序号（恢复用；生成器已设为 260）。")]
        private int canvasSortingOrder = 260;

        [SerializeField]
        [Tooltip("面板尺寸（参考分辨率 1920×1080 下的像素）。")]
        private Vector2 panelSize = new Vector2(400f, 208f);

        [SerializeField]
        [Tooltip("面板相对屏幕左下角的偏移。")]
        private Vector2 panelPosition = new Vector2(16f, 16f);

        private RectTransform _panelRect;
        private GameObject _body;
        private TextMeshProUGUI _statusText;
        private TextMeshProUGUI _toastText;
        private TextMeshProUGUI _collapseLabel;
        private float _toastUntil;
        private float _nextStatusRefresh;
        private bool _collapsed;

        // 攻击输入防穿透。
        private UnityEngine.InputSystem.InputAction _attackAction;
        private bool _attackGuardActive;
        private bool _attackWasEnabled;

        #region 生命周期

        private void Awake()
        {
            EnsureCanvas();
            BuildUi();
            RefreshStatus();
        }

        private void OnEnable()
        {
            if (axes != null)
            {
                axes.AxesChanged += OnAxesChanged;
            }

            RefreshStatus();
        }

        private void OnDisable()
        {
            if (axes != null)
            {
                axes.AxesChanged -= OnAxesChanged;
            }

            RestoreAttackGuard();
        }

        private void OnDestroy()
        {
            RestoreAttackGuard();
        }

        private void Update()
        {
            GuardPlayerAttack();

            if (Time.unscaledTime >= _nextStatusRefresh)
            {
                _nextStatusRefresh = Time.unscaledTime + StatusRefreshInterval;
                RefreshStatus();
            }

            if (_toastText != null && _toastUntil > 0f && Time.unscaledTime >= _toastUntil)
            {
                _toastUntil = 0f;
                _toastText.text = string.Empty;
            }
        }

        #endregion

        #region 对外按钮动作（PlayMode 探针也直接调用）

        /// <summary>增加腐化（负数为减少）。</summary>
        public void AddCorruption(int delta)
        {
            if (axes == null)
            {
                ShowToast("未绑定 RunAxesController", true);
                return;
            }

            int before = axes.Corruption;
            axes.AddCorruption(delta);
            int after = axes.Corruption;

            if (delta < 0)
            {
                if (after <= 0)
                {
                    ShowToast(string.Format("腐化已归零（{0} → 0）", before), false);
                }
                else
                {
                    ShowToast(string.Format(
                        "已尽量归零：腐化 {0}（受永久腐化下限 {1} 限制）",
                        after,
                        axes.PermanentCorruptionFloor), true);
                }
            }
            else if (after >= 100)
            {
                ShowToast(string.Format("腐化已满 100（{0} → 100）", before), true);
            }
            else
            {
                ShowToast(string.Format("腐化 {0} → {1}/100", before, after), false);
            }

            RefreshStatus();
        }

        /// <summary>把腐化直接归零（受永久腐化下限限制时会提示）。</summary>
        public void ResetCorruption()
        {
            if (axes == null)
            {
                ShowToast("未绑定 RunAxesController", true);
                return;
            }

            AddCorruption(-axes.Corruption);
        }

        /// <summary>把理智设为指定值（0~100）。</summary>
        public void SetSanity(int target)
        {
            if (axes == null)
            {
                ShowToast("未绑定 RunAxesController", true);
                return;
            }

            int clamped = Mathf.Clamp(target, 0, 100);
            int before = axes.Sanity;
            axes.AddSanity(clamped - before);
            int after = axes.Sanity;

            if (after <= 0)
            {
                ShowToast(string.Format("理智 {0} → 0：已触发疯狂结算（按死亡处理）", before), true);
            }
            else if (after >= 100)
            {
                ShowToast(string.Format("理智 {0} → 100/100", before), false);
            }
            else
            {
                ShowToast(string.Format("理智 {0} → {1}/100", before, after), false);
            }

            RefreshStatus();
        }

        /// <summary>在玩家右侧约 4 米处召唤一只骷髅兵。</summary>
        public void SummonSkeleton()
        {
            if (player == null)
            {
                ShowToast("未绑定玩家", true);
                return;
            }

            if (skeletonPrefab == null)
            {
                ShowToast("未绑定 SkeletonEnemy.prefab", true);
                return;
            }

            Vector2 position = (Vector2)player.transform.position + new Vector2(4f, 0f);
            GameObject summoned = null;

            if (spawner != null && spawner.isActiveAndEnabled)
            {
                summoned = spawner.SpawnPrefabAt(skeletonPrefab, position);
            }

            if (summoned == null)
            {
                summoned = Instantiate(skeletonPrefab, position, Quaternion.identity);
            }

            if (summoned != null)
            {
                summoned.name = "测试召唤_骷髅兵";
                ShowToast(string.Format("已在玩家右侧 4 米召唤骷髅兵：{0}", summoned.name), false);
            }
            else
            {
                ShowToast("召唤失败：骷髅兵生成接口返回 null", true);
            }

            RefreshStatus();
        }

        /// <summary>清空场上所有存活敌人（只处理带 EnemyBrain 的敌人，绝不误伤玩家）。</summary>
        public void ClearEnemies()
        {
            Health[] healths = UnityEngine.Object.FindObjectsOfType<Health>();
            int killed = 0;
            for (int i = 0; i < healths.Length; i++)
            {
                Health health = healths[i];
                if (health == null || health.IsDead || health.GetComponent<EnemyBrain>() == null)
                {
                    continue;
                }

                health.Kill(DeathCause.HpZero);
                killed++;
            }

            ShowToast(string.Format("已清空场上敌人：{0} 个", killed), killed == 0);
            RefreshStatus();
        }

        /// <summary>统计场上仍存活、且属于敌人（带 EnemyBrain）的单位数量。</summary>
        private static int CountAliveEnemies()
        {
            Health[] healths = UnityEngine.Object.FindObjectsOfType<Health>();
            int alive = 0;
            for (int i = 0; i < healths.Length; i++)
            {
                if (healths[i] != null && !healths[i].IsDead && healths[i].GetComponent<EnemyBrain>() != null)
                {
                    alive++;
                }
            }

            return alive;
        }

        /// <summary>立即刷新底部状态文字。</summary>
        public void RefreshStatus()
        {
            if (_statusText == null)
            {
                return;
            }

            string corruption = axes != null ? axes.Corruption.ToString() : "--";
            string sanity = axes != null ? axes.Sanity.ToString() : "--";
            string floor = axes != null && axes.PermanentCorruptionFloor > 0
                ? "（下限 " + axes.PermanentCorruptionFloor + "）"
                : string.Empty;
            int alive = CountAliveEnemies();

            _statusText.text = string.Format(
                "腐化 {0}/100{1} · 理智 {2}/100 · 场上敌人 {3}",
                corruption,
                floor,
                sanity,
                alive);
        }

        #endregion

        #region 界面搭建

        private void EnsureCanvas()
        {
            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
            }

            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = canvasSortingOrder;

            CanvasScaler scaler = GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = gameObject.AddComponent<CanvasScaler>();
            }

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }
        }

        private void BuildUi()
        {
            if (_panelRect != null)
            {
                return;
            }

            Transform root = transform;

            GameObject panel = new GameObject("测试工具条面板", typeof(RectTransform));
            panel.transform.SetParent(root, false);
            _panelRect = (RectTransform)panel.transform;
            _panelRect.anchorMin = new Vector2(0f, 0f);
            _panelRect.anchorMax = new Vector2(0f, 0f);
            _panelRect.pivot = new Vector2(0f, 0f);
            _panelRect.anchoredPosition = panelPosition;
            _panelRect.sizeDelta = panelSize;

            Image panelImage = panel.AddComponent<Image>();
            panelImage.color = new Color(0.02f, 0.03f, 0.04f, 0.9f);
            panelImage.raycastTarget = true;

            // 标题栏。
            GameObject header = new GameObject("标题栏", typeof(RectTransform));
            header.transform.SetParent(panel.transform, false);
            RectTransform headerRect = (RectTransform)header.transform;
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, HeaderHeight);
            Image headerImage = header.AddComponent<Image>();
            headerImage.color = new Color(0.08f, 0.26f, 0.3f, 0.95f);
            headerImage.raycastTarget = true;

            CreateText(header.transform, "标题", "测试工具条（battle_test）",
                16f, TextAlignmentOptions.Left, new Vector2(12f, -6f), new Vector2(250f, 24f),
                new Color(0.9f, 1f, 0.95f, 1f));

            Button collapse = CreateButton(panel.transform, "收起按钮", "收起",
                new Vector2(panelSize.x - 100f, -6f), new Vector2(88f, 24f),
                new Color(0.22f, 0.32f, 0.36f, 1f), ToggleCollapsed);
            _collapseLabel = collapse.GetComponentInChildren<TextMeshProUGUI>();

            // 主体。
            _body = new GameObject("主体", typeof(RectTransform));
            _body.transform.SetParent(panel.transform, false);
            RectTransform bodyRect = (RectTransform)_body.transform;
            bodyRect.anchorMin = new Vector2(0f, 1f);
            bodyRect.anchorMax = new Vector2(0f, 1f);
            bodyRect.pivot = new Vector2(0f, 1f);
            bodyRect.anchoredPosition = new Vector2(0f, -HeaderHeight);
            bodyRect.sizeDelta = new Vector2(panelSize.x, panelSize.y - HeaderHeight);
            Image bodyImage = _body.AddComponent<Image>();
            bodyImage.color = new Color(0f, 0f, 0f, 0.32f);
            bodyImage.raycastTarget = true;

            // 第一行：腐化。
            CreateText(_body.transform, "腐化标签", "腐化", 15f, TextAlignmentOptions.Left,
                new Vector2(10f, -9f), new Vector2(52f, 26f), new Color(1f, 0.78f, 0.55f, 1f));
            CreateButton(_body.transform, "腐化+30", "+30", new Vector2(64f, -9f), new Vector2(62f, 26f),
                new Color(0.5f, 0.24f, 0.14f, 1f), delegate { AddCorruption(30); });
            CreateButton(_body.transform, "腐化+60", "+60", new Vector2(132f, -9f), new Vector2(62f, 26f),
                new Color(0.5f, 0.24f, 0.14f, 1f), delegate { AddCorruption(60); });
            CreateButton(_body.transform, "腐化+85", "+85", new Vector2(200f, -9f), new Vector2(62f, 26f),
                new Color(0.5f, 0.24f, 0.14f, 1f), delegate { AddCorruption(85); });
            CreateButton(_body.transform, "腐化归零", "归零", new Vector2(268f, -9f), new Vector2(84f, 26f),
                new Color(0.3f, 0.3f, 0.34f, 1f), ResetCorruption);

            // 第二行：理智。
            CreateText(_body.transform, "理智标签", "理智", 15f, TextAlignmentOptions.Left,
                new Vector2(10f, -41f), new Vector2(52f, 26f), new Color(0.62f, 0.85f, 1f, 1f));
            CreateButton(_body.transform, "理智=50", "=50", new Vector2(64f, -41f), new Vector2(62f, 26f),
                new Color(0.14f, 0.32f, 0.5f, 1f), delegate { SetSanity(50); });
            CreateButton(_body.transform, "理智=80", "=80", new Vector2(132f, -41f), new Vector2(62f, 26f),
                new Color(0.14f, 0.32f, 0.5f, 1f), delegate { SetSanity(80); });
            CreateButton(_body.transform, "理智=0", "=0", new Vector2(200f, -41f), new Vector2(62f, 26f),
                new Color(0.4f, 0.18f, 0.3f, 1f), delegate { SetSanity(0); });
            CreateButton(_body.transform, "理智=100", "=100", new Vector2(268f, -41f), new Vector2(84f, 26f),
                new Color(0.14f, 0.32f, 0.5f, 1f), delegate { SetSanity(100); });

            // 第三行：召唤与清场。
            CreateButton(_body.transform, "召唤骷髅兵", "召唤骷髅兵", new Vector2(10f, -77f), new Vector2(180f, 26f),
                new Color(0.15f, 0.42f, 0.24f, 1f), SummonSkeleton);
            CreateButton(_body.transform, "清空场上敌人", "清空场上敌人", new Vector2(198f, -77f), new Vector2(182f, 26f),
                new Color(0.48f, 0.16f, 0.18f, 1f), ClearEnemies);

            // 状态与提示。
            _statusText = CreateText(_body.transform, "状态行", string.Empty, 14f, TextAlignmentOptions.Left,
                new Vector2(10f, -110f), new Vector2(panelSize.x - 20f, 20f), new Color(0.82f, 0.9f, 0.95f, 1f));
            _toastText = CreateText(_body.transform, "提示行", string.Empty, 13f, TextAlignmentOptions.Left,
                new Vector2(10f, -134f), new Vector2(panelSize.x - 20f, 36f), new Color(0.6f, 1f, 0.75f, 1f));
            _toastText.enableWordWrapping = true;
            _toastText.overflowMode = TextOverflowModes.Overflow;
            _toastText.alignment = TextAlignmentOptions.TopLeft;
        }

        private TextMeshProUGUI CreateText(Transform parent, string name, string content, float size,
            TextAlignmentOptions alignment, Vector2 topLeft, Vector2 rectSize, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = topLeft;
            rect.sizeDelta = rectSize;

            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset usedFont = font != null ? font : TMP_Settings.defaultFontAsset;
            if (usedFont != null)
            {
                text.font = usedFont;
                text.fontSharedMaterial = usedFont.material;
            }

            text.text = content;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private Button CreateButton(Transform parent, string name, string label, Vector2 topLeft,
            Vector2 size, Color color, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = topLeft;
            rect.sizeDelta = size;

            Image image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = true;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.selectedColor = Color.white;
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            if (onClick != null)
            {
                button.onClick.AddListener(onClick);
            }

            GameObject labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(go.transform, false);
            RectTransform labelRect = (RectTransform)labelGo.transform;
            labelRect.anchorMin = new Vector2(0f, 0f);
            labelRect.anchorMax = new Vector2(1f, 1f);
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            TextMeshProUGUI text = labelGo.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset usedFont = font != null ? font : TMP_Settings.defaultFontAsset;
            if (usedFont != null)
            {
                text.font = usedFont;
                text.fontSharedMaterial = usedFont.material;
            }

            text.text = label;
            text.fontSize = 15f;
            text.color = new Color(0.96f, 0.98f, 1f, 1f);
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Overflow;
            return button;
        }

        private void ToggleCollapsed()
        {
            _collapsed = !_collapsed;
            if (_body != null)
            {
                _body.SetActive(!_collapsed);
            }

            if (_panelRect != null)
            {
                _panelRect.sizeDelta = new Vector2(panelSize.x, _collapsed ? HeaderHeight : panelSize.y);
            }

            if (_collapseLabel != null)
            {
                _collapseLabel.text = _collapsed ? "展开" : "收起";
            }
        }

        #endregion

        #region 提示与攻击防穿透

        private void OnAxesChanged(int corruption, int sanity)
        {
            RefreshStatus();
        }

        private void ShowToast(string message, bool warning)
        {
            _toastUntil = Time.unscaledTime + 4f;
            if (_toastText != null)
            {
                _toastText.text = message;
                _toastText.color = warning
                    ? new Color(1f, 0.72f, 0.38f, 1f)
                    : new Color(0.6f, 1f, 0.75f, 1f);
            }
        }

        private void GuardPlayerAttack()
        {
            if (player == null)
            {
                return;
            }

            if (_attackAction == null)
            {
                Rouge.Core.Input.InputService input = player.Input;
                if (input == null || input.Actions == null)
                {
                    return;
                }

                _attackAction = input.Actions.Player.Attack;
            }

            if (_attackAction == null)
            {
                return;
            }

            bool inside = IsPointerOverPanel();
            if (inside)
            {
                if (!_attackGuardActive)
                {
                    _attackWasEnabled = _attackAction.enabled;
                    _attackGuardActive = true;
                    if (_attackWasEnabled)
                    {
                        _attackAction.Disable();
                    }
                }
            }
            else if (_attackGuardActive)
            {
                RestoreAttackGuard();
            }
        }

        private void RestoreAttackGuard()
        {
            if (!_attackGuardActive)
            {
                return;
            }

            _attackGuardActive = false;
            if (_attackAction != null && _attackWasEnabled && !_attackAction.enabled)
            {
                _attackAction.Enable();
            }
        }

        private bool IsPointerOverPanel()
        {
            if (_panelRect == null)
            {
                return false;
            }

            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null)
            {
                return false;
            }

            Canvas canvas = GetComponent<Canvas>();
            Camera worldCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            return RectTransformUtility.RectangleContainsScreenPoint(
                _panelRect,
                mouse.position.ReadValue(),
                worldCamera);
        }

        #endregion
    }
}
