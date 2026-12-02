namespace Rouge.Save
{
    /// <summary>
    /// 存档系统的全局常量（版本号、路径片段、默认值）。
    ///
    /// 版本号规则：
    ///   · 每次改变 payload 的 JSON 结构（增删字段、改字段含义）都必须 +1；
    ///   · 旧版本文件读取时走 <see cref="SaveMigration"/> 升级；
    ///   · 文件里的 schemaVersion 比当前程序高时拒绝读取（不猜、不静默丢数据）。
    /// </summary>
    public static class SaveConstants
    {
        /// <summary>存档槽数量（Demo 固定三槽）。</summary>
        public const int SlotCount = 3;

        /// <summary>
        /// 当前存档槽 payload 结构版本。
        /// v2：局内背包/容器状态 + 据点物资/仓库/佣兵/工作台；
        /// v3：佣兵 Q/E 配装、据点出战佣兵与冷启动播种标记、战前预装补给；
        /// v4：欠债从 SaveMercenary 迁至 SaveHubSnapshot.debtAmount（玩家级欠债）；
        /// v5：佣兵永久技能树解锁节点（unlockedSkillNodeIds）与击杀经验（skillKillExp）。
        /// </summary>
        public const int CurrentSlotSchemaVersion = 5;

        /// <summary>当前全局设置 payload 结构版本。</summary>
        public const int CurrentSettingsSchemaVersion = 1;

        /// <summary>persistentDataPath 下的根目录名。</summary>
        public const string SaveFolderName = "RougeSaves";

        /// <summary>槽位文件所在子目录。</summary>
        public const string SlotsFolderName = "slots";

        /// <summary>全局设置文件名。</summary>
        public const string SettingsFileName = "settings.json";

        /// <summary>槽位文件名前缀，最终形如 slot_1.json（下标从 1 开始，方便玩家看）。</summary>
        public const string SlotFilePrefix = "slot_";

        /// <summary>槽位文件扩展名。</summary>
        public const string SlotFileExtension = ".json";

        /// <summary>原子写入的临时文件后缀。</summary>
        public const string TempSuffix = ".tmp";

        /// <summary>上一次成功写入的备份后缀。</summary>
        public const string BackupSuffix = ".bak";

        /// <summary>默认主音量（0~100）。</summary>
        public const int DefaultMasterVolume = 100;

        /// <summary>默认分辨率宽。</summary>
        public const int DefaultResolutionWidth = 1920;

        /// <summary>默认分辨率高。</summary>
        public const int DefaultResolutionHeight = 1080;

        /// <summary>新建存档的默认角色名。</summary>
        public const string DefaultDisplayName = "无名冒险者";

        /// <summary>单个存档/设置文件允许的最大字节数，防止损坏文件把内存吃满。</summary>
        public const int MaxSaveFileBytes = 4 * 1024 * 1024;

        /// <summary>解析/校验失败后用于展示的错误文案长度上限。</summary>
        public const int MaxErrorMessageLength = 160;

        /// <summary>单格物品堆叠数量上限（v2 背包模型）。</summary>
        public const int MaxItemStackCount = 99;

        /// <summary>新建雇佣兵未经命名时使用的占位名（v2 佣兵名册）。</summary>
        public const string DefaultMercenaryName = "无名佣兵";

        /// <summary>冷启动播种的固定佣兵 id（跨旧档迁移与 RunSessionContext 共用）。</summary>
        public const string DefaultStarterMercenaryId = "mercenary_joanna";

        /// <summary>冷启动播种的固定佣兵显示名。</summary>
        public const string DefaultStarterMercenaryName = "乔安娜";

        /// <summary>佣兵默认 Q 技能 id（旧档缺失字段时的回退值）。</summary>
        public const string DefaultQSkillId = "skill_q_holyslash";

        /// <summary>佣兵默认 E 技能 id（旧档缺失字段时的回退值）。</summary>
        public const string DefaultESkillId = "skill_e_lightcut";

        /// <summary>各类稳定 ID（词条/物品/佣兵/强化项）的长度上限，用于清洗异常数据。</summary>
        public const int MaxIdLength = 64;
    }
}
