using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Rouge.Battle.EnemySystem;
using Rouge.Battle.Loot;
using Rouge.Core.Data;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Rouge.Editor
{
    /// <summary>
    /// M6 配置表导入器：把 Config/Generated/*.json（Wave 1 由 excel_to_json.py 导出）原地写回
    /// ScriptableObject 资产，并从 global_constants / skill_tree 生成 C# 常量与数据文件。
    ///
    /// 红线：
    /// 1) 已存在的 .asset 一律 LoadAssetAtPath + SerializedObject 原地修改，绝不 DeleteAsset/CreateAsset，
    ///    保证 .meta GUID 不变；
    /// 2) 项目根目录上一级存在 T5_allow_autorebuild 标记时拒绝执行；
    /// 3) JSON 中为 null 的可选列不覆盖既有字段；
    /// 4) 枚举按成员名解析，modifiers 为 {kind, flat, percent}，vector2 为 {x, y}。
    /// </summary>
    public static class ConfigTableImporter
    {
        private const string JsonFolderRelative = "Config/Generated";
        private const string RebuildFlagName = "T5_allow_autorebuild";

        private const string BuildCatalogAssetPath = "Assets/ScriptableObjects/Builds/BuildCatalog.asset";
        private const string BlessingPoolAssetPath = "Assets/ScriptableObjects/Blessings/BlessingPool.asset";
        private const string AffixPoolAssetPath = "Assets/ScriptableObjects/Corruption/CorruptionAffixPool.asset";
        private const string MutationPoolAssetPath = "Assets/ScriptableObjects/Corruption/AbyssMutationPool.asset";

        private const string EnemyDefinitionFolder = "Assets/ScriptableObjects/Configs/Enemies";
        private const string GeneratedCodeFolder = "Assets/Scripts/Core/Data/Generated";
        private const string ConfigConstantsCodePath = GeneratedCodeFolder + "/ConfigConstants.Generated.cs";
        private const string SkillTreeCodePath = GeneratedCodeFolder + "/SkillTreeCatalog.Generated.cs";
        private const string UITextsCodePath = GeneratedCodeFolder + "/ConfigUITexts.Generated.cs";

        private const string GuidWatchFolderA = "Assets/ScriptableObjects";
        private const string GuidWatchFolderB = "Assets/Prefabs/Enemy";

        private static string ProjectRoot
        {
            get { return Path.GetDirectoryName(Application.dataPath); }
        }

        private static string JsonRoot
        {
            get { return Path.Combine(ProjectRoot, JsonFolderRelative.Replace('/', Path.DirectorySeparatorChar)); }
        }

        // ---------------------------------------------------------------- 菜单

        [MenuItem("Rouge/配置表/预览导入（DryRun）", false, 100)]
        private static void MenuPreviewImport()
        {
            ImportReport report = PreviewImport();
            LogReport(report);
        }

        [MenuItem("Rouge/配置表/导入 JSON 到资产", false, 101)]
        private static void MenuImportAll()
        {
            ImportReport report = ImportAll();
            LogReport(report);
        }

        [MenuItem("Rouge/配置表/生成全局常量与技能树", false, 102)]
        private static void MenuGenerateCode()
        {
            ImportReport report = GenerateCodeFiles();
            LogReport(report);
        }

        [MenuItem("Rouge/配置表/挂载敌人定义到预制体", false, 103)]
        private static void MenuBindEnemyPrefabs()
        {
            ImportReport report = BindEnemyDefinitionsToPrefabs();
            LogReport(report);
        }

        // ------------------------------------------------- 敌人预制体挂载

        /// <summary>
        /// 把 enemies.json 对应的 <see cref="EnemyDefinitionSO"/> 挂到敌人预制体的
        /// <c>EnemyBrain.enemyDefinition</c> 上。预制体一律原地保存（PrefabUtility.SaveAsPrefabAsset
        /// 覆盖同一路径），保存前后校验 .meta GUID 不变。
        /// </summary>
        public static ImportReport BindEnemyDefinitionsToPrefabs()
        {
            ImportReport report = new ImportReport();
            Stopwatch stopwatch = Stopwatch.StartNew();

            if (!EnsureSafeEnvironment(report))
            {
                stopwatch.Stop();
                report.DurationMs = stopwatch.ElapsedMilliseconds;
                return report;
            }

            Dictionary<string, string> beforeGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            CaptureGuidsFromFolder(beforeGuids, GuidWatchFolderB);

            try
            {
                JArray rows = GetRows(ReadTable("enemies.json", report));
                for (int i = 0; i < rows.Count; i++)
                {
                    JObject row = (JObject)rows[i];
                    string enemyId = Str(row, "enemyId");
                    string prefabPath = Str(row, "prefabPath");
                    if (string.IsNullOrEmpty(prefabPath))
                    {
                        report.Errors.Add("enemies: 第 " + (i + 1) + " 行缺少 prefabPath（" + enemyId + "）");
                        continue;
                    }

                    string definitionPath = EnemyDefinitionFolder + "/Enemy_" + ShortEnemyName(enemyId) + ".asset";
                    EnemyDefinitionSO definition = AssetDatabase.LoadAssetAtPath<EnemyDefinitionSO>(definitionPath);
                    if (definition == null)
                    {
                        report.Errors.Add("enemies: 找不到敌人定义资产 " + definitionPath);
                        continue;
                    }

                    GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
                    try
                    {
                        EnemyBrain brain = contents.GetComponent<EnemyBrain>();
                        if (brain == null)
                        {
                            report.Errors.Add("enemies: 预制体缺少 EnemyBrain " + prefabPath);
                            continue;
                        }

                        report.AssetsChecked++;
                        SerializedObject serialized = new SerializedObject(brain);
                        SerializedProperty property = serialized.FindProperty("enemyDefinition");
                        if (property == null)
                        {
                            report.Errors.Add("enemies: EnemyBrain 缺少 enemyDefinition 字段 " + prefabPath);
                            continue;
                        }

                        if (property.objectReferenceValue != definition)
                        {
                            property.objectReferenceValue = definition;
                            serialized.ApplyModifiedPropertiesWithoutUndo();
                            report.FieldsChanged++;
                            report.ModifiedAssetCount++;
                            report.ModifiedAssets.Add(prefabPath + " (enemyDefinition)");
                        }
                        else
                        {
                            report.Notes.Add("已是最新，无需重存: " + prefabPath);
                            continue;
                        }

                        PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(contents);
                    }
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            catch (Exception exception)
            {
                report.Errors.Add("挂载敌人定义失败: " + exception.Message);
            }

            CompareGuids(beforeGuids, report);
            stopwatch.Stop();
            report.DurationMs = stopwatch.ElapsedMilliseconds;
            return report;
        }

        // ------------------------------------------------------- 无弹窗静态入口

        /// <summary>DryRun：完整走一遍导入与代码生成比对，但不写盘。菜单/探针/CI 均可直接调用。</summary>
        public static ImportReport PreviewImport()
        {
            ImportReport report = RunImport(true, false);
            if (report.Errors.Count == 0)
            {
                RunCodeGeneration(report, true);
            }

            return report;
        }

        /// <summary>把全部 JSON 表原地写回资产（可选同时生成 C# 常量/技能树数据）。</summary>
        public static ImportReport ImportAll(bool generateCodeFiles = false)
        {
            ImportReport report = RunImport(false, generateCodeFiles);
            return report;
        }

        /// <summary>只生成 ConfigConstants.Generated.cs 与 SkillTreeCatalog.Generated.cs。</summary>
        public static ImportReport GenerateCodeFiles()
        {
            ImportReport report = new ImportReport();
            if (!EnsureSafeEnvironment(report))
            {
                return report;
            }

            RunCodeGeneration(report, false);
            if (!report.HasErrors)
            {
                AssetDatabase.Refresh();
            }

            return report;
        }

        // ------------------------------------------------------------ 主流程

        private static ImportReport RunImport(bool dryRun, bool generateCode)
        {
            ImportReport report = new ImportReport { DryRun = dryRun };
            Stopwatch stopwatch = Stopwatch.StartNew();

            if (!EnsureSafeEnvironment(report))
            {
                stopwatch.Stop();
                report.DurationMs = stopwatch.ElapsedMilliseconds;
                return report;
            }

            Dictionary<string, string> beforeGuids = CaptureGuids();
            ImportContext context = new ImportContext(report, dryRun);

            try
            {
                ImportItems(context);
                ImportSkills(context);
                ImportBlessings(context);
                ImportBlessingPool(context);
                ImportCorruptionAffixes(context);
                ImportAbyssMutations(context);
                ImportLootContainers(context);
                ImportHubEconomy(context);
                ImportInventoryConfig(context);
                ImportEnemies(context);

                if (generateCode)
                {
                    RunCodeGeneration(report, dryRun);
                }

                if (!dryRun)
                {
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
            }
            catch (Exception exception)
            {
                report.Errors.Add("导入过程中断: " + exception);
            }

            CompareGuids(beforeGuids, report);
            stopwatch.Stop();
            report.DurationMs = stopwatch.ElapsedMilliseconds;
            return report;
        }

        private static bool EnsureSafeEnvironment(ImportReport report)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                report.Errors.Add("当前处于 PlayMode（或即将切换），已拒绝导表。");
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                report.Errors.Add("Unity 正在编译/刷新，请稍后重试。");
            }

            string flagPath = Path.GetFullPath(Path.Combine(ProjectRoot, "..", RebuildFlagName));
            if (File.Exists(flagPath) || Directory.Exists(flagPath))
            {
                report.Errors.Add("检测到自动重建标记文件（" + flagPath + "），为防止资产被后台覆写，已拒绝导表。");
            }

            if (!Directory.Exists(JsonRoot))
            {
                report.Errors.Add("未找到配置表导出目录: " + JsonRoot);
            }

            return !report.HasErrors;
        }

        // ------------------------------------------------------------ 各类表

        private static void ImportItems(ImportContext context)
        {
            JObject table = ReadTable("items.json", context.Report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            List<JToken> builds = new List<JToken>();

            foreach (JToken row in rows)
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                if (string.IsNullOrEmpty(assetPath))
                {
                    context.Report.Errors.Add("items: 行 " + id + " 缺少 assetPath。");
                    continue;
                }

                if (!string.IsNullOrEmpty(id))
                {
                    context.ItemPaths[id] = assetPath;
                }

                ItemDefinitionSO asset = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("items: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("id", id);
                    session.String("displayName", Str(row, "displayName"));
                    session.Enum("category", typeof(ItemCategory), Str(row, "category"));
                    session.Int("slotSize", IntVal(row, "slotSize"));
                    session.Int("maxStack", IntVal(row, "maxStack"));
                    session.Float("weight", FloatVal(row, "weight"));
                    session.Int("baseValue", IntVal(row, "baseValue"));
                    session.String("description", Str(row, "description"));
                    session.Enum("effectType", typeof(ConsumableEffectType), Str(row, "effectType"));
                    session.Int("effectValue", IntVal(row, "effectValue"));
                    session.String("buildFamily", Str(row, "buildFamily"));
                    session.Int("buildLevel", IntVal(row, "buildLevel"));
                    session.Int("buildMaxLevel", IntVal(row, "buildMaxLevel"));
                    WriteModifiers(session, "buildModifiers", row["buildModifiers"] as JArray);
                }

                if (BoolVal(row, "inBuildCatalog"))
                {
                    builds.Add(row);
                }
            }

            ImportBuildCatalog(context, builds);
        }

        private static void ImportBuildCatalog(ImportContext context, List<JToken> buildRows)
        {
            BuildCatalogSO catalog = AssetDatabase.LoadAssetAtPath<BuildCatalogSO>(BuildCatalogAssetPath);
            if (catalog == null)
            {
                context.Report.MissingAssets.Add(BuildCatalogAssetPath);
                context.Report.Errors.Add("items: BuildCatalog 资产不存在 " + BuildCatalogAssetPath);
                return;
            }

            // 稳定顺序：按 buildFamily、buildLevel、id 排序，避免不同机器上的行序差异。
            List<JToken> ordered = buildRows
                .OrderBy(row => Str(row, "buildFamily"), StringComparer.Ordinal)
                .ThenBy(row => IntVal(row, "buildLevel"))
                .ThenBy(row => Str(row, "id"), StringComparer.Ordinal)
                .ToList();

            context.Report.AssetsChecked++;
            using (AssetEditSession session = new AssetEditSession(catalog, BuildCatalogAssetPath, context))
            {
                int oldSize = session.GetArraySize("builds");
                bool resized = session.SetArraySize("builds", ordered.Count);
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (context.DryRun && resized && i >= oldSize)
                    {
                        continue;
                    }

                    ItemDefinitionSO item = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(Str(ordered[i], "assetPath"));
                    if (item == null)
                    {
                        context.Report.Errors.Add("items: BuildCatalog 引用的资产不存在 " + Str(ordered[i], "assetPath"));
                        continue;
                    }

                    session.Object("builds.Array.data[" + i + "]", item);
                }
            }
        }

        private static void ImportSkills(ImportContext context)
        {
            JObject table = ReadTable("skills.json", context.Report);
            if (table == null)
            {
                return;
            }

            foreach (JToken row in GetRows(table))
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                if (string.IsNullOrEmpty(assetPath))
                {
                    context.Report.Errors.Add("skills: 行 " + id + " 缺少 assetPath。");
                    continue;
                }

                if (!string.IsNullOrEmpty(id))
                {
                    context.SkillPaths[id] = assetPath;
                }

                SkillDefinitionSO asset = AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("skills: 资产不存在 " + assetPath);
                    continue;
                }

                Vector2 box = Vec2(row["hitBoxSize"], new Vector2(1f, 1f));
                float dashStart = Mathf.Clamp01(FloatVal(row, "dashStartNormalized"));
                float dashEnd = Mathf.Max(dashStart, Mathf.Clamp01(FloatVal(row, "dashEndNormalized")));

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("id", id);
                    session.String("displayName", Str(row, "displayName"));
                    session.Float("cooldown", Mathf.Max(0f, FloatVal(row, "cooldown")));
                    session.Float("clipDuration", Mathf.Max(0.01f, FloatVal(row, "clipDuration")));
                    session.Float("hitTimeRatio", Mathf.Clamp01(FloatVal(row, "hitTimeRatio")));
                    session.Float("damageMultiplier", Mathf.Max(0f, FloatVal(row, "damageMultiplier")));
                    session.Float("knockbackForce", Mathf.Max(0f, FloatVal(row, "knockbackForce")));
                    session.Enum("hitShape", typeof(SkillHitShapeType), Str(row, "hitShape"));
                    session.Float("hitRange", Mathf.Max(0.05f, FloatVal(row, "hitRange")));
                    session.Float("hitAngle", Mathf.Clamp(FloatVal(row, "hitAngle"), 1f, 360f));
                    session.Vector2("hitBoxSize", new Vector2(Mathf.Max(0.05f, box.x), Mathf.Max(0.05f, box.y)));
                    session.Float("hitOffset", Mathf.Max(0f, FloatVal(row, "hitOffset")));
                    session.Float("sweepDegrees", Mathf.Max(0f, FloatVal(row, "sweepDegrees")));
                    session.Bool("hasDash", BoolVal(row, "hasDash"));
                    session.Float("dashDistance", Mathf.Max(0f, FloatVal(row, "dashDistance")));
                    session.Float("dashSpeed", Mathf.Max(0f, FloatVal(row, "dashSpeed")));
                    session.Float("dashStartNormalized", dashStart);
                    session.Float("dashEndNormalized", dashEnd);
                    session.Bool("dashUsesAimDirection", BoolVal(row, "dashUsesAimDirection"));
                    session.String("skillTag", Str(row, "skillTag"));
                    session.String("secondarySkillTag", Str(row, "secondarySkillTag"));
                    session.String("description", Str(row, "description"));
                    session.String("corruptedDescription", Str(row, "corruptedDescription"));
                    session.String("animatorStateName", Str(row, "animatorStateName").Trim());
                    session.Float("healMaxHpPercent", Mathf.Clamp01(FloatVal(row, "healMaxHpPercent")));
                }
            }
        }

        private static void ImportBlessings(ImportContext context)
        {
            JObject table = ReadTable("blessings.json", context.Report);
            if (table == null)
            {
                return;
            }

            foreach (JToken row in GetRows(table))
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                if (string.IsNullOrEmpty(assetPath))
                {
                    context.Report.Errors.Add("blessings: 行 " + id + " 缺少 assetPath。");
                    continue;
                }

                if (!string.IsNullOrEmpty(id))
                {
                    context.BlessingPaths[id] = assetPath;
                }

                BlessingDefinitionSO asset = AssetDatabase.LoadAssetAtPath<BlessingDefinitionSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("blessings: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("id", id);
                    session.String("displayName", Str(row, "displayName"));
                    session.String("description", Str(row, "description"));
                    session.Enum("rarity", typeof(BlessingRarity), Str(row, "rarity"));
                    session.Bool("isEvilPantheon", BoolVal(row, "isEvilPantheon"));
                    session.Int("corruptionGain", Mathf.Max(0, IntVal(row, "corruptionGain")));
                    WriteModifiers(session, "modifiers", row["modifiers"] as JArray);
                }
            }
        }

        private static void ImportBlessingPool(ImportContext context)
        {
            JObject table = ReadTable("blessing_pool.json", context.Report);
            if (table == null)
            {
                return;
            }

            JObject metadata = table["metadata"] as JObject;
            string poolPath = metadata != null ? Str(metadata, "poolAssetPath") : string.Empty;
            if (string.IsNullOrEmpty(poolPath))
            {
                poolPath = BlessingPoolAssetPath;
            }

            BlessingPoolSO pool = AssetDatabase.LoadAssetAtPath<BlessingPoolSO>(poolPath);
            if (pool == null)
            {
                context.Report.MissingAssets.Add(poolPath);
                context.Report.Errors.Add("blessing_pool: 资产不存在 " + poolPath);
                return;
            }

            JArray rows = GetRows(table);
            List<JToken> blessingRows = rows
                .Where(row => IsBlessingRow(row))
                .OrderBy(row => IntVal(row, "entryOrder"))
                .ToList();
            List<JToken> bandRows = rows
                .Where(row => IsSanityBandRow(row))
                .OrderByDescending(row => FloatVal(row, "minSanity"))
                .ToList();

            context.Report.AssetsChecked++;
            using (AssetEditSession session = new AssetEditSession(pool, poolPath, context))
            {
                int oldEntries = session.GetArraySize("entries");
                bool resizeEntries = session.SetArraySize("entries", blessingRows.Count);
                for (int i = 0; i < blessingRows.Count; i++)
                {
                    if (context.DryRun && resizeEntries && i >= oldEntries)
                    {
                        continue;
                    }

                    string blessingId = Str(blessingRows[i], "entryId");
                    BlessingDefinitionSO blessing = LoadByPath<BlessingDefinitionSO>(context, context.BlessingPaths, blessingId);
                    if (blessing == null)
                    {
                        continue;
                    }

                    session.Object("entries.Array.data[" + i + "]", blessing);
                }

                int offerCount = blessingRows.Count > 0 ? IntVal(blessingRows[0], "offerCount") : 3;
                int maxOffers = blessingRows.Count > 0 ? IntVal(blessingRows[0], "maxOffersPerRun") : 3;
                if (metadata != null && metadata["offerCount"] != null)
                {
                    offerCount = IntVal(metadata, "offerCount");
                }

                if (metadata != null && metadata["maxOffersPerRun"] != null)
                {
                    maxOffers = IntVal(metadata, "maxOffersPerRun");
                }

                session.Int("offerCount", Mathf.Max(1, offerCount));
                session.Int("maxOffersPerRun", Mathf.Max(1, maxOffers));

                // sanityBands 的 displayName 不在 JSON 里，按 minSanity 匹配既有资产并保留。
                List<string> existingBandNames = new List<string>();
                List<float> existingBandMins = new List<float>();
                int oldBands = session.GetArraySize("sanityBands");
                for (int i = 0; i < oldBands; i++)
                {
                    existingBandNames.Add(session.GetStringRaw("sanityBands.Array.data[" + i + "].displayName"));
                    existingBandMins.Add(session.GetFloatRaw("sanityBands.Array.data[" + i + "].minSanity"));
                }

                int oldBandCount = oldBands;
                bool resizeBands = session.SetArraySize("sanityBands", bandRows.Count);
                for (int i = 0; i < bandRows.Count; i++)
                {
                    if (context.DryRun && resizeBands && i >= oldBandCount)
                    {
                        continue;
                    }

                    JToken band = bandRows[i];
                    float minSanity = FloatVal(band, "minSanity");
                    string displayName = FindBandDisplayName(existingBandNames, existingBandMins, minSanity);
                    if (string.IsNullOrEmpty(displayName))
                    {
                        displayName = DeriveBandDisplayName(minSanity);
                    }

                    string prefix = "sanityBands.Array.data[" + i + "]";
                    session.String(prefix + ".displayName", displayName);
                    session.Float(prefix + ".minSanity", minSanity);

                    JArray weights = new JArray
                    {
                        new JObject { ["rarity"] = "Common", ["weight"] = FloatVal(band, "commonWeight") },
                        new JObject { ["rarity"] = "Rare", ["weight"] = FloatVal(band, "rareWeight") },
                        new JObject { ["rarity"] = "Epic", ["weight"] = FloatVal(band, "epicWeight") }
                    };

                    int oldWeights = session.GetArraySize(prefix + ".rarityWeights");
                    bool resizeWeights = session.SetArraySize(prefix + ".rarityWeights", weights.Count);
                    for (int j = 0; j < weights.Count; j++)
                    {
                        if (context.DryRun && resizeWeights && j >= oldWeights)
                        {
                            continue;
                        }

                        string weightPrefix = prefix + ".rarityWeights.Array.data[" + j + "]";
                        session.Enum(weightPrefix + ".rarity", typeof(BlessingRarity), Str(weights[j], "rarity"));
                        session.Float(weightPrefix + ".weight", Mathf.Max(0f, FloatVal(weights[j], "weight")));
                    }
                }
            }
        }

        private static bool IsBlessingRow(JToken row)
        {
            string kind = Str(row, "rowKind");
            return string.Equals(kind, "blessing", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSanityBandRow(JToken row)
        {
            string kind = Str(row, "rowKind");
            return string.Equals(kind, "band", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kind, "SanityBand", StringComparison.OrdinalIgnoreCase);
        }

        private static string FindBandDisplayName(List<string> names, List<float> mins, float minSanity)
        {
            for (int i = 0; i < mins.Count && i < names.Count; i++)
            {
                if (Mathf.Abs(mins[i] - minSanity) <= 0.01f && !string.IsNullOrEmpty(names[i]))
                {
                    return names[i];
                }
            }

            return null;
        }

        private static string DeriveBandDisplayName(float minSanity)
        {
            if (minSanity >= 60f)
            {
                return "高理智";
            }

            if (minSanity >= 30f)
            {
                return "中理智";
            }

            return "低理智";
        }

        private static void ImportCorruptionAffixes(ImportContext context)
        {
            JObject table = ReadTable("corruption_affixes.json", context.Report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            List<JToken> ordered = rows.OrderBy(row => IntVal(row, "poolOrder")).ToList();

            foreach (JToken row in ordered)
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                CorruptionAffixSO asset = AssetDatabase.LoadAssetAtPath<CorruptionAffixSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("corruption_affixes: 资产不存在 " + assetPath);
                    continue;
                }

                float cooldownMultiplier = FloatVal(row, "cooldownMultiplier");
                if (cooldownMultiplier <= 0f)
                {
                    cooldownMultiplier = 1f;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("id", id);
                    session.String("displayName", Str(row, "displayName"));
                    session.String("description", Str(row, "description"));
                    session.String("requiredSkillTag", Str(row, "requiredSkillTag"));
                    session.Float("damageMultiplierBonus", FloatVal(row, "damageMultiplierBonus"));
                    session.Float("cooldownMultiplier", cooldownMultiplier);
                    session.Float("hitRangeBonus", FloatVal(row, "hitRangeBonus"));
                    session.Float("hitAngleBonus", FloatVal(row, "hitAngleBonus"));
                    session.Int("corruptionCost", Mathf.Max(0, IntVal(row, "corruptionCost")));
                }
            }

            CorruptionAffixPoolSO pool = AssetDatabase.LoadAssetAtPath<CorruptionAffixPoolSO>(AffixPoolAssetPath);
            if (pool == null)
            {
                context.Report.MissingAssets.Add(AffixPoolAssetPath);
                context.Report.Errors.Add("corruption_affixes: 池资产不存在 " + AffixPoolAssetPath);
                return;
            }

            context.Report.AssetsChecked++;
            using (AssetEditSession session = new AssetEditSession(pool, AffixPoolAssetPath, context))
            {
                int oldSize = session.GetArraySize("affixes");
                bool resized = session.SetArraySize("affixes", ordered.Count);
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (context.DryRun && resized && i >= oldSize)
                    {
                        continue;
                    }

                    CorruptionAffixSO affix = AssetDatabase.LoadAssetAtPath<CorruptionAffixSO>(Str(ordered[i], "assetPath"));
                    if (affix != null)
                    {
                        session.Object("affixes.Array.data[" + i + "]", affix);
                    }
                    else
                    {
                        context.Report.Errors.Add("corruption_affixes: 池引用资产不存在 " + Str(ordered[i], "assetPath"));
                    }
                }
            }
        }

        private static void ImportAbyssMutations(ImportContext context)
        {
            JObject table = ReadTable("abyss_mutations.json", context.Report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            List<JToken> ordered = rows.OrderBy(row => IntVal(row, "poolOrder")).ToList();

            foreach (JToken row in ordered)
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                AbyssMutationSO asset = AssetDatabase.LoadAssetAtPath<AbyssMutationSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("abyss_mutations: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("id", id);
                    session.String("displayName", Str(row, "displayName"));
                    session.String("description", Str(row, "description"));
                    session.Enum("kind", typeof(AbyssMutationKind), Str(row, "kind"));
                    session.Float("magnitude", Mathf.Max(0f, FloatVal(row, "magnitude")));
                    session.Float("durationSeconds", Mathf.Max(0f, FloatVal(row, "durationSeconds")));
                    session.Int("maxStacks", Mathf.Max(1, IntVal(row, "maxStacks")));
                    session.Float("windowSeconds", Mathf.Max(0.1f, FloatVal(row, "windowSeconds")));
                    session.Int("corruptionPerStack", Mathf.Max(0, IntVal(row, "corruptionPerStack")));
                    session.Int("sanityCostPerCast", Mathf.Max(0, IntVal(row, "sanityCostPerCast")));
                }
            }

            AbyssMutationPoolSO pool = AssetDatabase.LoadAssetAtPath<AbyssMutationPoolSO>(MutationPoolAssetPath);
            if (pool == null)
            {
                context.Report.MissingAssets.Add(MutationPoolAssetPath);
                context.Report.Errors.Add("abyss_mutations: 池资产不存在 " + MutationPoolAssetPath);
                return;
            }

            context.Report.AssetsChecked++;
            using (AssetEditSession session = new AssetEditSession(pool, MutationPoolAssetPath, context))
            {
                int oldSize = session.GetArraySize("mutations");
                bool resized = session.SetArraySize("mutations", ordered.Count);
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (context.DryRun && resized && i >= oldSize)
                    {
                        continue;
                    }

                    AbyssMutationSO mutation = AssetDatabase.LoadAssetAtPath<AbyssMutationSO>(Str(ordered[i], "assetPath"));
                    if (mutation != null)
                    {
                        session.Object("mutations.Array.data[" + i + "]", mutation);
                    }
                    else
                    {
                        context.Report.Errors.Add("abyss_mutations: 池引用资产不存在 " + Str(ordered[i], "assetPath"));
                    }
                }
            }
        }

        private static void ImportLootContainers(ImportContext context)
        {
            JObject table = ReadTable("loot_containers.json", context.Report);
            if (table == null)
            {
                return;
            }

            foreach (JToken row in GetRows(table))
            {
                string id = Str(row, "id");
                string assetPath = Str(row, "assetPath");
                LootContainerConfigSO asset = AssetDatabase.LoadAssetAtPath<LootContainerConfigSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("loot_containers: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.Enum("containerType", typeof(ContainerType), Str(row, "containerType"));
                    session.Bool("useTypeDefaultDuration", BoolVal(row, "useTypeDefaultDuration"));
                    session.Float("channelDuration", Mathf.Max(0f, FloatVal(row, "channelDuration")));
                    session.Bool("useTypeDefaultRipple", BoolVal(row, "useTypeDefaultRipple"));
                    session.Float("rippleRadius", Mathf.Max(0f, FloatVal(row, "rippleRadius")));
                    session.Bool("rippleWhileChanneling", BoolVal(row, "rippleWhileChanneling"));
                    session.Float("rippleInterval", Mathf.Max(0.05f, FloatVal(row, "rippleInterval")));
                    session.Float("burstRippleRadiusMultiplier", Mathf.Max(0f, FloatVal(row, "burstRippleRadiusMultiplier")));
                    session.Bool("breakable", BoolVal(row, "breakable"));
                    session.Int("breakHp", Mathf.Max(1, IntVal(row, "breakHp")));
                    session.Float("breakLootLossChance", FloatVal(row, "breakLootLossChance"));
                    session.Int("minRolls", Mathf.Max(0, IntVal(row, "minRolls")));
                    session.Int("maxRolls", Mathf.Max(Mathf.Max(0, IntVal(row, "minRolls")), IntVal(row, "maxRolls")));
                    session.Int("maxStackPerItem", Mathf.Max(0, IntVal(row, "maxStackPerItem")));
                    session.Float("sanityRevealThreshold", Mathf.Clamp(FloatVal(row, "sanityRevealThreshold"), 0f, 100f));
                    session.Bool("requireSanityForInteraction", BoolVal(row, "requireSanityForInteraction"));

                    string interactVerb = NullableStr(row, "interactVerb");
                    if (interactVerb != null)
                    {
                        session.String("interactVerb", interactVerb);
                    }

                    string interactKeyLabel = NullableStr(row, "interactKeyLabel");
                    if (interactKeyLabel != null)
                    {
                        session.String("interactKeyLabel", interactKeyLabel);
                    }

                    session.Float("interactRange", Mathf.Max(0.1f, FloatVal(row, "interactRange")));

                    WriteDropTable(context, session, row["dropTable"] as JArray);
                }
            }
        }

        private static void WriteDropTable(ImportContext context, AssetEditSession session, JArray dropTable)
        {
            List<JToken> ordered = dropTable == null
                ? new List<JToken>()
                : dropTable.OrderBy(entry => IntVal(entry, "order")).ToList();

            int oldSize = session.GetArraySize("dropTable");
            bool resized = session.SetArraySize("dropTable", ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                if (context.DryRun && resized && i >= oldSize)
                {
                    continue;
                }

                JToken entry = ordered[i];
                string itemId = Str(entry, "itemId");
                ItemDefinitionSO item = LoadByPath<ItemDefinitionSO>(context, context.ItemPaths, itemId);
                if (item == null)
                {
                    context.Report.Errors.Add("loot_containers: 掉落引用不存在 itemId=" + itemId);
                }

                string prefix = "dropTable.Array.data[" + i + "]";
                session.Object(prefix + ".item", item);
                session.Int(prefix + ".weight", Mathf.Max(0, IntVal(entry, "weight")));
                session.Int(prefix + ".minCount", Mathf.Max(0, IntVal(entry, "minCount")));
                session.Int(prefix + ".maxCount", Mathf.Max(Mathf.Max(0, IntVal(entry, "minCount")), IntVal(entry, "maxCount")));
            }
        }

        private static void ImportHubEconomy(ImportContext context)
        {
            JObject table = ReadTable("hub_economy.json", context.Report);
            if (table == null)
            {
                return;
            }

            foreach (JToken row in GetRows(table))
            {
                string assetPath = Str(row, "assetPath");
                HubEconomyConfigSO asset = AssetDatabase.LoadAssetAtPath<HubEconomyConfigSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("hub_economy: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.Int("initialSupplies", Mathf.Max(0, IntVal(row, "initialSupplies")));
                    session.Float("sellPriceRatio", Mathf.Clamp(FloatVal(row, "sellPriceRatio"), 0f, 5f));
                    session.Float("buyPriceRatio", Mathf.Clamp(FloatVal(row, "buyPriceRatio"), 0f, 5f));
                    session.Int("recruitCost", Mathf.Max(0, IntVal(row, "recruitCost")));
                    session.Int("sanatoriumCost", Mathf.Max(0, IntVal(row, "sanatoriumCost")));
                    session.Int("sanatoriumDurationRuns", Mathf.Max(1, IntVal(row, "sanatoriumDurationRuns")));
                    session.Int("sanatoriumSanityGain", Mathf.Max(0, IntVal(row, "sanatoriumSanityGain")));
                    session.Int("sanatoriumCorruptionReduce", Mathf.Max(0, IntVal(row, "sanatoriumCorruptionReduce")));
                    session.Float("debtRepayRatio", Mathf.Clamp01(FloatVal(row, "debtRepayRatio")));

                    JArray upgrades = row["workshopUpgrades"] as JArray;
                    List<JToken> ordered = upgrades == null
                        ? new List<JToken>()
                        : upgrades.OrderBy(upgrade => IntVal(upgrade, "order")).ToList();

                    int oldSize = session.GetArraySize("workshopUpgrades");
                    bool resized = session.SetArraySize("workshopUpgrades", ordered.Count);
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        if (context.DryRun && resized && i >= oldSize)
                        {
                            continue;
                        }

                        JToken upgrade = ordered[i];
                        string prefix = "workshopUpgrades.Array.data[" + i + "]";
                        session.String(prefix + ".id", Str(upgrade, "upgradeId"));
                        session.String(prefix + ".displayName", Str(upgrade, "displayName"));
                        session.String(prefix + ".description", Str(upgrade, "description").Trim());
                        session.Int(prefix + ".maxLevel", Mathf.Max(1, IntVal(upgrade, "maxLevel")));
                        session.Int(prefix + ".baseCost", Mathf.Max(0, IntVal(upgrade, "baseCost")));
                        session.Int(prefix + ".costIncreasePerLevel", Mathf.Max(0, IntVal(upgrade, "costIncreasePerLevel")));
                        session.Float(prefix + ".valuePerLevel", Mathf.Max(0f, FloatVal(upgrade, "valuePerLevel")));
                        session.Bool(prefix + ".isPlaceholderDisabled", BoolVal(upgrade, "isPlaceholderDisabled"));
                        session.String(prefix + ".disabledReason", Str(upgrade, "disabledReason"));
                    }
                }
            }
        }

        private static void ImportInventoryConfig(ImportContext context)
        {
            JObject table = ReadTable("inventory_config.json", context.Report);
            if (table == null)
            {
                return;
            }

            foreach (JToken row in GetRows(table))
            {
                string assetPath = Str(row, "assetPath");
                InventoryConfigSO asset = AssetDatabase.LoadAssetAtPath<InventoryConfigSO>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("inventory_config: 资产不存在 " + assetPath);
                    continue;
                }

                context.Report.AssetsChecked++;
                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    int mainCapacity = Mathf.Max(1, IntVal(row, "mainCapacity"));
                    session.Int("mainCapacity", mainCapacity);
                    session.Int("safeSlotCount", Mathf.Clamp(IntVal(row, "safeSlotCount"), 0, mainCapacity));
                    session.Int("quickSlotCount", Mathf.Max(1, IntVal(row, "quickSlotCount")));
                    session.Float("maxWeight", Mathf.Max(0.1f, FloatVal(row, "maxWeight")));
                    session.Float("overweightRatio", Mathf.Clamp01(FloatVal(row, "overweightRatio")));
                    session.Float("overweightSpeedMultiplier", Mathf.Clamp(FloatVal(row, "overweightSpeedMultiplier"), 0.05f, 1f));
                }
            }
        }

        private static void ImportEnemies(ImportContext context)
        {
            JObject table = ReadTable("enemies.json", context.Report);
            if (table == null)
            {
                return;
            }

            if (!context.DryRun)
            {
                EnsureFolder(EnemyDefinitionFolder);
            }

            foreach (JToken row in GetRows(table))
            {
                string enemyId = Str(row, "enemyId");
                if (string.IsNullOrEmpty(enemyId))
                {
                    context.Report.Errors.Add("enemies: 存在缺少 enemyId 的行。");
                    continue;
                }

                string assetPath = EnemyDefinitionFolder + "/Enemy_" + ShortEnemyName(enemyId) + ".asset";
                EnemyDefinitionSO asset = AssetDatabase.LoadAssetAtPath<EnemyDefinitionSO>(assetPath);

                if (asset == null)
                {
                    context.Report.NewAssets++;
                    context.Report.CreatedAssets.Add(assetPath);

                    if (context.DryRun)
                    {
                        continue;
                    }

                    asset = ScriptableObject.CreateInstance<EnemyDefinitionSO>();
                    AssetDatabase.CreateAsset(asset, assetPath);
                }
                else
                {
                    context.Report.AssetsChecked++;
                }

                using (AssetEditSession session = new AssetEditSession(asset, assetPath, context))
                {
                    session.String("enemyId", enemyId);
                    session.Int("maxHp", Mathf.Max(1, IntVal(row, "maxHp")));
                    session.Int("damage", IntVal(row, "damage"));
                    session.Float("moveSpeed", FloatVal(row, "moveSpeed"));
                    session.Float("detectRange", FloatVal(row, "detectRange"));
                    session.Float("attackRange", FloatVal(row, "attackRange"));
                    session.Float("attackCooldown", FloatVal(row, "attackCooldown"));
                    session.Float("attackWindup", FloatVal(row, "attackWindup"));
                    session.Float("attackRecovery", FloatVal(row, "attackRecovery"));
                    session.Float("hurtDuration", FloatVal(row, "hurtDuration"));
                    session.Float("patrolRadius", FloatVal(row, "patrolRadius"));
                    session.Float("idleDuration", FloatVal(row, "idleDuration"));
                    session.Float("patrolDuration", FloatVal(row, "patrolDuration"));
                    session.Float("investigateDuration", FloatVal(row, "investigateDuration"));
                    session.Float("investigateArriveRadius", FloatVal(row, "investigateArriveRadius"));
                    session.Float("investigateLookDuration", FloatVal(row, "investigateLookDuration"));
                    session.Float("investigateSpeedMultiplier", FloatVal(row, "investigateSpeedMultiplier"));
                    session.Float("leashDistance", FloatVal(row, "leashDistance"));
                    session.Float("pathRefreshInterval", FloatVal(row, "pathRefreshInterval"));
                    session.Float("waypointArriveRadius", FloatVal(row, "waypointArriveRadius"));
                    session.Float("chaseLoseSightDelay", FloatVal(row, "chaseLoseSightDelay"));
                    session.Float("returnHomeSpeedMultiplier", FloatVal(row, "returnHomeSpeedMultiplier"));
                    session.Float("returnHomeTimeout", FloatVal(row, "returnHomeTimeout"));
                    session.Int("killCorruptionDelta", Mathf.Max(0, IntVal(row, "killCorruptionDelta")));
                }
            }
        }

        private static string ShortEnemyName(string enemyId)
        {
            const string suffix = "Enemy";
            string name = enemyId.EndsWith(suffix, StringComparison.Ordinal)
                ? enemyId.Substring(0, enemyId.Length - suffix.Length)
                : enemyId;

            if (name.Length == 0)
            {
                return "Unknown";
            }

            return char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string[] segments = folder.Split('/');
            string current = segments[0];
            for (int i = 1; i < segments.Length; i++)
            {
                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[i]);
                }

                current = next;
            }
        }

        // ------------------------------------------------------------ 代码生成

        private static void RunCodeGeneration(ImportReport report, bool dryRun)
        {
            GenerateConfigConstants(report, dryRun);
            GenerateSkillTreeCatalog(report, dryRun);
            GenerateUITexts(report, dryRun);
        }

        private static void GenerateConfigConstants(ImportReport report, bool dryRun)
        {
            JObject table = ReadTable("global_constants.json", report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            List<string> groupOrder = new List<string>();
            Dictionary<string, List<ConstantEntry>> groups = new Dictionary<string, List<ConstantEntry>>(StringComparer.Ordinal);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (JToken row in rows)
            {
                string id = Str(row, "id");
                if (string.IsNullOrEmpty(id))
                {
                    report.Errors.Add("global_constants: 存在缺少 id 的行。");
                    continue;
                }

                int dot = id.IndexOf('.');
                string prefix = dot > 0 ? id.Substring(0, dot) : "Global";
                string remainder = dot > 0 ? id.Substring(dot + 1) : id;
                string groupName = ToGroupName(prefix);
                string fieldName = ToPascalCase(remainder);
                string key = groupName + "." + fieldName;

                if (!seen.Add(key))
                {
                    report.Errors.Add("global_constants: 生成字段重名 " + key + "（id=" + id + "）。");
                    continue;
                }

                if (!groups.TryGetValue(groupName, out List<ConstantEntry> list))
                {
                    list = new List<ConstantEntry>();
                    groups.Add(groupName, list);
                    groupOrder.Add(groupName);
                }

                ConstantEntry entry = new ConstantEntry
                {
                    Id = id,
                    FieldName = fieldName,
                    ValueType = Str(row, "valueType"),
                    RawValue = row["value"],
                    Description = Str(row, "description")
                };

                if (!entry.TryBuildLiteral(out string literal, out string error))
                {
                    report.Errors.Add("global_constants: " + error);
                    continue;
                }

                entry.Literal = literal;
                list.Add(entry);
            }

            StringBuilder builder = new StringBuilder();
            builder.AppendLine("// <auto-generated>");
            builder.AppendLine("// 由 ConfigTableImporter 从 Config/Generated/global_constants.json 自动生成，请勿手改。");
            builder.AppendLine("// 行数: " + rows.Count.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("// </auto-generated>");
            builder.AppendLine();
            builder.AppendLine("namespace Rouge.Core.Data");
            builder.AppendLine("{");
            builder.AppendLine("    /// <summary>全局常量（配置表唯一事实来源）。</summary>");
            builder.AppendLine("    public static class ConfigConstants");
            builder.AppendLine("    {");

            for (int g = 0; g < groupOrder.Count; g++)
            {
                string groupName = groupOrder[g];
                List<ConstantEntry> entries = groups[groupName];
                if (g > 0)
                {
                    builder.AppendLine();
                }

                builder.AppendLine("        public static class " + groupName);
                builder.AppendLine("        {");
                for (int i = 0; i < entries.Count; i++)
                {
                    ConstantEntry entry = entries[i];
                    builder.Append("            // ").AppendLine(SanitizeComment(entry.Id + " — " + entry.Description));
                    builder.Append("            public const ").Append(entry.TypeKeyword).Append(' ')
                        .Append(entry.FieldName).Append(" = ").Append(entry.Literal).AppendLine(";");
                }

                builder.AppendLine("        }");
            }

            builder.AppendLine("    }");
            builder.AppendLine("}");

            WriteGeneratedFile(ConfigConstantsCodePath, builder.ToString(), report, dryRun);
        }

        private sealed class ConstantEntry
        {
            public string Id;
            public string FieldName;
            public string ValueType;
            public JToken RawValue;
            public string Description;
            public string Literal;
            public string TypeKeyword;

            public bool TryBuildLiteral(out string literal, out string error)
            {
                literal = null;
                error = null;
                string type = (ValueType ?? string.Empty).Trim().ToLowerInvariant();

                switch (type)
                {
                    case "int":
                        if (RawValue == null || RawValue.Type == JTokenType.Null)
                        {
                            error = "常量 " + Id + " 缺少 value。";
                            return false;
                        }

                        long longValue = RawValue.Value<long>();
                        literal = longValue.ToString(CultureInfo.InvariantCulture);
                        TypeKeyword = "int";
                        return true;

                    case "float":
                        if (RawValue == null || RawValue.Type == JTokenType.Null)
                        {
                            error = "常量 " + Id + " 缺少 value。";
                            return false;
                        }

                        double doubleValue = RawValue.Value<double>();
                        if (double.IsNaN(doubleValue) || double.IsInfinity(doubleValue))
                        {
                            error = "常量 " + Id + " 的数值非法。";
                            return false;
                        }

                        literal = doubleValue.ToString("R", CultureInfo.InvariantCulture) + "f";
                        TypeKeyword = "float";
                        return true;

                    case "string":
                        literal = CsString(RawValue == null || RawValue.Type == JTokenType.Null
                            ? string.Empty
                            : RawValue.Value<string>());
                        TypeKeyword = "string";
                        return true;

                    default:
                        error = "常量 " + Id + " 的 valueType 未知: " + ValueType;
                        return false;
                }
            }
        }

        /// <summary>ui_texts.json 的一行：生成常量时保留原始 id 与占位符数量。</summary>
        private sealed class UITextEntry
        {
            public string Id;
            public string FieldName;
            public string Text;
            public int ParamCount;
            public string Category;
            public string Owner;
        }

        /// <summary>
        /// 从 ui_texts.json 生成 <see cref="UITextsCodePath"/>：
        /// 嵌套常量类（按 id 第二段分组）+ All 字典 + UIText.Get/Format + 编辑器校验。
        /// </summary>
        private static void GenerateUITexts(ImportReport report, bool dryRun)
        {
            JObject table = ReadTable("ui_texts.json", report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            if (rows.Count == 0)
            {
                report.Errors.Add("ui_texts: 没有可生成的文案行。");
                return;
            }

            JObject metadata = table["metadata"] as JObject;
            if (metadata != null)
            {
                int declaredRowCount = IntVal(metadata, "rowCount");
                if (declaredRowCount > 0 && declaredRowCount != rows.Count)
                {
                    report.Warnings.Add("ui_texts: metadata.rowCount=" + declaredRowCount
                        + " 与实际行数 " + rows.Count + " 不一致。");
                }
            }

            List<UITextEntry> allEntries = new List<UITextEntry>();
            List<string> groupOrder = new List<string>();
            Dictionary<string, List<UITextEntry>> groups =
                new Dictionary<string, List<UITextEntry>>(StringComparer.Ordinal);
            HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> seenMembers = new HashSet<string>(StringComparer.Ordinal);

            foreach (JToken row in rows)
            {
                string id = Str(row, "id");
                if (string.IsNullOrEmpty(id))
                {
                    report.Errors.Add("ui_texts: 存在缺少 id 的行。");
                    continue;
                }

                if (!seenIds.Add(id))
                {
                    report.Errors.Add("ui_texts: id 重复 " + id + "。");
                    continue;
                }

                // 与导入器其它表不同：ui_texts 的 enabled 缺省视为启用，仅显式 false 才跳过。
                JToken enabledToken = row["enabled"];
                bool enabled = enabledToken == null
                    || enabledToken.Type == JTokenType.Null
                    || enabledToken.Value<bool>();
                if (!enabled)
                {
                    report.Notes.Add("ui_texts: 跳过已停用文案 " + id + "。");
                    continue;
                }

                string text = Str(row, "text");
                if (string.IsNullOrEmpty(text))
                {
                    report.Errors.Add("ui_texts: 文案为空 " + id + "。");
                    continue;
                }

                string groupName;
                string fieldName;
                string nameError;
                if (!TryBuildUITextMember(id, out groupName, out fieldName, out nameError))
                {
                    report.Errors.Add("ui_texts: " + nameError);
                    continue;
                }

                string memberKey = groupName + "." + fieldName;
                if (!seenMembers.Add(memberKey))
                {
                    report.Errors.Add("ui_texts: 生成字段重名 " + memberKey + "（id=" + id + "）。");
                    continue;
                }

                int paramCount = IntVal(row, "params");
                if (paramCount < 0)
                {
                    report.Warnings.Add("ui_texts: " + id + " 的 params<0，已按 0 处理。");
                    paramCount = 0;
                }

                if (!groups.TryGetValue(groupName, out List<UITextEntry> list))
                {
                    list = new List<UITextEntry>();
                    groups.Add(groupName, list);
                    groupOrder.Add(groupName);
                }

                UITextEntry entry = new UITextEntry
                {
                    Id = id,
                    FieldName = fieldName,
                    Text = text,
                    ParamCount = paramCount,
                    Category = Str(row, "category"),
                    Owner = Str(row, "owner")
                };
                list.Add(entry);
                allEntries.Add(entry);
            }

            if (allEntries.Count == 0)
            {
                report.Errors.Add("ui_texts: 没有启用的文案行。");
                return;
            }

            StringBuilder builder = new StringBuilder();
            builder.AppendLine("// <auto-generated>");
            builder.AppendLine("// 由 ConfigTableImporter 从 Config/Generated/ui_texts.json 自动生成，请勿手改。");
            builder.AppendLine("// 条目数: " + allEntries.Count.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("// </auto-generated>");
            builder.AppendLine();
            builder.AppendLine("using System;");
            builder.AppendLine("using System.Collections.Generic;");
            builder.AppendLine("using System.Globalization;");
            builder.AppendLine("using System.Reflection;");
            builder.AppendLine("using UnityEngine;");
            builder.AppendLine();
            builder.AppendLine("namespace Rouge.Core.Data");
            builder.AppendLine("{");
            builder.AppendLine("    /// <summary>UI 文案表（配置表唯一事实来源，按 id 前缀分组）。</summary>");
            builder.AppendLine("    public static class ConfigUITexts");
            builder.AppendLine("    {");

            for (int g = 0; g < groupOrder.Count; g++)
            {
                string groupName = groupOrder[g];
                List<UITextEntry> entries = groups[groupName];
                if (g > 0)
                {
                    builder.AppendLine();
                }

                builder.AppendLine("        /// <summary>" + SanitizeComment(
                    groupName + " 分组文案（ui." + groupName.ToLowerInvariant() + ".*）") + "</summary>");
                builder.AppendLine("        public static class " + groupName);
                builder.AppendLine("        {");
                for (int i = 0; i < entries.Count; i++)
                {
                    UITextEntry entry = entries[i];
                    string comment = entry.Id + "（" + entry.Category + "；owner=" + entry.Owner + "）";
                    builder.Append("            /// <summary>").Append(SanitizeComment(comment)).AppendLine("</summary>");
                    builder.Append("            [ConfigUITextId(").Append(CsString(entry.Id)).AppendLine(")]");
                    builder.Append("            public const string ").Append(entry.FieldName)
                        .Append(" = ").Append(CsString(entry.Text)).AppendLine(";");
                }

                builder.AppendLine("        }");
            }

            builder.AppendLine();
            builder.AppendLine("        /// <summary>生成的文案条目数。</summary>");
            builder.AppendLine("        public const int EntryCount = "
                + allEntries.Count.ToString(CultureInfo.InvariantCulture) + ";");
            builder.AppendLine();
            builder.AppendLine("        /// <summary>全部文案（id → 文本），供 UIText.Get 查询。</summary>");
            builder.AppendLine("        internal static readonly Dictionary<string, string> All = "
                + "new Dictionary<string, string>(StringComparer.Ordinal)");
            builder.AppendLine("        {");
            for (int i = 0; i < allEntries.Count; i++)
            {
                UITextEntry entry = allEntries[i];
                builder.Append("            { ").Append(CsString(entry.Id)).Append(", ")
                    .Append(CsString(entry.Text)).AppendLine(" },");
            }

            builder.AppendLine("        };");
            builder.AppendLine();
            builder.AppendLine("        /// <summary>每条文案声明的占位符数量（id → params），供编辑期校验。</summary>");
            builder.AppendLine("        internal static readonly Dictionary<string, int> ParameterCounts = "
                + "new Dictionary<string, int>(StringComparer.Ordinal)");
            builder.AppendLine("        {");
            for (int i = 0; i < allEntries.Count; i++)
            {
                UITextEntry entry = allEntries[i];
                builder.Append("            { ").Append(CsString(entry.Id)).Append(", ")
                    .Append(entry.ParamCount.ToString(CultureInfo.InvariantCulture)).AppendLine(" },");
            }

            builder.AppendLine("        };");
            builder.AppendLine("    }");
            builder.AppendLine();
            builder.AppendLine("    /// <summary>标记自动生成文案常量对应的配置表 id，供完整性校验使用。</summary>");
            builder.AppendLine("    [AttributeUsage(AttributeTargets.Field)]");
            builder.AppendLine("    public sealed class ConfigUITextIdAttribute : Attribute");
            builder.AppendLine("    {");
            builder.AppendLine("        public readonly string Id;");
            builder.AppendLine();
            builder.AppendLine("        public ConfigUITextIdAttribute(string id)");
            builder.AppendLine("        {");
            builder.AppendLine("            Id = id;");
            builder.AppendLine("        }");
            builder.AppendLine("    }");
            builder.AppendLine();
            AppendUITextRuntimeCode(builder);
            builder.AppendLine("}");

            WriteGeneratedFile(UITextsCodePath, builder.ToString(), report, dryRun);
        }

        /// <summary>
        /// 把 id 拆成「组名 + 字段名」：
        /// ui.hud.hp_format → Hud / HpFormat；ui.common.confirm → Common / Confirm。
        /// 非 ui.* 的 id 按第一段分组，便于后续扩表。
        /// </summary>
        private static bool TryBuildUITextMember(
            string id,
            out string groupName,
            out string fieldName,
            out string error)
        {
            groupName = null;
            fieldName = null;
            error = null;

            string[] segments = id.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                error = "id 无法拆分为合法标识符：" + id;
                return false;
            }

            string remainder;
            if (segments.Length >= 3
                && string.Equals(segments[0], "ui", StringComparison.OrdinalIgnoreCase))
            {
                groupName = ToGroupName(segments[1]);
                remainder = string.Join("_", segments.Skip(2).ToArray());
            }
            else if (segments.Length >= 2)
            {
                groupName = ToGroupName(segments[0]);
                remainder = string.Join("_", segments.Skip(1).ToArray());
            }
            else
            {
                groupName = "Global";
                remainder = segments[0];
            }

            fieldName = ToMemberName(remainder);
            if (!IsAsciiIdentifier(groupName))
            {
                error = "id 生成的类名非法：" + id + " -> " + groupName;
                return false;
            }

            if (!IsAsciiIdentifier(fieldName))
            {
                error = "id 生成的字段名非法：" + id + " -> " + fieldName;
                return false;
            }

            return true;
        }

        /// <summary>把任意 id 片段压成 ASCII 标识符片段（非法字符按 '_' 处理后转 PascalCase）。</summary>
        private static string ToMemberName(string value)
        {
            value = value ?? string.Empty;
            StringBuilder builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                builder.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            }

            return ToPascalCase(builder.ToString());
        }

        private static bool IsAsciiIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            char first = value[0];
            bool firstOk = first == '_'
                || (first >= 'A' && first <= 'Z')
                || (first >= 'a' && first <= 'z');
            if (!firstOk)
            {
                return false;
            }

            for (int i = 1; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = c == '_'
                    || (c >= 'A' && c <= 'Z')
                    || (c >= 'a' && c <= 'z')
                    || (c >= '0' && c <= '9');
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>追加 UIText 运行时查询入口与编辑器校验代码。</summary>
        private static void AppendUITextRuntimeCode(StringBuilder builder)
        {
            builder.AppendLine("    /// <summary>UI 文案查询入口（配置表唯一事实来源）。</summary>");
            builder.AppendLine("    public static class UIText");
            builder.AppendLine("    {");
            builder.AppendLine("        /// <summary>按 id 取文案；缺失时编辑器/开发包返回 [MISSING:id]，正式包回退 id。</summary>");
            builder.AppendLine("        public static string Get(string id)");
            builder.AppendLine("        {");
            builder.AppendLine("            if (!string.IsNullOrEmpty(id))");
            builder.AppendLine("            {");
            builder.AppendLine("                string value;");
            builder.AppendLine("                if (ConfigUITexts.All.TryGetValue(id, out value))");
            builder.AppendLine("                {");
            builder.AppendLine("                    return value;");
            builder.AppendLine("                }");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("#if UNITY_EDITOR || DEVELOPMENT_BUILD");
            builder.AppendLine("            return \"[MISSING:\" + id + \"]\";");
            builder.AppendLine("#else");
            builder.AppendLine("            return id ?? string.Empty;");
            builder.AppendLine("#endif");
            builder.AppendLine("        }");
            builder.AppendLine();
            builder.AppendLine("        /// <summary>");
            builder.AppendLine("        /// 取文案并填充占位符：id 可以是表键（ui.hud.hp_format），也可以直接传生成常量（常量值即文案）。");
            builder.AppendLine("        /// 既查不到、又不含占位符的字符串按缺失 id 处理。");
            builder.AppendLine("        /// </summary>");
            builder.AppendLine("        public static string Format(string id, params object[] args)");
            builder.AppendLine("        {");
            builder.AppendLine("            if (string.IsNullOrEmpty(id))");
            builder.AppendLine("            {");
            builder.AppendLine("                return Get(id);");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            string template;");
            builder.AppendLine("            if (!ConfigUITexts.All.TryGetValue(id, out template))");
            builder.AppendLine("            {");
            builder.AppendLine("                // 生成常量的值就是文案本身；仅当文本含占位符时才按模板直接格式化，");
            builder.AppendLine("                // 避免把拼错的表键静默当成普通文案。");
            builder.AppendLine("                if (id.IndexOf('{') < 0)");
            builder.AppendLine("                {");
            builder.AppendLine("                    return Get(id);");
            builder.AppendLine("                }");
            builder.AppendLine("                template = id;");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            if (args == null || args.Length == 0)");
            builder.AppendLine("            {");
            builder.AppendLine("                return template;");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            try");
            builder.AppendLine("            {");
            builder.AppendLine("                return string.Format(CultureInfo.InvariantCulture, template, args);");
            builder.AppendLine("            }");
            builder.AppendLine("            catch (FormatException exception)");
            builder.AppendLine("            {");
            builder.AppendLine("                Debug.LogError(\"[UIText] 文案格式化失败：\" + id + \" / \" + exception.Message);");
            builder.AppendLine("                return template;");
            builder.AppendLine("            }");
            builder.AppendLine("        }");
            builder.AppendLine("    }");
            builder.AppendLine();
            builder.AppendLine("#if UNITY_EDITOR");
            builder.AppendLine("    /// <summary>UI 文案表完整性校验（仅编辑器编译，供 EditMode 测试调用）。</summary>");
            builder.AppendLine("    public static class UITextValidation");
            builder.AppendLine("    {");
            builder.AppendLine("        /// <summary>校验全部文案；失败时逐条 LogError 并抛出聚合异常。</summary>");
            builder.AppendLine("        public static void ValidateAll()");
            builder.AppendLine("        {");
            builder.AppendLine("            List<string> errors = CollectErrors();");
            builder.AppendLine("            if (errors.Count == 0)");
            builder.AppendLine("            {");
            builder.AppendLine("                return;");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            for (int i = 0; i < errors.Count; i++)");
            builder.AppendLine("            {");
            builder.AppendLine("                Debug.LogError(\"[UITextValidation] \" + errors[i]);");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            throw new InvalidOperationException(\"UI 文案表校验失败，共 \" + errors.Count");
            builder.AppendLine("                + \" 项。\\n\" + string.Join(\"\\n\", errors.ToArray()));");
            builder.AppendLine("        }");
            builder.AppendLine();
            builder.AppendLine("        /// <summary>收集全部校验错误；空列表表示通过。</summary>");
            builder.AppendLine("        public static List<string> CollectErrors()");
            builder.AppendLine("        {");
            builder.AppendLine("            List<string> errors = new List<string>();");
            builder.AppendLine("            if (ConfigUITexts.All.Count != ConfigUITexts.EntryCount)");
            builder.AppendLine("            {");
            builder.AppendLine("                errors.Add(\"All 条目数 \" + ConfigUITexts.All.Count");
            builder.AppendLine("                    + \" 与 EntryCount \" + ConfigUITexts.EntryCount + \" 不一致。\");");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            foreach (KeyValuePair<string, string> pair in ConfigUITexts.All)");
            builder.AppendLine("            {");
            builder.AppendLine("                if (string.IsNullOrWhiteSpace(pair.Value))");
            builder.AppendLine("                {");
            builder.AppendLine("                    errors.Add(\"文案为空：\" + pair.Key);");
            builder.AppendLine("                }");
            builder.AppendLine();
            builder.AppendLine("                int declared;");
            builder.AppendLine("                if (!ConfigUITexts.ParameterCounts.TryGetValue(pair.Key, out declared))");
            builder.AppendLine("                {");
            builder.AppendLine("                    errors.Add(\"缺少 params 元数据：\" + pair.Key);");
            builder.AppendLine("                    continue;");
            builder.AppendLine("                }");
            builder.AppendLine();
            builder.AppendLine("                ValidatePlaceholders(pair.Key, pair.Value, declared, errors);");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            Type root = typeof(ConfigUITexts);");
            builder.AppendLine("            Type[] nestedTypes = root.GetNestedTypes(BindingFlags.Public);");
            builder.AppendLine("            int constantCount = 0;");
            builder.AppendLine("            for (int t = 0; t < nestedTypes.Length; t++)");
            builder.AppendLine("            {");
            builder.AppendLine("                FieldInfo[] fields = nestedTypes[t].GetFields(BindingFlags.Public | BindingFlags.Static);");
            builder.AppendLine("                for (int f = 0; f < fields.Length; f++)");
            builder.AppendLine("                {");
            builder.AppendLine("                    FieldInfo field = fields[f];");
            builder.AppendLine("                    if (field.FieldType != typeof(string) || !field.IsLiteral)");
            builder.AppendLine("                    {");
            builder.AppendLine("                        continue;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    constantCount++;");
            builder.AppendLine("                    ConfigUITextIdAttribute marker = (ConfigUITextIdAttribute)Attribute.GetCustomAttribute(");
            builder.AppendLine("                        field, typeof(ConfigUITextIdAttribute));");
            builder.AppendLine("                    if (marker == null)");
            builder.AppendLine("                    {");
            builder.AppendLine("                        errors.Add(\"常量缺少 id 标记：\" + nestedTypes[t].Name + \".\" + field.Name);");
            builder.AppendLine("                        continue;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    string expected;");
            builder.AppendLine("                    if (!ConfigUITexts.All.TryGetValue(marker.Id, out expected))");
            builder.AppendLine("                    {");
            builder.AppendLine("                        errors.Add(\"All 缺少 id：\" + marker.Id);");
            builder.AppendLine("                        continue;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    string actual = field.GetRawConstantValue() as string;");
            builder.AppendLine("                    if (!string.Equals(actual, expected, StringComparison.Ordinal))");
            builder.AppendLine("                    {");
            builder.AppendLine("                        errors.Add(\"常量与 All 不一致：\" + marker.Id);");
            builder.AppendLine("                    }");
            builder.AppendLine("                }");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            if (constantCount != ConfigUITexts.EntryCount)");
            builder.AppendLine("            {");
            builder.AppendLine("                errors.Add(\"常量数 \" + constantCount");
            builder.AppendLine("                    + \" 与 EntryCount \" + ConfigUITexts.EntryCount + \" 不一致。\");");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            return errors;");
            builder.AppendLine("        }");
            builder.AppendLine();
            builder.AppendLine("        private static void ValidatePlaceholders(");
            builder.AppendLine("            string id, string text, int declared, List<string> errors)");
            builder.AppendLine("        {");
            builder.AppendLine("            List<int> indices = new List<int>();");
            builder.AppendLine("            for (int i = 0; i < text.Length; i++)");
            builder.AppendLine("            {");
            builder.AppendLine("                if (text[i] == '{')");
            builder.AppendLine("                {");
            builder.AppendLine("                    if (i + 1 < text.Length && text[i + 1] == '{')");
            builder.AppendLine("                    {");
            builder.AppendLine("                        i++;");
            builder.AppendLine("                        continue;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    int close = text.IndexOf('}', i + 1);");
            builder.AppendLine("                    if (close < 0)");
            builder.AppendLine("                    {");
            builder.AppendLine("                        errors.Add(\"占位符未闭合：\" + id);");
            builder.AppendLine("                        return;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    string token = text.Substring(i + 1, close - i - 1).Trim();");
            builder.AppendLine("                    int cut = token.IndexOfAny(new[] { ',', ':' });");
            builder.AppendLine("                    if (cut >= 0)");
            builder.AppendLine("                    {");
            builder.AppendLine("                        token = token.Substring(0, cut).Trim();");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    int index;");
            builder.AppendLine("                    if (token.Length == 0");
            builder.AppendLine("                        || !int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out index)");
            builder.AppendLine("                        || index < 0)");
            builder.AppendLine("                    {");
            builder.AppendLine("                        errors.Add(\"占位符索引非法：{\" + token + \"}（\" + id + \"）\");");
            builder.AppendLine("                        return;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    indices.Add(index);");
            builder.AppendLine("                    i = close;");
            builder.AppendLine("                }");
            builder.AppendLine("                else if (text[i] == '}')");
            builder.AppendLine("                {");
            builder.AppendLine("                    if (i + 1 < text.Length && text[i + 1] == '}')");
            builder.AppendLine("                    {");
            builder.AppendLine("                        i++;");
            builder.AppendLine("                        continue;");
            builder.AppendLine("                    }");
            builder.AppendLine();
            builder.AppendLine("                    errors.Add(\"存在未配对的 }：\" + id);");
            builder.AppendLine("                    return;");
            builder.AppendLine("                }");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            indices.Sort();");
            builder.AppendLine("            if (indices.Count != declared)");
            builder.AppendLine("            {");
            builder.AppendLine("                errors.Add(\"占位符数量 \" + indices.Count + \" 与 params=\" + declared");
            builder.AppendLine("                    + \" 不一致：\" + id);");
            builder.AppendLine("            }");
            builder.AppendLine();
            builder.AppendLine("            for (int i = 0; i < indices.Count; i++)");
            builder.AppendLine("            {");
            builder.AppendLine("                if (indices[i] != i)");
            builder.AppendLine("                {");
            builder.AppendLine("                    errors.Add(\"占位符索引应从 0 连续递增：\" + id);");
            builder.AppendLine("                    break;");
            builder.AppendLine("                }");
            builder.AppendLine("            }");
            builder.AppendLine("        }");
            builder.AppendLine("    }");
            builder.AppendLine("#endif");
        }

        private static void GenerateSkillTreeCatalog(ImportReport report, bool dryRun)
        {
            JObject table = ReadTable("skill_tree.json", report);
            if (table == null)
            {
                return;
            }

            JArray rows = GetRows(table);
            JObject metadata = table["metadata"] as JObject;
            List<JToken> ordered = rows.OrderBy(row => IntVal(row, "order")).ToList();

            if (ordered.Count == 0)
            {
                report.Errors.Add("skill_tree: 没有可生成的节点行。");
                return;
            }

            if (metadata != null)
            {
                int declaredNodes = IntVal(metadata, "nodeCount");
                if (declaredNodes > 0 && declaredNodes != ordered.Count)
                {
                    report.Warnings.Add("skill_tree: metadata.nodeCount=" + declaredNodes + " 与实际行数 " + ordered.Count + " 不一致。");
                }
            }

            StringBuilder builder = new StringBuilder();
            builder.AppendLine("// <auto-generated>");
            builder.AppendLine("// 由 ConfigTableImporter 从 Config/Generated/skill_tree.json 自动生成，请勿手改。");
            builder.AppendLine("// 节点数: " + ordered.Count.ToString(CultureInfo.InvariantCulture) + "，边由前置关系派生。");
            builder.AppendLine("// </auto-generated>");
            builder.AppendLine();
            builder.AppendLine("namespace Rouge.Core.Data");
            builder.AppendLine("{");
            builder.AppendLine("    /// <summary>技能树节点定义数据（配置表生成的唯一事实来源）。</summary>");
            builder.AppendLine("    internal static class SkillTreeCatalogGenerated");
            builder.AppendLine("    {");
            builder.AppendLine("        internal sealed class Node");
            builder.AppendLine("        {");
            builder.AppendLine("            public readonly string Id;");
            builder.AppendLine("            public readonly string DisplayName;");
            builder.AppendLine("            public readonly SkillTreeNodeType Type;");
            builder.AppendLine("            public readonly int PointCost;");
            builder.AppendLine("            public readonly string SkillId;");
            builder.AppendLine("            public readonly string SkillAssetPath;");
            builder.AppendLine("            public readonly string Description;");
            builder.AppendLine("            public readonly float ReferenceX;");
            builder.AppendLine("            public readonly float ReferenceY;");
            builder.AppendLine("            public readonly string[] Prerequisites;");
            builder.AppendLine("            public readonly BuildStatModifier[] Modifiers;");
            builder.AppendLine();
            builder.AppendLine("            public Node(");
            builder.AppendLine("                string id,");
            builder.AppendLine("                string displayName,");
            builder.AppendLine("                SkillTreeNodeType type,");
            builder.AppendLine("                int pointCost,");
            builder.AppendLine("                string skillId,");
            builder.AppendLine("                string skillAssetPath,");
            builder.AppendLine("                string description,");
            builder.AppendLine("                float referenceX,");
            builder.AppendLine("                float referenceY,");
            builder.AppendLine("                string[] prerequisites,");
            builder.AppendLine("                BuildStatModifier[] modifiers)");
            builder.AppendLine("            {");
            builder.AppendLine("                Id = id;");
            builder.AppendLine("                DisplayName = displayName;");
            builder.AppendLine("                Type = type;");
            builder.AppendLine("                PointCost = pointCost;");
            builder.AppendLine("                SkillId = skillId;");
            builder.AppendLine("                SkillAssetPath = skillAssetPath;");
            builder.AppendLine("                Description = description;");
            builder.AppendLine("                ReferenceX = referenceX;");
            builder.AppendLine("                ReferenceY = referenceY;");
            builder.AppendLine("                Prerequisites = prerequisites ?? new string[0];");
            builder.AppendLine("                Modifiers = modifiers ?? new BuildStatModifier[0];");
            builder.AppendLine("            }");
            builder.AppendLine("        }");
            builder.AppendLine();
            builder.AppendLine("        internal static readonly Node[] Nodes = new Node[]");
            builder.AppendLine("        {");

            for (int i = 0; i < ordered.Count; i++)
            {
                JToken row = ordered[i];
                string id = Str(row, "id");
                string nodeType = Str(row, "nodeType");
                if (!EnumNamesContains(typeof(SkillTreeNodeType), nodeType))
                {
                    report.Errors.Add("skill_tree: 节点 " + id + " 的 nodeType 未知: " + nodeType);
                    nodeType = "Placeholder";
                }

                List<string> prerequisites = new List<string>();
                AddPrerequisite(prerequisites, row, "prereq1");
                AddPrerequisite(prerequisites, row, "prereq2");
                AddPrerequisite(prerequisites, row, "prereq3");
                string prereqLiteral = prerequisites.Count == 0
                    ? "new string[0]"
                    : "new string[] { " + string.Join(", ", prerequisites.Select(CsString).ToArray()) + " }";

                string modifiersLiteral = BuildModifiersLiteral(row["modifiers"] as JArray, id, report);

                builder.Append("            new Node(")
                    .Append(CsString(id)).Append(", ")
                    .Append(CsString(Str(row, "displayName"))).Append(", ")
                    .Append("SkillTreeNodeType.").Append(nodeType).Append(", ")
                    .Append(IntVal(row, "pointCost").ToString(CultureInfo.InvariantCulture)).Append(", ")
                    .Append(CsString(Str(row, "skillId"))).Append(", ")
                    .Append(CsString(Str(row, "skillAssetPath"))).Append(", ")
                    .Append(CsString(Str(row, "description"))).Append(", ")
                    .Append(FloatLiteral(FloatVal(row, "referenceX"))).Append(", ")
                    .Append(FloatLiteral(FloatVal(row, "referenceY"))).Append(", ")
                    .Append(prereqLiteral).Append(", ")
                    .Append(modifiersLiteral).AppendLine("),");
            }

            builder.AppendLine("        };");
            builder.AppendLine("    }");
            builder.AppendLine("}");

            WriteGeneratedFile(SkillTreeCodePath, builder.ToString(), report, dryRun);
        }

        private static void AddPrerequisite(List<string> prerequisites, JToken row, string column)
        {
            string value = NullableStr(row, column);
            if (!string.IsNullOrEmpty(value))
            {
                prerequisites.Add(value);
            }
        }

        private static string BuildModifiersLiteral(JArray modifiers, string ownerId, ImportReport report)
        {
            if (modifiers == null || modifiers.Count == 0)
            {
                return "new BuildStatModifier[0]";
            }

            List<string> parts = new List<string>();
            foreach (JToken modifier in modifiers)
            {
                string kind = Str(modifier, "kind");
                if (!EnumNamesContains(typeof(BuildStatKind), kind))
                {
                    report.Errors.Add("skill_tree: 节点 " + ownerId + " 的 modifier.kind 未知: " + kind);
                    continue;
                }

                parts.Add("new BuildStatModifier(BuildStatKind." + kind + ", "
                    + FloatLiteral(FloatVal(modifier, "flat")) + ", "
                    + FloatLiteral(FloatVal(modifier, "percent")) + ")");
            }

            return "new BuildStatModifier[] { " + string.Join(", ", parts.ToArray()) + " }";
        }

        private static void WriteGeneratedFile(string assetPath, string content, ImportReport report, bool dryRun)
        {
            string absolutePath = ToAbsolutePath(assetPath);
            string oldContent = File.Exists(absolutePath) ? File.ReadAllText(absolutePath, Encoding.UTF8) : null;
            if (string.Equals(oldContent, content, StringComparison.Ordinal))
            {
                return;
            }

            report.CodeFilesChanged++;
            report.CodeFiles.Add(assetPath + (oldContent == null ? " (新建)" : string.Empty));

            if (dryRun)
            {
                return;
            }

            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(absolutePath, content, new UTF8Encoding(false));
            report.CodeFilesWritten++;
        }

        // ------------------------------------------------------------ 字段写入

        private sealed class AssetEditSession : IDisposable
        {
            private readonly UnityEngine.Object _asset;
            private readonly string _assetPath;
            private readonly ImportContext _context;
            private int _changes;
            private bool _disposed;

            public AssetEditSession(UnityEngine.Object asset, string assetPath, ImportContext context)
            {
                _asset = asset;
                _assetPath = assetPath;
                _context = context;
                Serialized = new SerializedObject(asset);
            }

            public SerializedObject Serialized { get; private set; }

            public bool DryRun
            {
                get { return _context.DryRun; }
            }

            public bool String(string property, string value)
            {
                SerializedProperty target = Find(property);
                if (target == null)
                {
                    return false;
                }

                if (target.propertyType != SerializedPropertyType.String)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 不是 string。");
                    return false;
                }

                value = value ?? string.Empty;
                if (string.Equals(target.stringValue, value, StringComparison.Ordinal))
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.stringValue = value;
                }

                return true;
            }

            public bool Int(string property, int value)
            {
                SerializedProperty target = Find(property);
                if (target == null || !CheckType(property, target, SerializedPropertyType.Integer))
                {
                    return false;
                }

                if (target.intValue == value)
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.intValue = value;
                }

                return true;
            }

            public bool Float(string property, float value)
            {
                SerializedProperty target = Find(property);
                if (target == null || !CheckType(property, target, SerializedPropertyType.Float))
                {
                    return false;
                }

                if (Mathf.Approximately(target.floatValue, value))
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.floatValue = value;
                }

                return true;
            }

            public bool Bool(string property, bool value)
            {
                SerializedProperty target = Find(property);
                if (target == null || !CheckType(property, target, SerializedPropertyType.Boolean))
                {
                    return false;
                }

                if (target.boolValue == value)
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.boolValue = value;
                }

                return true;
            }

            public bool Enum(string property, Type enumType, string value)
            {
                SerializedProperty target = Find(property);
                if (target == null)
                {
                    return false;
                }

                if (target.propertyType != SerializedPropertyType.Enum)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 不是枚举。");
                    return false;
                }

                string[] names = System.Enum.GetNames(enumType);
                int index = Array.IndexOf(names, value);
                if (index < 0)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 的枚举值未知: " + value);
                    return false;
                }

                if (target.enumValueIndex == index)
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.enumValueIndex = index;
                }

                return true;
            }

            public bool Vector2(string property, Vector2 value)
            {
                SerializedProperty target = Find(property);
                if (target == null)
                {
                    return false;
                }

                if (target.propertyType != SerializedPropertyType.Vector2)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 不是 Vector2。");
                    return false;
                }

                if (Mathf.Approximately(target.vector2Value.x, value.x)
                    && Mathf.Approximately(target.vector2Value.y, value.y))
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.vector2Value = value;
                }

                return true;
            }

            public bool Object(string property, UnityEngine.Object value)
            {
                SerializedProperty target = Find(property);
                if (target == null)
                {
                    return false;
                }

                if (target.propertyType != SerializedPropertyType.ObjectReference)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 不是对象引用。");
                    return false;
                }

                if (target.objectReferenceValue == value)
                {
                    return false;
                }

                Mark(property);
                if (!DryRun)
                {
                    target.objectReferenceValue = value;
                }

                return true;
            }

            public int GetArraySize(string property)
            {
                SerializedProperty target = Serialized.FindProperty(property);
                if (target == null)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 找不到数组字段 " + property);
                    return 0;
                }

                SerializedProperty size = target.FindPropertyRelative("Array.size");
                return size != null ? size.intValue : 0;
            }

            /// <summary>设置数组长度；返回 true 表示长度需要变化（DryRun 下也会计数）。</summary>
            public bool SetArraySize(string property, int size)
            {
                SerializedProperty target = Find(property);
                if (target == null)
                {
                    return false;
                }

                SerializedProperty sizeProperty = target.FindPropertyRelative("Array.size");
                if (sizeProperty == null)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 不是数组。");
                    return false;
                }

                size = Mathf.Max(0, size);
                if (sizeProperty.intValue == size)
                {
                    return false;
                }

                Mark(property + ".Array.size");
                _context.Report.ArraysResized++;
                if (!DryRun)
                {
                    sizeProperty.intValue = size;
                }

                return true;
            }

            public string GetStringRaw(string property)
            {
                SerializedProperty target = Serialized.FindProperty(property);
                return target != null ? target.stringValue : string.Empty;
            }

            public float GetFloatRaw(string property)
            {
                SerializedProperty target = Serialized.FindProperty(property);
                return target != null ? target.floatValue : 0f;
            }

            private SerializedProperty Find(string property)
            {
                SerializedProperty target = Serialized.FindProperty(property);
                if (target == null)
                {
                    _context.Report.Errors.Add("[" + _assetPath + "] 找不到序列化字段: " + property);
                }

                return target;
            }

            private bool CheckType(string property, SerializedProperty target, SerializedPropertyType expected)
            {
                if (target.propertyType == expected)
                {
                    return true;
                }

                _context.Report.Errors.Add("[" + _assetPath + "] 字段 " + property + " 类型为 " + target.propertyType + "，期望 " + expected + "。");
                return false;
            }

            private void Mark(string property)
            {
                _changes++;
                _context.Report.FieldsChanged++;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (_changes <= 0)
                {
                    return;
                }

                _context.Report.ModifiedAssetCount++;
                _context.Report.ModifiedAssets.Add(_assetPath + " (" + _changes.ToString(CultureInfo.InvariantCulture) + " 字段)");

                if (!DryRun)
                {
                    Serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(_asset);
                    if (_asset is EnemyDefinitionSO newEnemy && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(newEnemy)))
                    {
                        // 理论上不会发生；保留以便定位异常。
                        _context.Report.Warnings.Add("敌人定义资产未正确落盘: " + _assetPath);
                    }
                }
            }
        }

        // ------------------------------------------------------------ 辅助

        private sealed class ImportContext
        {
            public ImportContext(ImportReport report, bool dryRun)
            {
                Report = report;
                DryRun = dryRun;
            }

            public ImportReport Report { get; private set; }
            public bool DryRun { get; private set; }
            public Dictionary<string, string> ItemPaths { get; private set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> SkillPaths { get; private set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> BlessingPaths { get; private set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private static T LoadByPath<T>(ImportContext context, Dictionary<string, string> paths, string id) where T : UnityEngine.Object
        {
            if (!string.IsNullOrEmpty(id) && paths.TryGetValue(id, out string assetPath))
            {
                T asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
                if (asset == null)
                {
                    context.Report.MissingAssets.Add(assetPath);
                    context.Report.Errors.Add("引用资产不存在: " + assetPath + "（id=" + id + "）");
                }

                return asset;
            }

            context.Report.Errors.Add("找不到 id=" + id + " 对应的资产路径。");
            return null;
        }

        private static void WriteModifiers(AssetEditSession session, string property, JArray modifiers)
        {
            modifiers = modifiers ?? new JArray();
            int oldSize = session.GetArraySize(property);
            bool resized = session.SetArraySize(property, modifiers.Count);
            for (int i = 0; i < modifiers.Count; i++)
            {
                if (session.DryRun && resized && i >= oldSize)
                {
                    continue;
                }

                JToken modifier = modifiers[i];
                string prefix = property + ".Array.data[" + i + "]";
                session.Enum(prefix + ".kind", typeof(BuildStatKind), Str(modifier, "kind"));
                session.Float(prefix + ".flat", FloatVal(modifier, "flat"));
                session.Float(prefix + ".percent", FloatVal(modifier, "percent"));
            }
        }

        private static JObject ReadTable(string fileName, ImportReport report)
        {
            string path = Path.Combine(JsonRoot, fileName);
            if (!File.Exists(path))
            {
                report.Errors.Add("缺少 JSON 表: " + path);
                return null;
            }

            try
            {
                return JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception exception)
            {
                report.Errors.Add("解析 " + fileName + " 失败: " + exception.Message);
                return null;
            }
        }

        private static JArray GetRows(JObject table)
        {
            JArray rows = table["rows"] as JArray;
            return rows ?? new JArray();
        }

        private static string Str(JToken token, string key)
        {
            if (token == null)
            {
                return string.Empty;
            }

            JToken value = token[key];
            return value == null || value.Type == JTokenType.Null ? string.Empty : value.Value<string>() ?? string.Empty;
        }

        private static string NullableStr(JToken token, string key)
        {
            if (token == null)
            {
                return null;
            }

            JToken value = token[key];
            return value == null || value.Type == JTokenType.Null ? null : value.Value<string>();
        }

        private static int IntVal(JToken token, string key)
        {
            if (token == null)
            {
                return 0;
            }

            JToken value = token[key];
            return value == null || value.Type == JTokenType.Null ? 0 : value.Value<int>();
        }

        private static float FloatVal(JToken token, string key)
        {
            if (token == null)
            {
                return 0f;
            }

            JToken value = token[key];
            return value == null || value.Type == JTokenType.Null ? 0f : (float)value.Value<double>();
        }

        private static bool BoolVal(JToken token, string key)
        {
            if (token == null)
            {
                return false;
            }

            JToken value = token[key];
            return value != null && value.Type != JTokenType.Null && value.Value<bool>();
        }

        private static Vector2 Vec2(JToken token, Vector2 fallback)
        {
            if (token is JObject obj)
            {
                return new Vector2(FloatVal(obj, "x"), FloatVal(obj, "y"));
            }

            return fallback;
        }

        private static string ToGroupName(string prefix)
        {
            switch ((prefix ?? string.Empty).ToLowerInvariant())
            {
                case "save":
                    return "Save";
                case "stat":
                    return "Stat";
                case "skill":
                    return "Skill";
                case "corruption":
                    return "Corruption";
                case "run":
                    return "Run";
                case "skilltree":
                    return "SkillTree";
                case "extraction":
                    return "Extraction";
                default:
                    return ToPascalCase(prefix);
            }
        }

        private static string ToPascalCase(string value)
        {
            value = value ?? string.Empty;
            string[] parts = value.Split(new[] { '_', '-', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries);
            StringBuilder builder = new StringBuilder();
            foreach (string part in parts)
            {
                builder.Append(char.ToUpperInvariant(part[0]));
                if (part.Length > 1)
                {
                    builder.Append(part.Substring(1));
                }
            }

            string result = builder.ToString();
            if (result.Length == 0)
            {
                result = "Value";
            }

            if (char.IsDigit(result[0]))
            {
                result = "_" + result;
            }

            return result;
        }

        private static string FloatLiteral(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture) + "f";
        }

        private static string CsString(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }

            StringBuilder builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    case '\0':
                        builder.Append("\\0");
                        break;
                    default:
                        if (c < 32)
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static string SanitizeComment(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace('\r', ' ').Replace('\n', ' ').Replace("\u2028", " ").Replace("\u2029", " ");
        }

        private static bool EnumNamesContains(Type enumType, string name)
        {
            return !string.IsNullOrEmpty(name) && Array.IndexOf(System.Enum.GetNames(enumType), name) >= 0;
        }

        private static string ToAbsolutePath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static Dictionary<string, string> CaptureGuids()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            CaptureGuidsFromFolder(map, GuidWatchFolderA);
            CaptureGuidsFromFolder(map, GuidWatchFolderB);
            return map;
        }

        private static void CaptureGuidsFromFolder(Dictionary<string, string> map, string folder)
        {
            string absoluteFolder = ToAbsolutePath(folder);
            if (!Directory.Exists(absoluteFolder))
            {
                return;
            }

            string root = Path.GetFullPath(ProjectRoot).Replace('\\', '/').TrimEnd('/');
            foreach (string metaPath in Directory.GetFiles(absoluteFolder, "*.meta", SearchOption.AllDirectories))
            {
                string normalized = Path.GetFullPath(metaPath).Replace('\\', '/');
                if (!normalized.EndsWith(".asset.meta", StringComparison.OrdinalIgnoreCase)
                    && !normalized.EndsWith(".prefab.meta", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!normalized.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string assetPath = normalized.Substring(root.Length + 1);
                assetPath = assetPath.Substring(0, assetPath.Length - ".meta".Length);
                map[assetPath] = ReadGuid(metaPath);
            }
        }

        private static string ReadGuid(string metaPath)
        {
            try
            {
                string content = File.ReadAllText(metaPath, Encoding.UTF8);
                Match match = Regex.Match(content, @"^guid:\s*([0-9a-fA-F]{32})", RegexOptions.Multiline);
                return match.Success ? match.Groups[1].Value : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void CompareGuids(Dictionary<string, string> before, ImportReport report)
        {
            foreach (KeyValuePair<string, string> pair in before)
            {
                string metaPath = ToAbsolutePath(pair.Key) + ".meta";
                string current = File.Exists(metaPath) ? ReadGuid(metaPath) : null;
                if (string.IsNullOrEmpty(current))
                {
                    report.GuidChanges++;
                    report.Errors.Add("GUID 丢失（资产或 .meta 不存在）: " + pair.Key);
                    continue;
                }

                if (!string.Equals(current, pair.Value, StringComparison.OrdinalIgnoreCase))
                {
                    report.GuidChanges++;
                    report.Notes.Add("GUID 变化: " + pair.Key + " " + pair.Value + " -> " + current);
                }
            }
        }

        private static void LogReport(ImportReport report)
        {
            if (report.HasErrors)
            {
                Debug.LogError(report.ToMarkdown());
            }
            else
            {
                Debug.Log(report.ToMarkdown());
            }
        }

        // ------------------------------------------------------------ 报告

        public sealed class ImportReport
        {
            public bool DryRun;
            public int AssetsChecked;
            public int ModifiedAssetCount;
            public int FieldsChanged;
            public int ArraysResized;
            public int NewAssets;
            public int CodeFilesChanged;
            public int CodeFilesWritten;
            public int GuidChanges;
            public long DurationMs;
            public readonly List<string> Errors = new List<string>();
            public readonly List<string> Warnings = new List<string>();
            public readonly List<string> Notes = new List<string>();
            public readonly List<string> ModifiedAssets = new List<string>();
            public readonly List<string> CreatedAssets = new List<string>();
            public readonly List<string> MissingAssets = new List<string>();
            public readonly List<string> CodeFiles = new List<string>();

            public bool HasErrors
            {
                get { return Errors.Count > 0; }
            }

            public string ToMarkdown()
            {
                StringBuilder builder = new StringBuilder();
                builder.AppendLine("=== M6 配置表" + (DryRun ? "预览（DryRun，不写盘）" : "导入") + " ===");
                builder.AppendLine("耗时: " + DurationMs + " ms");
                builder.AppendLine("检查资产数: " + AssetsChecked);
                builder.AppendLine("修改资产数: " + ModifiedAssetCount);
                builder.AppendLine("修改字段数: " + FieldsChanged);
                builder.AppendLine("数组长度变更: " + ArraysResized);
                builder.AppendLine("新建资产数: " + NewAssets);
                builder.AppendLine("生成代码变化: " + CodeFilesChanged + "（写盘 " + CodeFilesWritten + "）");
                builder.AppendLine("GUID 变更数: " + GuidChanges);

                if (Errors.Count > 0)
                {
                    builder.AppendLine("--- 错误 (" + Errors.Count + ") ---");
                    foreach (string error in Errors.Take(60))
                    {
                        builder.AppendLine("  ✗ " + error);
                    }

                    if (Errors.Count > 60)
                    {
                        builder.AppendLine("  ... 其余 " + (Errors.Count - 60) + " 条略");
                    }
                }

                if (Warnings.Count > 0)
                {
                    builder.AppendLine("--- 警告 (" + Warnings.Count + ") ---");
                    foreach (string warning in Warnings.Take(30))
                    {
                        builder.AppendLine("  ! " + warning);
                    }
                }

                if (ModifiedAssets.Count > 0)
                {
                    builder.AppendLine("--- 待写/已写资产 ---");
                    foreach (string asset in ModifiedAssets.Take(60))
                    {
                        builder.AppendLine("  * " + asset);
                    }
                }

                if (CreatedAssets.Count > 0)
                {
                    builder.AppendLine("--- 新建资产 ---");
                    foreach (string asset in CreatedAssets)
                    {
                        builder.AppendLine("  + " + asset);
                    }
                }

                if (CodeFiles.Count > 0)
                {
                    builder.AppendLine("--- 代码文件 ---");
                    foreach (string file in CodeFiles)
                    {
                        builder.AppendLine("  = " + file);
                    }
                }

                if (Notes.Count > 0)
                {
                    builder.AppendLine("--- 备注 ---");
                    foreach (string note in Notes.Take(40))
                    {
                        builder.AppendLine("  · " + note);
                    }
                }

                builder.AppendLine("结果: " + (HasErrors ? "失败" : "成功"));
                return builder.ToString();
            }
        }
    }
}
