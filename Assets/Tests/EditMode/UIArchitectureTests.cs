using NUnit.Framework;
using Rouge.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rouge.Tests
{
    /// <summary>
    /// UI 架构回归（Phase 2.3 画布收敛 / 面板互斥分组）。
    ///
    /// 为什么放在 EditMode：这些是「场景序列化数据 + 路由纯逻辑」层面的契约，
    /// 不需要进播放模式，跑起来快，能在改动构建器后第一时间挡住回归。
    /// 运行时行为（结算层展开、背包与搜刮互斥）由 Phase22 / T5 的 PlayMode 探针覆盖。
    /// </summary>
    public class UIArchitectureTests
    {
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string BattleScenePath = "Assets/Scenes/battle.unity";

        private string _openedScenePath;

        /// <summary>用于验证路由互斥的最小面板：分组与标识都由测试注入。</summary>
        private sealed class TestPanel : UIPanel
        {
            public UIPanelId Id;
            public UIPanelGroup Group;

            protected override UIPanelId DefaultPanelId
            {
                get { return Id; }
            }

            protected override UIPanelGroup DefaultPanelGroup
            {
                get { return Group; }
            }
        }

        [TearDown]
        public void TearDown()
        {
            TestPanel[] leftovers = Object.FindObjectsOfType<TestPanel>(true);
            for (int i = 0; i < leftovers.Length; i++)
            {
                if (leftovers[i] != null)
                {
                    Object.DestroyImmediate(leftovers[i].gameObject);
                }
            }

            if (!string.IsNullOrEmpty(_openedScenePath))
            {
                Scene opened = SceneManager.GetSceneByPath(_openedScenePath);
                if (opened.IsValid() && opened.isLoaded)
                {
                    EditorSceneManager.CloseScene(opened, true);
                }

                _openedScenePath = null;
            }
        }

        private static TestPanel CreatePanel(string name, UIPanelId id, UIPanelGroup group)
        {
            GameObject go = new GameObject(name);
            TestPanel panel = go.AddComponent<TestPanel>();
            panel.Id = id;
            panel.Group = group;
            panel.EnsureInitialized();
            return panel;
        }

        private Scene LoadAdditive(string path)
        {
            Scene existing = SceneManager.GetSceneByPath(path);
            if (existing.IsValid() && existing.isLoaded)
            {
                return existing;
            }

            _openedScenePath = path;
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        // ───────────────────────────── 路由互斥 ─────────────────────────────

        [Test]
        public void SameGroup_OpeningSecondPanel_ClosesFirst()
        {
            UIRouter router = new UIRouter();
            TestPanel inventory = CreatePanel("InventoryPanel", UIPanelId.Inventory, UIPanelGroup.BattleModal);
            TestPanel loot = CreatePanel("LootPanel", UIPanelId.Loot, UIPanelGroup.BattleModal);
            router.Register(inventory);
            router.Register(loot);

            router.Open(inventory);
            Assert.IsTrue(inventory.IsOpen, "背包应被打开");
            Assert.AreEqual(1, router.OpenPanelCount);

            router.Open(loot);
            Assert.IsTrue(loot.IsOpen, "搜刮应被打开");
            Assert.IsFalse(inventory.IsOpen, "打开搜刮后背包必须被自动关闭（同组互斥）");
            Assert.AreEqual(1, router.OpenPanelCount, "同组互斥后栈里只应剩一个面板");
            Assert.AreSame(loot, router.Top);
        }

        [Test]
        public void SameGroup_ReopenAfterClose_KeepsSingleEntry()
        {
            UIRouter router = new UIRouter();
            TestPanel first = CreatePanel("PanelA", UIPanelId.Inventory, UIPanelGroup.BattleModal);
            TestPanel second = CreatePanel("PanelB", UIPanelId.Loot, UIPanelGroup.BattleModal);
            router.Register(first);
            router.Register(second);

            router.Open(first);
            router.Open(second);
            router.Open(first);
            Assert.IsTrue(first.IsOpen);
            Assert.IsFalse(second.IsOpen);
            Assert.AreEqual(1, router.OpenPanelCount);
        }

        [Test]
        public void DifferentGroups_BothStayOpen()
        {
            UIRouter router = new UIRouter();
            TestPanel battle = CreatePanel("BattleModal", UIPanelId.Inventory, UIPanelGroup.BattleModal);
            TestPanel menu = CreatePanel("MainMenuModal", UIPanelId.Settings, UIPanelGroup.MainMenuModal);
            router.Register(battle);
            router.Register(menu);

            router.Open(battle);
            router.Open(menu);
            Assert.IsTrue(battle.IsOpen, "不同分组不应互相顶掉");
            Assert.IsTrue(menu.IsOpen);
            Assert.AreEqual(2, router.OpenPanelCount);
        }

        [Test]
        public void NoneGroup_DoesNotCloseSiblings()
        {
            UIRouter router = new UIRouter();
            TestPanel first = CreatePanel("NoneA", UIPanelId.HUD, UIPanelGroup.None);
            TestPanel second = CreatePanel("NoneB", UIPanelId.Character, UIPanelGroup.None);
            router.Register(first);
            router.Register(second);

            router.Open(first);
            router.Open(second);
            Assert.IsTrue(first.IsOpen, "None 组不参与互斥，不应被关闭");
            Assert.AreEqual(2, router.OpenPanelCount);
        }

        // ───────────────────────────── 主菜单场景 ─────────────────────────────

        [Test]
        public void MainMenuScene_ModalPanelsShareGroup()
        {
            Scene scene = LoadAdditive(MainMenuScenePath);
            Assert.IsTrue(scene.IsValid() && scene.isLoaded, "MainMenu.unity 应能加载");

            UIPanel settings = null;
            UIPanel saveSlots = null;
            int panelCount = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                UIPanel[] panels = roots[i].GetComponentsInChildren<UIPanel>(true);
                for (int p = 0; p < panels.Length; p++)
                {
                    panelCount++;
                    if (panels[p].name == "SettingsPanel")
                    {
                        settings = panels[p];
                    }
                    else if (panels[p].name == "SaveSlotPanel")
                    {
                        saveSlots = panels[p];
                    }
                }
            }

            Assert.AreEqual(2, panelCount, "主菜单应只有设置面板与存档槽面板两个模态 UIPanel");
            Assert.IsNotNull(settings, "未找到 SettingsPanel");
            Assert.IsNotNull(saveSlots, "未找到 SaveSlotPanel");
            Assert.AreEqual(UIPanelGroup.MainMenuModal, settings.PanelGroup, "设置面板必须属于 MainMenuModal 互斥组");
            Assert.AreEqual(UIPanelGroup.MainMenuModal, saveSlots.PanelGroup, "存档槽面板必须属于 MainMenuModal 互斥组");
            Assert.AreEqual(UIPanelId.Settings, settings.PanelId);
            Assert.AreEqual(UIPanelId.SaveSlots, saveSlots.PanelId);
        }

        [Test]
        public void MainMenuScene_HasSingleArchitectureCanvas()
        {
            Scene scene = LoadAdditive(MainMenuScenePath);
            Assert.IsTrue(scene.IsValid() && scene.isLoaded, "MainMenu.unity 应能加载");

            int rootCanvases = 0;
            int totalCanvases = 0;
            int dropdownCanvases = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].GetComponent<Canvas>() != null)
                {
                    rootCanvases++;
                }

                Canvas[] canvases = roots[i].GetComponentsInChildren<Canvas>(true);
                for (int c = 0; c < canvases.Length; c++)
                {
                    totalCanvases++;
                    if (canvases[c].overrideSorting)
                    {
                        dropdownCanvases++;
                    }
                }
            }

            Assert.AreEqual(1, rootCanvases, "主菜单只应保留一个架构画布");
            Assert.AreEqual(1, dropdownCanvases, "应保留 Dropdown 自带的 List 画布（overrideSorting）");
            Assert.AreEqual(2, totalCanvases, "主菜单画布总数应为 架构画布 + Dropdown List 画布");
        }

        // ───────────────────────────── 战斗场景结构 ─────────────────────────────

        [Test]
        public void BattleScene_HasTwoRootCanvasesAndOneEventSystem()
        {
            Scene scene = LoadAdditive(BattleScenePath);
            Assert.IsTrue(scene.IsValid() && scene.isLoaded, "battle.unity 应能加载");

            int rootCanvases = 0;
            int eventSystems = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].GetComponent<Canvas>() != null)
                {
                    rootCanvases++;
                }

                if (roots[i].GetComponent<UnityEngine.EventSystems.EventSystem>() != null)
                {
                    eventSystems++;
                }
            }

            Assert.AreEqual(2, rootCanvases, "battle.unity 只应保留 2 个根画布（战斗UI画布 + 终局结算面板画布）");
            Assert.AreEqual(1, eventSystems, "battle.unity 只应保留 1 个 EventSystem");
            Assert.IsNull(GameObject.Find("撤离状态覆盖画布"), "旧的撤离状态覆盖画布应已被清理");
        }

        [Test]
        public void BattleScene_OutcomeLayerIsCollapsedWithNonBlockingMask()
        {
            Scene scene = LoadAdditive(BattleScenePath);
            Assert.IsTrue(scene.IsValid() && scene.isLoaded, "battle.unity 应能加载");

            GameObject outcomeCanvas = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == "终局结算面板画布")
                {
                    outcomeCanvas = roots[i];
                    break;
                }
            }

            Assert.IsNotNull(outcomeCanvas, "未找到终局结算面板画布");
            Assert.IsTrue(outcomeCanvas.activeSelf, "终局结算面板画布必须常驻 active（否则 OnEnable 收不到 RunEnded）");
            Canvas canvas = outcomeCanvas.GetComponent<Canvas>();
            Assert.IsNotNull(canvas);
            Assert.IsTrue(canvas.sortingOrder == 240 || canvas.sortingOrder == 300, "终局结算画布排序应为 240 或 300");

            Transform layer = outcomeCanvas.transform.Find("结算层容器");
            Assert.IsNotNull(layer, "缺少 结算层容器 公共父节点");
            Assert.IsTrue(layer.Find("结算遮罩") != null, "结算遮罩 必须是 结算层容器 的子节点");
            Assert.IsTrue(layer.Find("结算遮罩/结算面板") != null, "结算面板 必须是 结算遮罩 的子节点");
            Assert.IsFalse(layer.gameObject.activeSelf, "开局时 结算层容器 必须为 inactive");

            UnityEngine.UI.Image mask = layer.Find("结算遮罩").GetComponent<UnityEngine.UI.Image>();
            Assert.IsNotNull(mask);
            Assert.IsFalse(mask.raycastTarget, "开局时 结算遮罩 不得拦截射线");
        }
    }
}
