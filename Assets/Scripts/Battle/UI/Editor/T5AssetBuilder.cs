#if UNITY_EDITOR
using System;
using System.IO;
using Rouge.Battle.Combat;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Battle.UI;
using Rouge.Core.Data;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Rouge.EditorTools
{
    /// <summary>T5 阶段一：创建 ScriptableObject 资产、搜刮预制体，并补齐角色预制体组件。</summary>
    public static class T5AssetBuilder
    {
        public const string SoRoot = "Assets/ScriptableObjects";
        public const string PrefabRoot = "Assets/Prefabs";
        public const string ChestSpritePath = "Assets/Sprites/ExtraAnimations#2/ExtraAnimations/OpenChest/Chest/Chest.png";
        public const string ChestOpenSpritePath = "Assets/Sprites/ExtraAnimations#2/ExtraAnimations/OpenChest/Chest/ChestOpen.png";
        public const string IconCoin = "Assets/DarkPixelRPGUI/Artwok/Icons/32_coin.png";
        public const string IconPotion = "Assets/DarkPixelRPGUI/Artwok/Icons/12_potion.png";
        public const string IconStone = "Assets/DarkPixelRPGUI/Artwok/Icons/33_stone.png";
        public const string IconMagic = "Assets/DarkPixelRPGUI/Artwok/Icons/69_magic.png";

        public static void BuildAll()
        {
            T5Util.Status("assets:start");
            EnsureFolders();

            // 先把九宫格切片写进导入设置（幂等，已切好的会跳过），再创建其余资产，
            // 保证后面构建器取到的 Sprite 已经带 border。
            T5NineSlice.ApplyAll();

            InventoryConfigSO inventoryConfig = BuildInventoryConfig();

            // 运行时道具资产（Assets/ScriptableObjects/Items/）只读取、不重建：
            // 2026-11-30 19:48 的域重载自动重建曾把 Item_HolyCharm 的 buildFamily/buildModifiers 覆盖为空，
            // 导致同族同级 Build 无法融合。自动链路缺失这些资产时直接中止，交给人工/显式重置处理。
            ItemDefinitionSO gold = LoadExistingItem("Items/Item_GoldCoin.asset");
            ItemDefinitionSO potion = LoadExistingItem("Items/Item_HealPotion.asset");
            ItemDefinitionSO relic = LoadExistingItem("Items/Item_HeavyRelic.asset");
            ItemDefinitionSO charm = LoadExistingItem("Items/Item_HolyCharm.asset");
            if (gold == null || potion == null || relic == null || charm == null)
            {
                T5Util.Status("assets:abort (Items/ 资产缺失；自动重建禁止写运行时道具资产)");
                return;
            }

            LootContainerConfigSO normal = BuildLootConfig("Loot/LootConfig_NormalChest.asset", ContainerType.Normal, 1.5f, 8.5f, true, 30, 0.4f, false, 99,
                new LootDropEntry(gold, 10, 3, 6),
                new LootDropEntry(potion, 6, 1, 2),
                new LootDropEntry(relic, 4, 1, 1),
                new LootDropEntry(charm, 2, 1, 1));

            LootContainerConfigSO hidden = BuildLootConfig("Loot/LootConfig_HiddenChest.asset", ContainerType.Hidden, 2.0f, 9.5f, true, 30, 0.4f, false, 99,
                new LootDropEntry(gold, 8, 5, 9),
                new LootDropEntry(potion, 4, 1, 2),
                new LootDropEntry(relic, 3, 1, 1),
                new LootDropEntry(charm, 5, 1, 1));

            T5Util.SaveAssets();
            T5Util.Log("assets flushed before prefab build");

            GameObject worldLoot = BuildWorldLootPrefab(gold);
            GameObject ripple = BuildSoundRipplePrefab();
            BuildChestPrefab("Loot/NormalChest.prefab", "NormalChest", normal, worldLoot, ripple, false);
            BuildChestPrefab("Loot/HiddenChest.prefab", "HiddenChest", hidden, worldLoot, ripple, true);
            BuildInventorySlotPrefab();
            BuildLootEntryPrefab();
            UpdateJoannaPrefab(inventoryConfig);
            UpdateSkeletonPrefab(gold, potion);

            T5Util.SaveAssets();
            T5Util.Status("assets:done");
        }

        private static void EnsureFolders()
        {
            T5Util.EnsureFolder(SoRoot);
            T5Util.EnsureFolder(SoRoot + "/Configs");
            T5Util.EnsureFolder(SoRoot + "/Items");
            T5Util.EnsureFolder(SoRoot + "/Loot");
            T5Util.EnsureFolder(PrefabRoot + "/Loot");
            T5Util.EnsureFolder(PrefabRoot + "/UI");
            T5Util.EnsureFolder("Assets/Materials");
        }

        private static InventoryConfigSO BuildInventoryConfig()
        {
            const string path = SoRoot + "/Configs/InventoryConfig_Default.asset";
            InventoryConfigSO asset = (InventoryConfigSO)T5Util.CreateOrReplace(typeof(InventoryConfigSO), path);
            SerializedObject so = new SerializedObject(asset);
            T5Util.SetInt(so, "mainCapacity", 11);
            T5Util.SetInt(so, "safeSlotCount", 2);
            T5Util.SetInt(so, "quickSlotCount", 1);
            T5Util.SetFloat(so, "overweightRatio", 0.7f);
            T5Util.SetFloat(so, "overweightSpeedMultiplier", 0.85f);
            T5Util.SetFloat(so, "maxWeight", 10f);
            T5Util.Apply(so);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            T5Util.Log("built inventory config: " + path + " main=" + asset.mainCapacity + " safe=" + asset.safeSlotCount + " maxWeight=" + asset.maxWeight);
            return asset;
        }

        /// <summary>
        /// 读取 Assets/ScriptableObjects/Items/ 下已存在的运行时道具资产。
        /// 自动重建链路禁止创建 / 覆盖这些资产（见 <see cref="BuildAll"/> 注释），缺失时返回 null。
        /// </summary>
        private static ItemDefinitionSO LoadExistingItem(string relativePath)
        {
            string path = SoRoot + "/" + relativePath;
            ItemDefinitionSO asset = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(path);
            if (asset == null)
            {
                T5Util.Status("missing item asset (auto-rebuild never writes Items/): " + path);
                return null;
            }

            return asset;
        }

        /// <summary>仅供显式重置流程使用的道具构建；自动重建链路禁止调用（会覆盖运行时道具数据，见 BuildAll 注释）。</summary>
        private static ItemDefinitionSO BuildItem(string relativePath, string id, string displayName, string iconPath, ItemCategory category, int slotSize, int maxStack, int value, float weight, string description, ConsumableEffectType effectType, int effectValue)
        {
            string path = SoRoot + "/" + relativePath;
            ItemDefinitionSO asset = (ItemDefinitionSO)T5Util.CreateOrReplace(typeof(ItemDefinitionSO), path);
            SerializedObject so = new SerializedObject(asset);
            T5Util.SetString(so, "id", id);
            T5Util.SetString(so, "displayName", displayName);
            T5Util.SetObject(so, "icon", T5Util.LoadSprite(iconPath));
            T5Util.SetEnum(so, "category", (int)category);
            T5Util.SetInt(so, "slotSize", slotSize);
            T5Util.SetInt(so, "maxStack", maxStack);
            T5Util.SetFloat(so, "weight", weight);
            T5Util.SetInt(so, "baseValue", value);
            T5Util.SetString(so, "description", description);
            T5Util.SetEnum(so, "effectType", (int)effectType);
            T5Util.SetInt(so, "effectValue", effectValue);
            T5Util.Apply(so);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            T5Util.Log("built item: " + path + " id=" + asset.id + " value=" + asset.baseValue + " stack=" + asset.maxStack + " weight=" + asset.weight);
            return asset;
        }

        private static LootContainerConfigSO BuildLootConfig(string relativePath, ContainerType type, float duration, float rippleRadius, bool breakable, int breakHp, float lossChance, bool requireSanity, int maxStackPerItem, params LootDropEntry[] table)
        {
            string path = SoRoot + "/" + relativePath;
            LootContainerConfigSO asset = (LootContainerConfigSO)T5Util.CreateOrReplace(typeof(LootContainerConfigSO), path);
            SerializedObject so = new SerializedObject(asset);
            T5Util.SetEnum(so, "containerType", (int)type);
            T5Util.SetBool(so, "useTypeDefaultDuration", false);
            T5Util.SetFloat(so, "channelDuration", duration);
            T5Util.SetBool(so, "useTypeDefaultRipple", false);
            T5Util.SetFloat(so, "rippleRadius", rippleRadius);
            T5Util.SetBool(so, "rippleWhileChanneling", true);
            T5Util.SetFloat(so, "rippleInterval", 0.55f);
            T5Util.SetFloat(so, "burstRippleRadiusMultiplier", 1.15f);
            T5Util.SetBool(so, "breakable", breakable);
            T5Util.SetInt(so, "breakHp", breakHp);
            T5Util.SetFloat(so, "breakLootLossChance", lossChance);
            T5Util.SetBool(so, "requireSanityForInteraction", requireSanity);
            T5Util.SetFloat(so, "sanityRevealThreshold", 60f);
            T5Util.SetInt(so, "maxStackPerItem", maxStackPerItem);
            T5Util.SetString(so, "interactKeyLabel", "F");
            T5Util.SetDropTable(so, "dropTable", table);
            T5Util.Apply(so);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            T5Util.Log("built loot config: " + path + " type=" + asset.Type + " duration=" + asset.ChannelDuration + " ripple=" + asset.RippleRadius + " drops=" + (table == null ? 0 : table.Length));
            return asset;
        }

        private static GameObject BuildWorldLootPrefab(ItemDefinitionSO fallbackItem)
        {
            string path = PrefabRoot + "/Loot/WorldLootItem.prefab";
            GameObject go = new GameObject("WorldLootItem");
            go.layer = LayerMask.NameToLayer("Default");
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = fallbackItem.icon;
            sr.sortingOrder = 8;
            CircleCollider2D circle = go.AddComponent<CircleCollider2D>();
            circle.isTrigger = true;
            circle.radius = 0.38f;
            WorldLootItem loot = go.AddComponent<WorldLootItem>();
            SerializedObject so = new SerializedObject(loot);
            T5Util.SetObject(so, "item", fallbackItem);
            T5Util.SetObject(so, "iconRenderer", sr);
            T5Util.SetObject(so, "fallbackIcon", fallbackItem.icon);
            T5Util.SetFloat(so, "bobAmplitude", 0.06f);
            T5Util.SetFloat(so, "bobSpeed", 2.2f);
            T5Util.Apply(so);
            GameObject wlSaved = T5Util.SavePrefab(go, path);
            WorldLootItem wl = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null
                ? AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<WorldLootItem>() : null;
            T5Util.Log("worldLoot item ref=" + (wl != null && F<ItemDefinitionSO>(wl, "item") != null ? F<ItemDefinitionSO>(wl, "item").name : "null"));
            return wlSaved;
        }

        private static GameObject BuildSoundRipplePrefab()
        {
            string materialPath = "Assets/Materials/T5_SoundRipple.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                material = new Material(shader);
                material.name = "T5_SoundRipple";
                T5Util.EnsureFolder("Assets/Materials");
                AssetDatabase.CreateAsset(material, materialPath);
            }

            string path = PrefabRoot + "/Loot/SoundRipple.prefab";
            GameObject go = new GameObject("SoundRipple");
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = 48;
            line.widthMultiplier = 0.055f;
            line.numCornerVertices = 4;
            line.numCapVertices = 2;
            line.material = material;
            line.sortingLayerName = "Default";
            line.sortingOrder = -5;
            line.textureMode = LineTextureMode.Stretch;

            SoundRipple ripple = go.AddComponent<SoundRipple>();
            SerializedObject so = new SerializedObject(ripple);
            T5Util.SetObject(so, "ringRenderer", line);
            T5Util.SetInt(so, "segments", 48);
            T5Util.SetFloat(so, "duration", 0.55f);
            T5Util.SetFloat(so, "startRadius", 0.15f);
            T5Util.SetFloat(so, "lineWidth", 0.055f);
            T5Util.SetInt(so, "sortingOrder", -5);
            T5Util.Apply(so);
            return T5Util.SavePrefab(go, path);
        }

        private static GameObject BuildChestPrefab(string relativePath, string name, LootContainerConfigSO config, GameObject worldLootPrefab, GameObject ripplePrefab, bool hiddenTint)
        {
            GameObject go = new GameObject(name);
            int lootLayer = LayerMask.NameToLayer("Loot");
            if (lootLayer >= 0) go.layer = lootLayer;
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = T5Util.LoadSprite(ChestSpritePath);
            sr.color = hiddenTint ? new Color(0.78f, 0.62f, 1f, 1f) : Color.white;
            sr.sortingOrder = 4;
            BoxCollider2D box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(1.1f, 1.0f);
            box.offset = new Vector2(0f, 0.1f);
            // 宝箱只作为攻击/交互目标：改用 Trigger 后不再阻挡玩家与敌人移动，
            // HitResolver 的 useTriggers 仍能把普通攻击命中到宝箱。
            box.isTrigger = true;

            LootContainer container = go.AddComponent<LootContainer>();
            SerializedObject so = new SerializedObject(container);
            T5Util.SetObject(so, "config", config);
            T5Util.SetBool(so, "overrideContainerType", false);
            T5Util.SetBool(so, "autoCollectOnOpen", false);
            T5Util.SetObject(so, "worldLootPrefab", worldLootPrefab);
            T5Util.SetObject(so, "ripplePrefab", ripplePrefab);
            T5Util.SetObject(so, "bodyRenderer", sr);
            T5Util.SetObject(so, "interactionCollider", box);
            T5Util.SetObject(so, "closedSprite", T5Util.LoadSprite(ChestSpritePath));
            T5Util.SetObject(so, "openedSprite", T5Util.LoadSprite(ChestOpenSpritePath));
            T5Util.SetString(so, "containerId", hiddenTint ? "t5_hidden_chest" : "t5_normal_chest");
            T5Util.Apply(so);
            SerializedProperty cfgProp = so.FindProperty("config");
            T5Util.Log("pre-save " + relativePath + " prop=" + (cfgProp != null)
                + " obj=" + (cfgProp != null && cfgProp.objectReferenceValue != null ? cfgProp.objectReferenceValue.name : "null")
                + " containerCfg=" + (container.Config != null ? container.Config.name : "null")
                + " persistent=" + (config != null && EditorUtility.IsPersistent(config)));

            GameObject saved = T5Util.SavePrefab(go, PrefabRoot + "/" + relativePath);
            GameObject contents = PrefabUtility.LoadPrefabContents(PrefabRoot + "/" + relativePath);
            if (contents != null)
            {
                LootContainer lc2 = contents.GetComponent<LootContainer>();
                SerializedObject so2 = new SerializedObject(lc2);
                SerializedProperty p2 = so2.FindProperty("config");
                if (p2 != null) p2.objectReferenceValue = config;
                so2.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(contents, PrefabRoot + "/" + relativePath);
                PrefabUtility.UnloadPrefabContents(contents);
                T5Util.Log("re-applied config on prefab contents: " + relativePath);
            }
            AssetDatabase.ImportAsset(PrefabRoot + "/" + relativePath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            LootContainer savedLc = saved != null ? saved.GetComponent<LootContainer>() : null;
            LootContainer diskLc = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + "/" + relativePath) != null
                ? AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + "/" + relativePath).GetComponent<LootContainer>()
                : null;
            T5Util.Log("prefab cfg check " + relativePath + " saved=" + (savedLc != null && savedLc.Config != null ? savedLc.Config.name : "null")
                + " disk=" + (diskLc != null && diskLc.Config != null ? diskLc.Config.name : "null")
                + " type=" + (savedLc != null ? savedLc.Type.ToString() : "-"));
            if (diskLc != null)
            {
                SerializedObject dso = new SerializedObject(diskLc);
                SerializedProperty dp = dso.FindProperty("config");
                LootContainerConfigSO expect = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(
                    "Assets/ScriptableObjects/Loot/" + (relativePath.Contains("Hidden") ? "LootConfig_HiddenChest.asset" : "LootConfig_NormalChest.asset"));
                T5Util.Log("disk prop=" + (dp != null)
                    + " ref=" + (dp != null && dp.objectReferenceValue != null ? dp.objectReferenceValue.name : "null")
                    + " expect=" + (expect != null ? expect.name : "null")
                    + " guid=" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(expect)));
            }
            return saved;
        }

        private static void BuildInventorySlotPrefab()
        {
            GameObject go = new GameObject("InventorySlot", typeof(RectTransform), typeof(CanvasGroup));
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(62f, 62f);
            InventorySlotUI slot = go.AddComponent<InventorySlotUI>();

            Image bg = T5Util.NewImage("Background", go.transform, new Color(0.14f, 0.14f, 0.18f, 0.95f), new Vector2(62f, 62f), Vector2.zero, true);
            Stretch(bg.rectTransform);
            Image border = T5Util.NewImage("Border", go.transform, new Color(0.36f, 0.36f, 0.42f, 1f), new Vector2(62f, 62f), Vector2.zero);
            Stretch(border.rectTransform);
            Image selection = T5Util.NewImage("SelectionFrame", go.transform, new Color(1f, 0.86f, 0.35f, 0.9f), new Vector2(62f, 62f), Vector2.zero);
            Stretch(selection.rectTransform);
            Image extension = T5Util.NewImage("ExtensionOverlay", go.transform, new Color(0f, 0f, 0f, 0.45f), new Vector2(62f, 62f), Vector2.zero);
            Stretch(extension.rectTransform);

            Image icon = T5Util.NewImage("Icon", go.transform, Color.white, new Vector2(44f, 44f), new Vector2(0f, 4f));
            TextMeshProUGUI count = T5Util.NewText("Count", go.transform, string.Empty, 16f, Color.white, new Vector2(54f, 20f), new Vector2(12f, -20f), TextAlignmentOptions.BottomRight);
            TextMeshProUGUI index = T5Util.NewText("SlotIndex", go.transform, string.Empty, 12f, new Color(1f, 1f, 1f, 0.45f), new Vector2(24f, 16f), new Vector2(-19f, 21f), TextAlignmentOptions.TopLeft);

            GameObject safeBadge = T5Util.NewImage("SafeBadge", go.transform, new Color(1f, 0.78f, 0.25f, 0.85f), new Vector2(26f, 14f), new Vector2(-17f, -21f)).gameObject;
            T5Util.NewText("SafeLabel", safeBadge.transform, "安", 10f, new Color(0.1f, 0.08f, 0.02f), new Vector2(26f, 14f), Vector2.zero, TextAlignmentOptions.Center);

            GameObject emptyMark = T5Util.NewImage("EmptyMark", go.transform, new Color(1f, 1f, 1f, 0.12f), new Vector2(18f, 18f), new Vector2(0f, -4f)).gameObject;
            T5Util.NewText("EmptyDot", emptyMark.transform, "·", 18f, new Color(1f, 1f, 1f, 0.25f), new Vector2(18f, 18f), Vector2.zero, TextAlignmentOptions.Center);

            GameObject quickBadge = T5Util.NewImage("QuickSlotBadge", go.transform, new Color(0.25f, 0.7f, 1f, 0.9f), new Vector2(30f, 15f), new Vector2(-14f, -21f)).gameObject;
            TextMeshProUGUI quickText = T5Util.NewText("QuickSlotLabel", quickBadge.transform, "[R]", 10f, Color.white, new Vector2(30f, 15f), Vector2.zero, TextAlignmentOptions.Center);

            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.alpha = 1f;
            group.blocksRaycasts = true;
            group.interactable = true;

            SerializedObject so = new SerializedObject(slot);
            T5Util.SetObject(so, "backgroundImage", bg);
            T5Util.SetObject(so, "borderImage", border);
            T5Util.SetObject(so, "selectionFrame", selection);
            T5Util.SetObject(so, "extensionOverlay", extension);
            T5Util.SetObject(so, "safeSlotBadge", safeBadge);
            T5Util.SetObject(so, "slotIndexText", index);
            T5Util.SetObject(so, "iconImage", icon);
            T5Util.SetObject(so, "countText", count);
            T5Util.SetObject(so, "emptyMark", emptyMark);
            T5Util.SetObject(so, "quickSlotBadge", quickBadge);
            T5Util.SetObject(so, "quickSlotBadgeText", quickText);
            T5Util.SetObject(so, "dragCanvasGroup", group);
            T5Util.SetColor(so, "normalBorderColor", new Color(0.36f, 0.36f, 0.42f, 1f));
            T5Util.SetColor(so, "safeBorderColor", new Color(1f, 0.78f, 0.25f, 1f));
            T5Util.SetColor(so, "highlightBorderColor", new Color(1f, 0.9f, 0.45f, 1f));
            T5Util.SetColor(so, "normalBackgroundColor", new Color(0.14f, 0.14f, 0.18f, 0.95f));
            T5Util.SetColor(so, "safeBackgroundColor", new Color(0.22f, 0.18f, 0.08f, 0.95f));
            T5Util.SetColor(so, "extensionBackgroundColor", new Color(0.1f, 0.1f, 0.13f, 0.95f));
            T5Util.Apply(so);

            T5Util.SavePrefab(go, PrefabRoot + "/UI/InventorySlot.prefab");
        }

        private static void BuildLootEntryPrefab()
        {
            GameObject go = new GameObject("LootEntry", typeof(RectTransform), typeof(CanvasGroup));
            RectTransform rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(500f, 64f);
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.13f, 0.13f, 0.17f, 0.98f);
            bg.raycastTarget = true;
            Button button = go.AddComponent<Button>();
            button.targetGraphic = bg;
            LootEntryUI entry = go.AddComponent<LootEntryUI>();

            Image highlight = T5Util.NewImage("Highlight", go.transform, new Color(1f, 0.85f, 0.4f, 0.14f), new Vector2(500f, 64f), Vector2.zero);
            Stretch(highlight.rectTransform);
            Image icon = T5Util.NewImage("Icon", go.transform, Color.white, new Vector2(42f, 42f), new Vector2(-222f, 0f));
            TextMeshProUGUI name = T5Util.NewText("Name", go.transform, "物品", 20f, Color.white, new Vector2(230f, 24f), new Vector2(-78f, 12f), TextAlignmentOptions.Left);
            TextMeshProUGUI summary = T5Util.NewText("Summary", go.transform, "战利品 · 占 1 格", 14f, new Color(0.7f, 0.7f, 0.75f), new Vector2(270f, 20f), new Vector2(-58f, -14f), TextAlignmentOptions.Left);
            TextMeshProUGUI count = T5Util.NewText("Count", go.transform, string.Empty, 18f, Color.white, new Vector2(60f, 22f), new Vector2(112f, 0f), TextAlignmentOptions.Center);
            Button take = T5Util.NewButton("TakeButton", go.transform, "取", new Color(0.28f, 0.42f, 0.62f, 1f), new Vector2(58f, 38f), new Vector2(214f, 0f), 18f);

            SerializedObject so = new SerializedObject(entry);
            T5Util.SetObject(so, "backgroundImage", bg);
            T5Util.SetObject(so, "highlightImage", highlight);
            T5Util.SetObject(so, "iconImage", icon);
            T5Util.SetObject(so, "nameText", name);
            T5Util.SetObject(so, "summaryText", summary);
            T5Util.SetObject(so, "countText", count);
            T5Util.SetObject(so, "takeButton", take);
            T5Util.Apply(so);

            T5Util.SavePrefab(go, PrefabRoot + "/UI/LootEntry.prefab");
        }

        private static void UpdateJoannaPrefab(InventoryConfigSO config)
        {
            string path = PrefabRoot + "/Player/Joanna.prefab";
            EditPrefab(path, delegate (GameObject root)
            {
                PlayerInventory inventory = root.GetComponent<PlayerInventory>();
                if (inventory == null) inventory = root.AddComponent<PlayerInventory>();
                SerializedObject inventorySo = new SerializedObject(inventory);
                T5Util.SetObject(inventorySo, "config", config);
                T5Util.SetObject(inventorySo, "health", root.GetComponent<Health>());
                T5Util.Apply(inventorySo);

                PlayerInteractor interactor = root.GetComponent<PlayerInteractor>();
                if (interactor == null) interactor = root.AddComponent<PlayerInteractor>();
                SerializedObject interactorSo = new SerializedObject(interactor);
                T5Util.SetFloat(interactorSo, "interactRadius", 1.8f);
                T5Util.Apply(interactorSo);
            });
        }

        private static void UpdateSkeletonPrefab(ItemDefinitionSO gold, ItemDefinitionSO potion)
        {
            string path = PrefabRoot + "/Enemy/SkeletonEnemy.prefab";
            EditPrefab(path, delegate (GameObject root)
            {
                Transform trigger = root.transform.Find("CorpseInteractTrigger");
                if (trigger == null)
                {
                    GameObject triggerGo = new GameObject("CorpseInteractTrigger");
                    triggerGo.transform.SetParent(root.transform, false);
                    triggerGo.transform.localPosition = Vector3.zero;
                    CircleCollider2D circle = triggerGo.AddComponent<CircleCollider2D>();
                    circle.isTrigger = true;
                    circle.radius = 0.55f;
                    trigger = triggerGo.transform;
                }

                CorpseLootable corpse = root.GetComponent<CorpseLootable>();
                if (corpse == null) corpse = root.AddComponent<CorpseLootable>();
                SerializedObject so = new SerializedObject(corpse);
                T5Util.SetBool(so, "useConfigValues", false);
                T5Util.SetFloat(so, "channelDuration", 1.2f);
                T5Util.SetFloat(so, "rippleRadius", 4f);
                T5Util.SetBool(so, "autoCollectOnLoot", false);
                T5Util.SetBool(so, "dropToWorldOnLoot", false);
                T5Util.SetObject(so, "interactionCollider", trigger.GetComponent<Collider2D>());
                T5Util.SetDropTable(so, "lootTable", new LootDropEntry[]
                {
                    new LootDropEntry(gold, 10, 8, 15),
                    new LootDropEntry(potion, 5, 1, 2),
                });
                T5Util.Apply(so);
            });
        }

        private static void EditPrefab(string path, Action<GameObject> edit)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            if (root == null)
            {
                T5Util.Log("ERROR cannot load prefab: " + path);
                return;
            }

            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                T5Util.Log("updated prefab: " + path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private static T F<T>(object target, string field) where T : class
        {
            if (target == null) return null;
            var f = target.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return f == null ? null : f.GetValue(target) as T;
        }
    }
}
#endif
