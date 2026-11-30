#if UNITY_EDITOR
using Rouge.Battle.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// 撤离覆盖 UI 的统一搭建器（Phase 2.3 架构收敛）。
    ///
    /// 背景：旧实现把撤离读条 / 中断提示 / 双轴数值放在独立的「撤离状态覆盖画布」（排序 220）里，
    /// 只为保证它不被背包（100）盖住，代价是 battle.unity 多一个根 Canvas 与一整套重复的
    /// Canvas Scaler / Graphic Raycaster。合并后统一挂在主画布「战斗UI画布（背包与搜刮）」的
    /// 最后一个子节点 <see cref="LayerOverlayName"/> 下，靠同一画布内的层级顺序置顶，
    /// 语义等价且不再多一层画布。
    ///
    /// 为什么放在 Editor 目录：这里用 T5Util 的编辑器构建工具与 SerializedObject，
    /// 只在场景/预制体构建期运行，运行时零开销。
    /// </summary>
    public static class BattleOverlayBuilder
    {
        public const string LayerOverlayName = "LayerOverlay";
        public const string ChannelPanelName = "撤离读条面板";
        public const string InterruptPanelName = "撤离中断提示";
        public const string CorruptionName = "腐化数值";
        public const string SanityName = "理智数值";

        private const string PopupFramePath = "Assets/DarkPixelRPGUI/Artwok/UI/Popup_window.png";

        /// <summary>
        /// 在 canvasRoot 下建 LayerOverlay 并完整绑定 ExtractionOverlayUI 的 11 个序列化引用。
        /// 调用方负责保证它是最后一个子节点（本方法内部也会 SetAsLastSibling）。
        /// </summary>
        public static GameObject Build(Transform canvasRoot)
        {
            if (canvasRoot == null)
            {
                return null;
            }

            GameObject layer = new GameObject(LayerOverlayName, typeof(RectTransform));
            layer.layer = 5;
            layer.transform.SetParent(canvasRoot, false);

            RectTransform layerRect = (RectTransform)layer.transform;
            layerRect.localScale = Vector3.one;
            layerRect.localRotation = Quaternion.identity;
            layerRect.anchorMin = Vector2.zero;
            layerRect.anchorMax = Vector2.one;
            layerRect.offsetMin = Vector2.zero;
            layerRect.offsetMax = Vector2.zero;

            ExtractionOverlayUI overlay = layer.AddComponent<ExtractionOverlayUI>();

            // ── 撤离读条面板（顶部居中，仅读条期间显示） ──
            Image banner = T5Util.NewImage(ChannelPanelName, layer.transform,
                new Color(0.05f, 0.06f, 0.09f, 0.92f), new Vector2(820f, 230f), new Vector2(0f, 380f));
            ApplyFrame(banner, PopupFramePath);

            TextMeshProUGUI title = T5Util.NewText("撤离标题", banner.transform, "撤离中", 30f,
                new Color(1f, 0.86f, 0.5f), new Vector2(760f, 42f), new Vector2(0f, 76f));
            TextMeshProUGUI hint = T5Util.NewText("撤离提示", banner.transform, "长按 [F] 撤离", 20f,
                new Color(0.85f, 0.88f, 0.92f), new Vector2(760f, 32f), new Vector2(0f, 42f));
            TextMeshProUGUI countdown = T5Util.NewText("撤离倒计时", banner.transform, "剩余 8.0 秒", 30f,
                Color.white, new Vector2(760f, 44f), new Vector2(0f, 2f));

            Image barBack = T5Util.NewImage("撤离进度条底板", banner.transform,
                new Color(0.16f, 0.18f, 0.22f, 1f), new Vector2(620f, 24f), new Vector2(0f, -48f));
            Image fill = T5Util.NewImage("撤离进度填充", barBack.transform,
                new Color(0.36f, 0.85f, 0.45f, 1f), new Vector2(620f, 24f), Vector2.zero);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;

            TextMeshProUGUI progress = T5Util.NewText("撤离进度文本", banner.transform, "0%", 18f,
                new Color(0.8f, 0.84f, 0.88f), new Vector2(760f, 28f), new Vector2(0f, -82f));

            // ── 中断提示（读条被打断时闪 2 秒红字） ──
            Image interrupt = T5Util.NewImage(InterruptPanelName, layer.transform,
                new Color(0.35f, 0.06f, 0.08f, 0.9f), new Vector2(620f, 90f), new Vector2(0f, 240f));
            ApplyFrame(interrupt, PopupFramePath);
            TextMeshProUGUI interruptText = T5Util.NewText("中断提示文本", interrupt.transform,
                "撤离读条已中断！", 24f, new Color(1f, 0.5f, 0.5f), new Vector2(580f, 70f), Vector2.zero);

            // ── 双轴真实数值（常驻，HUD 里那两个是占位） ──
            TextMeshProUGUI corruption = T5Util.NewText(CorruptionName, layer.transform, "腐化 0 / 100", 22f,
                new Color(0.9f, 0.5f, 0.85f), new Vector2(300f, 34f), new Vector2(-760f, -480f));
            TextMeshProUGUI sanity = T5Util.NewText(SanityName, layer.transform, "理智 100 / 100", 22f,
                new Color(0.6f, 0.8f, 1f), new Vector2(300f, 34f), new Vector2(760f, -480f));

            // 11 个序列化引用一次性绑全（root + 读条 5 件 + 中断 2 件 + 双轴 2 件 + 进度填充）。
            overlay.Configure(layer, banner.gameObject, fill, progress, countdown, title, hint,
                interrupt.gameObject, interruptText, corruption, sanity);

            SerializedObject so = new SerializedObject(overlay);
            T5Util.SetBool(so, "autoBuildOverlayIfMissing", false);
            T5Util.SetBool(so, "enforceSortingOrder", true);
            T5Util.SetInt(so, "minSortingOrder", 200);
            T5Util.Apply(so);

            // 覆盖层是纯显示层：任何文本 / 底图都不许拦截射线，否则会挡住背包和搜刮的点击。
            DisableRaycast(layer);

            layer.transform.SetAsLastSibling();
            return layer;
        }

        /// <summary>把覆盖层子树里所有 Graphic 的「射线检测目标」关掉。</summary>
        public static void DisableRaycast(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            Graphic[] graphics = root.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].raycastTarget = false;
                }
            }
        }

        private static void ApplyFrame(Image image, string spritePath)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            if (sprite == null)
            {
                return;
            }

            image.sprite = sprite;
            image.type = Image.Type.Sliced;
        }
    }
}
#endif
