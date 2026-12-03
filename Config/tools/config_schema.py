"""《Rouge》M6 配置表 —— Sheet / 列 / 枚举 契约（单一事实源）。

build_workbook.py（写表）与 excel_to_json.py（读表 + 校验 + 导出）
共用本模块，避免两处口径漂移。

列定义字段：
    key   —— 第 1 行英文 key（与 C# 字段名 / JSON 契约键一致）
    desc  —— 第 2 行中文说明
    type  —— 第 3 行类型记号，见下方 TYPE 语法
    width —— 可选列宽（不填则按内容自适应）
    ref   —— 当 type 为 ref:xxx 时，目标表（Sheet 名）与目标列 key
    export—— 可选；显式 False 表示该列只用于表内协作，不写入 JSON（如 14.note）

TYPE 语法：
    string | string|null | int | int|null | float | float|null | bool
    enum:<EnumName>          取值必须在 01_枚举对照 的 <EnumName> 白名单内
    vector2                  "x,y"
    modifiers                "kind|flat|percent" 多条用 ";" 分隔
    ref:<fieldName>          字符串外键，目标表 / 目标列由列的 ref 字段给出
    order                    连续序号（int），用于还原数组顺序
    raw                      原样保留（13_全局常量 的 value 列，按 valueType 解释）
"""

SHEET_SPEC = "00_填表规范"
SHEET_ENUM = "01_枚举对照"
SHEET_ITEM = "02_物品"
SHEET_SKILL = "03_技能"
SHEET_BLESSING = "04_赐福"
SHEET_AFFIX = "05_腐化词条"
SHEET_MUTATION = "06_深渊突变"
SHEET_LOOT = "07_搜刮容器"
SHEET_LOOT_DROP = "07b_掉落明细"
SHEET_HUB = "08_据点经济"
SHEET_WORKSHOP = "08b_工作台"
SHEET_INVENTORY = "09_背包配置"
SHEET_ENEMY = "10_敌人"
SHEET_TREE = "11_技能树节点"
SHEET_BLESSING_POOL = "12_赐福池"
SHEET_CONST = "13_全局常量"
SHEET_UI_TEXT = "14_UI文案"

# --------------------------------------------------------------------------- #
# 枚举白名单（01_枚举对照）—— enum_name, value, member, 中文说明, 来源
# --------------------------------------------------------------------------- #
ENUMS = [
    ("BuildStatKind", 0, "MaxHp", "生命上限", "Core/Data/BuildStatModifier.cs"),
    ("BuildStatKind", 1, "MoveSpeed", "移动速度", "Core/Data/BuildStatModifier.cs"),
    ("BuildStatKind", 2, "AttackDamage", "攻击伤害", "Core/Data/BuildStatModifier.cs"),
    ("BuildStatKind", 3, "Defense", "防御", "Core/Data/BuildStatModifier.cs"),
    ("BuildStatKind", 4, "SkillCooldown", "技能冷却", "Core/Data/BuildStatModifier.cs"),
    ("BuildStatKind", 5, "MaxSanity", "理智上限", "Core/Data/BuildStatModifier.cs"),
    ("ItemCategory", 0, "Loot", "战利品（可带出变现）", "Core/Data/ItemDefinitionSO.cs"),
    ("ItemCategory", 1, "Consumable", "消耗品", "Core/Data/ItemDefinitionSO.cs"),
    ("ItemCategory", 2, "BuildProp", "Build 占格道具", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 0, "None", "无效果", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 1, "HealHp", "回复生命", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 2, "ReduceCorruption", "降低腐化", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 3, "RestoreSanity", "回复理智", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 4, "Lockpick", "开锁", "Core/Data/ItemDefinitionSO.cs"),
    ("ConsumableEffectType", 5, "SmokeBomb", "烟雾弹", "Core/Data/ItemDefinitionSO.cs"),
    ("BlessingRarity", 0, "Common", "普通", "Core/Data/BlessingDefinitionSO.cs"),
    ("BlessingRarity", 1, "Rare", "稀有", "Core/Data/BlessingDefinitionSO.cs"),
    ("BlessingRarity", 2, "Epic", "史诗", "Core/Data/BlessingDefinitionSO.cs"),
    ("SkillHitShapeType", 0, "Sector", "扇形（按角度判定）", "Core/Data/SkillDefinitionSO.cs"),
    ("SkillHitShapeType", 1, "Box", "矩形（按 box 判定）", "Core/Data/SkillDefinitionSO.cs"),
    ("SkillTreeNodeType", 0, "Root", "职业根节点", "Core/Data/SkillTreeCatalog.cs"),
    ("SkillTreeNodeType", 1, "StatBoost", "属性强化", "Core/Data/SkillTreeCatalog.cs"),
    ("SkillTreeNodeType", 2, "SkillUnlock", "技能解锁", "Core/Data/SkillTreeCatalog.cs"),
    ("SkillTreeNodeType", 3, "Placeholder", "占位节点", "Core/Data/SkillTreeCatalog.cs"),
    ("ContainerType", 0, "Normal", "普通容器（可直接开启）", "Battle/Loot/ContainerType.cs"),
    ("ContainerType", 1, "Hidden", "隐藏容器（需理智阈值显形）", "Battle/Loot/ContainerType.cs"),
    ("ContainerType", 2, "Locked", "上锁容器（需开锁）", "Battle/Loot/ContainerType.cs"),
    ("ContainerType", 3, "GuardedLocked", "守卫上锁容器", "Battle/Loot/ContainerType.cs"),
    ("AbyssMutationKind", 0, "CooldownEcho", "冷却回响", "Core/Data/AbyssMutationSO.cs"),
    ("AbyssMutationKind", 1, "DamageStack", "伤害叠层", "Core/Data/AbyssMutationSO.cs"),
    ("AbyssMutationKind", 2, "SanityHunger", "理智饥渴", "Core/Data/AbyssMutationSO.cs"),
    ("PoolRowKind", 0, "blessing", "赐福池成员行（entryOrder + entryId）", "本表约定"),
    ("PoolRowKind", 1, "band", "赐福池理智段行（minSanity + 三档权重）", "本表约定"),
    ("ConstantType", 0, "int", "整数常量", "本表约定"),
    ("ConstantType", 1, "float", "浮点常量", "本表约定"),
    ("ConstantType", 2, "string", "字符串常量", "本表约定"),
    ("ConstantType", 3, "bool", "布尔常量", "本表约定"),
    ("UITextCategory", 0, "Label", "静态标签 / 标题", "本表约定"),
    ("UITextCategory", 1, "Button", "按钮文案", "本表约定"),
    ("UITextCategory", 2, "Format", "带占位符的格式串", "本表约定"),
    ("UITextCategory", 3, "Toast", "短时提示（Toast）", "本表约定"),
    ("UITextCategory", 4, "Error", "错误 / 阻断原因", "本表约定"),
    ("UITextCategory", 5, "Dialog", "对话框标题与正文", "本表约定"),
    ("UITextCategory", 6, "Help", "操作提示 / 帮助文本", "本表约定"),
]

# --------------------------------------------------------------------------- #
# 各 Sheet 的列定义
# --------------------------------------------------------------------------- #
COLS_ITEM = [
    dict(key="id", desc="物品唯一 ID（存档与引用用的稳定 ID）", type="string", width=22),
    dict(key="displayName", desc="显示名称", type="string", width=16),
    dict(key="category", desc="物品分类", type="enum:ItemCategory", width=14),
    dict(key="slotSize", desc="占用格数（1..3，跨格判定）", type="int", width=9),
    dict(key="maxStack", desc="单格最大堆叠数（Build 类运行期固定按 1 处理）", type="int", width=11),
    dict(key="weight", desc="单件重量（0 表示不占负重）", type="float", width=9),
    dict(key="baseValue", desc="基础价值（撤离结算 / 商店估价）", type="int", width=10),
    dict(key="description", desc="详情面板描述文本", type="string", width=44),
    dict(key="effectType", desc="消耗品效果类型（非消耗品填 None）", type="enum:ConsumableEffectType", width=20),
    dict(key="effectValue", desc="效果数值（HealHp=回血量，其它按枚举语义）", type="int", width=10),
    dict(key="buildFamily", desc="Build 家族 ID（同族各级共享；非 Build 留空）", type="string", width=18),
    dict(key="buildLevel", desc="当前等级（1 起，融合升一级）", type="int", width=9),
    dict(key="buildMaxLevel", desc="家族等级上限（满级不再参与融合）", type="int", width=11),
    dict(key="buildModifiers", desc="拾取后属性加成：kind|flat|percent，多条用 ; 分隔", type="modifiers", width=30),
    dict(key="inBuildCatalog", desc="是否登记在 BuildCatalog.builds（融合查表用）", type="bool", width=12),
    dict(key="assetPath", desc="来源资产路径（导回 Unity 的落地键）", type="string", width=56),
]

COLS_SKILL = [
    dict(key="id", desc="技能唯一 ID", type="string", width=22),
    dict(key="displayName", desc="显示名称", type="string", width=14),
    dict(key="cooldown", desc="冷却秒数", type="float", width=9),
    dict(key="clipDuration", desc="动作动画时长（秒）", type="float", width=10),
    dict(key="hitTimeRatio", desc="判定生效时刻占 clipDuration 的比例", type="float", width=11),
    dict(key="damageMultiplier", desc="伤害倍率（乘以攻击力）", type="float", width=11),
    dict(key="knockbackForce", desc="击退力度", type="float", width=10),
    dict(key="hitShape", desc="判定形状", type="enum:SkillHitShapeType", width=14),
    dict(key="hitRange", desc="判定距离（Sector 用）", type="float", width=9),
    dict(key="hitAngle", desc="判定总角度（Sector 用）", type="float", width=9),
    dict(key="hitBoxSize", desc="判定框尺寸，x,y（Box 用）", type="vector2", width=11),
    dict(key="hitOffset", desc="判定中心相对角色的前向偏移", type="float", width=9),
    dict(key="sweepDegrees", desc="挥砍视觉扫掠角度", type="float", width=10),
    dict(key="hasDash", desc="是否带位移", type="bool", width=8),
    dict(key="dashDistance", desc="位移距离", type="float", width=9),
    dict(key="dashSpeed", desc="位移速度", type="float", width=9),
    dict(key="dashStartNormalized", desc="位移起点（占 clipDuration 比例）", type="float", width=12),
    dict(key="dashEndNormalized", desc="位移终点（占 clipDuration 比例）", type="float", width=12),
    dict(key="dashUsesAimDirection", desc="位移是否朝向瞄准方向", type="bool", width=12),
    dict(key="skillTag", desc="技能标签（腐化词条匹配用）", type="string", width=11),
    dict(key="secondarySkillTag", desc="次要技能标签", type="string", width=12),
    dict(key="description", desc="描述文本", type="string", width=40),
    dict(key="corruptedDescription", desc="腐化后描述文本", type="string", width=30),
    dict(key="animatorStateName", desc="Animator 状态名", type="string", width=14),
    dict(key="healMaxHpPercent", desc="治疗量占最大生命比例（0=无治疗）", type="float", width=12),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_BLESSING = [
    dict(key="id", desc="赐福唯一 ID", type="string", width=22),
    dict(key="displayName", desc="显示名称", type="string", width=14),
    dict(key="description", desc="描述文本", type="string", width=40),
    dict(key="rarity", desc="稀有度", type="enum:BlessingRarity", width=10),
    dict(key="isEvilPantheon", desc="是否邪恶万神殿赐福", type="bool", width=12),
    dict(key="corruptionGain", desc="获得时增加的腐化值", type="int", width=11),
    dict(key="modifiers", desc="属性加成：kind|flat|percent，多条用 ; 分隔", type="modifiers", width=28),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_AFFIX = [
    dict(key="id", desc="词条唯一 ID", type="string", width=22),
    dict(key="displayName", desc="显示名称", type="string", width=12),
    dict(key="description", desc="描述文本", type="string", width=40),
    dict(key="requiredSkillTag", desc="要求的技能标签（空=通用）", type="string", width=14),
    dict(key="damageMultiplierBonus", desc="伤害倍率加成（0.5 = +50%）", type="float", width=13),
    dict(key="cooldownMultiplier", desc="冷却倍率（0.75 = 缩短 25%）", type="float", width=12),
    dict(key="hitRangeBonus", desc="判定距离加成（可负）", type="float", width=11),
    dict(key="hitAngleBonus", desc="判定角度加成（可负）", type="float", width=11),
    dict(key="corruptionCost", desc="每次施放额外腐化", type="int", width=11),
    dict(key="poolOrder", desc="在 CorruptionAffixPool.affixes 中的顺序（1 起）", type="order", width=12),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_MUTATION = [
    dict(key="id", desc="突变唯一 ID", type="string", width=22),
    dict(key="displayName", desc="显示名称", type="string", width=12),
    dict(key="description", desc="描述文本", type="string", width=46),
    dict(key="kind", desc="突变类型", type="enum:AbyssMutationKind", width=16),
    dict(key="magnitude", desc="强度（比例语义）", type="float", width=9),
    dict(key="durationSeconds", desc="持续时间（秒，0=瞬时/常驻）", type="float", width=11),
    dict(key="maxStacks", desc="最大层数", type="int", width=9),
    dict(key="windowSeconds", desc="叠层窗口（秒）", type="float", width=10),
    dict(key="corruptionPerStack", desc="每层额外腐化", type="int", width=11),
    dict(key="sanityCostPerCast", desc="每次施放理智消耗", type="int", width=11),
    dict(key="poolOrder", desc="在 AbyssMutationPool.mutations 中的顺序（1 起）", type="order", width=12),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_LOOT = [
    dict(key="id", desc="容器唯一 ID（= 资产名）", type="string", width=34),
    dict(key="containerType", desc="容器类型", type="enum:ContainerType", width=12),
    dict(key="useTypeDefaultDuration", desc="时长是否走类型默认值（TRUE 则忽略 channelDuration）", type="bool", width=14),
    dict(key="channelDuration", desc="开启所需读条时长（秒）", type="float", width=12),
    dict(key="useTypeDefaultRipple", desc="涟漪是否走类型默认值（TRUE 则忽略 rippleRadius）", type="bool", width=14),
    dict(key="rippleRadius", desc="涟漪半径", type="float", width=10),
    dict(key="rippleWhileChanneling", desc="读条期间是否持续涟漪", type="bool", width=13),
    dict(key="rippleInterval", desc="涟漪间隔（>=0.05）", type="float", width=11),
    dict(key="burstRippleRadiusMultiplier", desc="开启瞬间爆发涟漪倍率", type="float", width=14),
    dict(key="breakable", desc="是否可被击毁", type="bool", width=9),
    dict(key="breakHp", desc="可击毁血量（>=1）", type="int", width=10),
    dict(key="breakLootLossChance", desc="击毁导致掉落损失概率（0..1）", type="float", width=14),
    dict(key="minRolls", desc="最少抽取次数", type="int", width=9),
    dict(key="maxRolls", desc="最多抽取次数", type="int", width=9),
    dict(key="maxStackPerItem", desc="单格产出上限", type="int", width=11),
    dict(key="sanityRevealThreshold", desc="显形所需理智阈值（0..100）", type="float", width=14),
    dict(key="requireSanityForInteraction", desc="是否要求理智达标才能交互", type="bool", width=14),
    dict(key="interactVerb", desc="交互动词覆盖（留空=用类型默认文案）", type="string|null", width=16),
    dict(key="interactKeyLabel", desc="交互按键文案覆盖（留空=用类型默认）", type="string|null", width=16),
    dict(key="interactRange", desc="交互距离", type="float", width=10),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_LOOT_DROP = [
    dict(key="assetPath", desc="所属容器资产路径（→ 07_搜刮容器.assetPath）", type="ref:containerAssetPath",
         width=56, ref=(SHEET_LOOT, "assetPath")),
    dict(key="containerId", desc="所属容器 ID（便于阅读）", type="ref:containerId", width=34, ref=(SHEET_LOOT, "id")),
    dict(key="itemId", desc="物品 ID（→ 02_物品.id）", type="ref:itemId", width=22, ref=(SHEET_ITEM, "id")),
    dict(key="weight", desc="抽取权重（>0）", type="float", width=9),
    dict(key="minCount", desc="最少数量", type="int", width=9),
    dict(key="maxCount", desc="最多数量", type="int", width=9),
]

COLS_HUB = [
    dict(key="id", desc="经济配置唯一 ID", type="string", width=24),
    dict(key="initialSupplies", desc="初始补给", type="int", width=11),
    dict(key="sellPriceRatio", desc="出售价格倍率", type="float", width=11),
    dict(key="buyPriceRatio", desc="购买价格倍率", type="float", width=11),
    dict(key="recruitCost", desc="招募消耗", type="int", width=10),
    dict(key="sanatoriumCost", desc="疗养院消耗", type="int", width=11),
    dict(key="sanatoriumDurationRuns", desc="疗养持续局数", type="int", width=12),
    dict(key="sanatoriumSanityGain", desc="疗养每次理智回复", type="int", width=12),
    dict(key="sanatoriumCorruptionReduce", desc="疗养每次腐化降低", type="int", width=13),
    dict(key="debtRepayRatio", desc="债务偿还比例（0..1）", type="float", width=12),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_WORKSHOP = [
    dict(key="hubId", desc="所属据点经济配置（→ 08_据点经济.id）", type="ref:hubId", width=24,
         ref=(SHEET_HUB, "id")),
    dict(key="upgradeId", desc="工作台强化唯一 ID", type="string", width=20),
    dict(key="displayName", desc="显示名称", type="string", width=18),
    dict(key="description", desc="描述文本", type="string", width=44),
    dict(key="maxLevel", desc="最大等级", type="int", width=9),
    dict(key="baseCost", desc="1 级升级消耗", type="int", width=10),
    dict(key="costIncreasePerLevel", desc="每级消耗增量", type="int", width=12),
    dict(key="valuePerLevel", desc="每级数值增量", type="float", width=11),
    dict(key="isPlaceholderDisabled", desc="是否为占位（暂未开放）", type="bool", width=13),
    dict(key="disabledReason", desc="未开放提示文案（开放时留空）", type="string", width=34),
]

COLS_INVENTORY = [
    dict(key="id", desc="背包配置唯一 ID", type="string", width=24),
    dict(key="mainCapacity", desc="主背包格数", type="int", width=11),
    dict(key="safeSlotCount", desc="安全格数量（<= mainCapacity）", type="int", width=12),
    dict(key="quickSlotCount", desc="随身补给槽数量", type="int", width=12),
    dict(key="maxWeight", desc="负重上限", type="float", width=10),
    dict(key="overweightRatio", desc="超重判定比例（0..1）", type="float", width=12),
    dict(key="overweightSpeedMultiplier", desc="超重移动速度倍率", type="float", width=14),
    dict(key="assetPath", desc="来源资产路径", type="string", width=56),
]

COLS_ENEMY = [
    dict(key="enemyId", desc="敌人唯一 ID（沿用预制体名）", type="string", width=16),
    dict(key="prefabPath", desc="来源预制体路径", type="string", width=48),
    dict(key="maxHp", desc="最大生命", type="int", width=8),
    dict(key="damage", desc="单次攻击伤害", type="int", width=8),
    dict(key="moveSpeed", desc="移动速度", type="float", width=9),
    dict(key="detectRange", desc="侦测半径", type="float", width=9),
    dict(key="attackRange", desc="攻击距离", type="float", width=9),
    dict(key="attackCooldown", desc="攻击冷却", type="float", width=10),
    dict(key="attackWindup", desc="攻击前摇", type="float", width=9),
    dict(key="attackRecovery", desc="攻击后摇", type="float", width=10),
    dict(key="hurtDuration", desc="受击硬直时长", type="float", width=10),
    dict(key="patrolRadius", desc="巡逻半径", type="float", width=9),
    dict(key="idleDuration", desc="待机时长", type="float", width=9),
    dict(key="patrolDuration", desc="单次巡逻时长", type="float", width=10),
    dict(key="investigateDuration", desc="调查持续时长", type="float", width=11),
    dict(key="investigateArriveRadius", desc="调查到达判定半径", type="float", width=13),
    dict(key="investigateLookDuration", desc="调查后张望时长", type="float", width=13),
    dict(key="investigateSpeedMultiplier", desc="调查移动速度倍率", type="float", width=14),
    dict(key="leashDistance", desc="脱离追击距离", type="float", width=10),
    dict(key="pathRefreshInterval", desc="寻路刷新间隔", type="float", width=12),
    dict(key="waypointArriveRadius", desc="路点到达判定半径", type="float", width=13),
    dict(key="chaseLoseSightDelay", desc="丢失视野后继续追击延时", type="float", width=14),
    dict(key="returnHomeSpeedMultiplier", desc="回巢速度倍率", type="float", width=14),
    dict(key="returnHomeTimeout", desc="回巢超时", type="float", width=11),
    dict(key="killCorruptionDelta", desc="被击杀时给予玩家的腐化增量", type="int", width=13),
]

COLS_TREE = [
    dict(key="id", desc="节点唯一 ID（u 前缀）", type="string", width=9),
    dict(key="order", desc="在 SkillTreeCatalog.s_nodes 中的顺序（1 起）", type="order", width=8),
    dict(key="displayName", desc="节点显示名称", type="string", width=20),
    dict(key="nodeType", desc="节点类型", type="enum:SkillTreeNodeType", width=14),
    dict(key="pointCost", desc="解锁消耗技能点", type="int", width=9),
    dict(key="skillId", desc="解锁的技能 ID（无则留空）", type="ref:skillId", width=20, ref=(SHEET_SKILL, "id"),
         nullable=True),
    dict(key="skillAssetPath", desc="解锁的技能资产路径（无则留空）", type="string|null", width=56),
    dict(key="description", desc="节点描述文本", type="string", width=46),
    dict(key="referenceX", desc="参考坐标 X（美术稿 374..2965）", type="float", width=11),
    dict(key="referenceY", desc="参考坐标 Y（美术稿 524..3051，个别超出）", type="float", width=11),
    dict(key="normalizedX", desc="归一化 X（派生：max(0,(refX-374)/2591)）", type="float", width=11),
    dict(key="normalizedY", desc="归一化 Y（派生：max(0,(refY-524)/2527)）", type="float", width=11),
    dict(key="prereq1", desc="前置节点 1（无则留空）", type="ref:nodeId", width=9, ref=(SHEET_TREE, "id"),
         nullable=True),
    dict(key="prereq2", desc="前置节点 2（无则留空）", type="ref:nodeId", width=9, ref=(SHEET_TREE, "id"),
         nullable=True),
    dict(key="prereq3", desc="前置节点 3（无则留空）", type="ref:nodeId", width=9, ref=(SHEET_TREE, "id"),
         nullable=True),
    dict(key="modifiers", desc="属性加成：kind|flat|percent，多条用 ; 分隔", type="modifiers", width=26),
]

COLS_POOL = [
    dict(key="poolId", desc="池唯一 ID", type="string", width=20),
    dict(key="poolAssetPath", desc="池资产路径", type="string", width=56),
    dict(key="rowKind", desc="行类型：blessing=成员行，band=理智段行", type="enum:PoolRowKind", width=12),
    dict(key="entryOrder", desc="成员顺序（1 起，按 BlessingPool.entries 数组顺序）", type="int|null", width=10),
    dict(key="entryId", desc="赐福 ID（→ 04_赐福.id）", type="ref:blessingId", width=20,
         ref=(SHEET_BLESSING, "id"), nullable=True),
    dict(key="offerCount", desc="单次抽取数量", type="int", width=10),
    dict(key="maxOffersPerRun", desc="单局最多抽取次数", type="int", width=13),
    dict(key="minSanity", desc="理智段下限（含）", type="float|null", width=10),
    dict(key="commonWeight", desc="普通权重", type="float|null", width=10),
    dict(key="rareWeight", desc="稀有权重", type="float|null", width=10),
    dict(key="epicWeight", desc="史诗权重", type="float|null", width=10),
    dict(key="remark", desc="备注", type="string", width=24),
]

COLS_CONST = [
    dict(key="id", desc="常量唯一 ID（域.名称）", type="string", width=30),
    dict(key="value", desc="常量值（按 valueType 解析）", type="raw", width=24),
    dict(key="valueType", desc="值类型", type="enum:ConstantType", width=9),
    dict(key="unit", desc="单位（无则留空）", type="string", width=8),
    dict(key="sourceFile", desc="来源脚本（工程内相对路径，以 Assets/ 开头）", type="string", width=44),
    dict(key="sourceSymbol", desc="来源符号名", type="string", width=30),
    dict(key="sourceLine", desc="来源行号", type="int", width=9),
    dict(key="description", desc="语义说明", type="string", width=46),
]

COLS_UI_TEXT = [
    dict(key="id", desc="文案唯一 ID（全局小写点分，如 ui.hud.hp_format）", type="string", width=30),
    dict(key="text", desc="正文（支持 \\n 换行与 {0}~{3} 占位符，字面花括号写 {{ }}）", type="string", width=62),
    dict(key="params", desc="占位符个数（0..4，必须与正文 {0}..{n} 严格一致）", type="int", width=9),
    dict(key="category", desc="文案分类", type="enum:UITextCategory", width=11),
    dict(key="owner", desc="来源脚本 / 模块（nullable）", type="string|null", width=36),
    dict(key="note", desc="协作备注（不导出 JSON）", type="string|null", width=48, export=False),
    dict(key="enabled", desc="是否启用（TRUE / FALSE）", type="bool", width=9),
]

COLS_ENUM = [
    dict(key="enumName", desc="枚举类型名（与 C# 一致）", type="string", width=22),
    dict(key="value", desc="枚举整数值", type="int", width=9),
    dict(key="member", desc="枚举成员名（表内以此填写）", type="string", width=16),
    dict(key="description", desc="中文含义", type="string", width=34),
    dict(key="sourceFile", desc="来源脚本（相对 Assets/Scripts/）", type="string", width=40),
]

COLS_SPEC = [
    dict(key="item", desc="规范条目", type="string", width=26),
    dict(key="rule", desc="规则说明", type="string", width=90),
    dict(key="example", desc="示例 / 取值", type="string", width=48),
]

# sheet -> (列定义, 说明, 是否参与 JSON 导出)
SHEETS = [
    (SHEET_SPEC, COLS_SPEC, "填表规范：三行表头、类型记号、嵌套编码、空值语义、校验口径", False),
    (SHEET_ENUM, COLS_ENUM, "枚举白名单：所有 enum: 列的取值必须在此登记", True),
    (SHEET_ITEM, COLS_ITEM, "物品定义（ItemDefinitionSO）：来源 Assets/ScriptableObjects/Items 与 Builds", True),
    (SHEET_SKILL, COLS_SKILL, "技能定义（SkillDefinitionSO）：来源 Assets/ScriptableObjects/Skills", True),
    (SHEET_BLESSING, COLS_BLESSING, "赐福定义（BlessingDefinitionSO）：来源 Assets/ScriptableObjects/Blessings", True),
    (SHEET_AFFIX, COLS_AFFIX, "腐化词条（CorruptionAffixSO）：来源 Assets/ScriptableObjects/Corruption/Affixes", True),
    (SHEET_MUTATION, COLS_MUTATION, "深渊突变（AbyssMutationSO）：来源 Assets/ScriptableObjects/Corruption/Mutations", True),
    (SHEET_LOOT, COLS_LOOT, "搜刮容器（LootContainerConfigSO）：主表，掉落明细见 07b", True),
    (SHEET_LOOT_DROP, COLS_LOOT_DROP, "掉落明细（LootContainerConfigSO.dropTable）：07 的子表", True),
    (SHEET_HUB, COLS_HUB, "据点经济（HubEconomyConfigSO）：工作台强化见 08b", True),
    (SHEET_WORKSHOP, COLS_WORKSHOP, "工作台强化（WorkshopUpgradeDefinition）：08 的子表，必须 4 行", True),
    (SHEET_INVENTORY, COLS_INVENTORY, "背包配置（InventoryConfigSO）", True),
    (SHEET_ENEMY, COLS_ENEMY, "敌人数值（EnemyBrain.stats + killCorruptionDelta）：来源 Assets/Prefabs/Enemy", True),
    (SHEET_TREE, COLS_TREE, "技能树节点（SkillTreeCatalog）：来源 Assets/Scripts/Core/Data/SkillTreeCatalog.cs", True),
    (SHEET_BLESSING_POOL, COLS_POOL, "赐福池（BlessingPoolSO）：entries 顺序 + sanityBands 权重 + 抽取参数", True),
    (SHEET_CONST, COLS_CONST, "全局常量：逐条标注来源脚本与行号", True),
    (SHEET_UI_TEXT, COLS_UI_TEXT,
     "UI 文案：id 全局唯一小写点分；text 支持 \\n 与 {0}~{3}；params 与占位符严格一致；note 不导出", True),
]

SHEET_BY_NAME = {name: (cols, note, exported) for name, cols, note, exported in SHEETS}

# --------------------------------------------------------------------------- #
# JSON 导出映射：导出文件名 -> (主 Sheet, 附加 Sheet)
# --------------------------------------------------------------------------- #
EXPORTS = {
    "items.json": SHEET_ITEM,
    "skills.json": SHEET_SKILL,
    "blessings.json": SHEET_BLESSING,
    "blessing_pool.json": SHEET_BLESSING_POOL,
    "corruption_affixes.json": SHEET_AFFIX,
    "abyss_mutations.json": SHEET_MUTATION,
    "loot_containers.json": SHEET_LOOT,
    "hub_economy.json": SHEET_HUB,
    "inventory_config.json": SHEET_INVENTORY,
    "enemies.json": SHEET_ENEMY,
    "skill_tree.json": SHEET_TREE,
    "global_constants.json": SHEET_CONST,
    "ui_texts.json": SHEET_UI_TEXT,
}
