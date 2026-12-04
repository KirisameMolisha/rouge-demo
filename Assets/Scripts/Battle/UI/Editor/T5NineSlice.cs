#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Rouge.EditorTools
{
    /// <summary>
    /// T5 阶段二：为 DarkPixelRPGUI 中「会被拉伸」的框体贴图写入九宫格切片（spriteBorder）并重新导入。
    /// 只改导入设置里的九宫格与网格类型，不动像素、不动 FilterMode（保持点采样）、不动 PPU。
    /// spriteBorder 的单位是像素，顺序为 左, 下, 右, 上。
    /// </summary>
    public static class T5NineSlice
    {
        private const string UiRoot = "Assets/DarkPixelRPGUI/Artwok/UI";

        /// <summary>一条切片规则：文件名 + 左/下/右/上 边距（像素）。</summary>
        private struct Slice
        {
            public readonly string File;
            public readonly int Left;
            public readonly int Bottom;
            public readonly int Right;
            public readonly int Top;

            public Slice(string file, int left, int bottom, int right, int top)
            {
                File = file;
                Left = left;
                Bottom = bottom;
                Right = right;
                Top = top;
            }
        }

        /// <summary>
        /// 切片规则表。原则：只切「四边有装饰、中间可平铺」的框体/按钮/条，
        /// 纯色填充条（Hp_red / Hp_blue 等）与整体图案（角色立绘、地图参考图）不切。
        /// </summary>
        private static readonly Slice[] Slices =
        {
            // ——— 大框体：面板底板 ———
            new Slice("Frame_square_512.png", 12, 12, 12, 12),
            new Slice("Frame_square_256.png", 10, 10, 10, 10),
            new Slice("Frame_square_256_512.png", 10, 10, 10, 10),
            new Slice("Frame_square_256_vert.png", 10, 10, 10, 10),
            new Slice("Frame_square_316.png", 12, 12, 12, 12),
            new Slice("Frame_square_768.png", 12, 12, 12, 12),
            new Slice("Frame_bg_big.png", 39, 39, 41, 63),
            new Slice("Frame_bg_big_2.png", 39, 39, 41, 63),
            new Slice("Frame_bg_big_and_title.png", 39, 39, 41, 63),

            // ——— 竖栏 / 侧边栏底板 ———
            new Slice("Inventory_bg.png", 12, 12, 12, 12),
            new Slice("BAR_Bag.png", 14, 14, 14, 14),
            new Slice("BAR_Basic.png", 14, 14, 14, 14),
            new Slice("BAR_Equipment.png", 14, 14, 14, 14),
            new Slice("Stats_bar.png", 12, 12, 12, 12),
            new Slice("Main_menu_bar.png", 14, 14, 14, 14),
            new Slice("Options_bar.png", 14, 14, 14, 14),

            // ——— 浮窗 / 提示 / 对话框 ———
            new Slice("Quest_bot_frame.png", 10, 10, 10, 10),
            new Slice("Popup_window.png", 8, 6, 8, 6),
            new Slice("Dialogue_frame.png", 10, 10, 10, 10),
            new Slice("Description_mini_bar.png", 8, 8, 8, 8),
            new Slice("Target_frame.png", 10, 8, 10, 8),

            // ——— 标题条 / 分隔 ———
            new Slice("Title_frame_0L.png", 12, 10, 12, 10),
            new Slice("Title_frame_0m.png", 12, 10, 12, 10),
            new Slice("Title_frame_m.png", 14, 12, 14, 12),
            new Slice("Stats_title.png", 4, 3, 4, 3),
            new Slice("Decor_st_hr.png", 2, 2, 2, 2),
            new Slice("Inventory_gold_frame.png", 4, 3, 4, 3),
            new Slice("Inventory_search.png", 4, 3, 4, 3),

            // ——— 血条 / 资源条外框 ———
            new Slice("Hp_frame.png", 8, 4, 8, 4),
            new Slice("Hp_frame_short.png", 8, 4, 8, 4),
            new Slice("HP_MP_little_frame.png", 4, 3, 4, 3),
            new Slice("HP_Portrait_frame.png", 8, 8, 8, 8),
            new Slice("HP_Portrait_frame_bg.png", 6, 6, 6, 6),
            new Slice("Icon_Frame.png", 8, 8, 8, 8),

            // ——— 按钮 ———
            new Slice("1_basic_button.png", 6, 6, 6, 6),
            new Slice("1_basic_button_s.png", 6, 6, 6, 6),
            new Slice("1_orange_button.png", 6, 6, 6, 6),
            new Slice("1_orange_button_s.png", 6, 6, 6, 6),
            new Slice("1_blue_button.png", 6, 6, 6, 6),
            new Slice("1_blue_button_s.png", 6, 6, 6, 6),
            new Slice("1_violet_button.png", 6, 6, 6, 6),
            new Slice("1_violet_button_s.png", 6, 6, 6, 6),
            new Slice("1_gray_button.png", 6, 6, 6, 6),
            new Slice("1_gray_button_s.png", 6, 6, 6, 6),
            new Slice("1_white_button.png", 6, 6, 6, 6),
            new Slice("1_white_button_s.png", 6, 6, 6, 6),
            new Slice("1_orange_button_xs.png", 6, 6, 6, 6),
            new Slice("special_button.png", 8, 8, 8, 8),
            new Slice("Shop_tab.png", 10, 10, 10, 10),
            new Slice("Shop_tab_picked.png", 10, 10, 10, 10),

            // ——— 技能栏 ———
            new Slice("Skill_bar_noColbs_little.png", 10, 10, 10, 10),
            new Slice("Skill_bar_tile.png", 8, 8, 8, 8),
            new Slice("Skill_paper.png", 10, 10, 10, 10),
            new Slice("Skill_paper2.png", 10, 10, 10, 10),

            // ——— 原有切片（保持，防止被默认值覆盖）———
            new Slice("Arrow_talents.png", 0, 5, 0, 4),
            new Slice("Scroll_button.png", 0, 1, 0, 1)
        };

        /// <summary>逐条应用切片规则；返回本次真正写入并重新导入的贴图数量。</summary>
        public static int ApplyAll()
        {
            int changed = 0;
            int missing = 0;

            for (int i = 0; i < Slices.Length; i++)
            {
                Slice slice = Slices[i];
                string path = UiRoot + "/" + slice.File;
                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null)
                {
                    missing++;
                    continue;
                }

                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null)
                {
                    missing++;
                    continue;
                }

                // 九宫格必须能切开：左右边距之和 < 宽，上下边距之和 < 高，否则 Unity 会忽略边框。
                int width = texture.width;
                int height = texture.height;
                if (slice.Left + slice.Right >= width || slice.Bottom + slice.Top >= height)
                {
                    T5Util.Log("9slice SKIP " + slice.File + " (" + width + "x" + height +
                               ") border " + slice.Left + "," + slice.Bottom + "," + slice.Right + "," + slice.Top +
                               " is not sliceable");
                    continue;
                }

                Vector4 target = new Vector4(slice.Left, slice.Bottom, slice.Right, slice.Top);
                bool borderDiffers = (importer.spriteBorder - target).sqrMagnitude > 0.0001f;

                TextureImporterSettings current = new TextureImporterSettings();
                importer.ReadTextureSettings(current);
                bool meshDiffers = current.spriteMeshType != SpriteMeshType.FullRect;
                if (!borderDiffers && !meshDiffers)
                {
                    continue;
                }

                // 保留点采样与 100 PPU，只把边框与网格类型改成可拉伸的正确形态。
                // 注意：spriteMeshType 只存在于 TextureImporterSettings 上（TextureImporter 没有该属性）。
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.spritePixelsPerUnit = 100f;

                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.textureType = TextureImporterType.Sprite;
                settings.spriteMode = (int)SpriteImportMode.Single;
                settings.filterMode = FilterMode.Point;
                settings.mipmapEnabled = false;
                settings.spritePixelsPerUnit = 100f;
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);

                importer.spriteBorder = target;
                importer.SaveAndReimport();

                changed++;
                T5Util.Log("9slice " + slice.File + " " + width + "x" + height +
                           " -> border(" + slice.Left + "," + slice.Bottom + "," + slice.Right + "," + slice.Top + ")");
            }

            T5Util.Log("9slice applied " + changed + " / total " + Slices.Length + " / missing " + missing);
            return changed;
        }

        /// <summary>按文件名取一张 UI 贴图的精灵（供构建器设置 Image.sprite 用）。</summary>
        public static Sprite Sprite(string fileName)
        {
            return T5Util.LoadSprite(UiRoot + "/" + fileName);
        }

        /// <summary>把一张带九宫格的贴图以 Sliced 方式贴到 Image 上（构建器统一入口）。</summary>
        public static void ApplySliced(UnityEngine.UI.Image image, string fileName)
        {
            if (image == null)
            {
                return;
            }

            Sprite sprite = Sprite(fileName);
            if (sprite == null)
            {
                return;
            }

            image.sprite = sprite;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.preserveAspect = false;
        }

        /// <summary>以 Simple 方式贴图（图标、立绘、纯色条）。</summary>
        public static void ApplySimple(UnityEngine.UI.Image image, string fileName, bool preserveAspect = false)
        {
            if (image == null)
            {
                return;
            }

            Sprite sprite = Sprite(fileName);
            if (sprite == null)
            {
                return;
            }

            image.sprite = sprite;
            image.type = UnityEngine.UI.Image.Type.Simple;
            image.preserveAspect = preserveAspect;
        }
    }
}
#endif
