#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rouge.Battle.Map;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Marshland 美术资产构建器（task-110）：
    /// 1) 统一配置 32 PPU / Point / 无压缩 / FullRect 的像素导入参数；
    /// 2) 把树图集切成 4×3、10 帧、Pivot=Bottom 的 Sprite（实测仅第 0 帧有像素，运行时只用第 0 帧）；
    /// 3) 按树种归一化 spritePixelsToUnits（树高≈3.1 世界单位），树木改为静态主帧 + TreeSway 微幅摇摆；
    /// 4) 生成 10 个树木 Prefab（树干底座 BoxCollider2D + YSort + Entities 排序层）；
    /// 5) 生成岩石/珊瑚/植物 Prop Prefab；
    /// 6) 生成 Tile 资产、MarshlandTileSet 与 MapPropLayout（数据驱动布局）。
    ///
    /// 运行顺序：本构建器 →「Phase 2.2/① 构建敌人与瓦片资产」→「Phase 2.2/② 搭建开放地图场景」。
    /// </summary>
    public static class MarshlandMapAssetBuilder
    {
        public const string ArtRoot = "Assets/Art/Map/Marshland";
        public const string TileSourceRoot = ArtRoot + "/Tiles";
        public const string PropSourceRoot = ArtRoot + "/Props";
        public const string TreeSourceRoot = ArtRoot + "/Trees";
        public const string BackgroundSourcePath = ArtRoot + "/Background/Marshland_Background.png";

        public const string TileAssetRoot = "Assets/ScriptableObjects/Map/Tiles";
        public const string TileSetPath = "Assets/ScriptableObjects/Map/MarshlandTileSet.asset";
        public const string LayoutPath = "Assets/ScriptableObjects/Map/MapPropLayout.asset";

        public const string TreePrefabRoot = "Assets/Prefabs/Map/Trees";
        public const string PropPrefabRoot = "Assets/Prefabs/Map/Props";
        public const string AnimRoot = "Assets/Animations/Map/Trees";

        public const string LogPath = "B:/Unity/Marshland_build.log";

        private const float PixelsPerUnit = 32f;
        private const int TreeFrameCount = 10;
        private static bool _dumpedImporterProperties;
        private static bool _dumpedSpriteElement;

        private sealed class TreeDef
        {
            public readonly string name;
            public readonly int frameWidth;
            public readonly int frameHeight;
            public readonly Vector2 colliderSize;
            public readonly Vector2 colliderOffset;

            public TreeDef(string name, int frameWidth, int frameHeight, Vector2 colliderSize, Vector2 colliderOffset)
            {
                this.name = name;
                this.frameWidth = frameWidth;
                this.frameHeight = frameHeight;
                this.colliderSize = colliderSize;
                this.colliderOffset = colliderOffset;
            }
        }

        private static readonly TreeDef[] TreeDefs =
        {
            new TreeDef("Tree01A", 160, 160, new Vector2(0.55f, 0.30f), new Vector2(0f, 0.15f)),
            new TreeDef("Tree01B", 160, 160, new Vector2(0.55f, 0.30f), new Vector2(0f, 0.15f)),
            new TreeDef("Tree01C", 160, 160, new Vector2(0.55f, 0.30f), new Vector2(0f, 0.15f)),
            new TreeDef("Tree02A", 160, 192, new Vector2(0.60f, 0.38f), new Vector2(0f, 0.19f)),
            new TreeDef("Tree02B", 160, 192, new Vector2(0.60f, 0.38f), new Vector2(0f, 0.19f)),
            new TreeDef("Tree02C", 160, 192, new Vector2(0.60f, 0.38f), new Vector2(0f, 0.19f)),
            new TreeDef("TreeMarsh01", 128, 128, new Vector2(0.50f, 0.30f), new Vector2(0f, 0.15f)),
            new TreeDef("TreeMarsh02", 128, 96, new Vector2(0.42f, 0.26f), new Vector2(0f, 0.13f)),
            new TreeDef("TreeMarsh03", 128, 96, new Vector2(0.38f, 0.24f), new Vector2(0f, 0.12f)),
            new TreeDef("TreeMarsh04", 128, 128, new Vector2(0.52f, 0.32f), new Vector2(0f, 0.16f)),
        };

        /// <summary>
        /// task-113 树木比例归一化：按图集"帧高"反推 PPU，让 10 种树的 bounds 高度统一到 ≈3.1 世界单位。
        /// 帧高 160→52、192→62、128→41、96→31（整数 PPU）；对应高度 3.077 / 3.097 / 3.122 / 3.097，
        /// 与 Joanna 的 1.33 相比约 2.3 倍（目标 2.2~2.6），两类树（垂柳/枯树）高度差 &lt; 10%。
        /// </summary>
        private static float TreePixelsPerUnit(TreeDef def)
        {
            if (def.frameWidth == 160 && def.frameHeight == 160) return 52f;
            if (def.frameWidth == 160 && def.frameHeight == 192) return 62f;
            if (def.frameWidth == 128 && def.frameHeight == 128) return 41f;
            if (def.frameWidth == 128 && def.frameHeight == 96) return 31f;
            return def.frameHeight / 3.1f;
        }

        /// <summary>
        /// 树干碰撞体随视觉同比缩放：PPU 从 32 提到 52 时，Sprite 世界尺寸变为 32/52，
        /// 碰撞体用同一系数缩小，才能保持"只挡树干"的手感（宽度约 0.29~0.41，约玩家胶囊 0.41 的 0.7~1.0 倍）。
        /// </summary>
        private static float TreeColliderScale(TreeDef def)
        {
            return PixelsPerUnit / TreePixelsPerUnit(def);
        }

        private struct TreePlacement
        {
            public readonly string type;
            public readonly float x;
            public readonly float y;
            public readonly float scale;
            public readonly bool flipX;

            public TreePlacement(string type, float x, float y, float scale, bool flipX)
            {
                this.type = type;
                this.x = x;
                this.y = y;
                this.scale = scale;
                this.flipX = flipX;
            }
        }

        private struct PropPlacement
        {
            public readonly string type;
            public readonly float x;
            public readonly float y;
            public readonly float scale;
            public readonly bool flipX;

            public PropPlacement(string type, float x, float y, float scale, bool flipX)
            {
                this.type = type;
                this.x = x;
                this.y = y;
                this.scale = scale;
                this.flipX = flipX;
            }
        }

        // 由 Python 0.25 格 BFS 预演通过：距墙 ≥1.5，避开出生/撤离/宝箱/双门/刷怪点，
        // 且 A 区与 B 区所有关键目标从出生点仍连通。坐标是树根（树干底部）。
        private static readonly TreePlacement[] Trees =
        {
            new TreePlacement("Tree01A", -17f, 13f, 1.04f, false),
            new TreePlacement("Tree02A", -12f, 13f, 0.98f, true),
            new TreePlacement("Tree01B", -7f, 13f, 1.06f, false),
            new TreePlacement("Tree02B", -2f, 13f, 0.96f, true),
            new TreePlacement("Tree01C", -17f, 7f, 0.94f, true),
            new TreePlacement("Tree01A", -12f, 7f, 1.08f, false),
            new TreePlacement("Tree02A", -2f, 7f, 0.98f, false),
            new TreePlacement("Tree01B", -17f, 1f, 1.02f, true),
            new TreePlacement("Tree02B", -7f, 1f, 0.96f, false),
            new TreePlacement("Tree01C", -2f, 1f, 1.06f, true),
            new TreePlacement("Tree01A", -17f, -5f, 0.98f, false),
            new TreePlacement("Tree02A", -7f, -5f, 1.04f, true),
            new TreePlacement("Tree01B", -2f, -5f, 0.94f, false),
            new TreePlacement("Tree02B", -12f, -13f, 1.02f, true),
            new TreePlacement("Tree01C", -7f, -13f, 1.08f, false),
            new TreePlacement("Tree01A", -9f, 3f, 0.96f, true),
            new TreePlacement("Tree02A", -9f, -9f, 1.03f, false),
            new TreePlacement("Tree01B", -14f, -9f, 0.95f, true),

            new TreePlacement("TreeMarsh01", 2f, 13f, 1.05f, false),
            new TreePlacement("TreeMarsh02", 7f, 13f, 0.97f, true),
            new TreePlacement("TreeMarsh03", 13f, 13f, 1.06f, false),
            new TreePlacement("TreeMarsh04", 21f, 13f, 0.98f, true),
            new TreePlacement("TreeMarsh01", 2f, 8f, 0.94f, true),
            new TreePlacement("TreeMarsh03", 7f, 8f, 1.03f, false),
            new TreePlacement("TreeMarsh01", 2f, 3f, 1.07f, false),
            new TreePlacement("TreeMarsh02", 2f, -2f, 0.96f, true),
            new TreePlacement("TreeMarsh03", 13f, -2f, 1.04f, false),
            new TreePlacement("TreeMarsh04", 16f, -2f, 0.95f, true),
            new TreePlacement("TreeMarsh01", 21f, -2f, 1.02f, false),
            new TreePlacement("TreeMarsh03", 2f, -13f, 0.97f, true),
            new TreePlacement("TreeMarsh01", 13f, -13f, 1.06f, false),
            new TreePlacement("TreeMarsh02", 16f, -13f, 0.94f, true),
            new TreePlacement("TreeMarsh03", 21f, -9f, 1.03f, false),
            new TreePlacement("TreeMarsh04", 1f, 5f, 0.96f, true),
            new TreePlacement("TreeMarsh01", 1f, -7f, 1.05f, false),
        };

        // 装饰物（不参与阻挡）。贴近墙脚/树脚摆放，避免挡住主通路与交互点。
        private static readonly PropPlacement[] Props =
        {
            new PropPlacement("RockOutcrop_04", -22.5f, -14.5f, 0.92f, false),
            new PropPlacement("RockOutcrop_03", 9.5f, 13.4f, 1.02f, false),
            new PropPlacement("RockOutcrop_04", 22.4f, 11.8f, 0.82f, true),
            new PropPlacement("RockOutcrop_01", -22.4f, 12.6f, 1.00f, false),
            new PropPlacement("RockOutcrop_01", -5.8f, -14.6f, 0.88f, true),
            new PropPlacement("RockOutcrop_01", 22.4f, -2.5f, 0.94f, true),
            new PropPlacement("RockOutcrop_02", -22.4f, -7.6f, 1.05f, false),
            new PropPlacement("RockOutcrop_02", 22.4f, 4.8f, 0.90f, true),
            new PropPlacement("RockOutcrop_03", -10.6f, -14.8f, 0.86f, true),
            new PropPlacement("SmallRock_01", -16.5f, 10.2f, 1.00f, false),
            new PropPlacement("SmallRock_01", -10.5f, -10.8f, 0.92f, true),
            new PropPlacement("SmallRock_02", 10.8f, -14.4f, 0.96f, false),
            new PropPlacement("SmallRock_02", 19.5f, 12.2f, 1.00f, true),
            new PropPlacement("SmallRock_01", 12.4f, 11.6f, 0.88f, false),

            new PropPlacement("BloodCoral_01", 10.4f, -3.6f, 1.02f, false),
            new PropPlacement("BloodCoral_02", 16.8f, -5.8f, 0.98f, true),
            new PropPlacement("BloodCoral_03", 8.6f, 12.4f, 0.94f, false),
            new PropPlacement("BloodCoral_04", 16.6f, 11.4f, 1.00f, true),
            new PropPlacement("BloodCoral_01", 3.6f, -9.4f, 0.96f, false),
            new PropPlacement("BloodCoral_02", 20.8f, 1.2f, 1.04f, true),
            new PropPlacement("BloodCoral_03", 14.9f, 13.0f, 0.90f, false),

            new PropPlacement("MarshPlant_01", -21.4f, 3.6f, 1.00f, false),
            new PropPlacement("MarshPlant_02", -13.2f, 11.2f, 0.96f, true),
            new PropPlacement("MarshPlant_03", -6.4f, 9.8f, 1.04f, false),
            new PropPlacement("MarshPlant_04", -19.0f, -7.0f, 0.92f, true),
            new PropPlacement("MarshPlant_05", -15.4f, -11.6f, 1.00f, false),
            new PropPlacement("MarshPlant_06", -2.2f, -10.2f, 0.96f, false),
            new PropPlacement("MarshPlant_07", -9.4f, 9.2f, 1.02f, true),
            new PropPlacement("MarshPlant_01", 3.2f, 6.2f, 0.94f, false),
            new PropPlacement("MarshPlant_02", 11.8f, -9.2f, 1.05f, true),
            new PropPlacement("MarshPlant_03", 19.8f, -6.2f, 0.96f, false),
            new PropPlacement("MarshPlant_04", 6.4f, 12.2f, 1.00f, true),
            new PropPlacement("MarshPlant_05", 21.8f, -10.4f, 0.92f, false),
            new PropPlacement("MarshPlant_06", 17.4f, -14.2f, 1.03f, true),
        };

        private static readonly string[] DecorTileNames =
        {
            "Decor_Grass_01", "Decor_Grass_02", "Decor_Grass_03",
            "Decor_Grass_04", "Decor_Grass_05", "Decor_Grass_06",
            "Decor_Flower_01", "Decor_Flower_02", "Decor_Mushroom_01",
            "Decor_Rock_01", "Decor_Coral_01",
        };

        [MenuItem("Rouge/Marshland/① 构建 Marshland 美术与地图资产")]
        public static void BuildAll()
        {
            try { File.WriteAllText(LogPath, ""); } catch { }

            Log("BuildAll 开始");
            EnsureFolders();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ConfigureAllImporters();
            CreateTileAssets();
            CreateTreeAssets();
            CreatePropPrefabs();
            CreateLayoutAsset();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Log("BuildAll 完成：树木 " + Trees.Length + " 株，装饰 " + Props.Length + " 个，瓦片 " + DecorTileNames.Length + " 种地面装饰");
            T5Util.Log("Marshland 美术与布局资产构建完成");
        }

        public static MapPropLayoutSO LoadLayout()
        {
            return AssetDatabase.LoadAssetAtPath<MapPropLayoutSO>(LayoutPath);
        }

        public static MarshlandTileSetSO LoadTileSet()
        {
            return AssetDatabase.LoadAssetAtPath<MarshlandTileSetSO>(TileSetPath);
        }

        private static void EnsureFolders()
        {
            T5Util.EnsureFolder(ArtRoot);
            T5Util.EnsureFolder(TileAssetRoot);
            T5Util.EnsureFolder("Assets/ScriptableObjects/Map");
            T5Util.EnsureFolder(TreePrefabRoot);
            T5Util.EnsureFolder(PropPrefabRoot);
            T5Util.EnsureFolder(AnimRoot);
        }

        // ───────────────────────────── 导入设置 ─────────────────────────────

        private static void ConfigureAllImporters()
        {
            string[] tilePaths = Directory.GetFiles(TileSourceRoot, "*.png").OrderBy(p => p).ToArray();
            for (int i = 0; i < tilePaths.Length; i++)
            {
                ConfigureSingleSprite(ToAssetPath(tilePaths[i]), new Vector2(0.5f, 0.5f), FilterMode.Point);
            }

            string[] propPaths = Directory.GetFiles(PropSourceRoot, "*.png").OrderBy(p => p).ToArray();
            for (int i = 0; i < propPaths.Length; i++)
            {
                ConfigureSingleSprite(ToAssetPath(propPaths[i]), new Vector2(0.5f, 0f), FilterMode.Point);
            }

            ConfigureSingleSprite(BackgroundSourcePath, new Vector2(0.5f, 0.5f), FilterMode.Bilinear);

            for (int i = 0; i < TreeDefs.Length; i++)
            {
                TreeDef def = TreeDefs[i];
                ConfigureTreeSheet(TreeSourceRoot + "/" + def.name + ".png", def);
            }

            Log("TextureImporter 配置完成：Tiles=" + tilePaths.Length + " Props=" + propPaths.Length + " Trees=" + TreeDefs.Length);
        }

        private static string ToAssetPath(string fullOrRelative)
        {
            string normalized = fullOrRelative.Replace('\\', '/');
            int index = normalized.IndexOf("Assets/", StringComparison.Ordinal);
            return index >= 0 ? normalized.Substring(index) : normalized;
        }

        private static TextureImporter GetImporter(string assetPath)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            }

            return importer;
        }

        private static void ApplyCommon(TextureImporter importer, FilterMode filter)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.filterMode = filter;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.isReadable = false;
        }

        private static void ApplyPivotAndMesh(TextureImporter importer, Vector2 pivot)
        {
            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteExtrude = 0;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = pivot;
            importer.SetTextureSettings(settings);
        }

        private static void ApplyFullRectMesh(TextureImporter importer)
        {
            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteExtrude = 0;
            importer.SetTextureSettings(settings);
        }

        private static void ConfigureSingleSprite(string assetPath, Vector2 pivot, FilterMode filter)
        {
            TextureImporter importer = GetImporter(assetPath);
            if (importer == null)
            {
                Log("ERROR 无法读取 TextureImporter: " + assetPath);
                return;
            }

            ApplyCommon(importer, filter);
            importer.spriteImportMode = SpriteImportMode.Single;
            ApplyPivotAndMesh(importer, pivot);
            importer.SaveAndReimport();
        }

        private static void ConfigureTreeSheet(string assetPath, TreeDef def)
        {
            TextureImporter importer = GetImporter(assetPath);
            if (importer == null)
            {
                Log("ERROR 无法读取树的 TextureImporter: " + assetPath);
                return;
            }

            ApplyCommon(importer, FilterMode.Point);
            // task-113：树木按树种单独归一化 PPU，覆盖 ApplyCommon 的 32。
            importer.spritePixelsPerUnit = TreePixelsPerUnit(def);
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.SaveAndReimport();

            // SaveAndReimport 会让旧 importer 实例失效；必须重新获取，否则后续 spritesheet 写入会丢失。
            importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                Log("ERROR 重新获取树的 TextureImporter 失败: " + assetPath);
                return;
            }


            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (texture == null)
            {
                Log("ERROR 无法读取树图集: " + assetPath);
                return;
            }

            int atlasWidth = texture.width;
            int atlasHeight = texture.height;
            int columns = Mathf.Max(1, atlasWidth / def.frameWidth);
            int rows = Mathf.Max(1, atlasHeight / def.frameHeight);

            List<SpriteMetaData> metas = new List<SpriteMetaData>();
            for (int row = 0; row < rows && metas.Count < TreeFrameCount; row++)
            {
                for (int column = 0; column < columns && metas.Count < TreeFrameCount; column++)
                {
                    metas.Add(new SpriteMetaData
                    {
                        name = def.name + "_" + metas.Count.ToString("00"),
                        rect = new Rect(column * def.frameWidth, atlasHeight - (row + 1) * def.frameHeight, def.frameWidth, def.frameHeight),
                        alignment = (int)SpriteAlignment.BottomCenter,
                        pivot = new Vector2(0.5f, 0f),
                        border = Vector4.zero,
                    });
                }
            }

            if (!ApplySpriteSheetSerialized(importer, metas))
            {
                Log("ERROR 树切片序列化失败: " + def.name);
                return;
            }

            importer.SaveAndReimport();
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            TextureImporter reloaded = AssetImporter.GetAtPath(assetPath) as TextureImporter;
#pragma warning disable 0618
            SpriteMetaData[] verifyAfter = reloaded != null ? reloaded.spritesheet : null;
#pragma warning restore 0618
            Log("树切片落盘校验：" + def.name + " count=" + (verifyAfter != null ? verifyAfter.Length : -1) + " mode=" + (reloaded != null ? reloaded.spriteImportMode.ToString() : "null"));
            Log("树图集切片完成：" + def.name + " " + metas.Count + " 帧 " + def.frameWidth + "×" + def.frameHeight + " pivot=Bottom");
        }

        private static bool ApplySpriteSheetSerialized(TextureImporter importer, List<SpriteMetaData> metas)
        {
            try
            {
                SerializedObject so = new SerializedObject(importer);
                so.Update();
                SerializedProperty sheet = so.FindProperty("m_SpriteSheet");
                if (sheet == null)
                {
                    sheet = so.FindProperty("spriteSheet");
                }

                SerializedProperty sprites = sheet != null ? sheet.FindPropertyRelative("m_Sprites") : null;
                if (sprites == null && sheet != null)
                {
                    sprites = sheet.FindPropertyRelative("sprites");
                }

                if (sprites == null)
                {
                    if (!_dumpedImporterProperties)
                    {
                        _dumpedImporterProperties = true;
                        SerializedProperty iterator = so.GetIterator();
                        int guard = 0;
                        while (iterator.NextVisible(true) && guard++ < 400)
                        {
                            if (iterator.propertyPath.IndexOf("Sprite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                iterator.propertyPath.IndexOf("Sheet", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                Log("IMPORTER PROP " + iterator.propertyPath + " type=" + iterator.propertyType);
                            }
                        }
                    }

                    Log("ERROR SerializedObject 未找到 m_SpriteSheet.sprites");
                    return false;
                }

                sprites.arraySize = metas.Count;
                if (!_dumpedSpriteElement && metas.Count > 0)
                {
                    _dumpedSpriteElement = true;
                    SerializedProperty probe = sprites.GetArrayElementAtIndex(0);
                    SerializedProperty iterator = probe.Copy();
                    int guard = 0;
                    while (iterator.Next(true) && guard++ < 80)
                    {
                        Log("SPRITE ELEM PROP " + iterator.propertyPath + " type=" + iterator.propertyType);
                    }
                }

                for (int i = 0; i < metas.Count; i++)
                {
                    SpriteMetaData meta = metas[i];
                    SerializedProperty element = sprites.GetArrayElementAtIndex(i);
                    SetString(element, "m_Name", meta.name);
                    SetRect(element, "m_Rect", meta.rect);
                    SetVector2(element, "m_Pivot", new Vector2(0.5f, 0f));
                    SetVector4(element, "m_Border", Vector4.zero);
                    SerializedProperty alignment = element.FindPropertyRelative("m_Alignment");
                    if (alignment != null)
                    {
                        alignment.intValue = (int)SpriteAlignment.Custom;
                    }

                    SerializedProperty internalId = element.FindPropertyRelative("m_InternalID");
                    if (internalId != null && internalId.intValue == 0)
                    {
                        internalId.intValue = i + 1;
                    }

                    SerializedProperty spriteId = element.FindPropertyRelative("m_SpriteID");
                    if (spriteId != null)
                    {
                        // task-113：之前只在 spriteID 为空时才生成，而 Unity 会给空值填同一个默认 GUID，
                        // 导致 10 帧的 internalID 全部相同（Console 报 “Importer generated inconsistent result”，
                        // 且 Prefab 的 m_Sprite 无法区分帧）。这里按“图集路径 + 帧名”生成确定性唯一 ID。
                        spriteId.stringValue = DeterministicSpriteId(importer.assetPath, meta.name);
                    }
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                return true;
            }
            catch (Exception exception)
            {
                Log("ERROR ApplySpriteSheetSerialized: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 生成确定性的 spriteID（32 位十六进制 GUID 文本）：同一图集 + 帧名永远得到同一 ID，
        /// 不同帧得到不同 ID。Unity 会据此为每帧派生唯一的 internalID / fileID。
        /// </summary>
        private static string DeterministicSpriteId(string assetPath, string spriteName)
        {
            string key = "RougeSprite|" + assetPath + "|" + spriteName;
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] hash = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key));
                System.Text.StringBuilder builder = new System.Text.StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static void SetString(SerializedProperty element, string name, string value)
        {
            SerializedProperty property = element.FindPropertyRelative(name);
            if (property != null)
            {
                property.stringValue = value;
            }
        }

        private static void SetRect(SerializedProperty element, string name, Rect value)
        {
            SerializedProperty property = element.FindPropertyRelative(name);
            if (property == null)
            {
                return;
            }

            if (property.propertyType == SerializedPropertyType.Rect)
            {
                property.rectValue = value;
                return;
            }

            SerializedProperty x = property.FindPropertyRelative("x");
            SerializedProperty y = property.FindPropertyRelative("y");
            SerializedProperty width = property.FindPropertyRelative("width");
            SerializedProperty height = property.FindPropertyRelative("height");
            if (x != null) x.floatValue = value.x;
            if (y != null) y.floatValue = value.y;
            if (width != null) width.floatValue = value.width;
            if (height != null) height.floatValue = value.height;
        }

        private static void SetVector2(SerializedProperty element, string name, Vector2 value)
        {
            SerializedProperty property = element.FindPropertyRelative(name);
            if (property == null)
            {
                return;
            }

            if (property.propertyType == SerializedPropertyType.Vector2)
            {
                property.vector2Value = value;
                return;
            }

            SerializedProperty x = property.FindPropertyRelative("x");
            SerializedProperty y = property.FindPropertyRelative("y");
            if (x != null) x.floatValue = value.x;
            if (y != null) y.floatValue = value.y;
        }

        private static void SetVector4(SerializedProperty element, string name, Vector4 value)
        {
            SerializedProperty property = element.FindPropertyRelative(name);
            if (property == null)
            {
                return;
            }

            if (property.propertyType == SerializedPropertyType.Vector4)
            {
                property.vector4Value = value;
                return;
            }

            SerializedProperty x = property.FindPropertyRelative("x");
            SerializedProperty y = property.FindPropertyRelative("y");
            SerializedProperty z = property.FindPropertyRelative("z");
            SerializedProperty w = property.FindPropertyRelative("w");
            if (x != null) x.floatValue = value.x;
            if (y != null) y.floatValue = value.y;
            if (z != null) z.floatValue = value.z;
            if (w != null) w.floatValue = value.w;
        }

        // ───────────────────────────── 瓦片资产 ─────────────────────────────

        private static void CreateTileAssets()
        {
            CreateTileSeries("GroundSafe", 6, Tile.ColliderType.None);
            CreateTileSeries("GroundPolluted", 6, Tile.ColliderType.None);
            CreateTileSeries("GroundMud", 3, Tile.ColliderType.None);
            CreateTileSeries("Path_Moss", 4, Tile.ColliderType.None);
            CreateTileSeries("Wall_Stone", 4, Tile.ColliderType.Sprite);
            CreateTileSeries("Wall_Brick", 2, Tile.ColliderType.Sprite);
            for (int i = 0; i < DecorTileNames.Length; i++)
            {
                CreateTileAsset(DecorTileNames[i], Tile.ColliderType.None);
            }

            MarshlandTileSetSO set = AssetDatabase.LoadAssetAtPath<MarshlandTileSetSO>(TileSetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<MarshlandTileSetSO>();
                AssetDatabase.CreateAsset(set, TileSetPath);
            }

            set.safeGround = LoadTileSeries("GroundSafe", 6);
            set.pollutedGround = LoadTileSeries("GroundPolluted", 6);
            set.mudGround = LoadTileSeries("GroundMud", 3);
            set.pathMoss = LoadTileSeries("Path_Moss", 4);
            set.wallStone = LoadTileSeries("Wall_Stone", 4);
            set.wallBrick = LoadTileSeries("Wall_Brick", 2);
            set.decor = LoadTileSeries(DecorTileNames);
            EditorUtility.SetDirty(set);
            Log("瓦片资产完成：safe=" + set.safeGround.Length + " polluted=" + set.pollutedGround.Length + " wall=" + set.wallStone.Length + " decor=" + set.decor.Length);
        }

        private static void CreateTileSeries(string prefix, int count, Tile.ColliderType collider)
        {
            for (int i = 1; i <= count; i++)
            {
                CreateTileAsset(prefix + "_" + i.ToString("00"), collider);
            }
        }

        private static void CreateTileAsset(string sourceName, Tile.ColliderType collider)
        {
            string spritePath = TileSourceRoot + "/" + sourceName + ".png";
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            if (sprite == null)
            {
                Log("ERROR 瓦片 Sprite 缺失: " + spritePath);
                return;
            }

            string assetPath = TileAssetRoot + "/Tile_" + sourceName + ".asset";
            Tile tile = AssetDatabase.LoadAssetAtPath<Tile>(assetPath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, assetPath);
            }

            tile.sprite = sprite;
            tile.color = Color.white;
            tile.colliderType = collider;
            tile.flags = TileFlags.None;
            EditorUtility.SetDirty(tile);
        }

        private static TileBase[] LoadTileSeries(string prefix, int count)
        {
            TileBase[] result = new TileBase[count];
            for (int i = 0; i < count; i++)
            {
                string assetPath = TileAssetRoot + "/Tile_" + prefix + "_" + (i + 1).ToString("00") + ".asset";
                result[i] = AssetDatabase.LoadAssetAtPath<TileBase>(assetPath);
            }

            return result;
        }

        private static TileBase[] LoadTileSeries(string[] names)
        {
            TileBase[] result = new TileBase[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                result[i] = AssetDatabase.LoadAssetAtPath<TileBase>(TileAssetRoot + "/Tile_" + names[i] + ".asset");
            }

            return result;
        }

        // ───────────────────────────── 树 / 动画 / Prefab ─────────────────────────────

        private static void CreateTreeAssets()
        {
            for (int i = 0; i < TreeDefs.Length; i++)
            {
                TreeDef def = TreeDefs[i];
                string spritePath = TreeSourceRoot + "/" + def.name + ".png";
                List<Sprite> frames = AssetDatabase.LoadAllAssetsAtPath(spritePath)
                    .OfType<Sprite>()
                    .OrderBy(s => s.name, StringComparer.Ordinal)
                    .ToList();
                if (frames.Count < TreeFrameCount)
                {
                    Log("ERROR " + def.name + " 只有 " + frames.Count + " 帧，期望 " + TreeFrameCount);
                    continue;
                }

                // task-113：图集只有第 0 帧有像素，逐帧动画会让树 11/12 时间隐形。
                // 彻底删除旧的 10 帧 Sway Clip/Controller，树木只保留静态主帧 + TreeSway 根节点摇摆。
                string clipPath = AnimRoot + "/" + def.name + "_Sway.anim";
                string controllerPath = AnimRoot + "/" + def.name + "_Sway.controller";
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
                {
                    AssetDatabase.DeleteAsset(clipPath);
                }

                if (AssetDatabase.LoadMainAssetAtPath(controllerPath) != null)
                {
                    AssetDatabase.DeleteAsset(controllerPath);
                }

                CreateTreePrefab(def, frames[0]);
            }
        }

        private static void CreateTreePrefab(TreeDef def, Sprite firstFrame)
        {
            GameObject root = new GameObject(def.name);
            root.layer = 0;

            SpriteRenderer renderer = root.AddComponent<SpriteRenderer>();
            renderer.sprite = firstFrame;
            renderer.sortingLayerName = "Entities";
            renderer.sortingOrder = 0;
            renderer.flipX = false;

            // task-113：不再挂 Animator（旧 10 帧 Clip 已删除），改为 TreeSway 对根节点做 ±1.2° 正弦摇摆。
            // Sprite 永远是第 0 帧，不会出现换帧隐形。
            root.AddComponent<TreeSway>();

            YSort ySort = root.AddComponent<YSort>();
            SerializedObject so = new SerializedObject(ySort);
            SerializedProperty units = so.FindProperty("unitsToOrder");
            if (units != null)
            {
                units.floatValue = 100f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                Log("ERROR YSort.unitsToOrder 字段缺失");
            }

            GameObject baseObject = new GameObject("树干底座");
            baseObject.layer = 0;
            baseObject.transform.SetParent(root.transform, false);
            BoxCollider2D box = baseObject.AddComponent<BoxCollider2D>();
            // 碰撞体与视觉同比缩放（PPU 32→52 时世界尺寸 ×32/52），保持"只挡树干"。
            float colliderScale = TreeColliderScale(def);
            box.size = def.colliderSize * colliderScale;
            box.offset = def.colliderOffset * colliderScale;
            box.isTrigger = false;
            // SavePrefab 会销毁临时 GameObject，必须先把尺寸取出来再保存，否则日志访问已销毁的 BoxCollider2D 会抛
            // MissingReferenceException 并中断整轮树 Prefab 重建（task-113 现场：只有 Tree01A 被重建）。
            Vector2 worldSize = box.size;
            Vector2 worldOffset = box.offset;

            string prefabPath = TreePrefabRoot + "/" + def.name + ".prefab";
            T5Util.SavePrefab(root, prefabPath);
            Log("树 Prefab 完成：" + def.name + " ppu=" + TreePixelsPerUnit(def) + " collider=" + worldSize + " offset=" + worldOffset);
        }

        // ───────────────────────────── 装饰 Prop Prefab ─────────────────────────────

        private static void CreatePropPrefabs()
        {
            string[] propPaths = Directory.GetFiles(PropSourceRoot, "*.png").OrderBy(p => p).ToArray();
            for (int i = 0; i < propPaths.Length; i++)
            {
                string name = Path.GetFileNameWithoutExtension(propPaths[i]);
                string spritePath = ToAssetPath(propPaths[i]);
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null)
                {
                    Log("ERROR Prop Sprite 缺失: " + spritePath);
                    continue;
                }

                GameObject root = new GameObject(name);
                root.layer = 0;
                SpriteRenderer renderer = root.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingLayerName = "Entities";
                renderer.sortingOrder = 0;

                YSort ySort = root.AddComponent<YSort>();
                SerializedObject so = new SerializedObject(ySort);
                SerializedProperty units = so.FindProperty("unitsToOrder");
                if (units != null)
                {
                    units.floatValue = 100f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                string prefabPath = PropPrefabRoot + "/" + name + ".prefab";
                T5Util.SavePrefab(root, prefabPath);
            }

            Log("装饰 Prop Prefab 完成：" + propPaths.Length + " 个");
        }

        // ───────────────────────────── 数据驱动布局 ─────────────────────────────

        private static void CreateLayoutAsset()
        {
            MapPropLayoutSO layout = AssetDatabase.LoadAssetAtPath<MapPropLayoutSO>(LayoutPath);
            if (layout == null)
            {
                layout = ScriptableObject.CreateInstance<MapPropLayoutSO>();
                AssetDatabase.CreateAsset(layout, LayoutPath);
            }

            layout.trees.Clear();
            layout.props.Clear();

            for (int i = 0; i < Trees.Length; i++)
            {
                TreePlacement placement = Trees[i];
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TreePrefabRoot + "/" + placement.type + ".prefab");
                if (prefab == null)
                {
                    Log("ERROR 树 Prefab 缺失: " + placement.type);
                    continue;
                }

                layout.trees.Add(new MapPropLayoutSO.TreeEntry
                {
                    id = "树木_" + (placement.x < 0f ? "A" : "B") + "_" + (i + 1).ToString("00"),
                    prefab = prefab,
                    position = new Vector2(placement.x, placement.y),
                    region = placement.x < 0f ? MapRegion.OuterSafe : MapRegion.Polluted,
                    // task-113：实例缩放夹到 0.96~1.03，保证 35 棵树的最终高度落在 2.95~3.21（Joanna 的 2.2~2.4 倍）。
                    scale = Mathf.Clamp(placement.scale, 0.96f, 1.03f),
                    flipX = placement.flipX,
                    sortingOrderBias = 0,
                });
            }

            for (int i = 0; i < Props.Length; i++)
            {
                PropPlacement placement = Props[i];
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PropPrefabRoot + "/" + placement.type + ".prefab");
                if (prefab == null)
                {
                    Log("ERROR 装饰 Prefab 缺失: " + placement.type);
                    continue;
                }

                layout.props.Add(new MapPropLayoutSO.PropEntry
                {
                    id = "装饰_" + (placement.x < 0f ? "A" : "B") + "_" + (i + 1).ToString("00"),
                    prefab = prefab,
                    position = new Vector2(placement.x, placement.y),
                    region = placement.x < 0f ? MapRegion.OuterSafe : MapRegion.Polluted,
                    scale = placement.scale,
                    flipX = placement.flipX,
                    sortingOrderBias = 0,
                });
            }

            EditorUtility.SetDirty(layout);
            AssetDatabase.SaveAssets();
            Log("布局资产完成：" + layout.trees.Count + " 棵树 / " + layout.props.Count + " 个装饰 → " + LayoutPath);
        }

        private static void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            try { File.AppendAllText(LogPath, line + "\n"); } catch { }
            Debug.Log("[Marshland] " + message);
        }
    }
}
#endif
