using UnityEngine;

namespace Rouge.UI
{
    /// <summary>
    /// 显示/呈现层校正（M9 字体模糊专项）。
    ///
    /// 背景：无边框全屏（FullScreenWindow）下如果后缓冲分辨率不是显示器原生像素尺寸，
    /// GPU/桌面会把整帧放大 1.25×/1.5× 后送出，导致「所有 UI（不只是文字）整体发虚」。
    /// 这类发虚无法通过换字体、调 TMP 点尺寸或重新烘焙图集解决，必须在呈现层消除。
    ///
    /// 处理：仅在无边框全屏且尺寸与显示器原生尺寸不一致时，把分辨率校正为原生尺寸
    /// （窗口模式不做任何干预，尊重玩家自己拖出来的窗口大小）。
    /// </summary>
    public static class RougeDisplay
    {
        /// <summary>是否执行过分辨率校正。</summary>
        public static bool Corrected { get; private set; }

        /// <summary>校正后的宽（未校正为 0）。</summary>
        public static int AppliedWidth { get; private set; }

        /// <summary>校正后的高（未校正为 0）。</summary>
        public static int AppliedHeight { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void EnsureNativeFullscreenResolution()
        {
            Corrected = false;
            AppliedWidth = 0;
            AppliedHeight = 0;

            Display main = Display.main;
            if (main == null)
            {
                return;
            }

            int nativeWidth = main.systemWidth;
            int nativeHeight = main.systemHeight;
            if (nativeWidth <= 0 || nativeHeight <= 0)
            {
                return;
            }

            // 只处理无边框全屏；独占全屏与窗口模式都不强行改分辨率。
            if (Screen.fullScreenMode != FullScreenMode.FullScreenWindow)
            {
                return;
            }

            if (Mathf.Abs(Screen.width - nativeWidth) <= 1 && Mathf.Abs(Screen.height - nativeHeight) <= 1)
            {
                return;
            }

            int oldWidth = Screen.width;
            int oldHeight = Screen.height;
            Screen.SetResolution(nativeWidth, nativeHeight, FullScreenMode.FullScreenWindow);

            Corrected = true;
            AppliedWidth = nativeWidth;
            AppliedHeight = nativeHeight;
            Debug.Log("[RougeDisplay] 无边框全屏分辨率 " + oldWidth + "x" + oldHeight +
                      " 不是显示器原生尺寸 " + nativeWidth + "x" + nativeHeight +
                      "，已校正（避免整帧放大导致 UI/文字发虚）。");
        }
    }
}
