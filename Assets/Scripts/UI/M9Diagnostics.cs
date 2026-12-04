using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Rouge.Hub;
using Rouge.Hub.UI;

namespace Rouge.M9
{
    /// <summary>
    /// ▸ 模块：M9「字体模糊 / 口口口」诊断设施（**运行期**，Player 与编辑器都能跑）。
    ///   为什么必须能进 Player：`HubUIFactory.ResolveFont()` 在编辑器里有 AssetDatabase 兜底、
    ///   在 Player 里没有，所以「字体落到 LiberationSans → 口口口」这个 bug 在编辑器 PlayMode 里
    ///   完全复现不出来，只能在 Player 里验证。
    ///
    /// ▸ 两件事：
    ///   1) 字体审计：逐场景列出每个 TMP_Text 的字体名 / 字号 / 缺失字形数 / 路径；
    ///   2) 定点截图：把 Hub 的页签栏、下潜确认框、返回主菜单确认框、Toast 按固定顺序截下来，
    ///      让「改前 / 改后」「编辑器 / Player」在同一角度、同一内容下可比。
    ///
    /// ▸ 触发（命令行）：`-m9fontaudit` 开审计；`-m9capture` 进 Hub 后跑截图流程；
    ///   `-m9tag &lt;前缀&gt;` 指定截图文件名前缀（默认 player）。
    /// ▸ 编辑器：`Assets/Scripts/Battle/UI/Editor/M9FontCapture.cs` 用请求文件转调本类。
    /// ▸ 产物：`B:/Unity/M9_player_audit.txt`、`B:/Unity/M9_capture_diag.txt`、
    ///   `B:/Unity/Rouge/Assets/Screenshots/M9Font/&lt;tag&gt;_*.png`
    /// ▸ 副作用：只读存档渲染界面；Hub 启动本身可能回写存档，跑正式验证前必须备份 slots。
    /// </summary>
    public static class M9Diagnostics
    {
        public const string AuditPath = "B:/Unity/M9_player_audit.txt";
        public const string CaptureDiagPath = "B:/Unity/M9_capture_diag.txt";
        public const string CaptureDonePath = "B:/Unity/M9_capture_done.txt";
        public const string CaptureRequestPath = "B:/Unity/M9_capture_request.txt";
        public const string OutDir = "B:/Unity/Rouge/Assets/Screenshots/M9Font";

        private static readonly StringBuilder Buffer = new StringBuilder();
        private static bool installed;

        /// <summary>命令行开关：是否开启字体审计。</summary>
        public static bool AuditRequested { get; private set; }

        /// <summary>命令行开关：是否跑 Hub 定点截图。</summary>
        public static bool CaptureRequested { get; private set; }

        /// <summary>截图文件名前缀。</summary>
        public static string CaptureTag { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstall()
        {
            if (installed) return;
            AuditRequested = HasArgument("-m9fontaudit");
            CaptureRequested = HasArgument("-m9capture");
            CaptureTag = ArgumentValue("-m9tag", "player");
            if (!AuditRequested && !CaptureRequested) return;
            Install();
        }

        /// <summary>编辑器请求文件路径：编辑器里没有命令行参数，改用磁盘请求文件。</summary>
        public static void InstallFromEditor(string tag)
        {
            AuditRequested = true;
            CaptureRequested = true;
            CaptureTag = string.IsNullOrEmpty(tag) ? "editor" : tag;
            Install();
        }

        private static void Install()
        {
            if (installed) return;
            installed = true;
            GameObject go = new GameObject("[M9Diagnostics]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<M9DiagnosticsRunner>();
            Append("=== M9 diagnostics start " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " audit=" + AuditRequested +
                   " capture=" + CaptureRequested + " tag=" + CaptureTag + " ===");
            Append("platform=" + Application.platform + " version=" + Application.version + " unity=" + Application.unityVersion);
            Append("Screen=" + Screen.width + "x" + Screen.height + " dpi=" + Screen.dpi + " fullscreen=" + Screen.fullScreen);
        }

        private static bool HasArgument(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string ArgumentValue(string flag, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return fallback;
        }

        internal static void Append(string line)
        {
            Buffer.AppendLine(line);
            try { File.WriteAllText(AuditPath, Buffer.ToString()); } catch (Exception) { }
        }
    }

    /// <summary>诊断执行体：逐场景审计；需要时进 Hub 跑截图流程。</summary>
    public sealed class M9DiagnosticsRunner : MonoBehaviour
    {
        private bool captureStarted;

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            StartCoroutine(AuditSoon(SceneManager.GetActiveScene().name, 2.0f));
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            StartCoroutine(AuditSoon(scene.name, 2.5f));
        }

        private IEnumerator AuditSoon(string sceneName, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (M9Diagnostics.AuditRequested) Audit(sceneName);

            if (!M9Diagnostics.CaptureRequested || captureStarted) yield break;

            // 截图流程需要一个可用的据点：没有就自己从主菜单跳一次（等价于点「继续游戏」）。
            HubSceneController hub = FindObjectOfType<HubSceneController>(true);
            if (hub == null && sceneName != "Hub" && !IsLoadingHub)
            {
                Append("  [capture] no Hub in scene '" + sceneName + "', loading Hub scene directly");
                IsLoadingHub = true;
                SceneManager.LoadScene("Hub", LoadSceneMode.Single);
                yield break;
            }

            if (hub == null) yield break;
            captureStarted = true;
            M9HubCaptureFlow.Run(M9Diagnostics.CaptureTag);
        }

        private static bool IsLoadingHub;

        internal static void Append(string line)
        {
            M9Diagnostics.Append(line);
        }

        private void Audit(string sceneName)
        {
            Append("--- SCENE " + sceneName + " ---");
            Append("  Screen=" + Screen.width + "x" + Screen.height + " dpi=" + Screen.dpi +
                   " fullscreen=" + Screen.fullScreen + " mode=" + Screen.fullScreenMode +
                   " quality=" + QualitySettings.GetQualityLevel());
            if (Display.main != null)
            {
                Append("  Display.main system=" + Display.main.systemWidth + "x" + Display.main.systemHeight +
                       " rendering=" + Display.main.renderingWidth + "x" + Display.main.renderingHeight +
                       " currentResolution=" + Screen.currentResolution.width + "x" + Screen.currentResolution.height);
            }
            Append("  RougeDisplay corrected=" + Rouge.UI.RougeDisplay.Corrected +
                   " applied=" + Rouge.UI.RougeDisplay.AppliedWidth + "x" + Rouge.UI.RougeDisplay.AppliedHeight);
            Camera[] cams = FindObjectsOfType<Camera>(true);
            for (int ci = 0; ci < cams.Length; ci++)
            {
                Camera cam = cams[ci];
                if (cam == null) continue;
                Append("  camera '" + cam.name + "' rt=" + (cam.targetTexture != null ? cam.targetTexture.width + "x" + cam.targetTexture.height : "screen") +
                       " pixelRect=" + cam.pixelRect.width.ToString("0.#") + "x" + cam.pixelRect.height.ToString("0.#"));
            }
            Append("  TMP_Settings.defaultFontAsset=" + (TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset.name : "null"));

            Canvas[] canvases = FindObjectsOfType<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null) continue;
                CanvasScaler sc = c.GetComponent<CanvasScaler>();
                Canvas root = c.rootCanvas;
                string scaler = sc != null
                    ? ("mode=" + sc.uiScaleMode + " sf=" + sc.scaleFactor + " ref=" + sc.referenceResolution.x + "x" + sc.referenceResolution.y + " match=" + sc.matchWidthOrHeight)
                    : "<no CanvasScaler>";
                Append("  canvas '" + c.name + "' root=" + (root != null ? root.name : "?") +
                       " rootScaleFactor=" + (root != null ? root.scaleFactor : -1f).ToString("0.####") +
                       " localScale=" + c.transform.localScale.x.ToString("0.####") + "," + c.transform.localScale.y.ToString("0.####") +
                       " " + scaler);
            }

            TMP_Text[] texts = FindObjectsOfType<TMP_Text>(true);
            Dictionary<string, int> fonts = new Dictionary<string, int>();
            int nullFont = 0;
            int missingTotal = 0;
            int logged = 0;
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null) continue;
                string fontName = t.font != null ? t.font.name : "null";
                if (!fonts.ContainsKey(fontName)) fonts[fontName] = 0;
                fonts[fontName] = fonts[fontName] + 1;
                if (t.font == null) nullFont++;
                TMP_FontAsset fa = t.font;
                string missing = "";
                int missingCount = 0;
                if (fa != null && !string.IsNullOrEmpty(t.text))
                {
                    for (int k = 0; k < t.text.Length; k++)
                    {
                        char ch = t.text[k];
                        if (ch == '\n' || ch == '\r' || ch == '\t' || ch == ' ') continue;
                        if (!fa.HasCharacter(ch))
                        {
                            missingCount++;
                            if (missing.Length < 24) missing += ch;
                        }
                    }
                }
                missingTotal += missingCount;
                if ((missingCount > 0 || t.font == null) && logged < 80)
                {
                    logged++;
                    Append("  !! '" + PathOf(t.transform) + "' font=" + fontName + " size=" + t.fontSize +
                           " missing=" + missingCount + " chars='" + missing + "' text='" + Short(t.text) + "'");
                }
            }
            StringBuilder desc = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in fonts)
            {
                if (desc.Length > 0) desc.Append(", ");
                desc.Append(kv.Key).Append("=").Append(kv.Value);
            }
            Append("  texts total=" + texts.Length + " nullFont=" + nullFont + " missingGlyphs=" + missingTotal + " fonts=" + desc);

            // UGUI 传统 Text 走 OS 字体回退，属另一条渲染路径，单独统计便于区分「缺字」与「字体丑」。
            Text[] legacy = FindObjectsOfType<Text>(true);
            int legacyVisible = 0;
            for (int i = 0; i < legacy.Length; i++)
            {
                if (legacy[i] != null && legacy[i].enabled && legacy[i].color.a > 0f) legacyVisible++;
            }
            Append("  legacyUGUIText total=" + legacy.Length + " visible=" + legacyVisible);
        }

        internal static string PathOf(Transform t)
        {
            StringBuilder b = new StringBuilder(t.name);
            Transform p = t.parent;
            int guard = 0;
            while (p != null && guard < 8)
            {
                b.Insert(0, p.name + "/");
                p = p.parent;
                guard++;
            }
            return b.ToString();
        }

        internal static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\n", "\\n");
            return s.Length <= 40 ? s : s.Substring(0, 40) + "...";
        }
    }

    /// <summary>
    /// Hub 定点截图流程：按固定顺序把「页签栏 / 下潜确认 / 返回主菜单确认 / Toast」截下来。
    /// 编辑器与 Player 共用同一段代码，保证两张图（改前改后、编辑器 Player）角度完全一致。
    /// </summary>
    public sealed class M9HubCaptureFlow : MonoBehaviour
    {
        /// <summary>启动流程（自带 DontDestroyOnLoad）。</summary>
        public static void Run(string tag)
        {
            GameObject go = new GameObject("[M9HubCaptureFlow]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            M9HubCaptureFlow flow = go.AddComponent<M9HubCaptureFlow>();
            flow.captureTag = tag;
        }

        private readonly StringBuilder log = new StringBuilder();
        private string captureTag = "player";

        private IEnumerator Start()
        {
            try { Directory.CreateDirectory(M9Diagnostics.OutDir); } catch (Exception) { }
            yield return new WaitForSecondsRealtime(0.5f);

            HubSceneController hub = null;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (hub == null && Time.realtimeSinceStartup < deadline)
            {
                hub = FindObjectOfType<HubSceneController>(true);
                if (hub == null) yield return new WaitForSecondsRealtime(0.25f);
            }

            if (hub == null)
            {
                Log("FAIL: HubSceneController not found, scene=" + SceneManager.GetActiveScene().name);
                Flush();
                yield break;
            }

            deadline = Time.realtimeSinceStartup + 30f;
            while (!hub.IsBootstrapped && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }

            HubRootPanelUI panel = hub.Panel;
            Log("scene=" + SceneManager.GetActiveScene().name + " bootstrapped=" + hub.IsBootstrapped +
                " panelBuilt=" + (panel != null && panel.IsBuilt));
            DumpEnvironment(panel);
            DumpTexts("hub-default");

            yield return new WaitForSecondsRealtime(0.6f);
            yield return CaptureRoutine("01_hub_warehouse", 1.0f);

            if (panel != null)
            {
                panel.SelectTab(HubTab.Workshop);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return CaptureRoutine("02_hub_workshop", 0.8f);
                DumpTexts("hub-workshop");

                panel.SelectTab(HubTab.Mercenaries);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return CaptureRoutine("03_hub_mercenaries", 0.8f);
                DumpTexts("hub-mercenaries");

                panel.SelectTab(HubTab.Sanatorium);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return CaptureRoutine("04_hub_sanatorium", 0.8f);

                panel.SelectTab(HubTab.Warehouse);
                yield return new WaitForSecondsRealtime(0.5f);
            }

            // 下潜确认框：Header.DeployButton.onClick -> OnDeployClicked -> host.ShowConfirm
            if (panel != null && panel.Header != null && panel.Header.DeployButton != null)
            {
                panel.Header.DeployButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.5f);
                bool open = panel.IsConfirmOpen;
                Log("deploy confirm open=" + open + " title=" + (panel.ConfirmDialog != null ? panel.ConfirmDialog.CurrentTitle : "<no dialog>"));
                DumpTexts("deploy-confirm");
                yield return CaptureRoutine("05_deploy_confirm", 0.6f);
                if (open && panel.ConfirmDialog != null) panel.ConfirmDialog.Cancel();
                yield return new WaitForSecondsRealtime(0.4f);
            }

            // 返回主菜单确认框
            if (panel != null && panel.Header != null && panel.Header.ReturnButton != null)
            {
                panel.Header.ReturnButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.5f);
                bool open = panel.IsConfirmOpen;
                Log("return confirm open=" + open + " title=" + (panel.ConfirmDialog != null ? panel.ConfirmDialog.CurrentTitle : "<no dialog>"));
                DumpTexts("return-confirm");
                yield return CaptureRoutine("06_return_confirm", 0.6f);
                if (open && panel.ConfirmDialog != null) panel.ConfirmDialog.Cancel();
                yield return new WaitForSecondsRealtime(0.4f);
            }

            // Toast
            if (panel != null)
            {
                panel.ShowToast("M9 字体渲染检查：这条提示应当清晰无缺字", false);
                yield return new WaitForSecondsRealtime(0.25f);
                Log("toast visible=" + (panel.Toast != null && panel.Toast.IsVisible) + " msg=" + (panel.Toast != null ? panel.Toast.CurrentMessage : ""));
                yield return CaptureRoutine("07_toast", 0.3f);
            }

            if (panel != null && panel.TabRail != null)
            {
                TextMeshProUGUI first = panel.TabRail.GetTabLabel(HubTab.Warehouse);
                if (first != null)
                {
                    Log("sample tab label: text='" + first.text + "' font=" + (first.font != null ? first.font.name : "null") +
                        " size=" + first.fontSize + " autosize=" + first.enableAutoSizing);
                }
            }

            Log("DONE");
            Flush();
            yield return new WaitForSecondsRealtime(0.2f);
            try { File.WriteAllText(M9Diagnostics.CaptureDonePath, "done at " + DateTime.Now.ToString("HH:mm:ss") + "\n" + log.ToString()); } catch (Exception) { }
        }

        private IEnumerator CaptureRoutine(string name, float wait)
        {
            if (wait > 0f) yield return new WaitForSecondsRealtime(wait);
            yield return new WaitForEndOfFrame();
            string path = M9Diagnostics.OutDir + "/" + captureTag + "_" + name + ".png";
            try
            {
                ScreenCapture.CaptureScreenshot(path);
                Log("capture " + path);
            }
            catch (Exception ex)
            {
                Log("CAPTURE-EX " + name + ": " + ex.Message);
            }
        }

        private void Log(string line)
        {
            log.AppendLine(line);
            M9Diagnostics.Append("  [capture] " + line);
        }

        private void Flush()
        {
            try { File.WriteAllText(M9Diagnostics.CaptureDiagPath, log.ToString()); } catch (Exception) { }
        }

        private void DumpEnvironment(HubRootPanelUI panel)
        {
            Log("--- ENV ---");
            Log("Screen=" + Screen.width + "x" + Screen.height + " dpi=" + Screen.dpi + " fullscreen=" + Screen.fullScreen +
                " quality=" + QualitySettings.GetQualityLevel() + "/" + QualitySettings.names.Length);
            Log("TMP_Settings.defaultFontAsset=" + (TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset.name : "null"));
            Canvas[] canvases = FindObjectsOfType<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null) continue;
                CanvasScaler sc = c.GetComponent<CanvasScaler>();
                Canvas root = c.rootCanvas;
                string scaler = "<no CanvasScaler>";
                if (sc != null)
                {
                    scaler = "uiScaleMode=" + sc.uiScaleMode + " scaleFactor=" + sc.scaleFactor +
                             " refRes=" + sc.referenceResolution.x + "x" + sc.referenceResolution.y +
                             " match=" + sc.matchWidthOrHeight + " refPPU=" + sc.referencePixelsPerUnit +
                             " screenMatch=" + sc.screenMatchMode;
                }
                Log("  canvas '" + c.name + "' root=" + (root != null ? root.name : "?") + " rootScaleFactor=" +
                    (root != null ? root.scaleFactor : -1f).ToString("0.####") +
                    " localScale=" + c.transform.localScale.x.ToString("0.####") + "," + c.transform.localScale.y.ToString("0.####") +
                    " " + scaler);
            }
            if (panel != null && panel.transform is RectTransform)
            {
                RectTransform rt = panel.transform as RectTransform;
                Log("panel rect=" + rt.rect.width.ToString("0.##") + "x" + rt.rect.height.ToString("0.##") +
                    " lossyScale=" + rt.lossyScale.x.ToString("0.####") + "," + rt.lossyScale.y.ToString("0.####"));
            }
        }

        private void DumpTexts(string label)
        {
            Log("--- TEXTS [" + label + "] ---");
            TMP_Text[] texts = FindObjectsOfType<TMP_Text>(true);
            Dictionary<string, int> fontCount = new Dictionary<string, int>();
            int nullFont = 0;
            int missingTotal = 0;
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null) continue;
                string fontName = t.font != null ? t.font.name : "null";
                if (!fontCount.ContainsKey(fontName)) fontCount[fontName] = 0;
                fontCount[fontName] = fontCount[fontName] + 1;
                if (t.font == null) nullFont++;
                TMP_FontAsset fa = t.font;
                string missing = "";
                int missingCount = 0;
                if (fa != null && !string.IsNullOrEmpty(t.text))
                {
                    for (int k = 0; k < t.text.Length; k++)
                    {
                        char ch = t.text[k];
                        if (ch == '\n' || ch == '\r' || ch == '\t' || ch == ' ') continue;
                        if (!fa.HasCharacter(ch))
                        {
                            missingCount++;
                            if (missing.Length < 24) missing += ch;
                        }
                    }
                }
                missingTotal += missingCount;
                if (missingCount > 0 || t.font == null)
                {
                    Log("  !! '" + M9DiagnosticsRunner.PathOf(t.transform) + "' font=" + fontName + " size=" + t.fontSize +
                        " missing=" + missingCount + " chars='" + missing + "' text='" + M9DiagnosticsRunner.Short(t.text) + "'");
                }
            }
            StringBuilder desc = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in fontCount)
            {
                if (desc.Length > 0) desc.Append(", ");
                desc.Append(kv.Key).Append("=").Append(kv.Value);
            }
            Log("  total=" + texts.Length + " nullFont=" + nullFont + " missingGlyphs=" + missingTotal + " fonts=" + desc);
        }
    }

    /// <summary>
    /// 运行期一次性审计器：等若干秒（让目标场景把 UI 建完）→ 统计全部 TMP_Text 的字体/缺字 →
    /// 截一张全屏图到 Assets/Screenshots/M9Font/&lt;tag&gt;_hud.png → 写 B:/Unity/M9_play_audit.txt。
    /// 由 execute_code 在 PlayMode 里动态挂载，不参与 Player 构建路径。
    /// </summary>
    public class M9PlayAuditHost : MonoBehaviour
    {
        public string tagName = "battle";
        public float delaySeconds = 8f;
        public bool stopPlayMode = false;

        /// <summary>字形是否可解析：主字体 → 字体自身 fallback 表 → TMP Settings 全局 fallback 链。</summary>
        private static bool Resolvable(TMP_FontAsset main, char ch)
        {
            if (main == null) return false;
            if (main.HasCharacter(ch)) return true;
            if (main.fallbackFontAssetTable != null)
            {
                for (int i = 0; i < main.fallbackFontAssetTable.Count; i++)
                {
                    TMP_FontAsset f = main.fallbackFontAssetTable[i];
                    if (f != null && f.HasCharacter(ch)) return true;
                }
            }
            if (TMP_Settings.fallbackFontAssets != null)
            {
                for (int i = 0; i < TMP_Settings.fallbackFontAssets.Count; i++)
                {
                    TMP_FontAsset f = TMP_Settings.fallbackFontAssets[i];
                    if (f != null && f.HasCharacter(ch)) return true;
                }
            }
            return false;
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            yield return new WaitForSecondsRealtime(delaySeconds);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== M9 play audit " + DateTime.Now.ToString("HH:mm:ss") + " scene=" + SceneManager.GetActiveScene().name +
                          " screen=" + Screen.width + "x" + Screen.height + " mode=" + Screen.fullScreenMode + " ===");

            TMP_Text[] texts = FindObjectsOfType<TMP_Text>(true);
            Dictionary<string, int> fontCount = new Dictionary<string, int>();
            int nullFont = 0;
            int missingTotal = 0;
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null) continue;
                string fontName = t.font != null ? t.font.name : "null";
                if (!fontCount.ContainsKey(fontName)) fontCount[fontName] = 0;
                fontCount[fontName] = fontCount[fontName] + 1;
                if (t.font == null) nullFont++;
                TMP_FontAsset fa = t.font;
                int missingCount = 0;
                string missing = "";
                if (fa != null && !string.IsNullOrEmpty(t.text))
                {
                    for (int k = 0; k < t.text.Length; k++)
                    {
                        char ch = t.text[k];
                        if (ch == '\n' || ch == '\r' || ch == '\t' || ch == ' ') continue;
                        if (!Resolvable(fa, ch))
                        {
                            missingCount++;
                            if (missing.Length < 24) missing += ch;
                        }
                    }
                }
                missingTotal += missingCount;
                if (missingCount > 0 || t.font == null)
                {
                    sb.AppendLine("  !! '" + t.transform.name + "' font=" + fontName + " size=" + t.fontSize +
                                  " missing=" + missingCount + " chars='" + missing + "' text='" + (t.text != null && t.text.Length > 40 ? t.text.Substring(0, 40) : t.text) + "'");
                }
            }
            sb.Append("  total=").Append(texts.Length).Append(" nullFont=").Append(nullFont).Append(" missingGlyphs=").Append(missingTotal).Append(" fonts=");
            foreach (KeyValuePair<string, int> kv in fontCount) sb.Append(kv.Key).Append("=").Append(kv.Value).Append("; ");
            sb.AppendLine();

            try
            {
                Directory.CreateDirectory(M9Diagnostics.OutDir);
                string path = M9Diagnostics.OutDir + "/" + tagName + "_hud.png";
                ScreenCapture.CaptureScreenshot(path);
                sb.AppendLine("  screenshot=" + path);
            }
            catch (Exception ex)
            {
                sb.AppendLine("  screenshot FAILED " + ex.Message);
            }

            // 等一帧让截图落盘
            yield return new WaitForEndOfFrame();
            yield return null;

            try { File.WriteAllText("B:/Unity/M9_play_audit.txt", sb.ToString()); } catch (Exception) { }
            Debug.Log("[M9PlayAudit] done\n" + sb);

            if (stopPlayMode)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#endif
            }
        }
    }
}
