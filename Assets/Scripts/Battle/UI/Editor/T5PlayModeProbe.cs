#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;

namespace Rouge.EditorTools
{
    public static class T5PlayModeBootstrap
    {
        private const string RequestPath = "B:/Unity/T5_playtest_request.txt";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            if (!File.Exists(RequestPath)) return;

            // 一次性消费标记：否则每次进入播放模式都会再启动一份探针，与 Phase 2.2 探针并发时
            // 会因场景重载导致缓存引用（JoannaPlayer/协调器）被销毁并抛出 MissingReferenceException。
            try { File.Delete(RequestPath); }
            catch (IOException) { }

            var go = new GameObject("[T5PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<T5PlayModeProbe>();
        }
    }

    public sealed class T5PlayModeProbe : MonoBehaviour
    {
        private const string ResultPath = "B:/Unity/T5_playtest.txt";
        private readonly StringBuilder _out = new StringBuilder();
        private int _pass, _fail;
        private JoannaPlayer _player;
        private BattleLootUICoordinator _coord;
        private PlayerInventory _bag;
        private InventoryModel _inv;
        private InventoryGridView _grid;
        private LootPanelUI _lootPanel;
        private BuildCatalogSO _catalogActiveBackup;

        private void Check(string id, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            _out.AppendLine((ok ? "PASS" : "FAIL") + " | " + id + " | " + detail);
            Debug.Log("[T5Probe] " + (ok ? "PASS" : "FAIL") + " " + id + " :: " + detail);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("INFO | " + id + " | " + detail);
            Debug.Log("[T5Probe] INFO " + id + " :: " + detail);
        }

        private IEnumerator Start()
        {
            _out.AppendLine("# T5 PlayMode probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            yield return null; yield return null;
            yield return RunGuarded();
            BuildCatalogSO.SetActive(_catalogActiveBackup);
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail);
            File.WriteAllText(ResultPath, _out.ToString());
            Debug.Log("[T5Probe] DONE pass=" + _pass + " fail=" + _fail);
            yield return new WaitForSecondsRealtime(0.4f);
            EditorApplication.isPlaying = false;
        }

        private IEnumerator RunGuarded()
        {
            IEnumerator it = Run();
            while (true)
            {
                object cur;
                try
                {
                    if (!it.MoveNext()) break;
                    cur = it.Current;
                }
                catch (Exception ex)
                {
                    _fail++;
                    _out.AppendLine("FAIL | probe.exception | " + ex);
                    Debug.LogError("[T5Probe] EXCEPTION " + ex);
                    break;
                }
                yield return cur;
            }
        }

        private IEnumerator Run()
        {
            _player = FindScene<JoannaPlayer>();
            _coord = FindScene<BattleLootUICoordinator>();
            var bridge = FindScene<BattlePlayerUIBridge>();
            if (_player == null || _coord == null)
            {
                Check("refs", false, "player=" + (_player != null) + " coord=" + (_coord != null));
                yield break;
            }

            _bag = _player.Inventory;
            _inv = _bag != null ? _bag.Inventory : null;
            _grid = _coord.InventoryPanel != null ? _coord.InventoryPanel.Grid : null;
            _lootPanel = _coord.LootPanel;

            // 0. 建立确定性基线：
            //    - 存档腐化可能已 ≥85%，进战斗场景会自动弹出深渊三选一面板并冻结时间（Freeze 模式），
            //      探针里的 WaitForSeconds 会随之永不返回。这里先收起面板（Hide 会释放时间锁），
            //      再把腐化压回 0，避免任何后续轴变化再次触发 85% 阈值把时间锁回去。
            //    - 注意不要用 CorruptionErosionDriver.ResetRunState()：它会清空已触发阈值，
            //      导致下一次 EvaluateNow 又当成「首次触发 85%」重新弹面板。
            AbyssMutationPanelUI openingAbyss = FindScene<AbyssMutationPanelUI>();
            if (openingAbyss != null && openingAbyss.IsShown) openingAbyss.Hide();

            RunAxesController openingAxes = FindScene<RunAxesController>();
            if (openingAxes != null && openingAxes.Corruption > RunAxesController.AxisMin)
            {
                openingAxes.AddCorruption(RunAxesController.AxisMin - openingAxes.Corruption);
            }

            BattleTimeScaleLock.ResetAll();
            Time.timeScale = 1f;

            _catalogActiveBackup = BuildCatalogSO.Active;
            BuildCatalogSO.SetActive(null);

            Check("refs", _bag != null && _inv != null && bridge != null && _lootPanel != null,
                "bridge=" + (bridge != null) + " bag=" + (_bag != null) + " inv=" + (_inv != null) + " lootPanel=" + (_lootPanel != null));

            // 0. 禁用所有刷怪器并清场，避免 Phase 2.2 新增的巡逻/污染/检验点刷怪器干扰定点测试
            foreach (var s in UnityEngine.Object.FindObjectsOfType<EnemySpawner>(true))
            {
                if (s != null)
                {
                    s.SetRespawnEnabled(false);
                    s.enabled = false;
                }
            }
            foreach (var brain in UnityEngine.Object.FindObjectsOfType<EnemyBrain>(true))
            {
                if (brain != null) Destroy(brain.gameObject);
            }
            yield return null;
            yield return null;

            // 1. 配置/资产数值
            var cfg = _bag.Config;
            Check("config.inventory", cfg != null && cfg.mainCapacity == 11 && cfg.safeSlotCount == 2 && cfg.quickSlotCount == 1
                && Mathf.Approximately(cfg.overweightRatio, 0.7f) && Mathf.Approximately(cfg.overweightSpeedMultiplier, 0.85f)
                && Mathf.Approximately(cfg.maxWeight, 10f),
                cfg == null ? "null" : string.Format("main={0} safe={1} quick={2} ratio={3} slow={4} maxWeight={5}", cfg.mainCapacity, cfg.safeSlotCount, cfg.quickSlotCount, cfg.overweightRatio, cfg.overweightSpeedMultiplier, cfg.maxWeight));

            var gold = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_GoldCoin.asset");
            var potion = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HealPotion.asset");
            var relic = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HeavyRelic.asset");
            var charm = LoadAsset<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HolyCharm.asset");
            var catalog = LoadAsset<BuildCatalogSO>("Assets/ScriptableObjects/Builds/BuildCatalog.asset");
            Check("item.gold", gold != null && gold.category == ItemCategory.Loot && gold.slotSize == 1 && gold.maxStack > 1 && gold.baseValue == 100,
                gold == null ? "null" : string.Format("{0} cat={1} size={2} stack={3} value={4}", gold.id, gold.category, gold.slotSize, gold.maxStack, gold.baseValue));
            Check("item.potion", potion != null && potion.category == ItemCategory.Consumable && potion.slotSize == 1 && potion.maxStack == 3
                && potion.effectType == ConsumableEffectType.HealHp && potion.HealAmount == 30,
                potion == null ? "null" : string.Format("{0} cat={1} stack={2} effect={3} heal={4}", potion.id, potion.category, potion.maxStack, potion.effectType, potion.HealAmount));
            Check("item.relic", relic != null && relic.category == ItemCategory.Loot && relic.slotSize == 2 && relic.maxStack == 1 && relic.baseValue == 250,
                relic == null ? "null" : string.Format("{0} cat={1} size={2} value={3}", relic.id, relic.category, relic.slotSize, relic.baseValue));
            Check("item.charm", charm != null && charm.category == ItemCategory.BuildProp && charm.slotSize == 1 && charm.maxStack == 1 && charm.baseValue == 300,
                charm == null ? "null" : string.Format("{0} cat={1} size={2} value={3}", charm.id, charm.category, charm.slotSize, charm.baseValue));
            Check("item.weights", gold != null && potion != null && relic != null && charm != null
                && Mathf.Approximately(gold.Weight, 0.2f) && Mathf.Approximately(potion.Weight, 0.8f)
                && Mathf.Approximately(relic.Weight, 4.5f) && Mathf.Approximately(charm.Weight, 1.5f),
                "gold=" + (gold != null ? gold.Weight : -1f) + " potion=" + (potion != null ? potion.Weight : -1f)
                + " relic=" + (relic != null ? relic.Weight : -1f) + " charm=" + (charm != null ? charm.Weight : -1f));

            var normalCfg = LoadAsset<LootContainerConfigSO>("Assets/ScriptableObjects/Loot/LootConfig_NormalChest.asset");
            var hiddenCfg = LoadAsset<LootContainerConfigSO>("Assets/ScriptableObjects/Loot/LootConfig_HiddenChest.asset");
            Check("cfg.normalChest", normalCfg != null && F<ContainerType>(normalCfg, "containerType") == ContainerType.Normal
                && Mathf.Approximately(F<float>(normalCfg, "channelDuration"), 1.5f)
                && Mathf.Approximately(F<float>(normalCfg, "rippleRadius"), 8.5f)
                && Mathf.Approximately(F<float>(normalCfg, "breakHp"), 30f)
                && Mathf.Approximately(F<float>(normalCfg, "breakLootLossChance"), 0.4f)
                && ArraySize(normalCfg, "dropTable") > 0,
                normalCfg == null ? "null" : "type=" + F<ContainerType>(normalCfg, "containerType") + " dur=" + F<float>(normalCfg, "channelDuration") + " ripple=" + F<float>(normalCfg, "rippleRadius") + " hp=" + F<float>(normalCfg, "breakHp") + " loss=" + F<float>(normalCfg, "breakLootLossChance"));
            Check("cfg.hiddenChest", hiddenCfg != null && F<ContainerType>(hiddenCfg, "containerType") == ContainerType.Hidden
                && Mathf.Approximately(F<float>(hiddenCfg, "channelDuration"), 2.0f)
                && Mathf.Approximately(F<float>(hiddenCfg, "rippleRadius"), 9.5f)
                && F<bool>(hiddenCfg, "requireSanityForInteraction") == false,
                hiddenCfg == null ? "null" : "type=" + F<ContainerType>(hiddenCfg, "containerType") + " dur=" + F<float>(hiddenCfg, "channelDuration") + " ripple=" + F<float>(hiddenCfg, "rippleRadius") + " requireSanity=" + F<bool>(hiddenCfg, "requireSanityForInteraction"));

            // 2. 桥接绑定 + 背包面板结构
            _coord.CloseAll();
            yield return null;
            _coord.OpenInventory();
            yield return null;
            var panel = _coord.InventoryPanel;
            Check("ui.inventoryOpen", panel != null && panel.IsOpen, panel == null ? "null" : "open=" + panel.IsOpen);
            Check("bridge.bound", panel != null && panel.InventoryService == _inv,
                panel == null ? "no panel" : "service=" + (panel.InventoryService == null ? "null" : panel.InventoryService.GetType().Name));

            // 引用自愈：场景重建或其它探针重载场景后，缓存的 JoannaPlayer/协调器可能已被销毁。
            if (_player == null || _coord == null)
            {
                _player = FindScene<JoannaPlayer>();
                _coord = FindScene<BattleLootUICoordinator>();
                if (_player != null)
                {
                    _bag = _player.Inventory;
                    _inv = _bag != null ? _bag.Inventory : null;
                }

                if (_coord != null)
                {
                    panel = _coord.InventoryPanel;
                    _grid = panel != null ? panel.Grid : null;
                    _lootPanel = _coord.LootPanel;
                }
            }

            if (_player == null || _coord == null)
            {
                Check("refs.lost", false, "player=" + (_player != null) + " coord=" + (_coord != null));
                yield break;
            }

            Check("bridge.modalBlocks", _player.enabled == false, "player.enabled=" + _player.enabled);

            var slots = panel != null ? panel.GetComponentsInChildren<InventorySlotUI>(true) : new InventorySlotUI[0];
            int mainCount = slots.Count(s => s.Kind == InventorySlotKind.Main);
            int quickCount = slots.Count(s => s.Kind == InventorySlotKind.Quick);
            int safeCount = slots.Count(s => s.Kind == InventorySlotKind.Main && s.IsSafeSlot);
            Check("ui.grid11", mainCount == 11 && quickCount == 1, "main=" + mainCount + " quick=" + quickCount);
            Check("ui.safe2", safeCount == 2, "safe=" + safeCount);
            var safeSlot = slots.FirstOrDefault(s => s.Kind == InventorySlotKind.Main && s.IsSafeSlot);
            var safeBorder = safeSlot != null ? F<Image>(safeSlot, "borderImage") : null;
            Check("ui.safeGold", safeBorder != null && safeBorder.color.r > 0.85f && safeBorder.color.g > 0.6f && safeBorder.color.b < 0.45f,
                safeBorder == null ? "no border" : "color=" + safeBorder.color);

            var weightText = _grid != null ? F<TextMeshProUGUI>(_grid, "weightText") : null;
            Check("ui.weightText", weightText != null && !string.IsNullOrEmpty(weightText.text)
                && weightText.text.Contains("总重量") && weightText.text.Contains("占格"),
                weightText == null ? "null" : weightText.text);
            string weightSummary = panel != null ? panel.BuildWeightSummaryText() : null;
            Check("ui.weightSummary", !string.IsNullOrEmpty(weightSummary)
                && weightSummary.Contains("总重量") && weightSummary.Contains("占格"),
                weightSummary == null ? "null" : weightSummary);
            _coord.CloseAll();
            yield return null;
            yield return null;

            // 3. 场景/预制体接线 + 中文层级命名
            var legacyRoots = new[] { "Main Camera", "Joanna", "EnemySpawner", "EventSystem", "CameraBounds", "T5_LootChests", "BattleLootCanvas" };
            var remainingLegacy = legacyRoots.Where(n => FindGO(n) != null).ToArray();
            var expectedRoots = new[] { "主摄像机（跟随与震屏）", "玩家_乔安娜", "敌人生成器", "相机活动边界", "宝箱容器组", "战斗UI画布（背包与搜刮）", "UI事件系统" };
            var missingRoots = expectedRoots.Where(n => FindGO(n) == null).ToArray();
            Check("scene.rootsRenamed", remainingLegacy.Length == 0 && missingRoots.Length == 0,
                "legacy=[" + string.Join(",", remainingLegacy) + "] missing=[" + string.Join(",", missingRoots) + "]");

            var chestsRoot = FindGO("宝箱容器组");
            var chestA = chestsRoot != null ? chestsRoot.transform.Find("普通宝箱_右（声源测试）") : null;
            var chestB = chestsRoot != null ? chestsRoot.transform.Find("普通宝箱_左") : null;
            var hiddenT = chestsRoot != null ? chestsRoot.transform.Find("隐藏宝箱_上") : null;
            var cA = chestA != null ? chestA.GetComponent<LootContainer>() : null;
            var cB = chestB != null ? chestB.GetComponent<LootContainer>() : null;
            var cH = hiddenT != null ? hiddenT.GetComponent<LootContainer>() : null;
            Check("scene.chests", cA != null && cB != null && cH != null, "A=" + (cA != null) + " B=" + (cB != null) + " H=" + (cH != null));
            if (cA == null || cB == null || cH == null) yield break;
            Check("scene.chestPositions",
                Vector3.Distance(cA.transform.position, new Vector3(2.5f, 0f, 0f)) < 0.05f
                && Vector3.Distance(cB.transform.position, new Vector3(-3.5f, 0f, 0f)) < 0.05f
                && Vector3.Distance(cH.transform.position, new Vector3(0f, 3.0f, 0f)) < 0.05f,
                "A=" + cA.transform.position + " B=" + cB.transform.position + " H=" + cH.transform.position);
            Check("chest.autoCollectOff", F<bool>(cA, "autoCollectOnOpen") == false && F<GameObject>(cA, "worldLootPrefab") != null,
                "auto=" + F<bool>(cA, "autoCollectOnOpen") + " worldPrefab=" + (F<GameObject>(cA, "worldLootPrefab") != null));
            // Phase 2.4：隐藏容器改为「低理智显形」机制（LootContainerConfigSO.ShouldRevealAtSanity：
            // sanity < sanityRevealThreshold 时才显形）。开局理智为满值时容器保持隐蔽是正确表现，
            // 因此这里不再硬断言「一定显形」，而是校验显隐状态与当前理智/阈值规则一致；
            // 真正的「低理智可显形并可搜刮」在下面第 9 段压低理智后再验证。
            var hiddenAxes = FindScene<RunAxesController>();
            float hiddenSanity = hiddenAxes != null ? hiddenAxes.Sanity : RunAxesController.DefaultSanity;
            LootContainerConfigSO sceneHiddenCfg = cH.Config;
            float hiddenRevealThreshold = sceneHiddenCfg != null ? sceneHiddenCfg.SanityRevealThreshold : 60f;
            bool hiddenGateOn = sceneHiddenCfg != null && sceneHiddenCfg.RequireSanityForInteraction;
            bool hiddenExpectRevealed = !hiddenGateOn || hiddenSanity < hiddenRevealThreshold;
            Check("chest.hiddenRevealed", cH.IsRevealed == hiddenExpectRevealed,
                "revealed=" + cH.IsRevealed + " expect=" + hiddenExpectRevealed + " sanity=" + hiddenSanity
                + " gate=" + hiddenGateOn + " threshold=" + hiddenRevealThreshold + " type=" + cH.Type);

            var boxA = cA.GetComponent<BoxCollider2D>();
            var boxB = cB.GetComponent<BoxCollider2D>();
            var boxH = cH.GetComponent<BoxCollider2D>();
            Check("chest.triggerCollider", boxA != null && boxA.isTrigger && boxB != null && boxB.isTrigger && boxH != null && boxH.isTrigger,
                "A=" + (boxA != null && boxA.isTrigger) + " B=" + (boxB != null && boxB.isTrigger) + " H=" + (boxH != null && boxH.isTrigger));
            var normalChestPrefab = LoadAsset<GameObject>("Assets/Prefabs/Loot/NormalChest.prefab");
            var hiddenChestPrefab = LoadAsset<GameObject>("Assets/Prefabs/Loot/HiddenChest.prefab");
            var prefabBoxN = normalChestPrefab != null ? normalChestPrefab.GetComponent<BoxCollider2D>() : null;
            var prefabBoxH = hiddenChestPrefab != null ? hiddenChestPrefab.GetComponent<BoxCollider2D>() : null;
            Check("chest.prefabTrigger", prefabBoxN != null && prefabBoxN.isTrigger && prefabBoxH != null && prefabBoxH.isTrigger,
                "normal=" + (prefabBoxN != null && prefabBoxN.isTrigger) + " hidden=" + (prefabBoxH != null && prefabBoxH.isTrigger));

            var spawnerRoot = FindGO("敌人生成器");
            var spawner = spawnerRoot != null ? spawnerRoot.GetComponent<EnemySpawner>() : null;
            var spawnPts = F<Transform[]>(spawner, "spawnPoints");
            var expectSpawnPos = new[] { new Vector3(-11.0f, 2.0f, 0f), new Vector3(9.5f, 0.5f, 0f), new Vector3(0f, 10.5f, 0f) };
            var expectSpawnNames = new[] { "刷怪点_1（左侧）", "刷怪点_2（右侧）", "刷怪点_3（上方）" };
            float minSpawnChestGap = float.MaxValue;
            bool spawnOk = spawnPts != null && spawnPts.Length == 3;
            string spawnDetail = spawnPts == null ? "null" : "count=" + spawnPts.Length;
            if (spawnOk)
            {
                var chestPositions = new[] { cA.transform.position, cB.transform.position, cH.transform.position };
                for (int i = 0; i < 3; i++)
                {
                    Transform pt = spawnPts[i];
                    spawnOk &= pt != null && pt.name == expectSpawnNames[i]
                        && Vector3.Distance(pt.position, expectSpawnPos[i]) < 0.05f;
                    spawnDetail += " | " + i + ":" + (pt != null ? pt.name + "@" + pt.position : "null");
                    if (pt != null)
                    {
                        foreach (var cp in chestPositions)
                        {
                            minSpawnChestGap = Mathf.Min(minSpawnChestGap, Vector3.Distance(pt.position, cp));
                        }
                    }
                }
            }
            Check("scene.spawnPoints", spawnOk, spawnDetail);
            Check("scene.spawnChestGap", minSpawnChestGap > 6f, "minGap=" + minSpawnChestGap.ToString("0.00"));

            var canvasGO = FindGO("战斗UI画布（背包与搜刮）");
            var canvas = canvasGO != null ? canvasGO.GetComponent<Canvas>() : null;
            var scaler = canvasGO != null ? canvasGO.GetComponent<CanvasScaler>() : null;
            var raycaster = canvasGO != null ? canvasGO.GetComponent<GraphicRaycaster>() : null;
            Check("ui.canvas", canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay && scaler != null && raycaster != null,
                "canvas=" + (canvas != null) + " scaler=" + (scaler != null) + " raycaster=" + (raycaster != null));
            var tmps = canvasGO != null ? canvasGO.GetComponentsInChildren<TextMeshProUGUI>(true) : new TextMeshProUGUI[0];
            int badFont = tmps.Count(t => t.font == null || !t.font.name.Contains("cat SDF"));
            Check("ui.fonts", tmps.Length > 0 && badFont == 0, "tmp=" + tmps.Length + " badFont=" + badFont + " font=" + (tmps.Length > 0 && tmps[0].font != null ? tmps[0].font.name : "null"));
            var es = FindScene<EventSystem>();
            Check("ui.eventSystem", es != null && es.GetComponent<InputSystemUIInputModule>() != null, "eventSystem=" + (es != null));

            var hud = FindScene<PlayerHudUI>();
            var hudRect = hud != null ? hud.transform as RectTransform : null;
            var hudHpFill = hud != null ? F<Image>(hud, "hpFill") : null;
            var hudHpText = hud != null ? F<TextMeshProUGUI>(hud, "hpText") : null;
            var hudKey = hud != null ? F<TextMeshProUGUI>(hud, "quickSlotKeyText") : null;
            var hudCount = hud != null ? F<TextMeshProUGUI>(hud, "quickSlotCountText") : null;
            var hudToast = hud != null ? F<TextMeshProUGUI>(hud, "toastText") : null;
            Check("ui.hud", hud != null && bridge.PlayerHud == hud && hud.BoundHealth == _player.Health && hud.BoundInventory == _bag
                && hudHpFill != null && hudHpFill.type == Image.Type.Filled && hudHpFill.fillMethod == Image.FillMethod.Horizontal
                && hudHpText != null && hudHpText.text == UIText.Format(
                    ConfigUITexts.Hud.HpFormat,
                    _player.Health.CurrentHp,
                    _player.Health.MaxHp)
                && hudKey != null && hudKey.text == ConfigUITexts.Hud.QuickSlotKey && hudCount != null && hudToast != null,
                "hud=" + (hud != null) + " bridge=" + (hud != null && bridge.PlayerHud == hud)
                + " hp=" + (hudHpText != null ? hudHpText.text : "null") + " key=" + (hudKey != null ? hudKey.text : "null")
                + " count=" + (hudCount != null ? hudCount.text : "null"));
            bool hudAnchor = hudRect != null
                && Vector2.Distance(hudRect.anchorMin, new Vector2(0f, 1f)) < 0.01f
                && Vector2.Distance(hudRect.anchorMax, new Vector2(0f, 1f)) < 0.01f
                && Vector2.Distance(hudRect.pivot, new Vector2(0f, 1f)) < 0.01f
                && Vector2.Distance(hudRect.anchoredPosition, new Vector2(24f, -24f)) < 0.5f;
            Check("ui.hudAnchor", hudAnchor, hudRect == null ? "null"
                : "anchor=" + hudRect.anchorMin + "/" + hudRect.anchorMax + " pivot=" + hudRect.pivot + " pos=" + hudRect.anchoredPosition);

            // 交互提示默认隐藏：远离交互物时 Root 不应显示
            var ipUI = FindScene<InteractionProgressUI>();
            SetPlayerAt(new Vector3(0f, 14f, 0f));
            yield return new WaitForSecondsRealtime(0.25f);
            Check("interact.hiddenByDefault", ipUI != null && !ipUI.IsVisible,
                ipUI == null ? "no InteractionProgressUI" : "visible=" + ipUI.IsVisible);

            var boundsGO = FindGO("相机活动边界");
            var poly = boundsGO != null ? boundsGO.GetComponent<PolygonCollider2D>() : null;
            var rig = FindScene<Rouge.CameraSystem.CameraRig>();
            Check("camera.bounds", poly != null && poly.isTrigger && poly.bounds.size.x > 45f && poly.bounds.size.y > 30f,
                poly == null ? "no poly" : "trigger=" + poly.isTrigger + " size=" + poly.bounds.size);
            var confinerShape = rig != null ? F<Collider2D>(rig, "boundingShape") : null;
            string boundsName = rig != null ? F<string>(rig, "boundingShapeObjectName") : null;
            Check("camera.confiner", rig != null && confinerShape == poly && boundsName == "相机活动边界",
                "rig=" + (rig != null) + " shape=" + (confinerShape != null ? confinerShape.name : "null") + " name=" + boundsName);

            // 4. 读条：提示 / 取消 / 完成 + 声响 Investigate
            _inv.ClearAll();
            yield return null;
            var enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemy/SkeletonEnemy.prefab");
            var soundEnemy = PrefabUtility.InstantiatePrefab(enemyPrefab) as GameObject;
            soundEnemy.transform.position = cA.transform.position + new Vector3(0f, 4.8f, 0f);
            yield return null;
            var soundBrain = soundEnemy.GetComponent<EnemyBrain>();
            SetPlayerAt(cA.transform.position + new Vector3(0f, -1.6f, 0f));
            yield return new WaitForSecondsRealtime(0.2f);
            _player.Interactor.RefreshNearest();
            var near = _player.Interactor.CurrentNearestInteractable;
            Check("interact.prompt", (object)near == (object)cA && !string.IsNullOrEmpty(cA.InteractPrompt) && cA.InteractPrompt.Contains("F"),
                "near=" + (near != null ? near.ToString() : "null") + " prompt=" + cA.InteractPrompt);
            yield return null;
            bool promptVisible = ipUI != null && ipUI.IsVisible;
            Check("interact.promptVisibleNear", promptVisible, "visible=" + promptVisible);
            bool promptSafe = false;
            string safeDetail = "invisible";
            if (promptVisible)
            {
                GameObject promptRootGo = F<GameObject>(ipUI, "root");
                RectTransform promptRootRt = promptRootGo != null ? promptRootGo.transform as RectTransform : null;
                if (promptRootRt != null)
                {
                    var corners = new Vector3[4];
                    promptRootRt.GetWorldCorners(corners);
                    float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                    foreach (var corner in corners)
                    {
                        minX = Mathf.Min(minX, corner.x); maxX = Mathf.Max(maxX, corner.x);
                        minY = Mathf.Min(minY, corner.y); maxY = Mathf.Max(maxY, corner.y);
                    }
                    promptSafe = minX >= 0f && maxX <= Screen.width && minY >= 0f && maxY <= Screen.height;
                    safeDetail = string.Format("rect=({0:0},{1:0})-({2:0},{3:0}) screen={4}x{5}",
                        minX, minY, maxX, maxY, Screen.width, Screen.height);
                }
                else safeDetail = "no root rect";
            }
            Check("interact.promptSafeArea", promptSafe, safeDetail);
            bool begunA = _player.Interactor.BeginInteraction(cA);
            yield return null;
            _player.Interactor.TickInteraction(0.5f);
            yield return new WaitForSecondsRealtime(0.15f);
            bool alertObserved = soundBrain != null && (soundBrain.HasSoundAlert || soundBrain.CurrentState == EnemyState.Investigate);
            Note("ripple.alert", "state=" + (soundBrain != null ? soundBrain.CurrentState.ToString() : "null") + " hasAlert=" + (soundBrain != null && soundBrain.HasSoundAlert));
            Check("interact.progress", begunA && cA.IsInteracting && cA.InteractProgress > 0.1f && !cA.IsOpened,
                "begun=" + begunA + " interacting=" + cA.IsInteracting + " progress=" + cA.InteractProgress.ToString("0.00") + " opened=" + cA.IsOpened);
            int lootBeforeCancel = cA.TotalItemCount;
            _player.Interactor.CancelInteraction();
            yield return null;
            Check("interact.cancelNoCost", !cA.IsOpened && cA.TotalItemCount == lootBeforeCancel,
                "opened=" + cA.IsOpened + " loot=" + cA.TotalItemCount + "/" + lootBeforeCancel);
            Check("ripple.investigate", alertObserved, "state=" + (soundBrain != null ? soundBrain.CurrentState.ToString() : "null"));

            _player.Interactor.BeginInteraction(cA);
            _player.Interactor.TickInteraction(1.6f);
            yield return new WaitForSecondsRealtime(0.15f);
            Check("interact.complete", cA.IsOpened, "opened=" + cA.IsOpened + " loot=" + cA.TotalItemCount);
            Check("loot.panel", _lootPanel.IsOpen && _lootPanel.Source != null && _lootPanel.InventoryGrid != null,
                "open=" + _lootPanel.IsOpen + " source=" + (_lootPanel.Source != null ? _lootPanel.Source.Title : "null") + " grid=" + (_lootPanel.InventoryGrid != null));
            int beforeTake = _inv.UsedSlots;
            var takeSrc = _lootPanel.Source;
            try
            {
                _out.AppendLine("# DIAG source=" + (takeSrc == null ? "null" : takeSrc.GetType().Name)
                    + " canTake=" + (takeSrc != null && takeSrc.CanTake)
                    + " stacks=" + (takeSrc != null ? takeSrc.StackCount : -1)
                    + " entries=" + (takeSrc != null && takeSrc.Entries != null ? takeSrc.Entries.Count : -1)
                    + " free=" + _inv.FreeSlots + " grid=" + (_lootPanel.InventoryGrid != null));
                _lootPanel.TakeAll();
            }
            catch (System.Exception ex)
            {
                _out.AppendLine("# DIAG TakeAll EX " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
            }
            yield return null;
            // 负重改造后 TakeAll 会在「下一堆放不进负重上限」时停下（不自动替换），因此剩余重量也算作合法停止条件
            float remainWeight = 0f;
            if (cA.TotalItemCount > 0)
            {
                var remainStacks = cA.Contents;
                for (int ri = 0; ri < remainStacks.Count; ri++)
                {
                    var remainStack = remainStacks[ri];
                    if (remainStack.IsEmpty) continue;
                    remainWeight += remainStack.Item.Weight * remainStack.Count;
                }
            }
            bool takeAllBounded = cA.TotalItemCount == 0 || _inv.IsWeightCapped || _inv.FreeSlots <= 0
                || _inv.CurrentTotalWeight + remainWeight > _inv.MaxWeight + 0.01f;
            Check("loot.takeAll", _inv.UsedSlots > beforeTake
                && _inv.CurrentTotalWeight <= _inv.MaxWeight + 0.01f && takeAllBounded,
                "chestLeft=" + cA.TotalItemCount + " used=" + _inv.UsedSlots + " (was " + beforeTake + ")"
                + " weight=" + _inv.CurrentTotalWeight.ToString("0.##") + "/" + _inv.MaxWeight.ToString("0.##")
                + " remainW=" + remainWeight.ToString("0.##"));

            var tooltip = FindScene<ItemTooltipUI>();
            if (tooltip != null && relic != null)
            {
                tooltip.Show(relic, 1);
                yield return null;
                var ttName = F<TextMeshProUGUI>(tooltip, "nameText");
                var ttEffect = F<TextMeshProUGUI>(tooltip, "effectText");
                var ttStat = F<TextMeshProUGUI>(tooltip, "statText");
                Check("tooltip.show", tooltip.gameObject.activeInHierarchy && ttName != null && ttName.text.Contains(relic.displayName),
                    "active=" + tooltip.gameObject.activeInHierarchy + " name=" + (ttName != null ? ttName.text : "null") + " effect=" + (ttEffect != null ? ttEffect.text : "null"));
                Check("tooltip.weight", ttStat != null && ttStat.text.Contains(UIText.Format(
                        ConfigUITexts.Tooltip.StatFormat,
                        relic.SlotSize,
                        relic.Weight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))),
                    ttStat != null ? ttStat.text : "null");
                if (ttStat != null && gold != null)
                {
                    tooltip.Show(gold, 5);
                    yield return null;
                    Check("tooltip.weightSubtotal", ttStat.text.Contains(UIText.Format(
                            ConfigUITexts.Tooltip.StackWeightSuffix,
                            (gold.Weight * 5).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                            5)),
                        ttStat.text);
                }
                tooltip.Hide();
            }
            else Check("tooltip.show", false, "tooltip=" + (tooltip != null) + " relic=" + (relic != null));
            _coord.CloseAll();
            yield return null; yield return null;

            // 5. 总重量 = 主背包 + 随身补给槽；>70%（>7.0）降速 0.85，恢复后立即回到 1.0
            _inv.ClearAll();
            yield return null;
            Check("weight.empty", Mathf.Approximately(_inv.CurrentTotalWeight, 0f) && Mathf.Approximately(_inv.MaxWeight, 10f)
                && Mathf.Approximately(_inv.WeightRatio, 0f) && !_inv.IsOverweight && !_inv.IsWeightCapped
                && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 1f),
                "total=" + _inv.CurrentTotalWeight.ToString("0.##") + " max=" + _inv.MaxWeight.ToString("0.##")
                + " over=" + _inv.IsOverweight + " motor=" + _player.Motor.WeightSpeedMultiplier);

            int got1 = _bag.TryCollect(relic, 1);
            yield return new WaitForSecondsRealtime(0.1f);
            Check("inv.relicTwoSlots", got1 == 1 && _inv.UsedSlots == 2 && _inv.GetAnchorIndexAt(1) == 0,
                "got=" + got1 + " used=" + _inv.UsedSlots + " anchor1=" + _inv.GetAnchorIndexAt(1));
            Check("weight.relic", Mathf.Approximately(_inv.CurrentTotalWeight, 4.5f),
                "total=" + _inv.CurrentTotalWeight.ToString("0.##"));

            // 随身补给槽同样计重：药水移入随身槽后总重量保持不变
            int gotPotion = _bag.TryCollect(potion, 1);
            yield return null;
            int potionAnchor = _inv.GetAnchorIndexAt(2);
            bool movedToQuick = potionAnchor >= 0 && _inv.TryMoveToQuickSlot(potionAnchor);
            yield return new WaitForSecondsRealtime(0.05f);
            Check("weight.quickSlotCounts", gotPotion == 1 && movedToQuick && _inv.UsedSlots == 2 && _inv.QuickSlot.Count == 1
                && Mathf.Approximately(_inv.CurrentTotalWeight, 5.3f),
                "potion=" + gotPotion + " moved=" + movedToQuick + " used=" + _inv.UsedSlots
                + " quick=" + (_inv.QuickSlot != null ? _inv.QuickSlot.Count : -1) + " total=" + _inv.CurrentTotalWeight.ToString("0.##"));

            int gotGold = _bag.TryCollect(gold, 5);
            yield return new WaitForSecondsRealtime(0.05f);
            Check("weight.under70NoSlow", gotGold == 5 && Mathf.Approximately(_inv.CurrentTotalWeight, 6.3f)
                && !_inv.IsOverweight && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 1f),
                "gold=" + gotGold + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " ratio=" + _inv.WeightRatio.ToString("0.00") + " motor=" + _player.Motor.WeightSpeedMultiplier);

            int gotCharm = _bag.TryCollect(charm, 1);
            yield return new WaitForSecondsRealtime(0.1f);
            Check("weight.over70Slow", gotCharm == 1 && Mathf.Approximately(_inv.CurrentTotalWeight, 7.8f)
                && _inv.IsOverweight && Mathf.Approximately(_inv.CurrentSpeedMultiplier, 0.85f)
                && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 0.85f),
                "charm=" + gotCharm + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " ratio=" + _inv.WeightRatio.ToString("0.00") + " over=" + _inv.IsOverweight
                + " motor=" + _player.Motor.WeightSpeedMultiplier);

            _coord.OpenInventory();
            yield return null;
            var warn = F<TextMeshProUGUI>(_grid, "overweightWarningText");
            var weightLive = F<TextMeshProUGUI>(_grid, "weightText");
            bool warnRed = warn != null && warn.gameObject.activeInHierarchy
                && warn.text.Contains(UIText.Format(
                    ConfigUITexts.Inventory.OverweightWarning,
                    Mathf.RoundToInt((1f - _inv.CurrentSpeedMultiplier) * 100f)))
                && warn.color.r > 0.7f && warn.color.g < 0.55f;
            Check("weight.warningUI", warnRed, warn == null ? "null" : "text=" + warn.text + " color=" + warn.color + " active=" + warn.gameObject.activeInHierarchy);
            Check("weight.textShowsTotal", weightLive != null && weightLive.text.Contains("总重量") && weightLive.text.Contains("7.8")
                && weightLive.color.r > 0.7f && weightLive.color.g < 0.55f,
                weightLive == null ? "null" : "text=" + weightLive.text + " color=" + weightLive.color);
            var liveSlots = _grid.GetComponentsInChildren<InventorySlotUI>(true);
            int extCount = liveSlots.Count(s => s.Kind == InventorySlotKind.Main && s.IsExtensionCell);
            Check("ui.extensionCell", extCount >= 1, "extension=" + extCount);
            _coord.CloseAll();
            yield return null; yield return null;

            // 喝药消耗随身槽 → 总重量同步下降；恰好 70%（=7.0）不属于「超过」，立即恢复 1.0
            bool consumed = _bag.TryUseQuickSlot();
            yield return new WaitForSecondsRealtime(0.1f);
            Check("weight.consumeQuickRestoresSpeed", consumed && Mathf.Approximately(_inv.CurrentTotalWeight, 7f)
                && _inv.QuickSlot == null && !_inv.IsOverweight && !_inv.IsWeightCapped
                && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 1f),
                "used=" + consumed + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " quick=" + (_inv.QuickSlot != null ? _inv.QuickSlot.Count : 0)
                + " over=" + _inv.IsOverweight + " motor=" + _player.Motor.WeightSpeedMultiplier);

            _coord.OpenInventory();
            yield return null;
            var warnCleared = F<TextMeshProUGUI>(_grid, "overweightWarningText");
            Check("weight.warningCleared", warnCleared != null && !warnCleared.gameObject.activeSelf,
                warnCleared == null ? "null" : "active=" + warnCleared.gameObject.activeSelf + " text=" + warnCleared.text);
            _coord.CloseAll();
            yield return null; yield return null;

            // 6. 负重 100% 硬上限：即使仍有空格位也禁止继续拾取（不自动替换），但可查看 / 丢弃
            _inv.ClearAll();
            yield return null;
            _bag.TryCollect(relic, 1);              // 4.5，占 2 格
            _bag.TryCollect(charm, 1);              // 1.5，占 1 格 → 6.0
            int gold15 = _bag.TryCollect(gold, 15); // 3.0，占 1 格 → 9.0（已用 4 格 / 余 7 格）
            yield return new WaitForSecondsRealtime(0.05f);
            Check("weight.underCap90", gold15 == 15 && Mathf.Approximately(_inv.CurrentTotalWeight, 9f)
                && _inv.FreeSlots == 7 && !_inv.IsWeightCapped && _inv.IsOverweight
                && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 0.85f),
                "gold=" + gold15 + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " free=" + _inv.FreeSlots + " capped=" + _inv.IsWeightCapped);

            // 放入后将超过上限（9.0 + 1.5 > 10）→ 拒绝，且不自动替换
            // Wave A 起 charm 属 Build 家族，同名同级拾取会原地融合升阶、不会触发重量拒绝；
            // 这里改用不可融合的重物 relic 触发超重拒绝（CanFit / GetMaxAddable 仍用 charm 校验数值口径）。
            int overCharm = _bag.TryCollect(relic, 1);
            Check("cap.rejectWouldExceed", overCharm == 0 && _inv.UsedSlots == 4
                && Mathf.Approximately(_inv.CurrentTotalWeight, 9f) && !_inv.CanFitWeight(charm, 1)
                && _inv.GetMaxAddableCountByWeight(charm) == 0,
                "got=" + overCharm + " used=" + _inv.UsedSlots + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " canFit=" + _inv.CanFitWeight(charm, 1));

            // 恰好补到 100%（9.0 + 1.0 = 10.0）允许；之后再拾取一律拒绝
            int gold5 = _bag.TryCollect(gold, 5);
            yield return new WaitForSecondsRealtime(0.05f);
            int atCapCharm = _bag.TryCollect(relic, 1);
            int atCapGold = _bag.TryCollect(gold, 1);
            int atCapPotion = _bag.TryCollect(potion, 1);
            yield return new WaitForSecondsRealtime(0.05f);
            Check("cap.reach100", gold5 == 5 && Mathf.Approximately(_inv.CurrentTotalWeight, 10f)
                && _inv.IsWeightCapped && Mathf.Approximately(_inv.WeightRatio, 1f),
                "gold5=" + gold5 + " total=" + _inv.CurrentTotalWeight.ToString("0.##")
                + " ratio=" + _inv.WeightRatio.ToString("0.000") + " capped=" + _inv.IsWeightCapped);
            Check("cap.noReplaceWithFreeSlots", atCapCharm == 0 && atCapGold == 0 && atCapPotion == 0
                && _inv.FreeSlots == 7 && _inv.UsedSlots == 4
                && Mathf.Approximately(_player.Motor.WeightSpeedMultiplier, 0.85f),
                "free=" + _inv.FreeSlots + " used=" + _inv.UsedSlots
                + " got=" + atCapCharm + "/" + atCapGold + "/" + atCapPotion
                + " motor=" + _player.Motor.WeightSpeedMultiplier);

            // 上限状态仍可开箱查看 / 整理
            _coord.OpenInventory();
            yield return null;
            var capWeightText = F<TextMeshProUGUI>(_grid, "weightText");
            var capWarn = F<TextMeshProUGUI>(_grid, "overweightWarningText");
            bool capUI = capWeightText != null && capWeightText.text.Contains("总重量")
                && capWeightText.text.Contains(UIText.Format(ConfigUITexts.Inventory.WeightPercentSuffix, 100))
                && capWeightText.text.Contains(ConfigUITexts.Inventory.WeightCappedSuffix)
                && capWarn != null && capWarn.gameObject.activeInHierarchy
                && capWarn.text.Contains(ConfigUITexts.Inventory.CappedWarning);
            Check("cap.uiNotice", capUI,
                "weight=" + (capWeightText != null ? capWeightText.text : "null") + " warn=" + (capWarn != null ? capWarn.text : "null"));
            Check("cap.panelOpenAtCap", panel != null && panel.IsOpen, "panelOpen=" + (panel != null && panel.IsOpen));
            _coord.CloseAll();
            yield return null; yield return null;

            // 7. 丢弃生成地面 WorldLootItem 并可再拾取
            var dropSlot = _grid.GetComponentsInChildren<InventorySlotUI>(true).FirstOrDefault(s => s.Kind == InventorySlotKind.Main && s.HasItem);
            int worldBefore = CountWorldLoot();
            _grid.DropSlot(dropSlot);
            yield return new WaitForSecondsRealtime(0.2f);
            int worldAfter = CountWorldLoot();
            Check("drop.worldItem", worldAfter > worldBefore, "before=" + worldBefore + " after=" + worldAfter);
            var ground = UnityEngine.Object.FindObjectsOfType<WorldLootItem>(true).OrderBy(w => Vector3.Distance(w.transform.position, _player.transform.position)).FirstOrDefault();
            if (ground != null)
            {
                SetPlayerAt(ground.transform.position + new Vector3(0f, -0.8f, 0f));
                yield return null;
                _player.Interactor.RefreshNearest();
                bool pickBegun = _player.Interactor.BeginInteraction(ground);
                _player.Interactor.TickInteraction(0.5f);
                yield return null;
                Check("drop.pickupAgain", pickBegun && _inv.UsedSlots >= 1, "begun=" + pickBegun + " used=" + _inv.UsedSlots);
            }
            else Check("drop.pickupAgain", false, "no ground item");

            // 8. 快捷槽 [R] 生命药水回血
            _inv.ClearAll();
            _bag.TryCollect(potion, 2);
            bool toQuick = _inv.TryMoveToQuickSlot(0);
            _player.Health.SetCurrentHp(40);
            int hpBefore = _player.Health.CurrentHp;
            bool usedQuick = _bag.TryUseQuickSlot();
            yield return null;
            Check("quickSlot.heal", toQuick && usedQuick && _player.Health.CurrentHp == Mathf.Min(_player.Health.MaxHp, hpBefore + 30) && _inv.QuickSlot.Count == 1,
                "moved=" + toQuick + " used=" + usedQuick + " hp=" + hpBefore + "->" + _player.Health.CurrentHp + " quickCount=" + (_inv.QuickSlot != null ? _inv.QuickSlot.Count : -1));
            Check("hud.healToast", hud != null && hud.IsToastVisible && hud.CurrentToast == UIText.Format(ConfigUITexts.Hud.UseItemHp, "治疗药水", 30),
                "toast=" + (hud != null ? hud.CurrentToast : "null") + " visible=" + (hud != null && hud.IsToastVisible));
            Check("hud.hpTextAfterHeal", hudHpText != null && hudHpText.text == UIText.Format(
                    ConfigUITexts.Hud.HpFormat,
                    _player.Health.CurrentHp,
                    _player.Health.MaxHp),
                hudHpText != null ? hudHpText.text : "null");
            Check("hud.quickCount", hudCount != null && hudCount.text == UIText.Format(ConfigUITexts.Common.Count, 1), "count=" + (hudCount != null ? hudCount.text : "null"));

            // 9. 搜刮面板：格位满 / 负重 100% 分别给出清晰提示（均不自动替换）+ 隐藏容器
            _inv.ClearAll();
            // 11 格全占且不超重：隐藏容器首堆可能是金币 / 药水（可堆叠）或 Build（本段已清空目录禁止融合），
            // 因此用临时占位物（独立 id、maxStack=1、0 重）填满，任何首堆都无法合并进背包，确保走「格位满」分支。
            // 目录必须保持清空到 TakeStack 之后——若先恢复目录，下一次拾取会触发融合腾出格位，反而能拾取成功。
            if (_bag != null)
            {
                _bag.SetBuildCatalog(null);
            }
            var filler = ScriptableObject.CreateInstance<ItemDefinitionSO>();
            filler.id = "probe_fullbag_filler";
            filler.displayName = "探针占位物";
            filler.icon = charm != null ? charm.icon : null;
            filler.category = ItemCategory.Loot;
            filler.slotSize = 1;
            filler.maxStack = 1;
            filler.weight = 0f;
            filler.baseValue = 0;
            var fillerRecords = new List<InventoryItemRecord>();
            for (int i = 0; i < _inv.Capacity; i++)
            {
                fillerRecords.Add(new InventoryItemRecord(filler.id, 1, i));
            }
            string fillError;
            bool filledFullBag = _inv.ImportItems(fillerRecords, id => filler, out fillError);
            Check("loot.fillFullBag", filledFullBag && _inv.FreeSlots == 0 && !_inv.IsWeightCapped,
                "filled=" + filledFullBag + " err=" + fillError + " free=" + _inv.FreeSlots
                + " weight=" + _inv.CurrentTotalWeight.ToString("0.##"));
            yield return null;
            // 低理智显形：把理智压到阈值以下，等理智显隐驱动（SanityRevealDriver）分发一帧。
            if (hiddenAxes != null && hiddenAxes.Sanity >= hiddenRevealThreshold)
            {
                hiddenAxes.AddSanity(Mathf.RoundToInt(hiddenRevealThreshold) - 1 - hiddenAxes.Sanity);
                yield return null;
                yield return null;
            }
            Check("hidden.revealedLowSanity",
                cH.IsRevealed && hiddenAxes != null && hiddenAxes.Sanity < hiddenRevealThreshold,
                "revealed=" + cH.IsRevealed + " sanity=" + (hiddenAxes != null ? hiddenAxes.Sanity : -1)
                + " threshold=" + hiddenRevealThreshold);
            SetPlayerAt(cH.transform.position + new Vector3(0f, -1.5f, 0f));
            yield return null;
            _player.Interactor.RefreshNearest();
            _player.Interactor.BeginInteraction(cH);
            _player.Interactor.TickInteraction(2.1f);
            yield return new WaitForSecondsRealtime(0.15f);
            Check("hidden.open", cH.IsOpened && _lootPanel.IsOpen, "opened=" + cH.IsOpened + " panel=" + _lootPanel.IsOpen + " source=" + (_lootPanel.Source != null ? _lootPanel.Source.Title : "null"));
            bool took = _lootPanel.TakeStack(0);
            yield return null;
            var msg = F<TextMeshProUGUI>(_lootPanel, "messageText");
            Check("loot.fullMessage", !took && msg != null && msg.text.Contains(ConfigUITexts.Loot.BagFull),
                "took=" + took + " msg=" + (msg != null ? msg.text : "null"));

            // 格位满断言完成后再恢复建造目录，避免后续步骤缺少融合规则。
            if (_bag != null && catalog != null)
            {
                _bag.SetBuildCatalog(catalog);
            }

            // 负重 100% 但仍有空格位 → 提示负重上限（而不是格满），且不自动替换
            _inv.ClearAll();
            yield return null;
            if (filler != null)
            {
                Destroy(filler);
                filler = null;
            }
            _bag.TryCollect(relic, 1);   // 4.5 / 2 格
            _bag.TryCollect(charm, 1);   // 1.5 / 1 格
            _bag.TryCollect(gold, 20);   // 4.0 / 1 格 → 10.0，已用 4 格 / 余 7 格
            yield return new WaitForSecondsRealtime(0.05f);
            bool tookAtCap = _lootPanel.TakeStack(0);
            yield return null;
            var capMsg = F<TextMeshProUGUI>(_lootPanel, "messageText");
            Check("loot.weightCappedMessage", !tookAtCap && capMsg != null && capMsg.text.Contains(ConfigUITexts.Loot.WeightCapped)
                && _inv.IsWeightCapped && _inv.FreeSlots == 7 && _inv.UsedSlots == 4,
                "took=" + tookAtCap + " free=" + _inv.FreeSlots + " used=" + _inv.UsedSlots
                + " msg=" + (capMsg != null ? capMsg.text : "null"));
            _coord.CloseAll();
            yield return null; yield return null;

            // 10. 攻击破坏宝箱 -> 散落 WorldLootItem
            var genLoot = typeof(LootContainer).GetMethod("EnsureLootGenerated", BindingFlags.Instance | BindingFlags.NonPublic);
            if (genLoot != null) genLoot.Invoke(cB, null);
            _out.AppendLine("# DIAG cB cfg=" + (cB.Config != null ? cB.Config.name : "null")
                + " type=" + cB.Type + " contents=" + cB.Contents.Count + " total=" + cB.TotalItemCount
                + " drops=" + (cB.Config != null ? ArraySize(cB.Config, "dropTable") : -1));
            int beforeBreak = CountWorldLoot();
            int groundBeforeBreak = CountWorldLootNear(cB.transform.position, 3f);
            int chestLootBeforeBreak = cB.TotalItemCount;
            // 走真实玩家攻击链路：把 Loot 层并入 HitResolver 后，三连击应打碎 30 HP 宝箱。
            var attackResolver = _player.GetComponent<HitResolver>();
            int lootLayerBit = LayerMask.NameToLayer("Loot") >= 0 ? (1 << LayerMask.NameToLayer("Loot")) : 0;
            bool maskHasLoot = attackResolver != null && (attackResolver.TargetLayers.value & lootLayerBit) != 0;
            SetPlayerAt(cB.transform.position + new Vector3(-1.05f, 0f, 0f));
            _player.Interactor.CancelInteraction();
            _player.Motor.Stop();
            yield return null;

            // Q4：攻击判定调试示意线 —— drawGizmos 默认开启；SetPreview / Resolve 正确更新状态
            var q4Shape = HitShape.Sector(1.1f, 120f, 0.2f);
            LayerMask savedMask = attackResolver.TargetLayers;
            attackResolver.SetPreview(q4Shape, Vector2.right);
            bool q4Preview = attackResolver.DrawGizmosEnabled && attackResolver.HasPreview
                && attackResolver.PreviewShape.Shape == HitShape.ShapeType.Sector
                && Mathf.Abs(attackResolver.PreviewShape.Angle - 120f) < 0.01f
                && Vector2.Dot(attackResolver.PreviewDirection, Vector2.right) > 0.99f
                && !attackResolver.IsSwingActive && !attackResolver.IsGizmoVisible;
            attackResolver.BeginSwing();
            bool q4SwingVisible = attackResolver.IsSwingActive && attackResolver.IsGizmoVisible;
            attackResolver.EndSwing();
            bool q4IdleAfterEnd = !attackResolver.IsSwingActive;
            attackResolver.SetTargetLayers(0);
            attackResolver.Resolve(q4Shape, new DamageInfo(1, _player.gameObject, _player.transform.position, Vector2.right), 90f);
            attackResolver.SetTargetLayers(savedMask);
            bool q4Resolve = attackResolver.HasPreview && Mathf.Abs(Mathf.DeltaAngle(attackResolver.PreviewAngle, 90f)) < 0.5f
                && attackResolver.IsGizmoVisible;
            Check("q4.gizmoPreview", q4Preview && q4SwingVisible && q4IdleAfterEnd,
                "default=" + attackResolver.DrawGizmosEnabled + " preview=" + attackResolver.HasPreview
                + " swingVisible=" + q4SwingVisible + " idleHidden=" + q4Preview + " ended=" + q4IdleAfterEnd);
            Check("q4.resolveGizmo", q4Resolve,
                "hasPreview=" + attackResolver.HasPreview + " angle=" + attackResolver.PreviewAngle.ToString("0.##")
                + " visible=" + attackResolver.IsGizmoVisible);

            _player.Aim.SetAimDirection(((Vector2)cB.transform.position - (Vector2)_player.transform.position).normalized);
            yield return null;
            int swings = 0;
            bool q4SwingSeen = false;
            bool q4PreviewDuringSwing = false;
            int hpStart = cB.BreakHp;
            Vector2 aimDir = ((Vector2)cB.transform.position - (Vector2)_player.transform.position).normalized;
            for (int i = 0; i < 6 && !cB.IsDestroyed; i++)
            {
                if (!_player.Combat.TryBeginAttack()) break;
                swings++;
                q4SwingSeen |= attackResolver.IsSwingActive;
                q4PreviewDuringSwing |= attackResolver.HasPreview
                    && attackResolver.PreviewShape.Shape == HitShape.ShapeType.Sector;
                float guard = 0f;
                while (guard < 1.3f)
                {
                    _player.Aim.SetAimDirection(aimDir);
                    bool fighting = _player.Combat.TickAttack();
                    guard += Time.deltaTime;
                    if (!fighting) break;
                    yield return null;
                }
                _out.AppendLine("# DIAG swing " + swings + " hp=" + cB.BreakHp + "/" + hpStart);
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.2f);
            int afterBreak = CountWorldLoot();
            int groundAfterBreak = CountWorldLootNear(cB.transform.position, 3f);
            _out.AppendLine("# DIAG attack maskLoot=" + maskHasLoot + " targetLayers=" + (attackResolver != null ? attackResolver.TargetLayers.value : -1) + " swings=" + swings + " hp=" + cB.BreakHp);
            // WorldLootItem 走对象池：回收后对象仍留在场景里（inactive），全局计数会被上一段的掉落物干扰，
            // 因此改判「宝箱散落半径内的地面物品总件数」是否增加。
            Check("chest.breakScatter", maskHasLoot && cB.IsDestroyed && chestLootBeforeBreak > 0 && groundAfterBreak > groundBeforeBreak,
                "destroyed=" + cB.IsDestroyed + " loot=" + chestLootBeforeBreak
                + " groundNear=" + groundBeforeBreak + "->" + groundAfterBreak
                + " world=" + beforeBreak + "->" + afterBreak + " swings=" + swings);
            Check("q4.playerSwing", q4SwingSeen && q4PreviewDuringSwing && attackResolver.HasPreview,
                "swingActive=" + q4SwingSeen + " preview=" + q4PreviewDuringSwing
                + " angle=" + attackResolver.PreviewAngle.ToString("0.##") + " swings=" + swings);

            // 11. 击杀敌人 -> 半透明尸体 -> F 搜刮
            _inv.ClearAll();
            var corpseEnemy = PrefabUtility.InstantiatePrefab(enemyPrefab) as GameObject;
            corpseEnemy.transform.position = _player.transform.position + new Vector3(2.2f, 0f, 0f);
            yield return null;
            var corpseHealth = corpseEnemy.GetComponent<Health>();
            var corpse = corpseEnemy.GetComponent<CorpseLootable>();
            var deathComp = corpseEnemy.GetComponent<EnemyDeath>();
            _out.AppendLine("# DIAG corpse auto=" + (F<CorpseLootable>(deathComp, "corpseLootable") == corpse)
                + " tableSize=" + ArraySize(corpse, "lootTable")
                + " minRolls=" + F<int>(corpse, "minRolls") + " maxRolls=" + F<int>(corpse, "maxRolls")
                + " enabled=" + (corpse != null && corpse.enabled) + " child=" + (corpse != null && corpse.transform != corpseEnemy.transform));
            var corpseTable = F<LootDropEntry[]>(corpse, "lootTable");
            if (corpseTable != null)
            {
                for (int ti = 0; ti < corpseTable.Length; ti++)
                {
                    _out.AppendLine("# DIAG corpEntry" + ti + " item=" + (corpseTable[ti].Item != null ? corpseTable[ti].Item.Id : "NULL")
                        + " w=" + corpseTable[ti].Weight + " " + corpseTable[ti].MinCount + "-" + corpseTable[ti].MaxCount);
                }
            }
            corpseHealth.Kill(DeathCause.HpZero);
            // Skeleton 死亡动画剪辑长 1.333s，EnemyDeath 现按剪辑对齐（1.35s），故等待需覆盖
            // 死亡延迟 + 0.25s 淡出，避免在死亡处理前就检查尸体。
            yield return new WaitForSecondsRealtime(1.55f);
            _out.AppendLine("# DIAG corpseAfterDelay active=" + (corpse != null && corpse.IsActive)
                + " loot=" + (corpse != null ? corpse.TotalItemCount : -1) + " goActive=" + corpseEnemy.activeInHierarchy);
            yield return new WaitForSecondsRealtime(0.35f);
            var srs = corpseEnemy.GetComponentsInChildren<SpriteRenderer>(true);
            float alpha = srs.Length > 0 ? srs[0].color.a : -1f;
            Check("corpse.keepFaded", corpse != null && corpse.IsActive && !corpse.IsDepleted && alpha > 0.35f && alpha < 0.8f,
                "active=" + (corpse != null && corpse.IsActive) + " alpha=" + alpha.ToString("0.00") + " loot=" + (corpse != null ? corpse.TotalItemCount : -1));
            SetPlayerAt(corpseEnemy.transform.position + new Vector3(0f, -1.2f, 0f));
            yield return null;
            _player.Interactor.RefreshNearest();
            bool corpseBegun = _player.Interactor.BeginInteraction(corpse);
            _player.Interactor.TickInteraction(1.6f);
            yield return new WaitForSecondsRealtime(0.2f);
            Check("corpse.lootPanel", corpseBegun && corpse.IsLooted && _lootPanel.IsOpen && _lootPanel.Source != null,
                "begun=" + corpseBegun + " looted=" + corpse.IsLooted + " panel=" + _lootPanel.IsOpen);
            if (_lootPanel.IsOpen) _lootPanel.TakeAll();
            yield return null;
            Check("corpse.looted", corpse.IsDepleted, "depleted=" + corpse.IsDepleted + " left=" + corpse.TotalItemCount);
            _coord.CloseAll();
            yield return null;

            // 12. HUD 受击提示 + 生命文本联动
            // 前面若干用例里敌人可能刚打过玩家：受击无敌（0.55s）会把这笔脚本伤害吞掉，
            // 出现 hp 54->54 的偶发失败。先等无敌结束再打，断言本身不变。
            for (int invincibleWait = 0; invincibleWait < 60 && _player.Health.IsInvincible; invincibleWait++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
            }
            int hpBeforeHit = _player.Health.CurrentHp;
            _player.Health.TakeDamage(new DamageInfo(7, null, _player.transform.position, Vector2.zero));
            yield return null;
            int hpAfterHit = _player.Health.CurrentHp;
            int actualDamage = hpBeforeHit - hpAfterHit;
            string hitToast = hud != null ? hud.CurrentToast : null;
            Check("hud.damageToast", hud != null && hud.IsToastVisible && actualDamage > 0
                && hitToast == UIText.Format(ConfigUITexts.Hud.DamageToast, actualDamage),
                "toast=" + hitToast + " visible=" + (hud != null && hud.IsToastVisible) + " hp=" + hpBeforeHit + "->" + hpAfterHit);
            Check("hud.hpTextAfterHit", hudHpText != null && hudHpText.text == UIText.Format(
                    ConfigUITexts.Hud.HpFormat,
                    hpAfterHit,
                    _player.Health.MaxHp),
                hudHpText != null ? hudHpText.text : "null");

            // 13. Q5：按住 A/D 向左移动 + 鼠标点击向右攻击 → 朝向以鼠标点击方向为准（点击优先于 A/D）
            // 受击硬直（Hurt，0.28s）期间 UpdateVisualFacing 不刷新朝向，先等硬直结束再模拟点击
            yield return new WaitForSecondsRealtime(0.55f);
            var facingComp = _player.VisualFacing;
            Check("q5.wired", facingComp != null && _player.Aim != null && _player.Input != null,
                "facing=" + (facingComp != null) + " aim=" + (_player.Aim != null) + " input=" + (_player.Input != null));

            bool q5Devices = Keyboard.current != null && Mouse.current != null;
            bool q5MoveLeft = false;
            bool q5FaceRightByClick = false;
            bool q5FallbackClickWins = false;
            if (facingComp != null && _player.Aim != null)
            {
                _player.Aim.SetAimDirection(Vector2.right);
                facingComp.SetFacing(-1);   // 先摆成「A/D 向左」的朝向

                if (q5Devices)
                {
                    var clickPos = new Vector2(Screen.width - 8f, Screen.height * 0.5f);
                    InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.A));
                    InputSystem.QueueStateEvent(Mouse.current, new MouseState
                    {
                        position = clickPos,
                        buttons = 1   // bit0 = 鼠标左键按下
                    });
                    yield return null;   // 下一帧生效：A 按住 + 左键点击（向右）
                    q5MoveLeft = _player.Input != null && _player.Input.Move.x < -0.5f;
                    // Update 写入朝向可能落在下一帧；最多采样 5 帧，只要鼠标点击把朝向翻到右即通过
                    for (int f = 0; f < 5 && facingComp.FacingSign <= 0; f++)
                    {
                        Note("q5.sample" + f,
                            "leftPressed=" + Mouse.current.leftButton.wasPressedThisFrame
                            + " leftHeld=" + Mouse.current.leftButton.isPressed
                            + " attackPressed=" + (_player.Input != null && _player.Input.AttackPressed)
                            + " facing=" + facingComp.FacingSign
                            + " aim=" + _player.Aim.AimDirection
                            + " sinking=" + (attackResolver != null && attackResolver.IsSwingActive));
                        yield return null;
                    }
                    q5FaceRightByClick = facingComp.FacingSign > 0;
                    Note("q5.realInput", "move=" + (_player.Input != null ? _player.Input.Move : Vector2.zero)
                        + " facing=" + facingComp.FacingSign + " aim=" + _player.Aim.AimDirection);
                    InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                    InputSystem.QueueStateEvent(Mouse.current, new MouseState
                    {
                        position = clickPos,
                        buttons = 0
                    });
                    yield return null;
                }
                else
                {
                    // 无真实键鼠设备（批处理播放模式）：直接验证「点击朝向」优先于已按 A/D 摆好的朝向左
                    facingComp.SetFacing(-1);
                    q5FallbackClickWins = _player.TryFaceTowardAim() && facingComp.FacingSign > 0;
                }
            }
            Check("q5.mouseClickFacingWins",
                facingComp != null && (q5Devices ? (q5MoveLeft && q5FaceRightByClick) : q5FallbackClickWins),
                "devices=" + q5Devices + " moveLeft=" + q5MoveLeft
                + " facing=" + (facingComp != null ? facingComp.FacingSign : 0)
                + " fallback=" + q5FallbackClickWins);

            // 13.5 E 技能冲刺方向锁存（task-76）：冲刺窗口首帧锁存指针方向，
            // 冲过鼠标世界点后「角色 → 指针」会反向 180°，位移方向必须保持锁存值，不能逐帧重采样。
            var skillCtrl = _player != null ? _player.Skills : null;
            Check("e.dash.wired", skillCtrl != null && _player.Aim != null && _player.Motor != null,
                "skills=" + (skillCtrl != null) + " aim=" + (_player.Aim != null) + " motor=" + (_player.Motor != null));
            if (skillCtrl != null && _player.Aim != null && _player.Motor != null)
            {
                skillCtrl.ResetCooldowns();
                // 编辑器里鼠标设备仍存在（q5 还注入了 clickPos），AimController.Update 每帧会按指针重采样；
                // 「SetAimDirection → 等 1.5s 锁存」会被覆盖成斜向。这里临时关闭每帧鼠标读，锁存语义才是被测对象。
                AimController skillAim = F<AimController>(skillCtrl, "aimController");
                bool aimReadMouse = F<bool>(_player.Aim, "readMouseEveryFrame");
                bool skillAimReadMouse = skillAim != null ? F<bool>(skillAim, "readMouseEveryFrame") : true;
                SetPrivate(_player.Aim, "readMouseEveryFrame", false);
                _player.Aim.SetAimDirection(Vector2.right);
                _player.Aim.SetAimEnabled(false);
                if (skillAim != null && !ReferenceEquals(skillAim, _player.Aim))
                {
                    SetPrivate(skillAim, "readMouseEveryFrame", false);
                    skillAim.SetAimEnabled(true);
                    skillAim.SetAimDirection(Vector2.right);
                    skillAim.SetAimEnabled(false);
                }
                // JoannaPlayer.Tick 还会每帧把 _input.AimScreenPosition 喂给 SetAimScreenPosition（绕过 readMouseEveryFrame），
                // 必须同时关掉 AimController 才不会再被指针覆盖；ResolveAimDirection 只读 AimDirection，不受开关影响。
                Note("e.dash.aimFreeze", "skillAimSame=" + ReferenceEquals(skillAim, _player.Aim)
                    + " skillAimNull=" + (skillAim == null)
                    + " readMouseBack=" + F<bool>(_player.Aim, "readMouseEveryFrame")
                    + " aimEnabled=" + _player.Aim.AimEnabled + " dirAfterSet=" + _player.Aim.AimDirection
                    + " skillDir=" + (skillAim != null ? skillAim.AimDirection.ToString() : "null"));
                // JoannaPlayer.Update 每帧无条件把指针喂给 SetAimScreenPosition（JoannaPlayer.cs:287），EnterLocomotion 还会
                // 重新 SetAimEnabled(true)（JoannaPlayer.cs:459）；本用例只验证锁存，不验证指针输入，临时停用玩家组件，
                // 施法进度由探针手动 TickCast 推进，避免真实鼠标在两帧之间重新覆盖方向。
                bool playerWasEnabled = _player.enabled;
                _player.enabled = false;
                bool eBegan = skillCtrl.TryBeginCast(PlayerSkillController.SlotE);
                Note("e.dash.begin", "began=" + eBegan + " casting=" + skillCtrl.IsCasting);
                if (eBegan)
                {
                    // 起手（前摇）阶段不应锁存方向。
                    Check("e.dash.preWindowNoLatch", !skillCtrl.HasLatchedDashDirection,
                        "latched=" + skillCtrl.HasLatchedDashDirection + " casting=" + skillCtrl.IsCasting);

                    // 等冲刺窗口首帧锁存。E 的冲刺窗口在施法进度 65.5%~79.3%（CastDuration≈2.4s，约 1.58s 处），
                    // 探针直接调 TryBeginCast 绕过了 JoannaPlayer 状态机，施法进度需由 TickCast 手动推进。
                    float castWait = 0f;
                    while (!skillCtrl.HasLatchedDashDirection && skillCtrl.IsCasting && castWait < 4f)
                    {
                        skillCtrl.TickCast(Time.deltaTime);
                        castWait += Time.deltaTime;
                        yield return null;
                    }

                    Vector2 latchedAtStart = skillCtrl.LatchedDashDirection;
                    Check("e.dash.latchAtWindowStart",
                        skillCtrl.HasLatchedDashDirection && Vector2.Dot(latchedAtStart, Vector2.right) > 0.9f,
                        "hasLatch=" + skillCtrl.HasLatchedDashDirection + " latched=" + latchedAtStart
                        + " casting=" + skillCtrl.IsCasting
                        + " elapsed=" + skillCtrl.CastElapsed.ToString("F3") + "/" + skillCtrl.CastDuration.ToString("F3")
                        + " timeScale=" + Time.timeScale + " dt=" + Time.deltaTime.ToString("F4"));

                    // 模拟「已冲过指针世界点」：指针反向 180°。锁存向量与位移方向都不得翻转。
                    _player.Aim.SetAimEnabled(true);
                    _player.Aim.SetAimDirection(Vector2.left);
                    _player.Aim.SetAimEnabled(false);
                    if (skillAim != null && !ReferenceEquals(skillAim, _player.Aim))
                    {
                        skillAim.SetAimEnabled(true);
                        skillAim.SetAimDirection(Vector2.left);
                        skillAim.SetAimEnabled(false);
                    }
                    bool stillLatched = true;
                    bool directionHeld = true;
                    for (int f = 0; f < 4; f++)
                    {
                        skillCtrl.TickCast(Time.deltaTime);
                        yield return null;
                        if (!skillCtrl.HasLatchedDashDirection)
                        {
                            stillLatched = false;
                            break;
                        }

                        directionHeld &= Vector2.Dot(skillCtrl.LatchedDashDirection, Vector2.right) > 0.9f;
                    }

                    Check("e.dash.lockHoldsAfterCrossing",
                        stillLatched && directionHeld && Vector2.Dot(skillCtrl.LatchedDashDirection, Vector2.right) > 0.9f,
                        "stillLatched=" + stillLatched + " latched=" + skillCtrl.LatchedDashDirection
                        + " dashing=" + _player.Motor.IsSkillDashing + " held=" + directionHeld);

                    // 收尾：等施法结束，方向锁存必须清空，避免影响后续用例。
                    float clearWait = 0f;
                    while ((skillCtrl.IsCasting || skillCtrl.HasLatchedDashDirection) && clearWait < 5f)
                    {
                        skillCtrl.TickCast(Time.deltaTime);
                        clearWait += Time.deltaTime;
                        yield return null;
                    }

                    Check("e.dash.latchCleared", !skillCtrl.HasLatchedDashDirection,
                        "casting=" + skillCtrl.IsCasting + " latched=" + skillCtrl.HasLatchedDashDirection);
                    _player.Aim.SetAimDirection(Vector2.right);
                }
                else
                {
                    Check("e.dash.begin", false, "E 技能未装配或仍在冷却，TryBeginCast 返回 false");
                }

                SetPrivate(_player.Aim, "readMouseEveryFrame", aimReadMouse);
                _player.Aim.SetAimEnabled(true);
                _player.Aim.SetAimDirection(Vector2.right);
                if (skillAim != null && !ReferenceEquals(skillAim, _player.Aim))
                {
                    SetPrivate(skillAim, "readMouseEveryFrame", skillAimReadMouse);
                    skillAim.SetAimEnabled(true);
                    skillAim.SetAimDirection(Vector2.right);
                }

                _player.enabled = playerWasEnabled;
            }
            else
            {
                Check("e.dash.skip", false, "缺少 PlayerSkillController / AimController / PlayerMotor");
            }

            // ————————————————————————————————————————————————————————————————
            // 阶段二新增：全屏三栏背包 / 三栏搜刮 / u4·u5 页签切换 / HUD 双轴实时条 / 九宫格
            // ————————————————————————————————————————————————————————————————
            SetPlayerAt(new Vector3(0f, 14f, 0f));
            _coord.CloseAll();
            yield return new WaitForSecondsRealtime(0.3f);

            var invPanel = _coord.InventoryPanel;
            var invRoot = invPanel != null ? invPanel.transform : null;
            var colU1 = invRoot != null ? invRoot.Find("LeftColumn") as RectTransform : null;
            var colU2 = invRoot != null ? invRoot.Find("QuickColumn") as RectTransform : null;
            var colU3 = invRoot != null ? invRoot.Find("BackpackColumn") as RectTransform : null;
            Check("ui.inv.threeColumns", colU1 != null && colU2 != null && colU3 != null
                && Vector2.Distance(colU1.sizeDelta, new Vector2(680f, 870f)) < 1f
                && Vector2.Distance(colU2.sizeDelta, new Vector2(162f, 870f)) < 1f
                && Vector2.Distance(colU3.sizeDelta, new Vector2(691f, 870f)) < 1f
                && Vector2.Distance(colU1.anchoredPosition, new Vector2(-440f, 0f)) < 1f
                && Vector2.Distance(colU2.anchoredPosition, Vector2.zero) < 1f
                && Vector2.Distance(colU3.anchoredPosition, new Vector2(445.5f, 0f)) < 1f,
                "u1=" + (colU1 != null ? colU1.sizeDelta + "@" + colU1.anchoredPosition : "null")
                + " u2=" + (colU2 != null ? colU2.sizeDelta + "@" + colU2.anchoredPosition : "null")
                + " u3=" + (colU3 != null ? colU3.sizeDelta + "@" + colU3.anchoredPosition : "null"));

            var invPortrait = invPanel != null ? F<Image>(invPanel, "portraitImage") : null;
            var invSanityStat = invPanel != null ? F<TextMeshProUGUI>(invPanel, "sanityStatText") : null;
            var invCorruptionStat = invPanel != null ? F<TextMeshProUGUI>(invPanel, "corruptionStatText") : null;
            var invSanityFill = invPanel != null ? F<Image>(invPanel, "sanityStatFill") : null;
            var invCorruptionFill = invPanel != null ? F<Image>(invPanel, "corruptionStatFill") : null;
            var invAxes = FindScene<RunAxesController>();

            // u1 左栏常驻 6 项基础属性行（生命 / 攻击 / 移速 / 技能冷却 / 防御 / 负重）。
            string[] u1Titles = { ConfigUITexts.Character.StatTitleHp, ConfigUITexts.Character.StatTitleAttack, ConfigUITexts.Character.StatKindMoveSpeed, ConfigUITexts.Character.StatKindSkillCooldown, ConfigUITexts.Character.StatKindDefense, ConfigUITexts.Character.StatTitleWeight };
            bool u1RowsOk = true;
            string u1Dump = "";
            for (int i = 0; i < u1Titles.Length; i++)
            {
                RectTransform rowRect = colU1 != null ? FindDeep(colU1, "StatRow" + (i + 1)) : null;
                CharacterPanelRow row = rowRect != null ? rowRect.GetComponent<CharacterPanelRow>() : null;
                string rowTitle = row != null ? row.Title : null;
                bool ok = row != null && !string.IsNullOrEmpty(rowTitle) && rowTitle.Contains(u1Titles[i]);
                u1RowsOk &= ok;
                u1Dump += (i > 0 ? " | " : "") + u1Titles[i] + "=" + (rowTitle ?? "null")
                    + (row != null && !string.IsNullOrEmpty(row.Badge) ? ":" + row.Badge : "");
            }

            Check("ui.inv.leftColumn", invPortrait != null && u1RowsOk
                && invSanityStat != null && invSanityStat.text.Contains(ConfigUITexts.Hud.SanityFormat.Split(' ')[0]) && !invSanityStat.text.Contains("占位")
                && invCorruptionStat != null && invCorruptionStat.text.Contains(ConfigUITexts.Hud.CorruptionFormat.Split(' ')[0]) && !invCorruptionStat.text.Contains("占位"),
                "portrait=" + (invPortrait != null) + " rows=" + u1Dump);

            // Phase 2.4：背包左栏双轴已接 RunAxesController，不再是固定比例占位条。
            float invExpectedSanity = invAxes != null ? Mathf.Clamp01(invAxes.Sanity / (float)RunAxesController.AxisMax) : -1f;
            float invExpectedCorruption = invAxes != null ? Mathf.Clamp01(invAxes.Corruption / (float)RunAxesController.AxisMax) : -1f;
            Check("ui.inv.placeholderBars", invSanityFill != null && invSanityFill.type == Image.Type.Filled
                && invSanityFill.fillMethod == Image.FillMethod.Horizontal
                && invCorruptionFill != null && invCorruptionFill.type == Image.Type.Filled
                && invCorruptionFill.fillMethod == Image.FillMethod.Horizontal
                && (invAxes == null || (Mathf.Abs(invSanityFill.fillAmount - invExpectedSanity) < 0.02f
                    && Mathf.Abs(invCorruptionFill.fillAmount - invExpectedCorruption) < 0.02f)),
                "sanity=" + (invSanityFill != null ? invSanityFill.fillAmount : -1f)
                + " corruption=" + (invCorruptionFill != null ? invCorruptionFill.fillAmount : -1f)
                + " axes=" + (invAxes != null ? invAxes.Sanity + "/" + invAxes.Corruption : "null"));

            var invQuickContainer = invPanel != null && invPanel.Grid != null ? F<RectTransform>(invPanel.Grid, "quickSlotContainer") : null;
            var invReserved2 = FindDeep(invRoot, "QuickSlotReserved2");
            Check("ui.inv.quickSlotReserved", invQuickContainer != null && invReserved2 != null
                && !invReserved2.gameObject.activeSelf
                && invQuickContainer.parent != null && invQuickContainer.parent.name == "QuickSlotColumn",
                "container=" + (invQuickContainer != null ? invQuickContainer.name : "null")
                + " parent=" + (invQuickContainer != null && invQuickContainer.parent != null ? invQuickContainer.parent.name : "null")
                + " reserved=" + (invReserved2 != null) + " active=" + (invReserved2 != null && invReserved2.gameObject.activeSelf));

            // 安全格竖向两格：容器约束 1 列 + 纵向排布，两格同 x、y 分离。
            var invSafeContainer = FindDeep(invRoot, "SafePocketContainer");
            var invSafeLayout = invSafeContainer != null ? invSafeContainer.GetComponent<GridLayoutGroup>() : null;
            var invSafeSlot0 = invSafeContainer != null && invSafeContainer.childCount > 0 ? invSafeContainer.GetChild(0) as RectTransform : null;
            var invSafeSlot1 = invSafeContainer != null && invSafeContainer.childCount > 1 ? invSafeContainer.GetChild(1) as RectTransform : null;
            bool safeVertical = invSafeLayout != null
                && invSafeLayout.constraint == GridLayoutGroup.Constraint.FixedColumnCount
                && invSafeLayout.constraintCount == 1
                && invSafeLayout.startAxis == GridLayoutGroup.Axis.Vertical
                && invSafeSlot0 != null && invSafeSlot1 != null
                && Mathf.Abs(invSafeSlot0.anchoredPosition.x - invSafeSlot1.anchoredPosition.x) < 1f
                && Mathf.Abs(invSafeSlot0.anchoredPosition.y - invSafeSlot1.anchoredPosition.y) >= 40f;
            Check("ui.inv.safePocketVertical", safeVertical,
                invSafeLayout == null ? "no SafePocketContainer/GridLayoutGroup"
                : "cols=" + invSafeLayout.constraintCount + " axis=" + invSafeLayout.startAxis
                + " s0=" + (invSafeSlot0 != null ? invSafeSlot0.anchoredPosition.ToString() : "null")
                + " s1=" + (invSafeSlot1 != null ? invSafeSlot1.anchoredPosition.ToString() : "null"));

            var invSlotContainer = FindDeep(invRoot, "SlotContainer");
            var invLayout = invSlotContainer != null ? invSlotContainer.GetComponent<GridLayoutGroup>() : null;
            Check("ui.inv.grid3col", invLayout != null
                && invLayout.constraint == GridLayoutGroup.Constraint.FixedColumnCount
                && invLayout.constraintCount == 3 && invLayout.cellSize.x >= 100f,
                invLayout == null ? "no grid layout" : "cols=" + invLayout.constraintCount + " cell=" + invLayout.cellSize);

            var tabRail = invPanel != null ? invPanel.TabRail : null;
            // M3：三页签并列（背包 / 技能树 / 角色详情）。角色详情页是原先独立弹窗合并进来的内容视图。
            Check("ui.inv.tabs", tabRail != null && tabRail.BackpackButton != null && tabRail.SkillTreeButton != null
                && tabRail.CharacterButton != null
                && tabRail.BackpackLabel == ConfigUITexts.Inventory.TabBackpack && tabRail.SkillTreeLabel == ConfigUITexts.Inventory.TabSkilltree
                && tabRail.CharacterLabel == ConfigUITexts.Inventory.TabCharacter,
                "rail=" + (tabRail != null) + " backpack=" + (tabRail != null ? tabRail.BackpackLabel : "null")
                + " skill=" + (tabRail != null ? tabRail.SkillTreeLabel : "null")
                + " character=" + (tabRail != null ? tabRail.CharacterLabel : "null"));

            var invBackpackPage = invPanel != null ? invPanel.BackpackPage : null;
            var invSkillPage = invPanel != null ? invPanel.SkillTreePage : null;
            Check("ui.inv.tabDefault", invPanel != null && invPanel.ActiveTab == InventoryTab.Backpack
                && invBackpackPage != null && invBackpackPage.activeSelf
                && invSkillPage != null && !invSkillPage.gameObject.activeSelf,
                "tab=" + (invPanel != null ? invPanel.ActiveTab.ToString() : "null")
                + " bag=" + (invBackpackPage != null && invBackpackPage.activeSelf)
                + " skill=" + (invSkillPage != null && invSkillPage.gameObject.activeSelf));

            _coord.OpenInventory();
            yield return new WaitForSecondsRealtime(0.1f);
            var invRect = invPanel != null ? invPanel.transform as RectTransform : null;
            var invBg = invPanel != null ? invPanel.GetComponent<Image>() : null;
            Check("ui.inv.fullscreen", invPanel != null && invPanel.IsOpen && invRect != null && invBg != null
                && Vector2.Distance(invRect.anchorMin, Vector2.zero) < 0.01f
                && Vector2.Distance(invRect.anchorMax, Vector2.one) < 0.01f
                && invBg.color.a > 0.4f,
                "open=" + (invPanel != null && invPanel.IsOpen)
                + " anchor=" + (invRect != null ? invRect.anchorMin + "/" + invRect.anchorMax : "null")
                + " alpha=" + (invBg != null ? invBg.color.a : -1f));

            if (tabRail != null && tabRail.SkillTreeButton != null) tabRail.SkillTreeButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.1f);
            var invTitle = invPanel != null ? F<TextMeshProUGUI>(invPanel, "titleText") : null;
            Check("ui.inv.tabSwitchSkill", invPanel != null && invPanel.ActiveTab == InventoryTab.SkillTree
                && invSkillPage != null && invSkillPage.gameObject.activeSelf
                && invBackpackPage != null && !invBackpackPage.activeSelf
                && invTitle != null && invTitle.text.Contains("技能树"),
                "tab=" + (invPanel != null ? invPanel.ActiveTab.ToString() : "null")
                + " title=" + (invTitle != null ? invTitle.text : "null"));

            // 中栏 u2 只在「背包」页签显示：切到技能树 / 角色详情时必须隐藏，避免遮挡加宽后的页面。
            Check("ui.inv.u2HiddenOnSkillTree", colU2 != null && !colU2.gameObject.activeSelf,
                "u2Active=" + (colU2 != null && colU2.gameObject.activeSelf));

            // 技能树页 P1-A 几何：1172×870 @ x=205，左缘贴折叠后的左栏右缘（−381），右缘对齐 u3 右缘（791）。
            var invTreePageRect = invSkillPage != null ? invSkillPage.transform as RectTransform : null;
            bool treeAligned = invTreePageRect != null && colU1 != null && colU3 != null
                && Mathf.Abs(invTreePageRect.sizeDelta.x - 1172f) < 1f
                && Mathf.Abs(invTreePageRect.sizeDelta.y - 870f) < 1f
                && Mathf.Abs(invTreePageRect.anchoredPosition.x - 205f) < 1f
                && Mathf.Abs((invTreePageRect.anchoredPosition.x - invTreePageRect.sizeDelta.x * 0.5f)
                    - (colU1.anchoredPosition.x + colU1.sizeDelta.x * 0.5f)) < 1f
                && Mathf.Abs((invTreePageRect.anchoredPosition.x + invTreePageRect.sizeDelta.x * 0.5f)
                    - (colU3.anchoredPosition.x + colU3.sizeDelta.x * 0.5f)) < 1f
                && Mathf.Abs(colU1.sizeDelta.x - 280f) < 1f;
            Check("ui.inv.skillTreeAligned", treeAligned,
                invTreePageRect == null ? "no tree page"
                : "rect=" + invTreePageRect.sizeDelta + "@" + invTreePageRect.anchoredPosition
                + " u1=" + (colU1 != null ? colU1.sizeDelta + "@" + colU1.anchoredPosition : "null"));

            // 12. 真技能树（M5 重制）：20 节点 / 26 条前置派生连线 / 三系分支 / 可拖动画布 / 平行双交点门禁。
            //     旧断言（6 节点占位页、18 节点 3 职业、选中祖先链高亮）已随 Wave 1-B 改版失效，此处整段重写。
            var m5PageRect = invSkillPage != null ? invSkillPage.transform as RectTransform : null;
            var m5Content = F<RectTransform>(invSkillPage, "canvasContent");
            RectTransform m5Viewport = m5Content != null ? m5Content.parent as RectTransform : null;
            var m5Mask = m5Viewport != null ? m5Viewport.GetComponent<RectMask2D>() : null;
            int m5ArrayButtons = invSkillPage != null ? ArraySize(invSkillPage, "nodeButtons") : -1;
            int m5ArrayLabels = invSkillPage != null ? ArraySize(invSkillPage, "nodeLabels") : -1;
            int m5ArrayStates = invSkillPage != null ? ArraySize(invSkillPage, "nodeStateLabels") : -1;
            int m5ArrayLinks = invSkillPage != null ? ArraySize(invSkillPage, "nodeLinkGroups") : -1;
            int m5ArrayEdges = invSkillPage != null ? ArraySize(invSkillPage, "edgeImages") : -1;
            bool m5Structure = invSkillPage != null
                && invSkillPage.NodeCount == 20
                && invSkillPage.TotalNodeCount == SkillTreeCatalog.NodeCount
                && !invSkillPage.UsesProfessionLayout
                && invSkillPage.ProfessionCount == 0
                && invSkillPage.ActiveProfessionName == "全部分支"
                && invSkillPage.ActiveProfessionIndex == 0
                && invSkillPage.GetProfessionTab(0) == null
                && m5ArrayButtons == 20 && m5ArrayLabels == 20 && m5ArrayStates == 20
                && m5ArrayLinks == 26 && m5ArrayEdges == 26
                && m5Content != null && m5Viewport != null && m5Mask != null
                && Mathf.Abs(m5Content.rect.width - 1660f) < 1f && Mathf.Abs(m5Content.rect.height - 1056f) < 1f
                && Mathf.Abs(m5Viewport.rect.width - 1132f) < 1f && Mathf.Abs(m5Viewport.rect.height - 520f) < 1f
                && Mathf.Abs(m5Viewport.anchoredPosition.y - 66f) < 1f
                && invSkillPage.AddPointButton != null
                && invSkillPage.PointsLabel.Contains(UIText.Format(ConfigUITexts.SkillTree.PointsFormat, string.Empty))
                && invSkillPage.NoticeLabel.Contains(ConfigUITexts.SkillTree.StatePlaceholder);
            Check("ui.inv.skillTree.structure", m5Structure,
                "page=" + (invSkillPage != null) + " nodes=" + (invSkillPage != null ? invSkillPage.NodeCount : -1)
                + " total=" + (invSkillPage != null ? invSkillPage.TotalNodeCount : -1)
                + " professions=" + (invSkillPage != null ? invSkillPage.ProfessionCount : -1)
                + " arrays=" + m5ArrayButtons + "/" + m5ArrayLabels + "/" + m5ArrayStates + "/" + m5ArrayLinks + "/" + m5ArrayEdges
                + " content=" + (m5Content != null ? m5Content.rect.size.ToString() : "null")
                + " viewport=" + (m5Viewport != null ? m5Viewport.rect.size.ToString() : "null")
                + " mask=" + (m5Mask != null)
                + " pointsLabel=" + (invSkillPage != null ? invSkillPage.PointsLabel : "null"));

            // 12.0.1 版面回归：节点必须落在内容区坐标系（左上角原点）内，且重置视图后根节点位于视口内。
            //        （Wave 2 曾因节点用中心锚点导致整棵树被平移出视口，此断言用于防止回归。）
            float m5MaxNodeOffset = -1f;
            int m5NodeRectCount = 0;
            bool m5RootInView = false;
            Transform m5NodesRoot = m5Content != null ? m5Content.Find("NodesRoot") : null;
            if (m5NodesRoot != null)
            {
                int m5NodeRects = Mathf.Min(SkillTreeCatalog.NodeCount, m5NodesRoot.childCount);
                for (int i = 0; i < m5NodeRects; i++)
                {
                    RectTransform nodeRect = m5NodesRoot.GetChild(i) as RectTransform;
                    SkillTreeNodeDefinition nodeDef = SkillTreePlaceholderUI.GetCatalogNode(i);
                    if (nodeRect == null || nodeDef == null) { continue; }
                    m5NodeRectCount++;
                    Vector2 expected = SkillTreePlaceholderUI.GetContentPosition(nodeDef);
                    m5MaxNodeOffset = Mathf.Max(m5MaxNodeOffset, Vector2.Distance(nodeRect.anchoredPosition, expected));
                }
            }
            if (invSkillPage != null) { invSkillPage.ResetCanvasView(); }
            if (m5NodesRoot != null && m5Viewport != null && m5NodesRoot.childCount > 0)
            {
                RectTransform rootRect = m5NodesRoot.GetChild(0) as RectTransform;
                if (rootRect != null)
                {
                    Vector2 rootLocal = m5Viewport.InverseTransformPoint(rootRect.TransformPoint(rootRect.rect.center));
                    m5RootInView = m5Viewport.rect.Contains(rootLocal);
                }
            }
            bool m5Layout = m5NodeRectCount == SkillTreeCatalog.NodeCount && m5MaxNodeOffset >= 0f && m5MaxNodeOffset < 0.5f && m5RootInView;
            Check("ui.inv.skillTree.layout", m5Layout,
                "nodeRects=" + m5NodeRectCount + " maxOffset=" + m5MaxNodeOffset.ToString("0.000")
                + " rootInView=" + m5RootInView);

            // 12.1 技能树服务基线：先记录当前进度，再重置为「仅根节点 + 0 经验」，让后续断言可重复。
            //      （SkillTreePlaceholderUI.OnEnable 会用存档槽初始化服务，直接断言会随机成功/失败。）
            PlayerSkillTreeService m5Tree = PlayerSkillTreeService.Active;
            if (m5Tree == null && _player != null && _player.Skills != null)
            {
                m5Tree = PlayerSkillTreeService.EnsureFor(_player.Skills);
            }
            List<string> m5SavedNodes = new List<string>();
            int m5SavedExp = 0;
            string m5SavedMercenary = string.Empty;
            bool m5HadService = m5Tree != null && m5Tree.IsInitialized;
            if (m5HadService)
            {
                m5SavedMercenary = m5Tree.MercenaryId;
                m5Tree.ExportState(out m5SavedNodes, out m5SavedExp);
            }
            SkillDefinitionSO m5OriginalQ = _player != null && _player.Skills != null
                ? _player.Skills.GetSlotDefinition(PlayerSkillController.SlotQ) : null;
            SkillDefinitionSO m5OriginalE = _player != null && _player.Skills != null
                ? _player.Skills.GetSlotDefinition(PlayerSkillController.SlotE) : null;
            int m5OriginalHp = _player != null && _player.Health != null ? _player.Health.CurrentHp : -1;
            bool m5Baseline = false;
            if (m5Tree != null)
            {
                m5Tree.Initialize("probe_m5_wave2", new string[0], 0);
                m5Baseline = m5Tree.IsInitialized && m5Tree.UnlockedCount == 1
                    && m5Tree.AvailablePoints == 0 && m5Tree.SkillKillExp == 0;
            }
            if (invSkillPage != null) invSkillPage.RefreshAll();
            Check("ui.inv.skillTree.baseline", m5Baseline,
                "service=" + (m5Tree != null) + " hadSave=" + m5HadService
                + " unlocked=" + (m5Tree != null ? m5Tree.UnlockedCount : -1)
                + " points=" + (m5Tree != null ? m5Tree.AvailablePoints : -1)
                + " exp=" + (m5Tree != null ? m5Tree.SkillKillExp : -1));

            var m5TreeSo = invSkillPage != null ? new SerializedObject(invSkillPage) : null;
            var m5StateProp = m5TreeSo != null ? m5TreeSo.FindProperty("nodeStateLabels") : null;
            var m5EdgeProp = m5TreeSo != null ? m5TreeSo.FindProperty("edgeImages") : null;
            int m5RootIdx = SkillTreePlaceholderUI.IndexOfNode(SkillTreeCatalog.RootNodeId);
            int m5PlaceholderIdx = SkillTreePlaceholderUI.IndexOfNode("u42");
            int m5HeavyIdx = SkillTreePlaceholderUI.IndexOfNode("u10");
            int m5FencingIdx = SkillTreePlaceholderUI.IndexOfNode("u3");
            string m5RootLabel = NodeStateLabel(m5StateProp, m5RootIdx);
            string m5PlaceholderLabel = NodeStateLabel(m5StateProp, m5PlaceholderIdx);
            string m5FencingBaselineLabel = NodeStateLabel(m5StateProp, m5FencingIdx);
            string m5HeavyBaselineLabel = NodeStateLabel(m5StateProp, m5HeavyIdx);
            string m5HeavyReasonBaseline = string.Empty;
            bool m5HeavyBlockedBaseline = m5Tree != null && !m5Tree.CanUnlock("u10", out m5HeavyReasonBaseline)
                && m5HeavyReasonBaseline.Contains("前置未解锁") && m5HeavyReasonBaseline.Contains("u3") && m5HeavyReasonBaseline.Contains("剑术精通");
            bool m5StateStyle = m5RootLabel == ConfigUITexts.SkillTree.Core && m5PlaceholderLabel == ConfigUITexts.SkillTree.StateComingSoon
                && m5HeavyBaselineLabel == ConfigUITexts.SkillTree.StatePrereqUnsatisfied
                && ColorNear(EdgeColorAt(m5EdgeProp, "u0", "u1"), SkillTreePlaceholderUI.EdgeLockedColor)
                && ColorNear(EdgeColorAt(m5EdgeProp, "u3", "u10"), SkillTreePlaceholderUI.EdgeLockedColor)
                && ColorNear(EdgeColorAt(m5EdgeProp, "u40", "u42"), SkillTreePlaceholderUI.EdgePlaceholderColor);
            Check("ui.inv.skillTree.states", m5StateStyle && m5HeavyBlockedBaseline && m5FencingBaselineLabel == ConfigUITexts.SkillTree.StatePrereqUnsatisfied,
                "labels=" + m5RootLabel + "/" + m5PlaceholderLabel + "/" + m5FencingBaselineLabel + "/" + m5HeavyBaselineLabel
                + " heavyReason=" + m5HeavyReasonBaseline);

            // 12.2 详情面板与真树数据同源：节点名 / 类型标签 / 效果 / 前置 / 分支均来自 SkillTreeCatalog。
            if (invSkillPage != null) invSkillPage.SelectNodeById("u10");
            bool m5DetailHeavy = invSkillPage != null
                && invSkillPage.CurrentNodeId == "u10"
                && invSkillPage.CurrentNodeName == "破阵重斩"
                && invSkillPage.CurrentNodeTypeLabel == ConfigUITexts.SkillTree.TypeSkillUnlock
                && invSkillPage.CurrentNodeEffect.Length > 0
                && invSkillPage.CurrentNodeDescription.Contains("解锁技能")
                && invSkillPage.CurrentNodePrerequisiteLabel.Contains("剑术精通")
                && invSkillPage.CurrentNodeProfessionName == ConfigUITexts.SkillTree.BranchSword;
            string m5DetailHeavyText = invSkillPage == null ? "null"
                : "name=" + invSkillPage.CurrentNodeName + " type=" + invSkillPage.CurrentNodeTypeLabel
                + " branch=" + invSkillPage.CurrentNodeProfessionName
                + " prereq=" + (invSkillPage.CurrentNodePrerequisiteLabel ?? string.Empty).Replace("\n", " / ");
            if (invSkillPage != null) invSkillPage.SelectNodeById("u42");
            bool m5DetailPlaceholder = invSkillPage != null && invSkillPage.CurrentNodeTypeLabel == ConfigUITexts.SkillTree.StatePlaceholderBracket
                && invSkillPage.CurrentNodePrerequisiteLabel.Contains("格挡精熟")
                && invSkillPage.CurrentNodeProfessionName == ConfigUITexts.SkillTree.BranchShield;
            if (invSkillPage != null) invSkillPage.SelectNodeById(SkillTreeCatalog.RootNodeId);
            bool m5DetailRoot = invSkillPage != null && invSkillPage.CurrentNodeTypeLabel == ConfigUITexts.SkillTree.TypeRoot
                && invSkillPage.CurrentNodePrerequisiteLabel.Contains("无（起始节点）");
            Check("ui.inv.skillTree.detail", m5DetailHeavy && m5DetailPlaceholder && m5DetailRoot,
                m5DetailHeavyText + " | placeholder=" + m5DetailPlaceholder + " root=" + m5DetailRoot);

            // 12.3 可拖动画布：左键拖动平移、越界夹紧、重置视图复位（RectMask2D 视口 + 1660x1056 内容）。
            bool m5DragOk = false;
            string m5DragDetail = "no canvas";
            if (invSkillPage != null && m5Content != null && m5Viewport != null && EventSystem.current != null)
            {
                invSkillPage.ResetCanvasView();
                Vector2 m5DragStart = m5Content.anchoredPosition;
                Canvas m5DragCanvas = m5Viewport.GetComponentInParent<Canvas>();
                Camera m5DragCamera = m5DragCanvas != null && m5DragCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? m5DragCanvas.worldCamera : null;
                Vector2 m5ScreenCenter = RectTransformUtility.WorldToScreenPoint(
                    m5DragCamera, m5Viewport.TransformPoint(m5Viewport.rect.center));
                var m5DragEvent = new PointerEventData(EventSystem.current) { position = m5ScreenCenter };
                invSkillPage.OnBeginDrag(m5DragEvent);
                m5DragEvent.position = m5ScreenCenter + new Vector2(2400f, 2400f);
                invSkillPage.OnDrag(m5DragEvent);
                invSkillPage.OnEndDrag(m5DragEvent);
                Vector2 m5DragMax = m5Content.anchoredPosition;
                m5DragEvent.position = m5ScreenCenter;
                invSkillPage.OnBeginDrag(m5DragEvent);
                m5DragEvent.position = m5ScreenCenter - new Vector2(2400f, 2400f);
                invSkillPage.OnDrag(m5DragEvent);
                invSkillPage.OnEndDrag(m5DragEvent);
                Vector2 m5DragMin = m5Content.anchoredPosition;
                invSkillPage.ResetCanvasView();
                Vector2 m5DragReset = m5Content.anchoredPosition;
                // M5：内容整体按 CanvasZoom=0.68 缩放（1660*0.68=1128.8 < 视口 1132），
                // 横向只剩 1.6px 居中余量，纵向有效高度 718.08 → 最大下移 198.08。
                float m5Zoom = SkillTreePlaceholderUI.CanvasZoom;
                Vector2 m5ScaledContent = SkillTreePlaceholderUI.ScaledCanvasContentSize;
                float m5ClampMinX = (m5Viewport.rect.width - m5ScaledContent.x) * 0.5f;
                float m5ClampMaxY = Mathf.Max(0f, m5ScaledContent.y - m5Viewport.rect.height);
                m5DragOk = Mathf.Abs(m5DragMax.x - m5ClampMinX) < 2f && Mathf.Abs(m5DragMax.y - m5ClampMaxY) < 2f
                    && Mathf.Abs(m5DragMin.x - m5ClampMinX) < 2f && Mathf.Abs(m5DragMin.y) < 2f
                    && Mathf.Abs(m5DragReset.x - m5DragStart.x) < 2f && Mathf.Abs(m5DragReset.y - m5DragStart.y) < 2f
                    && Vector2.Distance(m5DragStart, m5DragMin) > 1f;
                m5DragDetail = "start=" + m5DragStart + " max=" + m5DragMax + " min=" + m5DragMin
                    + " reset=" + m5DragReset + " zoom=" + m5Zoom + " clampX=" + m5ClampMinX + " clampY=0.." + m5ClampMaxY;
            }
            Check("ui.inv.skillTree.drag", m5DragOk, m5DragDetail);

            // 12.4 击杀给点：真敌人死亡走 EnemyDeath.OnDied → AddKillProgress(15)，两次即 30 经验 = 1 技能点。
            //      找不到敌人预制体或击杀未接线时用 AddKillProgress 兜底补足，保证后续链路仍可验证（detail 会标注）。
            int m5ExpBeforeKills = m5Tree != null ? m5Tree.SkillKillExp : -1;
            int m5RealKills = 0;
            if (enemyPrefab != null && _player != null)
            {
                for (int m5KillIndex = 0; m5KillIndex < 2; m5KillIndex++)
                {
                    GameObject m5KillEnemy = PrefabUtility.InstantiatePrefab(enemyPrefab) as GameObject;
                    if (m5KillEnemy == null) continue;
                    m5KillEnemy.transform.position = _player.transform.position + new Vector3(3f + m5KillIndex, 0f, 0f);
                    Health m5KillHealth = m5KillEnemy.GetComponentInChildren<Health>(true);
                    if (m5KillHealth != null && m5KillHealth.CurrentHp > 0)
                    {
                        m5KillHealth.Kill(DeathCause.HpZero);
                        m5RealKills++;
                    }
                    UnityEngine.Object.Destroy(m5KillEnemy);
                }
            }
            yield return null;
            int m5ExpAfterKills = m5Tree != null ? m5Tree.SkillKillExp : -1;
            int m5ExpGained = m5ExpAfterKills - m5ExpBeforeKills;
            bool m5KillTopUp = false;
            if (m5Tree != null && m5ExpGained < 30)
            {
                m5Tree.AddKillProgress(30 - m5ExpGained);
                m5KillTopUp = true;
                m5ExpGained = 30;
            }
            if (invSkillPage != null) invSkillPage.RefreshAll();
            bool m5KillPoints = m5Tree != null && m5ExpGained == 30 && m5Tree.AvailablePoints == 1
                && (m5RealKills == 0 || m5ExpAfterKills - m5ExpBeforeKills == m5RealKills * SkillTreeCatalog.KillExpPerKill);
            Check("ui.inv.skillTree.killPoints", m5KillPoints,
                "realKills=" + m5RealKills + " expBefore=" + m5ExpBeforeKills + " expAfter=" + m5ExpAfterKills
                + " gained=" + m5ExpGained + " points=" + (m5Tree != null ? m5Tree.AvailablePoints : -1)
                + " expNext=" + (m5Tree != null ? m5Tree.ExpToNextPoint : -1)
                + (m5KillTopUp ? " (topUp)" : string.Empty));

            // 12.5 光切门禁：u9 只需要 u10 破阵重斩 + u4 圣光启迪（平行双交点，u11 不再是前置）。
            string m5LightCutReason = string.Empty;
            bool m5LightCutBlocked = m5Tree != null && !m5Tree.CanUnlock("u9", out m5LightCutReason)
                && m5LightCutReason.Contains("前置未解锁")
                && m5LightCutReason.Contains("u10") && m5LightCutReason.Contains("破阵重斩")
                && m5LightCutReason.Contains("u4") && m5LightCutReason.Contains("圣光启迪")
                && !m5LightCutReason.Contains("u11") && !m5LightCutReason.Contains("剑势连携");
            Check("ui.inv.skillTree.gate.lightCut", m5LightCutBlocked, "reason=" + m5LightCutReason);

            // 12.6 加点链路：u3 剑术精通 → u10 破阵重斩 → u4 圣光启迪 → u21 圣疗术 → u8 疾风步法 → u11 剑势连携 → u9 光切。
            //      经验口径：30 经验 = 1 点；累计 300 经验 = 10 点；链上 7 个节点各 1 点，共用 7 点，余 3 点。
            //      u9 在 u4 解锁后即应满足门禁（u11 不是前置），此处额外记录「未解锁 u11 时已 ready」。
            var m5Aggregator = PlayerStatAggregator.Active;
            if (m5Aggregator == null) m5Aggregator = FindScene<PlayerStatAggregator>();
            int m5AggBonusBeforeHoly = m5Aggregator != null ? m5Aggregator.AppliedMaxHpBonus : 0;
            int m5MaxHpBeforeHoly = _player != null && _player.Health != null ? _player.Health.MaxHp : 0;
            bool m5UnlockFencing = m5Tree != null && m5Tree.TryUnlock("u3");
            if (m5Tree != null) m5Tree.AddKillProgress(150);
            bool m5UnlockHeavy = m5Tree != null && m5Tree.TryUnlock("u10");
            bool m5UnlockHoly = m5Tree != null && m5Tree.TryUnlock("u4");
            int m5AggBonusAfterHoly = m5Aggregator != null ? m5Aggregator.AppliedMaxHpBonus : 0;
            int m5MaxHpAfterHoly = _player != null && _player.Health != null ? _player.Health.MaxHp : 0;
            bool m5LightCutReadyWithoutFlow = m5Tree != null && m5Tree.CanUnlock("u9");
            bool m5UnlockSaintHeal = m5Tree != null && m5Tree.TryUnlock("u21");
            if (m5Tree != null) m5Tree.AddKillProgress(120);
            bool m5UnlockAgile = m5Tree != null && m5Tree.TryUnlock("u8");
            bool m5UnlockFencingFlow = m5Tree != null && m5Tree.TryUnlock("u11");
            // u11 解锁后再确认光切门禁仍放行，并真实加点。
            bool m5LightCutReady = m5Tree != null && m5Tree.CanUnlock("u9");
            bool m5UnlockLightCut = m5Tree != null && m5Tree.TryUnlock("u9");
            if (invSkillPage != null) invSkillPage.RefreshAll();
            bool m5UnlockChain = m5UnlockFencing && m5UnlockHeavy && m5UnlockHoly && m5UnlockSaintHeal
                && m5UnlockAgile && m5UnlockFencingFlow && m5LightCutReadyWithoutFlow && m5LightCutReady && m5UnlockLightCut
                && m5Tree.UnlockedCount == 8
                && m5Tree.AvailablePoints == 3
                && m5Tree.SpentPoints == 7
                && m5Tree.IsSkillUnlocked("skill_sword_heavyatk")
                && m5Tree.IsSkillUnlocked("skill_holy_saintheal")
                && m5Tree.IsSkillUnlocked("skill_e_lightcut")
                && !m5Tree.IsSkillUnlocked("skill_q_holyslash");
            string m5UnlockChainDetail = "u3=" + m5UnlockFencing + " u10=" + m5UnlockHeavy + " u4=" + m5UnlockHoly
                + " u21=" + m5UnlockSaintHeal + " u8=" + m5UnlockAgile + " u11=" + m5UnlockFencingFlow
                + " u9readyNoFlow=" + m5LightCutReadyWithoutFlow + " u9ready=" + m5LightCutReady
                + " u9=" + m5UnlockLightCut + " unlocked=" + (m5Tree != null ? m5Tree.UnlockedCount : -1)
                + " spent=" + (m5Tree != null ? m5Tree.SpentPoints : -1)
                + " points=" + (m5Tree != null ? m5Tree.AvailablePoints : -1)
                + " exp=" + (m5Tree != null ? m5Tree.SkillKillExp : -1);
            Check("ui.inv.skillTree.unlockChain", m5UnlockChain, m5UnlockChainDetail);

            // 12.7 圣光斩门禁：u23 还差 u19 坚毅体魄（u10 / u9 已解锁时前置文案必须点名 u19）。
            string m5HolySlashReason = string.Empty;
            bool m5HolySlashBlocked = m5Tree != null && !m5Tree.CanUnlock("u23", out m5HolySlashReason)
                && m5HolySlashReason.Contains("前置未解锁") && m5HolySlashReason.Contains("u19")
                && m5HolySlashReason.Contains("坚毅体魄");
            Check("ui.inv.skillTree.gate.holySlash", m5HolySlashBlocked, "reason=" + m5HolySlashReason);

            // 12.7.1 平行双交点结构：u9 只依赖 {u10,u4}，u23 只依赖 {u10,u19}，两者互不依赖且 u23 不依赖 u9。
            IReadOnlyList<string> m5U9Prereqs = SkillTreeCatalog.GetPrerequisites("u9");
            IReadOnlyList<string> m5U23Prereqs = SkillTreeCatalog.GetPrerequisites("u23");
            bool m5U9Exact = m5U9Prereqs.Count == 2 && m5U9Prereqs.Contains("u10") && m5U9Prereqs.Contains("u4")
                && !m5U9Prereqs.Contains("u11");
            bool m5U23Exact = m5U23Prereqs.Count == 2 && m5U23Prereqs.Contains("u10") && m5U23Prereqs.Contains("u19")
                && !m5U23Prereqs.Contains("u9");
            Check("ui.inv.skillTree.gate.parallel", m5U9Exact && m5U23Exact,
                "u9=" + string.Join(",", m5U9Prereqs) + " u23=" + string.Join(",", m5U23Prereqs));

            // 12.8 四态与连线颜色随解锁实时刷新：核心 / 已解锁 / 可解锁? / 占位符 / 未满足前置。
            string m5FencingLabel = NodeStateLabel(m5StateProp, m5FencingIdx);
            string m5HeavyLabel = NodeStateLabel(m5StateProp, m5HeavyIdx);
            int m5HolyNodeIdx = SkillTreePlaceholderUI.IndexOfNode("u21");
            int m5LightCutIdx = SkillTreePlaceholderUI.IndexOfNode("u9");
            string m5HolyLabel = NodeStateLabel(m5StateProp, m5HolyNodeIdx);
            string m5LightCutLabel = NodeStateLabel(m5StateProp, m5LightCutIdx);
            bool m5StatesAfter = m5FencingLabel == ConfigUITexts.SkillTree.StateUnlocked && m5HeavyLabel == ConfigUITexts.SkillTree.StateUnlocked
                && m5HolyLabel == ConfigUITexts.SkillTree.StateUnlocked && m5LightCutLabel == ConfigUITexts.SkillTree.StateUnlocked
                && NodeStateLabel(m5StateProp, m5PlaceholderIdx) == ConfigUITexts.SkillTree.StateComingSoon
                && ColorNear(EdgeColorAt(m5EdgeProp, "u3", "u10"), BranchEdgeColor("u3"))
                && ColorNear(EdgeColorAt(m5EdgeProp, "u40", "u42"), SkillTreePlaceholderUI.EdgePlaceholderColor)
                && ColorNear(EdgeColorAt(m5EdgeProp, "u0", "u1"), SkillTreePlaceholderUI.EdgeUnlockableColor);
            Check("ui.inv.skillTree.statesAfterUnlock", m5StatesAfter,
                "labels=" + m5FencingLabel + "/" + m5HeavyLabel + "/" + m5HolyLabel + "/" + m5LightCutLabel
                + " pointsLabel=" + (invSkillPage != null ? invSkillPage.PointsLabel : "null"));

            // 12.9 属性加成：u4 圣光启迪 +15% MaxHp 必须经 PlayerStatAggregator 下发（Health.MaxHp 同步变化）。
            bool m5StatBoosted = m5Aggregator != null
                ? m5AggBonusAfterHoly > m5AggBonusBeforeHoly
                : m5MaxHpAfterHoly > m5MaxHpBeforeHoly;
            Check("ui.inv.skillTree.statBoost", m5StatBoosted,
                "aggregator=" + (m5Aggregator != null) + " bonus=" + m5AggBonusBeforeHoly + "→" + m5AggBonusAfterHoly
                + " maxHp=" + m5MaxHpBeforeHoly + "→" + m5MaxHpAfterHoly);

            // 12.10 装配门禁：未解锁技能禁止装配；已解锁技能可装到 Q/E；Q/E 不能重复。
            string m5EquipLockedReason = string.Empty;
            bool m5EquipLockedBlocked = _player != null && _player.Skills != null
                && !m5Tree.TryEquipUnlockedSkill(_player.Skills, PlayerSkillController.SlotQ, "skill_q_holyslash", out m5EquipLockedReason)
                && m5EquipLockedReason.Contains("尚未解锁");
            string m5EquipHeavyReason = string.Empty;
            bool m5EquipHeavy = _player != null && _player.Skills != null
                && m5Tree.TryEquipUnlockedSkill(_player.Skills, PlayerSkillController.SlotQ, "skill_sword_heavyatk", out m5EquipHeavyReason);
            SkillDefinitionSO m5HeavyDef = m5EquipHeavy && _player != null && _player.Skills != null
                ? _player.Skills.GetSlotDefinition(PlayerSkillController.SlotQ) : null;
            string m5EquipSaintHealReason = string.Empty;
            bool m5EquipSaintHeal = _player != null && _player.Skills != null
                && m5Tree.TryEquipUnlockedSkill(_player.Skills, PlayerSkillController.SlotE, "skill_holy_saintheal", out m5EquipSaintHealReason);
            SkillDefinitionSO m5SaintHealDef = m5EquipSaintHeal && _player != null && _player.Skills != null
                ? _player.Skills.GetSlotDefinition(PlayerSkillController.SlotE) : null;
            string m5EquipDupReason = string.Empty;
            bool m5EquipDupBlocked = _player != null && _player.Skills != null
                && !m5Tree.TryEquipUnlockedSkill(_player.Skills, PlayerSkillController.SlotE, "skill_sword_heavyatk", out m5EquipDupReason)
                && m5EquipDupReason.Contains("不能重复");
            bool m5EquipOk = m5EquipLockedBlocked && m5EquipHeavy && m5HeavyDef != null && m5HeavyDef.Id == "skill_sword_heavyatk"
                && m5EquipSaintHeal && m5SaintHealDef != null && m5SaintHealDef.Id == "skill_holy_saintheal"
                && m5EquipDupBlocked;
            Check("ui.inv.skillTree.equip", m5EquipOk,
                "locked=" + m5EquipLockedReason + " heavy=" + m5EquipHeavyReason
                + " heal=" + m5EquipSaintHealReason + " dup=" + m5EquipDupReason
                + " slots=" + (m5HeavyDef != null ? m5HeavyDef.Id : "null") + "/" + (m5SaintHealDef != null ? m5SaintHealDef.Id : "null"));

            // 12.11 破阵重斩施法：Box 判定 + 伤害 = BaseDamage × 2.4（四舍五入，至少 1）。
            bool m5HeavyCast = false;
            string m5HeavyCastDetail = "no def";
            if (_player != null && _player.Skills != null && m5HeavyDef != null)
            {
                _player.Skills.EndCast();
                _player.Skills.ResetCooldowns();
                bool m5HeavyBegan = _player.Skills.TryBeginCast(PlayerSkillController.SlotQ);
                if (m5HeavyBegan) _player.Skills.TickCast(m5HeavyDef.HitTime + 0.05f);
                int m5HeavyExpected = Mathf.Max(1, Mathf.RoundToInt(_player.Skills.BaseDamage * m5HeavyDef.DamageMultiplier));
                int m5HeavyActual = _player.Skills.LastResolvedDamage;
                bool m5HeavyBox = _player.Skills.GetHitShape(PlayerSkillController.SlotQ).Shape == HitShape.ShapeType.Box;
                m5HeavyCast = m5HeavyBegan && m5HeavyActual == m5HeavyExpected && m5HeavyBox;
                m5HeavyCastDetail = "began=" + m5HeavyBegan + " dmg=" + m5HeavyActual + "/" + m5HeavyExpected
                    + " box=" + m5HeavyBox + " hits=" + _player.Skills.LastHitCount
                    + " casting=" + _player.Skills.IsCasting;
                _player.Skills.EndCast();
                _player.Skills.ResetCooldowns();
            }
            Check("ui.inv.skillTree.cast.heavy", m5HeavyCast, m5HeavyCastDetail);

            // 12.12 圣疗术施法：30% 生命上限回血（不造成伤害，LastResolvedDamage 必须为 0）。
            bool m5SaintHealCast = false;
            string m5SaintHealDetail = "no def";
            if (_player != null && _player.Skills != null && _player.Health != null && m5SaintHealDef != null)
            {
                _player.Health.SetCurrentHp(Mathf.Max(1, Mathf.RoundToInt(_player.Health.MaxHp * 0.5f)));
                int m5HealHpBefore = _player.Health.CurrentHp;
                int m5HealExpected = _player.Skills.GetHealAmount(PlayerSkillController.SlotE);
                _player.Skills.EndCast();
                _player.Skills.ResetCooldowns();
                bool m5HealBegan = _player.Skills.TryBeginCast(PlayerSkillController.SlotE);
                if (m5HealBegan) _player.Skills.TickCast(m5SaintHealDef.HitTime + 0.05f);
                int m5HealHpAfter = _player.Health.CurrentHp;
                m5SaintHealCast = m5HealBegan && m5HealExpected > 0
                    && m5HealHpAfter - m5HealHpBefore == m5HealExpected
                    && _player.Skills.LastResolvedDamage == 0;
                m5SaintHealDetail = "began=" + m5HealBegan + " hp=" + m5HealHpBefore + "→" + m5HealHpAfter
                    + " heal=" + m5HealExpected + " maxHp=" + _player.Health.MaxHp
                    + " dmg=" + _player.Skills.LastResolvedDamage;
                _player.Skills.EndCast();
                _player.Skills.ResetCooldowns();
            }
            Check("ui.inv.skillTree.cast.saintHeal", m5SaintHealCast, m5SaintHealDetail);

            // 12.13 还原：Q/E 槽、生命值、技能树进度回到进入技能树页之前，避免污染后续段落与存档。
            if (_player != null && _player.Skills != null)
            {
                _player.Skills.SetSlotDefinition(PlayerSkillController.SlotQ, m5OriginalQ);
                _player.Skills.SetSlotDefinition(PlayerSkillController.SlotE, m5OriginalE);
                _player.Skills.EndCast();
                _player.Skills.ResetCooldowns();
            }
            if (_player != null && _player.Health != null && m5OriginalHp > 0)
            {
                _player.Health.SetCurrentHp(Mathf.Min(m5OriginalHp, _player.Health.MaxHp));
            }
            if (m5Tree != null)
            {
                if (m5HadService) m5Tree.Initialize(m5SavedMercenary, m5SavedNodes, m5SavedExp);
                else m5Tree.ResetState();
            }
            if (invSkillPage != null)
            {
                invSkillPage.SelectNodeById(SkillTreeCatalog.RootNodeId);
                invSkillPage.RefreshAll();
                invSkillPage.ResetCanvasView();
            }
            bool m5Restored = _player != null && _player.Skills != null
                && SkillSame(_player.Skills.GetSlotDefinition(PlayerSkillController.SlotQ), m5OriginalQ)
                && SkillSame(_player.Skills.GetSlotDefinition(PlayerSkillController.SlotE), m5OriginalE)
                && (m5Tree == null || !m5HadService
                    || (m5Tree.UnlockedCount == m5SavedNodes.Count && m5Tree.SkillKillExp == m5SavedExp));
            Check("ui.inv.skillTree.restore", m5Restored,
                "q=" + (m5OriginalQ != null ? m5OriginalQ.Id : "null") + " e=" + (m5OriginalE != null ? m5OriginalE.Id : "null")
                + " unlocked=" + (m5Tree != null ? m5Tree.UnlockedCount : -1) + "/" + m5SavedNodes.Count
                + " exp=" + (m5Tree != null ? m5Tree.SkillKillExp : -1) + "/" + m5SavedExp
                + " hadSave=" + m5HadService);

            if (tabRail != null && tabRail.CharacterButton != null) tabRail.CharacterButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.1f);
            var invCharPage = invPanel != null ? invPanel.CharacterPage : null;
            Check("ui.inv.tabCharacter", invPanel != null && invPanel.ActiveTab == InventoryTab.Character
                && invCharPage != null && invCharPage.IsPageVisible
                && invBackpackPage != null && !invBackpackPage.activeSelf
                && invSkillPage != null && !invSkillPage.gameObject.activeSelf
                && invTitle != null && invTitle.text == ConfigUITexts.Character.Title,
                "tab=" + (invPanel != null ? invPanel.ActiveTab.ToString() : "null")
                + " page=" + (invCharPage != null) + " visible=" + (invCharPage != null && invCharPage.IsPageVisible)
                + " title=" + (invTitle != null ? invTitle.text : "null"));

            Check("ui.inv.u2HiddenOnCharacter", colU2 != null && !colU2.gameObject.activeSelf,
                "u2Active=" + (colU2 != null && colU2.gameObject.activeSelf));

            // 角色详情页拉宽：与 u2 左缘 / u3 右缘对齐，高度 870。
            var invCharRect = invCharPage != null ? invCharPage.transform as RectTransform : null;
            bool charAligned = invCharRect != null && colU2 != null && colU3 != null
                && Mathf.Abs((invCharRect.anchoredPosition.x - invCharRect.sizeDelta.x * 0.5f)
                    - (colU2.anchoredPosition.x - colU2.sizeDelta.x * 0.5f)) < 1f
                && Mathf.Abs((invCharRect.anchoredPosition.x + invCharRect.sizeDelta.x * 0.5f)
                    - (colU3.anchoredPosition.x + colU3.sizeDelta.x * 0.5f)) < 1f
                && Mathf.Abs(invCharRect.sizeDelta.y - 870f) < 1f;
            Check("ui.inv.characterPageAligned", charAligned,
                invCharRect == null ? "no character page"
                : "rect=" + invCharRect.sizeDelta + "@" + invCharRect.anchoredPosition);

            if (tabRail != null && tabRail.BackpackButton != null) tabRail.BackpackButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.1f);
            Check("ui.inv.tabBack", invPanel != null && invPanel.ActiveTab == InventoryTab.Backpack
                && invBackpackPage != null && invBackpackPage.activeSelf
                && invSkillPage != null && !invSkillPage.gameObject.activeSelf
                && invTitle != null && invTitle.text == ConfigUITexts.Inventory.Title,
                "tab=" + (invPanel != null ? invPanel.ActiveTab.ToString() : "null")
                + " title=" + (invTitle != null ? invTitle.text : "null"));

            Check("ui.inv.u2BackOnBackpack", colU2 != null && colU2.gameObject.activeSelf,
                "u2Active=" + (colU2 != null && colU2.gameObject.activeSelf));

            var invClose = FindDeep(invRoot, "XSmallIconButton");
            var lootRoot = _lootPanel != null ? _lootPanel.transform : null;
            var lootClose = FindDeep(lootRoot, "XSmallIconButton");
            var invCloseButton = invClose != null ? invClose.GetComponent<Button>() : null;
            if (invCloseButton != null) invCloseButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.1f);
            Check("ui.inv.closeButton", invClose != null && lootClose != null && invPanel != null && !invPanel.IsOpen,
                "invButton=" + (invClose != null) + " lootButton=" + (lootClose != null)
                + " stillOpen=" + (invPanel != null && invPanel.IsOpen));

            var lootU1 = lootRoot != null ? lootRoot.Find("LeftColumn") as RectTransform : null;
            var lootU2 = lootRoot != null ? lootRoot.Find("QuickColumn") as RectTransform : null;
            var lootU3 = lootRoot != null ? lootRoot.Find("BackpackColumn") as RectTransform : null;
            var lootTakeAll = _lootPanel != null ? F<Button>(_lootPanel, "takeAllButton") : null;
            var lootMessage = _lootPanel != null ? F<TextMeshProUGUI>(_lootPanel, "messageText") : null;
            var lootLeftContent = _lootPanel != null ? F<RectTransform>(_lootPanel, "leftContent") : null;
            Check("ui.loot.threeColumns", lootU1 != null && lootU2 != null && lootU3 != null
                && Vector2.Distance(lootU1.sizeDelta, new Vector2(680f, 870f)) < 1f
                && Vector2.Distance(lootU2.sizeDelta, new Vector2(162f, 870f)) < 1f
                && Vector2.Distance(lootU3.sizeDelta, new Vector2(691f, 870f)) < 1f
                && lootTakeAll != null && lootMessage != null && lootLeftContent != null
                && _lootPanel.InventoryGrid != null && FindDeep(lootRoot, "QuickSlotReserved2") != null,
                "u1=" + (lootU1 != null ? lootU1.sizeDelta.ToString() : "null")
                + " u3=" + (lootU3 != null ? lootU3.sizeDelta.ToString() : "null")
                + " takeAll=" + (lootTakeAll != null) + " left=" + (lootLeftContent != null)
                + " grid=" + (_lootPanel != null && _lootPanel.InventoryGrid != null));

            var hudSanityFill = hud != null ? F<Image>(hud, "sanityFill") : null;
            var hudSanityText = hud != null ? F<TextMeshProUGUI>(hud, "sanityText") : null;
            var hudCorruptionFill = hud != null ? F<Image>(hud, "corruptionFill") : null;
            var hudCorruptionText = hud != null ? F<TextMeshProUGUI>(hud, "corruptionText") : null;
            var hudAxes = FindScene<RunAxesController>();
            float hudExpectedSanity = hudAxes != null ? Mathf.Clamp01(hudAxes.Sanity / (float)RunAxesController.AxisMax) : -1f;
            float hudExpectedCorruption = hudAxes != null ? Mathf.Clamp01(hudAxes.Corruption / (float)RunAxesController.AxisMax) : -1f;
            Check("ui.hud.placeholderBars", hudSanityFill != null && hudSanityFill.type == Image.Type.Filled
                && hudSanityFill.fillMethod == Image.FillMethod.Horizontal
                && hudCorruptionFill != null && hudCorruptionFill.type == Image.Type.Filled
                && hudSanityText != null && hudSanityText.text.Contains(ConfigUITexts.Hud.SanityFormat.Split(' ')[0]) && !hudSanityText.text.Contains("占位")
                && hudCorruptionText != null && hudCorruptionText.text.Contains(ConfigUITexts.Hud.CorruptionFormat.Split(' ')[0]) && !hudCorruptionText.text.Contains("占位")
                && (hudAxes == null || (Mathf.Abs(hudSanityFill.fillAmount - hudExpectedSanity) < 0.02f
                    && Mathf.Abs(hudCorruptionFill.fillAmount - hudExpectedCorruption) < 0.02f)),
                "sanity=" + (hudSanityText != null ? hudSanityText.text : "null")
                + " corruption=" + (hudCorruptionText != null ? hudCorruptionText.text : "null")
                + " fill=" + (hudSanityFill != null ? hudSanityFill.fillAmount : -1f)
                + "/" + (hudCorruptionFill != null ? hudCorruptionFill.fillAmount : -1f)
                + " axes=" + (hudAxes != null ? hudAxes.Sanity + "/" + hudAxes.Corruption : "null"));

            var hudQKey = hud != null ? F<TextMeshProUGUI>(hud, "abilityQKeyText") : null;
            var hudEKey = hud != null ? F<TextMeshProUGUI>(hud, "abilityEKeyText") : null;
            var hudQIcon = hud != null ? F<Image>(hud, "abilityQIcon") : null;
            var hudEIcon = hud != null ? F<Image>(hud, "abilityEIcon") : null;
            Check("ui.hud.abilitySlots", hudQKey != null && hudQKey.text == "[Q]" && hudEKey != null && hudEKey.text == "[E]"
                && hudQIcon != null && hudEIcon != null,
                "q=" + (hudQKey != null ? hudQKey.text : "null") + " e=" + (hudEKey != null ? hudEKey.text : "null")
                + " icons=" + (hudQIcon != null) + "/" + (hudEIcon != null));

            var hudBgTransform = hud != null ? hud.transform.Find("HudBackground") : null;
            var hudBgImage = hudBgTransform != null ? hudBgTransform.GetComponent<Image>() : null;
            var sprite512 = LoadAsset<Sprite>("Assets/DarkPixelRPGUI/Artwok/UI/Frame_square_512.png");
            var spritePopup = LoadAsset<Sprite>("Assets/DarkPixelRPGUI/Artwok/UI/Popup_window.png");
            var spriteQuest = LoadAsset<Sprite>("Assets/DarkPixelRPGUI/Artwok/UI/Quest_bot_frame.png");
            bool border512 = sprite512 != null && Vector4.Distance(sprite512.border, new Vector4(12f, 12f, 12f, 12f)) < 0.01f;
            bool borderPopup = spritePopup != null && Vector4.Distance(spritePopup.border, new Vector4(8f, 6f, 8f, 6f)) < 0.01f;
            bool borderQuest = spriteQuest != null && Vector4.Distance(spriteQuest.border, new Vector4(10f, 10f, 10f, 10f)) < 0.01f;
            Check("ui.nineslice", border512 && borderPopup && borderQuest
                && hudBgImage != null && hudBgImage.sprite != null && hudBgImage.type == Image.Type.Sliced
                && hudBgImage.sprite.border.sqrMagnitude > 0.01f,
                "frame512=" + (sprite512 != null ? sprite512.border.ToString() : "null")
                + " popup=" + (spritePopup != null ? spritePopup.border.ToString() : "null")
                + " quest=" + (spriteQuest != null ? spriteQuest.border.ToString() : "null")
                + " hudSliced=" + (hudBgImage != null && hudBgImage.type == Image.Type.Sliced));

            _coord.CloseAll();
            yield return null;
        }

        private static void SetPlayerAt(Vector3 pos)
        {
            var p = FindScene<JoannaPlayer>();
            if (p == null) return;
            var rb = p.GetComponent<Rigidbody2D>();
            if (rb != null) rb.velocity = Vector2.zero;
            p.transform.position = pos;
        }

        private static int CountWorldLoot()
        {
            return UnityEngine.Object.FindObjectsOfType<WorldLootItem>(true).Length;
        }

        /// <summary>统计某点附近「仍在地面上（active）」的掉落物总件数，避免对象池 inactive 对象干扰。</summary>
        private static int CountWorldLootNear(Vector3 center, float radius)
        {
            int total = 0;
            foreach (WorldLootItem w in UnityEngine.Object.FindObjectsOfType<WorldLootItem>(true))
            {
                if (w == null || !w.gameObject.activeInHierarchy) continue;
                if (Vector3.Distance(w.transform.position, center) > radius) continue;
                total += Mathf.Max(0, w.Count);
            }
            return total;
        }

        private static T FindScene<T>() where T : Component
        {
            foreach (var c in UnityEngine.Object.FindObjectsOfType<T>(true))
            {
                if (c != null && c.gameObject.scene.IsValid()) return c;
            }
            return null;
        }

        private static GameObject FindGO(string name)
        {
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>(true))
            {
                if (t != null && t.name == name && t.gameObject.scene.IsValid()) return t.gameObject;
            }
            return null;
        }

        private static T LoadAsset<T>(string path) where T : UnityEngine.Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static T F<T>(object target, string field)
        {
            if (target == null) return default(T);
            var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) return default(T);
            object v;
            try { v = f.GetValue(target); }
            catch { return default(T); }
            if (v == null) return default(T);
            if (v is T direct) return direct;
            try
            {
                if (typeof(T).IsEnum) return (T)System.Enum.ToObject(typeof(T), v);
                return (T)System.Convert.ChangeType(v, typeof(T));
            }
            catch { return default(T); }
        }

        private static void SetPrivate(object target, string field, object value)
        {
            if (target == null) return;
            var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) f.SetValue(target, value);
        }

        private static int ArraySize(object target, string field)
        {
            if (target == null) return -1;
            SerializedObject so = new SerializedObject((UnityEngine.Object)target);
            SerializedProperty p = so.FindProperty(field);
            return p != null && p.isArray ? p.arraySize : -1;
        }

        /// <summary>读取真树节点状态标签（nodeStateLabels 数组，按 SkillTreeCatalog.Nodes 顺序）。</summary>
        private static string NodeStateLabel(SerializedProperty labels, int index)
        {
            if (labels == null || index < 0 || index >= labels.arraySize) return "null";
            SerializedProperty element = labels.GetArrayElementAtIndex(index);
            TMP_Text label = element != null ? element.objectReferenceValue as TMP_Text : null;
            return label != null ? label.text : "null";
        }

        /// <summary>按 from→to 找 SkillTreeCatalog.Edges 的可视连线下标（找不到返回 -1）。</summary>
        private static int EdgeIndex(string from, string to)
        {
            IReadOnlyList<SkillTreeEdgeDefinition> edges = SkillTreeCatalog.Edges;
            for (int i = 0; i < edges.Count; i++)
            {
                if (edges[i].From == from && edges[i].To == to) return i;
            }
            return -1;
        }

        /// <summary>读取某条可视连线的当前颜色（真树按「后续节点状态」着色）。</summary>
        private static Color EdgeColorAt(SerializedProperty edgeImages, string from, string to)
        {
            int index = EdgeIndex(from, to);
            if (edgeImages == null || index < 0 || index >= edgeImages.arraySize) return Color.black;
            SerializedProperty element = edgeImages.GetArrayElementAtIndex(index);
            Image image = element != null ? element.objectReferenceValue as Image : null;
            return image != null ? image.color : Color.black;
        }

        /// <summary>已解锁边按源节点分支色着色（α 0.95），探针按同一口径比对。</summary>
        private static Color BranchEdgeColor(string nodeId)
        {
            Color color = SkillTreePlaceholderUI.BranchColorOf(SkillTreeCatalog.GetNode(nodeId));
            color.a = 0.95f;
            return color;
        }

        private static bool ColorNear(Color a, Color b, float tolerance = 0.02f)
        {
            return Mathf.Abs(a.r - b.r) <= tolerance && Mathf.Abs(a.g - b.g) <= tolerance
                && Mathf.Abs(a.b - b.b) <= tolerance && Mathf.Abs(a.a - b.a) <= tolerance;
        }

        private static bool SkillSame(SkillDefinitionSO a, SkillDefinitionSO b)
        {
            if (a == null || b == null) return a == null && b == null;
            return string.Equals(a.Id, b.Id, StringComparison.Ordinal);
        }

        /// <summary>在整棵子树（含未激活节点）里按名字找 RectTransform，供三栏布局与预留槽位断言用。</summary>
        private static RectTransform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == name) return t as RectTransform;
            }
            return null;
        }
    }
}
#endif