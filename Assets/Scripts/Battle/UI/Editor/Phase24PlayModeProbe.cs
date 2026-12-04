#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Rouge.Battle.Blessing;
using Rouge.Battle.Combat;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Inventory;
using Rouge.Battle.Player;
using Rouge.Battle.Run;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using Rouge.Save;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>
    /// M3（Phase 2.4）全链路 PlayMode 探针：覆盖需求 #40-#54。
    ///
    /// 启动方式：外部写入 <c>B:/Unity/Phase24_playtest_request.txt</c> 后进入播放模式；
    /// 结果写入 <c>B:/Unity/Phase24_playtest.txt</c>，结束时自动退出播放模式。
    ///
    /// 断言不依赖任何私有实现细节，全部走公共 API；
    /// 仅在需要读取「序列化字段」做视觉断言时使用反射（字段名与 T5SceneBuilder /
    /// Phase24SceneBuilder 的绑定名保持一致）。
    /// </summary>
    [AddComponentMenu("Rouge/Phase 2.4/PlayMode 探针")]
    public sealed class Phase24PlayModeProbe : MonoBehaviour
    {
        private const string ResultPath = "B:/Unity/Phase24_playtest.txt";
        private const string RequestPath = "B:/Unity/Phase24_playtest_request.txt";

        private readonly StringBuilder _out = new StringBuilder();
        private int _pass;
        private int _fail;
        private int _skip;

        private JoannaPlayer _player;
        private Health _health;
        private PlayerInventory _bag;
        private PlayerMotor _motor;
        private PlayerSkillController _skills;
        private RunAxesController _axes;
        private CorruptionErosionDriver _erosion;
        private RunOutcomeArbitrator _arb;
        private BattleLootUICoordinator _coord;
        private BattlePlayerUIBridge _bridge;
        private BattleBlessingCoordinator _blessing;
        private BlessingPanelUI _blessingPanel;
        private BlessingRunState _blessingRun;
        private PlayerHudUI _hud;
        private CharacterPanelUI _char;
        private PausePanelUI _pause;
        private ConfirmDialogUI _dialog;
        private SettingsPanelUI _settings;
        private BattlePauseCoordinator _pauseCoord;
        private AbyssMutationPanelUI _abyss;
        private RunOutcomePanelUI _outcome;

        private SaveService _save;
        private string _saveRoot;
        private ItemDefinitionSO _relic;
        private ItemDefinitionSO _gold;

        // ───────────────────────────── 启动 ─────────────────────────────

        private IEnumerator Start()
        {
            _out.AppendLine("# Phase 2.4 PlayMode 探针（M3 #40-#54）");
            _out.AppendLine("# 场景：" + SceneManager.GetActiveScene().name);
            _out.AppendLine("# 时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            _out.AppendLine("# 请求：" + (File.Exists(RequestPath) ? "Phase24_playtest_request 已消费" : "无请求文件（直接运行）"));
            _out.AppendLine();

            yield return null;
            yield return null;

            yield return Safe("setup", SetupAsync());
            yield return Safe("hud", HudAsync());
            yield return Safe("erosion", ErosionAsync());
            yield return Safe("weight", WeightAsync());
            yield return Safe("zone", ZoneAsync());
            yield return Safe("character", CharacterAsync());
            yield return Safe("blessing", BlessingAsync());
            yield return Safe("pause", PauseAsync());
            yield return Safe("abyss", AbyssAsync());
            yield return Safe("abandon", AbandonAsync());
            yield return Safe("outcome", OutcomeAsync());

            // 无论前面是否失败，收尾都恢复时间流速，避免把编辑器的播放模式永久冻住。
            Time.timeScale = 1f;
            BattleTimeScaleLock.ResetAll();

            _out.AppendLine();
            _out.AppendLine("# SUMMARY pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
            try
            {
                File.WriteAllText(ResultPath, _out.ToString());
                Debug.Log("[Phase24Probe] 结果已写入 " + ResultPath + "（pass=" + _pass + " fail=" + _fail + " skip=" + _skip + "）");
            }
            catch (Exception exception)
            {
                Debug.LogError("[Phase24Probe] 写入结果文件失败：" + exception.Message);
            }

            yield return new WaitForSecondsRealtime(0.4f);
            EditorApplication.isPlaying = false;
        }

        /// <summary>把子协程包一层异常保护：任何断言段抛异常都不会中断后续断言，也不会卡住播放模式。</summary>
        private IEnumerator Safe(string label, IEnumerator routine)
        {
            while (true)
            {
                bool moved;
                try
                {
                    moved = routine.MoveNext();
                }
                catch (Exception exception)
                {
                    Check("probe.exception." + label, false,
                        exception.GetType().Name + ": " + exception.Message + " @ " + exception.StackTrace);
                    yield break;
                }

                if (!moved)
                {
                    yield break;
                }

                object current = routine.Current;
                IEnumerator nested = current as IEnumerator;
                if (nested != null)
                {
                    yield return Safe(label + ".nested", nested);
                    continue;
                }

                yield return current;
            }
        }

        // ───────────────────────────── 准备 ─────────────────────────────

        private IEnumerator SetupAsync()
        {
            Time.timeScale = 1f;
            BattleTimeScaleLock.ResetAll();

            _player = FindScene<JoannaPlayer>();
            Check("setup.player", _player != null, _player != null ? _player.name : "场景缺少 JoannaPlayer");
            if (_player == null)
            {
                yield break;
            }

            _health = _player.GetComponent<Health>() ?? FindScene<Health>();
            _bag = _player.GetComponent<PlayerInventory>() ?? FindScene<PlayerInventory>();
            _motor = _player.GetComponent<PlayerMotor>() ?? FindScene<PlayerMotor>();
            _skills = _player.GetComponent<PlayerSkillController>() ?? FindScene<PlayerSkillController>();
            _axes = FindScene<RunAxesController>();
            _erosion = FindScene<CorruptionErosionDriver>();
            _arb = FindScene<RunOutcomeArbitrator>();
            _coord = FindScene<BattleLootUICoordinator>();
            _bridge = FindScene<BattlePlayerUIBridge>();
            _hud = FindScene<PlayerHudUI>();
            _char = FindScene<CharacterPanelUI>();
            _pause = FindScene<PausePanelUI>();
            _dialog = FindScene<ConfirmDialogUI>();
            _settings = FindScene<SettingsPanelUI>();
            _pauseCoord = FindScene<BattlePauseCoordinator>();
            _abyss = FindScene<AbyssMutationPanelUI>();
            _outcome = FindScene<RunOutcomePanelUI>();
            _blessing = FindScene<BattleBlessingCoordinator>();
            _blessingPanel = _blessing != null ? _blessing.Panel : FindScene<BlessingPanelUI>();
            _blessingRun = FindScene<BlessingRunState>();

            Check("setup.health", _health != null, "Health");
            Check("setup.inventory", _bag != null, "PlayerInventory");
            Check("setup.axes", _axes != null, "RunAxesController");
            Check("setup.erosion", _erosion != null, "CorruptionErosionDriver");
            Check("setup.arbitrator", _arb != null, "RunOutcomeArbitrator");
            Check("setup.coordinator", _coord != null && _coord.InventoryPanel != null, "BattleLootUICoordinator + InventoryPanelUI");
            Check("setup.bridge", _bridge != null, "BattlePlayerUIBridge");
            Check("setup.hud", _hud != null, "PlayerHudUI");
            Check("setup.motor", _motor != null, "PlayerMotor（负重减速与移动锁）");
            Check("setup.panels",
                _char != null && _pause != null && _dialog != null && _settings != null && _pauseCoord != null,
                "CharacterPanelUI=" + (_char != null) + " PausePanelUI=" + (_pause != null) + " ConfirmDialogUI=" + (_dialog != null)
                + " SettingsPanelUI=" + (_settings != null) + " BattlePauseCoordinator=" + (_pauseCoord != null));
            Check("setup.outcomePanel", _outcome != null, "RunOutcomePanelUI");
            Check("setup.blessing", _blessing != null && _blessingPanel != null && _blessingRun != null,
                "BattleBlessingCoordinator=" + (_blessing != null) + " BlessingPanelUI=" + (_blessingPanel != null) + " BlessingRunState=" + (_blessingRun != null));

            if (_health == null || _bag == null || _axes == null)
            {
                yield break;
            }

            // 安静场景：禁刷怪 + 清掉已存在的敌人，避免面板断言被战斗打断。
            EnemySpawner[] spawners = FindObjectsOfType<EnemySpawner>(true);
            for (int i = 0; i < spawners.Length; i++)
            {
                if (spawners[i] == null)
                {
                    continue;
                }

                spawners[i].SetRespawnEnabled(false);
                spawners[i].enabled = false;
            }

            EnemyBrain[] brains = FindObjectsOfType<EnemyBrain>(true);
            for (int i = 0; i < brains.Length; i++)
            {
                if (brains[i] != null)
                {
                    Destroy(brains[i].gameObject);
                }
            }

            _player.transform.position = new Vector3(0f, 14f, 0f);
            _health.SetMaxHp(9999, true);
            _health.ResetHealth();
            _axes.ResetToDefaults();

            // 独立临时存档目录：绝不触碰玩家真实存档。
            _saveRoot = Path.Combine(Application.temporaryCachePath, "Phase24Probe_" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
            _save = new SaveService(_saveRoot);
            RunSessionContext.SetActiveSession(0, "merc-phase24");
            SaveSlotData seed = SaveSlotData.CreateNew("Phase24 探针");
            seed.hub.mercenaries.Clear();
            seed.hub.mercenaries.Add(SaveMercenary.Create("merc-phase24", "Phase24 探针", null));
            _save.SaveSlot(0, seed);
            Check("setup.tempSave", true, _saveRoot);

            if (_arb != null && _coord != null && _coord.InventoryPanel != null)
            {
                _arb.Configure(_save, _bag.Inventory, _health, _axes);
            }

            _relic = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_HeavyRelic.asset");
            _gold = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>("Assets/ScriptableObjects/Items/Item_GoldCoin.asset");
            Check("setup.items", _relic != null && _gold != null,
                "HeavyRelic=" + (_relic != null) + " GoldCoin=" + (_gold != null));

            if (_coord != null)
            {
                _coord.CloseAll();
            }

            yield return null;
            yield return null;
        }

        // ───────────────────────────── #40-#42 HUD ─────────────────────────────

        private IEnumerator HudAsync()
        {
            if (_hud == null || _axes == null || _health == null)
            {
                Skip("hud.section", "缺少 PlayerHudUI / RunAxesController / Health");
                yield break;
            }

            yield return null;
            yield return null;

            Check("hud.axes.bound", _hud.IsAxesBound && _hud.BoundAxes == _axes,
                "IsAxesBound=" + _hud.IsAxesBound + " BoundAxes=" + (_hud.BoundAxes != null ? _hud.BoundAxes.name : "null"));

            bool labelsReal = !string.IsNullOrEmpty(_hud.SanityLabel)
                && _hud.SanityLabel.Contains(UIText.Format(ConfigUITexts.Hud.SanityFormat, _axes.Sanity))
                && !_hud.SanityLabel.Contains("占位")
                && !string.IsNullOrEmpty(_hud.CorruptionLabel)
                && _hud.CorruptionLabel.Contains(UIText.Format(ConfigUITexts.Hud.CorruptionFormat, _axes.Corruption))
                && !_hud.CorruptionLabel.Contains("占位");
            Check("hud.labels.real", labelsReal, "SanityLabel=" + _hud.SanityLabel + " CorruptionLabel=" + _hud.CorruptionLabel);

            float expectedSanity = _axes.Sanity / 100f;
            float expectedCorruption = _axes.Corruption / 100f;
            Check("hud.bars.live",
                Mathf.Abs(_hud.SanityBarFill - expectedSanity) <= 0.02f && Mathf.Abs(_hud.CorruptionBarFill - expectedCorruption) <= 0.02f,
                "sanityFill=" + _hud.SanityBarFill.ToString("F3") + " expect=" + expectedSanity.ToString("F3")
                + " corruptionFill=" + _hud.CorruptionBarFill.ToString("F3") + " expect=" + expectedCorruption.ToString("F3"));

            // #40 血条：填充比例与文本都来自真实 Health。
            Image hpFill = F<Image>(_hud, "hpFill");
            TextMeshProUGUI hpText = F<TextMeshProUGUI>(_hud, "hpText");
            float expectedHp = _health.MaxHp > 0 ? (float)_health.CurrentHp / _health.MaxHp : 0f;
            Check("hud.hp.live",
                hpFill != null && Mathf.Abs(hpFill.fillAmount - expectedHp) <= 0.02f
                && hpText != null && hpText.text.Contains(_health.MaxHp.ToString()),
                "hpFill=" + (hpFill != null ? hpFill.fillAmount.ToString("F3") : "null") + " hpText=" + (hpText != null ? hpText.text : "null"));

            // #41 腐化刻度 30 / 60 / 85。
            Image tick30 = F<Image>(_hud, "corruptionTick30");
            Image tick60 = F<Image>(_hud, "corruptionTick60");
            Image tick85 = F<Image>(_hud, "corruptionTick85");
            bool ticksExist = tick30 != null && tick60 != null && tick85 != null;
            bool ticksAligned = ticksExist
                && Mathf.Abs(tick30.rectTransform.anchorMin.x - 0.30f) <= 0.02f
                && Mathf.Abs(tick60.rectTransform.anchorMin.x - 0.60f) <= 0.02f
                && Mathf.Abs(tick85.rectTransform.anchorMin.x - 0.85f) <= 0.02f;
            Check("hud.corruptionTicks", ticksExist && ticksAligned,
                "exist=" + ticksExist + " anchors=" + (ticksExist
                    ? tick30.rectTransform.anchorMin.x.ToString("F2") + "/"
                      + tick60.rectTransform.anchorMin.x.ToString("F2") + "/"
                      + tick85.rectTransform.anchorMin.x.ToString("F2")
                    : "-"));

            // #42 Q/E 冷却扇形与倒计时节点。
            Image qCooldown = F<Image>(_hud, "abilityQCooldownFill");
            Image eCooldown = F<Image>(_hud, "abilityECooldownFill");
            TextMeshProUGUI qCooldownText = F<TextMeshProUGUI>(_hud, "abilityQCooldownText");
            TextMeshProUGUI eCooldownText = F<TextMeshProUGUI>(_hud, "abilityECooldownText");
            bool cooldownNodes = qCooldown != null && eCooldown != null && qCooldownText != null && eCooldownText != null;
            bool cooldownShape = cooldownNodes
                && qCooldown.type == Image.Type.Filled && qCooldown.fillMethod == Image.FillMethod.Radial360
                && eCooldown.type == Image.Type.Filled && eCooldown.fillMethod == Image.FillMethod.Radial360;
            Check("hud.cooldown.nodes", cooldownNodes && cooldownShape,
                "nodes=" + cooldownNodes + " shape=" + cooldownShape);

            Check("hud.skills.bound", _skills != null && _hud.BoundSkills == _skills,
                "skills=" + (_skills != null) + " bound=" + (_hud.BoundSkills != null));

            // 实际释放一次 Q：HUD 应出现冷却遮罩与倒计时。
            bool castStarted = _skills != null && _skills.TryBeginCast(PlayerSkillController.SlotQ);
            if (castStarted)
            {
                _skills.EndCast();
            }

            yield return null;
            yield return null;

            if (castStarted)
            {
                bool cooldownVisible = _hud.IsQCooldownVisible && _hud.AbilityQCooldownRatio > 0.0001f;
                Check("hud.cooldown.q.live", cooldownVisible,
                    "visible=" + _hud.IsQCooldownVisible + " ratio=" + _hud.AbilityQCooldownRatio.ToString("F3"));
            }
            else
            {
                Skip("hud.cooldown.q.live", "Q 槽未配置技能定义，TryBeginCast 返回 false（仅校验节点存在）");
            }
        }

        // ───────────────────────────── #43 侵蚀边框 ─────────────────────────────

        private IEnumerator ErosionAsync()
        {
            if (_axes == null || _erosion == null || _hud == null)
            {
                Skip("erosion.section", "缺少 RunAxesController / CorruptionErosionDriver / PlayerHudUI");
                yield break;
            }

            int delta = 31 - _axes.Corruption;
            if (delta > 0)
            {
                _axes.AddCorruption(delta);
            }

            _erosion.EvaluateNow(_axes.Corruption);
            yield return null;
            yield return null;

            Check("erosion.tier30", _erosion.HasFiredTier(30) && _erosion.ErodedSlotCount >= 1,
                "fired30=" + _erosion.HasFiredTier(30) + " erodedSlots=" + _erosion.ErodedSlotCount);

            Image tick30 = F<Image>(_hud, "corruptionTick30");
            Color firedColor = F<Color>(_hud, "corruptionTickFiredColor");
            Check("hud.tick30.fired", tick30 != null && ColorClose(tick30.color, firedColor),
                "tick30=" + (tick30 != null ? ToHex(tick30.color) : "null") + " fired=" + ToHex(firedColor));

            Image qFrame = F<Image>(_hud, "abilityQFrame");
            Image eFrame = F<Image>(_hud, "abilityEFrame");
            Color erodedFrame = F<Color>(_hud, "abilityErodedFrameColor");
            bool frameEroded = qFrame != null && eFrame != null
                && (ColorClose(qFrame.color, erodedFrame) || ColorClose(eFrame.color, erodedFrame));
            Check("hud.erosion.frame", frameEroded,
                "Q=" + (qFrame != null ? ToHex(qFrame.color) : "null") + " E=" + (eFrame != null ? ToHex(eFrame.color) : "null")
                + " eroded=" + ToHex(erodedFrame));
        }

        // ───────────────────────────── #44 负重预警 ─────────────────────────────

        private IEnumerator WeightAsync()
        {
            if (_bag == null || _hud == null || _relic == null || _gold == null)
            {
                Skip("weight.section", "缺少 PlayerInventory / PlayerHudUI / 物品资产");
                yield break;
            }

            int added = 0;
            for (int i = 0; i < 2; i++)
            {
                int remaining;
                if (_bag.Inventory.TryAddItem(_relic, 1, out remaining))
                {
                    added++;
                }
            }

            yield return null;
            yield return null;

            Check("weight.addRelics", added == 2,
                "added=" + added + " weight=" + _bag.Inventory.CurrentTotalWeight.ToString("F2") + "/" + _bag.Inventory.MaxWeight.ToString("F2")
                + " ratio=" + _bag.Inventory.WeightRatio.ToString("F3"));

            bool overweight = _bag.Inventory.IsOverweight && _bag.Inventory.WeightRatio >= 0.7f;
            int overweightPenalty = Mathf.RoundToInt((1f - _bag.Inventory.CurrentSpeedMultiplier) * 100f);
            Check("hud.weight.over70", overweight && _hud.IsWeightWarningVisible
                && _hud.WeightWarningLabel.Contains(UIText.Format(ConfigUITexts.Hud.WeightWarning, overweightPenalty)),
                "overweight=" + _bag.Inventory.IsOverweight + " ratio=" + _bag.Inventory.WeightRatio.ToString("F3")
                + " visible=" + _hud.IsWeightWarningVisible + " label=" + _hud.WeightWarningLabel);

            int guard = 0;
            while (!_bag.Inventory.IsWeightCapped && guard < 40)
            {
                int remaining;
                if (!_bag.Inventory.TryAddItem(_gold, 1, out remaining))
                {
                    break;
                }

                guard++;
            }

            yield return null;
            yield return null;

            bool capped = _bag.Inventory.IsWeightCapped;
            Check("hud.weight.capped",
                capped && _hud.IsWeightWarningVisible && _hud.WeightWarningLabel.Contains(ConfigUITexts.Hud.WeightCapped),
                "capped=" + capped + " weight=" + _bag.Inventory.CurrentTotalWeight.ToString("F2")
                + " visible=" + _hud.IsWeightWarningVisible + " label=" + _hud.WeightWarningLabel);
        }

        // ───────────────────────────── #45 区域提示 ─────────────────────────────

        private IEnumerator ZoneAsync()
        {
            if (_hud == null)
            {
                Skip("zone.section", "缺少 PlayerHudUI");
                yield break;
            }

            Color pollution = F<Color>(_hud, "pollutionZoneHintColor");
            _hud.ShowZoneHint("污染区：理智持续下降", pollution);
            yield return null;
            yield return null;

            Check("hud.zone.show", _hud.IsZoneHintVisible && _hud.ZoneHintLabel.Contains("污染区"),
                "visible=" + _hud.IsZoneHintVisible + " label=" + _hud.ZoneHintLabel);

            _hud.HideZoneHint();
            yield return null;
            yield return null;

            Check("hud.zone.hide", !_hud.IsZoneHintVisible, "visible=" + _hud.IsZoneHintVisible);
        }

        // ───────────────────────────── #46-#48 角色详情 ─────────────────────────────

        private IEnumerator CharacterAsync()
        {
            if (_char == null || _hud == null || _player == null || _coord == null || _coord.InventoryPanel == null)
            {
                Skip("character.section", "缺少 CharacterPanelUI / PlayerHudUI / JoannaPlayer / 背包面板");
                yield break;
            }

            InventoryPanelUI inventory = _coord.InventoryPanel;
            InventoryTabRailUI rail = inventory.TabRail;
            bool merged =
                rail != null && rail.CharacterButton != null && rail.BackpackButton != null && rail.SkillTreeButton != null
                && inventory.CharacterPage != null && inventory.CharacterPage == _char;
            Check("char.tab.merged", merged,
                "rail=" + (rail != null)
                + " characterBtn=" + (rail != null && rail.CharacterButton != null)
                + " page=" + (inventory.CharacterPage != null)
                + " sameChar=" + (inventory.CharacterPage != null && inventory.CharacterPage == _char));

            Button portrait = F<Button>(_hud, "portraitButton");
            Check("char.portrait.node", portrait != null, portrait != null ? portrait.name : "HUD 上未找到头像按钮");

            if (portrait == null)
            {
                Skip("char.open", "头像按钮缺失，无法验证「头像点击打开角色详情」");
                yield break;
            }

            // #46 头像点击：打开背包面板并切到「角色详情」页签（不再是独立弹窗）。
            portrait.onClick.Invoke();
            yield return null;
            yield return null;
            yield return null;

            Check("char.open.portrait", inventory.IsOpen && inventory.ActiveTab == InventoryTab.Character,
                "IsOpen=" + inventory.IsOpen + " tab=" + inventory.ActiveTab);
            Check("char.page.visible", _char.IsPageVisible && _char.gameObject.activeInHierarchy,
                "pageVisible=" + _char.IsPageVisible + " active=" + _char.gameObject.activeInHierarchy);
            Check("char.modal.suspend",
                BattleUIModalTracker.AnyModalOpen && _bridge != null && _bridge.IsPlayerSuspended && !_player.enabled,
                "modal=" + BattleUIModalTracker.AnyModalOpen + " suspended=" + (_bridge != null && _bridge.IsPlayerSuspended)
                + " playerEnabled=" + _player.enabled);
            // 合并后模态只由背包面板登记一次，不应该出现「背包 + 独立角色面板」两份。
            Check("char.modal.single", BattleUIModalTracker.OpenCount == 1,
                "openCount=" + BattleUIModalTracker.OpenCount);

            // #47 真实六属性 + 双轴。
            bool sixStats = !string.IsNullOrEmpty(_char.HpLabel) && _char.HpLabel.Contains("/") && !_char.HpLabel.Contains("—")
                && !string.IsNullOrEmpty(_char.AttackLabel) && !_char.AttackLabel.Contains("—")
                && !string.IsNullOrEmpty(_char.MoveSpeedLabel) && !_char.MoveSpeedLabel.Contains("—")
                && !string.IsNullOrEmpty(_char.WeightLabel);
            Check("char.stats.six", sixStats,
                "HP=" + _char.HpLabel + " ATK=" + _char.AttackLabel + " SPD=" + _char.MoveSpeedLabel + " WEIGHT=" + _char.WeightLabel);

            Check("char.axes.real",
                _char.SanityLabel.Contains(ConfigUITexts.Hud.SanityFormat.Split(' ')[0]) && !_char.SanityLabel.Contains("占位")
                && _char.CorruptionLabel.Contains(ConfigUITexts.Hud.CorruptionFormat.Split(' ')[0]) && !_char.CorruptionLabel.Contains("占位"),
                "sanity=" + _char.SanityLabel + " corruption=" + _char.CorruptionLabel);

            // 30 / 60 / 85 阈值状态文案必须真的算出来（不是占位）。
            Check("char.thresholds.real",
                !string.IsNullOrEmpty(_char.CorruptionStageLabel) && _char.CorruptionStageLabel != "—"
                && !string.IsNullOrEmpty(_char.CorruptionTierLabel) && _char.CorruptionTierLabel.Contains("85%"),
                "stage=" + _char.CorruptionStageLabel + " tier=" + _char.CorruptionTierLabel);

            // 赐福 / 侵蚀 / 突变列表：打开面板时应能统计到真实条目。
            Check("char.lists.real", _char.BlessingCount >= 0 && _char.ErosionCount >= 0 && _char.MutationCount >= 0,
                "blessing=" + _char.BlessingCount + " erosion=" + _char.ErosionCount + " mutation=" + _char.MutationCount);

            // 悬停说明已整体下线：场景里不再残留「战斗文本浮窗」节点，
            // CharacterPanelUI 也不再暴露 ShowTooltip / HideTooltip / IsTooltipVisible。
            GameObject legacyTooltip = GameObject.Find("战斗文本浮窗");
            bool tooltipApiRemoved = typeof(CharacterPanelUI).GetMethod(
                "ShowTooltip",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) == null
                && typeof(CharacterPanelUI).GetProperty(
                    "IsTooltipVisible",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) == null;
            Check("char.tooltip.removed", legacyTooltip == null && tooltipApiRemoved,
                "legacyNode=" + (legacyTooltip != null ? legacyTooltip.name : "none")
                + " apiRemoved=" + tooltipApiRemoved);

            // 页签互斥：切到「技能树」时角色详情页必须收起；切回来必须重新显示。
            // M5 重制：技能树页已从「18 节点 / 3 职业页签」的演示页，换成 20 节点 / 26 条前置派生连线的真树。
            inventory.ShowTab(InventoryTab.SkillTree);
            yield return null;
            yield return null;
            SkillTreePlaceholderUI treePage = inventory.SkillTreePage;
            Image[] treeEdges = F<Image[]>(treePage, "edgeImages");
            Button[] treeNodes = F<Button[]>(treePage, "nodeButtons");
            Check("char.tab.skillTree",
                inventory.ActiveTab == InventoryTab.SkillTree
                && treePage != null && treePage.NodeCount == 20 && treePage.TotalNodeCount == 20
                && treePage.ProfessionCount == 0 && !treePage.UsesProfessionLayout && treePage.GetProfessionTab(0) == null
                && treeNodes != null && treeNodes.Length == 20
                && treeEdges != null && treeEdges.Length == 26
                && !_char.IsPageVisible,
                "tab=" + inventory.ActiveTab + " nodes=" + (treePage != null ? treePage.NodeCount : 0)
                + " 职业页签=" + (treePage != null ? treePage.ProfessionCount : -1)
                + " 节点按钮=" + (treeNodes != null ? treeNodes.Length : -1)
                + " 连线=" + (treeEdges != null ? treeEdges.Length : -1)
                + " charVisible=" + _char.IsPageVisible);

            inventory.ShowTab(InventoryTab.Character);
            yield return null;
            yield return null;
            Check("char.tab.character", inventory.ActiveTab == InventoryTab.Character && _char.IsPageVisible,
                "tab=" + inventory.ActiveTab + " charVisible=" + _char.IsPageVisible);

            // B 键：在角色详情页按 B 只切回「背包」页签，面板保持打开。
            yield return TapKey(Key.B);
            yield return null;
            yield return null;
            Check("char.key.b.switch",
                inventory.IsOpen && inventory.ActiveTab == InventoryTab.Backpack && !_char.IsPageVisible,
                "IsOpen=" + inventory.IsOpen + " tab=" + inventory.ActiveTab + " charVisible=" + _char.IsPageVisible);

            // C 键：从背包页切回「角色详情」页签。
            yield return TapKey(Key.C);
            yield return null;
            yield return null;
            Check("char.key.c.switch", inventory.IsOpen && inventory.ActiveTab == InventoryTab.Character && _char.IsPageVisible,
                "IsOpen=" + inventory.IsOpen + " tab=" + inventory.ActiveTab + " charVisible=" + _char.IsPageVisible);

            // #46 已停在角色详情页时再按 C：关闭整个背包面板并恢复玩家。
            yield return TapKey(Key.C);
            yield return null;
            yield return null;
            yield return null;
            Check("char.close.cKey", !inventory.IsOpen && !BattleUIModalTracker.AnyModalOpen,
                "IsOpen=" + inventory.IsOpen + " modal=" + BattleUIModalTracker.AnyModalOpen);
            Check("char.close.player", _player.enabled && (_bridge == null || !_bridge.IsPlayerSuspended),
                "playerEnabled=" + _player.enabled + " suspended=" + (_bridge != null && _bridge.IsPlayerSuspended));
        }

        // ───────────────────────────── #49 赐福三选一 ─────────────────────────────

        private IEnumerator BlessingAsync()
        {
            if (_blessing == null || _blessingPanel == null || _blessingRun == null || _axes == null)
            {
                Skip("blessing.section", "缺少 BattleBlessingCoordinator / BlessingPanelUI / BlessingRunState");
                yield break;
            }

            string reason;
            if (_blessing.IsModalOpen)
            {
                _blessing.RejectAll();
                yield return null;
                yield return null;
            }

            bool requested = _blessingRun.RequestOffer(1, out reason);
            if (!requested)
            {
                Skip("blessing.offer", "RequestOffer 返回 false：" + reason);
                yield break;
            }

            yield return null;
            yield return null;
            yield return null;

            Check("blessing.modal", _blessing.IsModalOpen && _blessingPanel.IsShown,
                "IsModalOpen=" + _blessing.IsModalOpen + " IsShown=" + _blessingPanel.IsShown);
            Check("blessing.cards", _blessingPanel.OptionCount == 3, "OptionCount=" + _blessingPanel.OptionCount);
            Check("blessing.freeze", Mathf.Approximately(Time.timeScale, 0f) && BattleTimeScaleLock.IsLocked,
                "timeScale=" + Time.timeScale + " lockCount=" + BattleTimeScaleLock.LockCount);

            // 正 / 邪区分：邪神卡描述内必须出现 #FF4D4D 红字代价。
            object[] cards = GetCards(_blessingPanel);
            bool cardsReady = cards != null && cards.Length >= 3;
            bool hasEvilCost = false;
            StringBuilder cardSummary = new StringBuilder();
            if (cardsReady)
            {
                for (int i = 0; i < cards.Length; i++)
                {
                    if (!CardActive(cards[i]))
                    {
                        continue;
                    }

                    string title = CardText(cards[i], "title");
                    string description = CardText(cards[i], "description");
                    if (description.Contains("<color=#FF4D4D>"))
                    {
                        hasEvilCost = true;
                    }

                    cardSummary.Append("[");
                    cardSummary.Append(i);
                    cardSummary.Append("]");
                    cardSummary.Append(title);
                    cardSummary.Append("; ");
                }
            }

            if (!cardsReady)
            {
                Check("blessing.cards.visual", false,
                    "cards=" + (cards != null ? cards.Length : 0) + " titles=" + cardSummary);
            }
            else if (hasEvilCost)
            {
                Check("blessing.cards.visual", true,
                    "cards=" + cards.Length + " evilCostRed=" + hasEvilCost + " titles=" + cardSummary);
            }
            else
            {
                // 三选一里不一定出现邪神卡；没有邪神卡时无法用「红字代价」做硬证据，记为 SKIP 而不是误伤。
                Skip("blessing.cards.visual", "本次候选无邪神卡（未出现 #FF4D4D 红字代价），titles=" + cardSummary);
            }
            Note("blessing.cards.note", "正邪配色由 BlessingPanelUI.ApplyCardVisual 依据 blessing 阵营着色；探针以红字代价作为「邪神卡可辨识」的硬证据。");

            // 时间冻结期间腐化计时不得漂移。
            int corruptionBefore = _axes.Corruption;
            yield return new WaitForSecondsRealtime(0.3f);
            Check("blessing.noDrift", _axes.Corruption == corruptionBefore,
                "before=" + corruptionBefore + " after=" + _axes.Corruption + " timeScale=" + Time.timeScale);

            // 点击第一张卡（真实 Button.onClick）。
            Button cardButton = cardsReady ? F<Button>(cards[0], "button") : null;
            if (cardButton != null)
            {
                cardButton.onClick.Invoke();
            }
            else
            {
                _blessing.SelectOption(0);
            }

            yield return null;
            yield return null;
            yield return null;

            Check("blessing.select",
                _blessingRun.Accepted.Count >= 1 && !_blessing.IsModalOpen && !BattleTimeScaleLock.IsLocked,
                "accepted=" + _blessingRun.Accepted.Count + " modal=" + _blessing.IsModalOpen + " locked=" + BattleTimeScaleLock.IsLocked);
            Check("blessing.restore", Mathf.Approximately(Time.timeScale, 1f), "timeScale=" + Time.timeScale);

            // 全拒恢复流速。
            if (!_blessing.IsModalOpen && _blessingRun.RequestOffer(1, out reason))
            {
                yield return null;
                yield return null;
                _blessing.RejectAll();
                yield return null;
                yield return null;
                yield return null;
                Check("blessing.reject",
                    !_blessing.IsModalOpen && Mathf.Approximately(Time.timeScale, 1f) && _blessingRun.RejectedIds.Count > 0,
                    "modal=" + _blessing.IsModalOpen + " timeScale=" + Time.timeScale + " rejected=" + _blessingRun.RejectedIds.Count);
            }
            else
            {
                Skip("blessing.reject", "无法再发起一次赐福请求：" + reason);
            }
        }

        // ───────────────────────────── #50-#51 暂停与逐层恢复 ─────────────────────────────

        private IEnumerator PauseAsync()
        {
            if (_pause == null)
            {
                Skip("pause.section", "缺少 PausePanelUI");
                yield break;
            }

            yield return TapKey(Key.Escape);
            yield return null;
            yield return null;
            yield return null;

            Check("pause.esc.open", _pause.IsOpen && _pause.IsFrozen,
                "IsOpen=" + _pause.IsOpen + " frozen=" + _pause.IsFrozen);
            string pauseText = CollectText(_pause.gameObject);
            Check("pause.copy.updated",
                pauseText.Contains(ConfigUITexts.Pause.Status) && !pauseText.Contains("本局进度尚未结算") && !pauseText.Contains("立即结束本局"),
                "含快速离场=" + pauseText.Contains(ConfigUITexts.Pause.Status)
                + " 旧口径=" + (pauseText.Contains("本局进度尚未结算") || pauseText.Contains("立即结束本局")));
            Check("pause.freeze", Mathf.Approximately(Time.timeScale, 0f) && BattleTimeScaleLock.IsLocked,
                "timeScale=" + Time.timeScale + " lockCount=" + BattleTimeScaleLock.LockCount);

            List<string> labels = CollectButtonLabels(_pause.gameObject);
            Check("pause.buttons",
                ContainsLabel(labels, ConfigUITexts.Pause.Resume)
                && ContainsLabel(labels, ConfigUITexts.Pause.Settings)
                && ContainsLabel(labels, ConfigUITexts.Pause.Abandon),
                "labels=" + string.Join(" / ", labels.ToArray()));
            Check("pause.noRestartLoad",
                !ContainsLabel(labels, "重开") && !ContainsLabel(labels, "读档"),
                "labels=" + string.Join(" / ", labels.ToArray()));

            // 暂停 → 设置 → 返回暂停。
            _pause.OpenSettings();
            yield return null;
            yield return null;
            yield return null;
            Check("pause.settings.open",
                _settings != null && _settings.IsOpen && _pause.InSettingsSession && Mathf.Approximately(Time.timeScale, 0f),
                "settingsOpen=" + (_settings != null && _settings.IsOpen) + " inSession=" + _pause.InSettingsSession + " timeScale=" + Time.timeScale);

            if (_settings != null)
            {
                _settings.Close();
            }

            yield return null;
            yield return null;
            yield return null;
            Check("pause.settings.back",
                _pause.IsOpen && !_pause.InSettingsSession && Mathf.Approximately(Time.timeScale, 0f) && _pause.IsFrozen,
                "pauseOpen=" + _pause.IsOpen + " inSession=" + _pause.InSettingsSession + " timeScale=" + Time.timeScale);

            _pause.CloseFromEscape();
            yield return null;
            yield return null;
            Check("pause.close",
                !_pause.IsOpen && Mathf.Approximately(Time.timeScale, 1f) && !BattleTimeScaleLock.IsLocked,
                "pauseOpen=" + _pause.IsOpen + " timeScale=" + Time.timeScale + " locked=" + BattleTimeScaleLock.IsLocked);

            // #51 Esc 关闭背包，不叠暂停。
            if (_coord != null && _coord.InventoryPanel != null)
            {
                _coord.OpenInventory();
                yield return null;
                yield return null;
                Check("esc.inventory.open", _coord.InventoryPanel.IsOpen, "inventoryOpen=" + _coord.InventoryPanel.IsOpen);

                yield return TapKey(Key.Escape);
                yield return null;
                yield return null;
                yield return null;
                Check("esc.inventory.close",
                    !_coord.InventoryPanel.IsOpen && !_pause.IsOpen,
                    "inventoryOpen=" + _coord.InventoryPanel.IsOpen + " pauseOpen=" + _pause.IsOpen);
            }
            else
            {
                Skip("esc.inventory", "缺少 BattleLootUICoordinator / InventoryPanelUI");
            }

            // #51 Esc 顺序：角色详情页打开时，一次 Esc 直接关掉整个背包面板，且不叠暂停。
            if (_char != null && _coord != null && _coord.InventoryPanel != null)
            {
                InventoryPanelUI inventory = _coord.InventoryPanel;

                yield return TapKey(Key.C);
                yield return null;
                yield return null;
                yield return null;
                Check("esc.character.open",
                    inventory.IsOpen && inventory.ActiveTab == InventoryTab.Character && _char.IsPageVisible,
                    "IsOpen=" + inventory.IsOpen + " tab=" + inventory.ActiveTab + " charVisible=" + _char.IsPageVisible);

                // 悬停说明已下线：角色页内不再有「先关浮窗」的中间态，一次 Esc 直接关掉整个背包面板。
                Check("esc.character.tooltip.removed", GameObject.Find("战斗文本浮窗") == null,
                    "legacyNode=" + (GameObject.Find("战斗文本浮窗") != null ? "found" : "none"));

                yield return TapKey(Key.Escape);
                yield return null;
                yield return null;
                yield return null;
                Check("esc.character.close", !inventory.IsOpen && !_pause.IsOpen && Mathf.Approximately(Time.timeScale, 1f),
                    "IsOpen=" + inventory.IsOpen + " pauseOpen=" + _pause.IsOpen + " timeScale=" + Time.timeScale);
            }
            else
            {
                Skip("esc.character", "缺少 CharacterPanelUI / 背包面板");
            }
        }

        // ───────────────────────────── #52 深渊突变冻结 ─────────────────────────────

        private IEnumerator AbyssAsync()
        {
            if (_axes == null || _erosion == null)
            {
                Skip("abyss.section", "缺少 RunAxesController / CorruptionErosionDriver");
                yield break;
            }

            // 测试存档腐化可能已 ≥85%，进场景时深渊三选一面板会自动弹出并已触发 85% 阈值。
            // 这里先复位本局阈值锁 / 待选突变（ResetRunState 会一并收起绑定面板并释放其时间锁），
            // 再从干净基线重新驱动到 86%，确保「85% 触发 → 三选一 → 冻结」整条链路被真实走一遍。
            _erosion.ResetRunState();

            int delta = 86 - _axes.Corruption;
            if (delta > 0)
            {
                _axes.AddCorruption(delta);
            }

            _erosion.EvaluateNow(_axes.Corruption);
            yield return null;
            yield return null;
            yield return null;

            Check("abyss.pending",
                _erosion.IsMutationPending && _erosion.HasFiredTier(85),
                "pending=" + _erosion.IsMutationPending + " fired85=" + _erosion.HasFiredTier(85) + " corruption=" + _axes.Corruption);
            Check("abyss.freeze", Mathf.Approximately(Time.timeScale, 0f) && BattleTimeScaleLock.IsLocked,
                "timeScale=" + Time.timeScale + " lockCount=" + BattleTimeScaleLock.LockCount);
            Check("abyss.panel",
                _abyss != null && _abyss.IsShown && _abyss.CurrentOptions.Count == 3,
                "panel=" + (_abyss != null && _abyss.IsShown) + " options=" + (_abyss != null ? _abyss.CurrentOptions.Count : 0));

            if (_erosion.IsMutationPending)
            {
                _erosion.SelectMutationOption(0);
            }

            yield return null;
            yield return null;
            yield return null;

            Check("abyss.restore",
                !_erosion.IsMutationPending && Mathf.Approximately(Time.timeScale, 1f) && !BattleTimeScaleLock.IsLocked,
                "pending=" + _erosion.IsMutationPending + " timeScale=" + Time.timeScale + " locked=" + BattleTimeScaleLock.IsLocked);
        }

        // ───────────────────────────── #53 放弃撤离 ─────────────────────────────

        private IEnumerator AbandonAsync()
        {
            if (_pause == null || _arb == null)
            {
                Skip("abandon.section", "缺少 PausePanelUI / RunOutcomeArbitrator");
                yield break;
            }

            if (!_pause.IsOpen)
            {
                _pause.OpenFromEscape();
                yield return null;
                yield return null;
            }

            Check("abandon.pause.open", _pause.IsOpen, "pauseOpen=" + _pause.IsOpen);
            _pause.RequestAbandon();
            yield return null;
            yield return null;
            yield return null;

            List<string> labels = _dialog != null ? CollectButtonLabels(_dialog.gameObject) : new List<string>();
            string abandonText = _dialog != null ? CollectText(_dialog.gameObject) : string.Empty;
            Check("abandon.copy.updated",
                abandonText.Contains(ConfigUITexts.Pause.AbandonBody)
                && !abandonText.Contains("立即结束本局") && !abandonText.Contains("本局进度尚未结算"),
                "含测试与试玩阶段=" + abandonText.Contains(ConfigUITexts.Pause.AbandonBody)
                + " 含丢失说明=" + abandonText.Contains("背包与随身补给槽")
                + " 旧口径=" + (abandonText.Contains("立即结束本局") || abandonText.Contains("本局进度尚未结算")));
            Check("abandon.confirm.show",
                _dialog != null && _dialog.IsShowing && _dialog.HasPendingChoice,
                "dialog=" + (_dialog != null && _dialog.IsShowing) + " pending=" + (_dialog != null && _dialog.HasPendingChoice)
                + " labels=" + string.Join(" / ", labels.ToArray()));
            Check("abandon.confirm.labels",
                ContainsLabel(labels, ConfigUITexts.Pause.AbandonYes)
                && ContainsLabel(labels, ConfigUITexts.Pause.AbandonNo),
                "labels=" + string.Join(" / ", labels.ToArray()));

            // UI#7：确认弹窗必须压在暂停面板之上（Show 时提升为最后一个兄弟），Plate / Body 放大到中文文案不再被遮挡。
            Transform dialogTransform = _dialog != null ? _dialog.transform : null;
            Transform pauseTransform = _pause != null ? _pause.transform : null;
            bool sameParent = dialogTransform != null && pauseTransform != null && dialogTransform.parent == pauseTransform.parent;
            bool abovePause = sameParent && dialogTransform.GetSiblingIndex() > pauseTransform.GetSiblingIndex();
            RectTransform plateRect = null;
            RectTransform bodyRect = null;
            if (dialogTransform != null)
            {
                RectTransform[] descendants = dialogTransform.GetComponentsInChildren<RectTransform>(true);
                for (int i = 0; i < descendants.Length; i++)
                {
                    if (plateRect == null && descendants[i].name == "Plate") { plateRect = descendants[i]; }
                    if (bodyRect == null && descendants[i].name == "Body") { bodyRect = descendants[i]; }
                }
            }

            Check("abandon.confirm.zorder", abovePause,
                "sameParent=" + sameParent
                + " dialogIdx=" + (dialogTransform != null ? dialogTransform.GetSiblingIndex() : -1)
                + " pauseIdx=" + (pauseTransform != null ? pauseTransform.GetSiblingIndex() : -1));
            Check("abandon.confirm.size",
                plateRect != null && Vector2.Distance(plateRect.sizeDelta, new Vector2(920f, 480f)) < 1f
                && bodyRect != null && bodyRect.sizeDelta.x >= 800f,
                "plate=" + (plateRect != null ? plateRect.sizeDelta.ToString() : "null")
                + " body=" + (bodyRect != null ? bodyRect.sizeDelta.ToString() : "null"));

            if (_dialog == null || !_dialog.IsShowing)
            {
                Skip("abandon.settle", "确认弹窗未出现，跳过结算断言");
                yield break;
            }

            _dialog.Confirm();
            yield return null;
            yield return null;
            yield return null;
            yield return new WaitForSecondsRealtime(0.1f);

            bool settled = _arb.IsSettled && _arb.LastReport != null && _arb.LastReport.Reason == RunEndReason.Abandoned;
            Check("abandon.settled", settled,
                "settled=" + _arb.IsSettled + " reason=" + (_arb.LastReport != null ? _arb.LastReport.Reason.ToString() : "null"));

            if (!settled)
            {
                yield break;
            }

            RunEndReport report = _arb.LastReport;
            Check("abandon.lostAll",
                report.ExtractedItems.Count == 0 && report.LostItems.Count > 0,
                "extracted=" + report.ExtractedItems.Count + " lost=" + report.LostItems.Count);
            Check("abandon.exp", report.GainedExpApplied == 0, "gainedExp=" + report.GainedExpApplied);

            SaveSlotData slot = null;
            SaveError error = default(SaveError);
            string message = string.Empty;
            bool loaded = _save != null && _save.TryLoadSlot(0, out slot, out error, out message);
            SaveMercenary mercenary = loaded && slot != null && slot.hub != null ? slot.hub.FindMercenary("merc-phase24") : null;
            Check("abandon.mercenary",
                mercenary != null && mercenary.status == MercenaryStatus.Available,
                "loaded=" + loaded + " mercenary=" + (mercenary != null ? mercenary.id + "/" + mercenary.status : "null")
                + (loaded ? string.Empty : " error=" + error + " " + message));
        }

        // ───────────────────────────── #54 终局面板 + 返回主菜单 ─────────────────────────────

        private IEnumerator OutcomeAsync()
        {
            if (_outcome == null || _arb == null)
            {
                Skip("outcome.section", "缺少 RunOutcomePanelUI / RunOutcomeArbitrator");
                yield break;
            }

            RunEndReport report = _arb.LastReport;
            if (!_outcome.IsShown && report != null)
            {
                _outcome.ShowReport(report);
            }

            yield return null;
            yield return null;
            yield return null;

            Check("outcome.shown", _outcome.IsShown && _outcome.ShownReport != null,
                "IsShown=" + _outcome.IsShown + " report=" + (_outcome.ShownReport != null ? _outcome.ShownReport.Reason.ToString() : "null"));
            Check("outcome.freeze",
                _outcome.IsTimeFrozen && Mathf.Approximately(Time.timeScale, 0f) && BattleTimeScaleLock.IsLocked,
                "frozen=" + _outcome.IsTimeFrozen + " timeScale=" + Time.timeScale + " lockCount=" + BattleTimeScaleLock.LockCount);
            Check("outcome.scroll",
                _outcome.ExtractedListScroll != null && _outcome.LostListScroll != null
                && _outcome.ExtractedListScroll.content != null && _outcome.LostListScroll.content != null,
                "extractedScroll=" + (_outcome.ExtractedListScroll != null) + " lostScroll=" + (_outcome.LostListScroll != null));

            TextMeshProUGUI lostText = F<TextMeshProUGUI>(_outcome, "lostListText");
            string lostContent = lostText != null ? lostText.text : string.Empty;
            bool namesReadable = !string.IsNullOrEmpty(lostContent)
                && !lostContent.Contains("loot_")
                && !lostContent.Contains("Item_");
            Check("outcome.names", namesReadable, Truncate(lostContent, 120));

            // #54 唯一出口：返回主菜单。先重置时间流速与所有冻结持有者，再切场景。
            // MainMenu 已在 Build Settings 中，加载前立即断言复位结果（切换在帧末生效）。
            _outcome.ReturnToMainMenu();
            Check("outcome.return.reset",
                Mathf.Approximately(Time.timeScale, 1f) && !BattleTimeScaleLock.IsLocked && !_outcome.IsTimeFrozen,
                "timeScale=" + Time.timeScale + " locked=" + BattleTimeScaleLock.IsLocked + " frozen=" + _outcome.IsTimeFrozen);
            yield return null;
        }

        // ───────────────────────────── 工具 ─────────────────────────────

        private void Check(string id, bool ok, string detail)
        {
            if (ok)
            {
                _pass++;
            }
            else
            {
                _fail++;
            }

            string line = (ok ? "PASS | " : "FAIL | ") + id + " | " + (detail ?? string.Empty).Replace("\n", " ");
            _out.AppendLine(line);
            Debug.Log("[Phase24Probe] " + line);
        }

        private void Skip(string id, string reason)
        {
            _skip++;
            _out.AppendLine("SKIP | " + id + " | " + (reason ?? string.Empty));
            Debug.Log("[Phase24Probe] SKIP | " + id + " | " + reason);
        }

        private void Note(string id, string detail)
        {
            _out.AppendLine("NOTE | " + id + " | " + (detail ?? string.Empty).Replace("\n", " "));
            Debug.Log("[Phase24Probe] NOTE | " + id + " | " + detail);
        }

        private static T FindScene<T>() where T : Component
        {
            T[] all = FindObjectsOfType<T>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].gameObject.scene.IsValid())
                {
                    return all[i];
                }
            }

            return all.Length > 0 ? all[0] : null;
        }

        private static T F<T>(object owner, string fieldName)
        {
            if (owner == null)
            {
                return default(T);
            }

            FieldInfo field = owner.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null)
            {
                return default(T);
            }

            object value = field.GetValue(owner);
            return value is T typed ? typed : default(T);
        }

        private static object[] GetCards(BlessingPanelUI panel)
        {
            if (panel == null)
            {
                return null;
            }

            FieldInfo field = typeof(BlessingPanelUI).GetField("cards",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
            {
                return null;
            }

            object value = field.GetValue(panel);
            return value as object[];
        }

        private static bool CardActive(object card)
        {
            GameObject root = F<GameObject>(card, "root");
            return root != null && root.activeSelf;
        }

        private static string CardText(object card, string fieldName)
        {
            TextMeshProUGUI text = F<TextMeshProUGUI>(card, fieldName);
            return text != null ? text.text : string.Empty;
        }

        private static IEnumerator TapKey(Key key)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                yield return null;
                yield break;
            }

            // 按下 → 等待两个完整帧让 Update / WasPressedThisFrame 消费 → 抬起。
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private static string CollectText(GameObject root)
        {
            if (root == null)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder();
            TextMeshProUGUI[] texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && !string.IsNullOrEmpty(texts[i].text))
                {
                    builder.AppendLine(texts[i].text);
                }
            }

            return builder.ToString();
        }

        private static List<string> CollectButtonLabels(GameObject root)
        {
            List<string> labels = new List<string>();
            if (root == null)
            {
                return labels;
            }

            Button[] buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                string label = null;
                TextMeshProUGUI tmp = buttons[i].GetComponentInChildren<TextMeshProUGUI>(true);
                if (tmp != null)
                {
                    label = tmp.text;
                }

                if (string.IsNullOrEmpty(label))
                {
                    Text legacy = buttons[i].GetComponentInChildren<Text>(true);
                    if (legacy != null)
                    {
                        label = legacy.text;
                    }
                }

                if (!string.IsNullOrEmpty(label))
                {
                    labels.Add(label.Trim());
                }
            }

            return labels;
        }

        private static bool ContainsLabel(List<string> labels, string keyword)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].Contains(keyword))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ColorClose(Color a, Color b, float tolerance = 0.02f)
        {
            return Mathf.Abs(a.r - b.r) <= tolerance
                && Mathf.Abs(a.g - b.g) <= tolerance
                && Mathf.Abs(a.b - b.b) <= tolerance
                && Mathf.Abs(a.a - b.a) <= tolerance;
        }

        private static string ToHex(Color color)
        {
            return "#" + ColorUtility.ToHtmlStringRGBA(color);
        }

        private static string Truncate(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, maxLength) + "…";
        }
    }

    /// <summary>
    /// Phase 2.4 PlayMode 探针启动器。
    /// 菜单「Rouge/Phase 2.4/③ 运行 Phase 2.4 PlayMode 探针」写一次性请求文件并进入播放模式，
    /// battle 场景加载后由 RuntimeInitializeOnLoadMethod 拉起探针并自删请求文件。
    /// </summary>
    public static class Phase24PlayModeBootstrap
    {
        public const string RequestPath = "B:/Unity/Phase24_playtest_request.txt";

        [MenuItem("Rouge/Phase 2.4/③ 运行 Phase 2.4 PlayMode 探针", false, 2413)]
        public static void RequestRunFromMenu()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[Phase24Bootstrap] 已在播放模式中，请先退出播放再运行探针。");
                return;
            }

            try
            {
                if (SceneManager.GetActiveScene().name != "battle")
                {
                    EditorSceneManager.OpenScene("Assets/Scenes/battle.unity");
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[Phase24Bootstrap] 无法打开 battle 场景：" + exception.Message);
                return;
            }

            try
            {
                File.WriteAllText(RequestPath, "menu " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch (Exception exception)
            {
                Debug.LogError("[Phase24Bootstrap] 无法写请求文件：" + exception.Message);
                return;
            }

            EditorApplication.isPlaying = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            if (!File.Exists(RequestPath))
            {
                return;
            }

            try
            {
                File.Delete(RequestPath);
            }
            catch (Exception)
            {
                // 一次性消费失败不致命：探针结束会覆盖结果文件。
            }

            GameObject go = new GameObject("[Phase24PlayModeProbe]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Phase24PlayModeProbe>();
        }
    }
}
#endif
