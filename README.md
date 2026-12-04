# Rouge · 搜打撤 × 肉鸽构筑 Demo

一款 **2D 伪俯视角**（左右翻转 + 360° 指针攻击，无跳跃）的「搜打撤 × 肉鸽构筑」单机 Demo。
带**双轴风险系统**（腐化 ⟷ 理智）、**据点经营**与**跨场景存档**，从战斗一路串到结算、回据点、再下潜的完整闭环。

![地图总览](docs/images/map-overview.png)

## 核心玩法

| 系统 | 说明 |
|---|---|
| **战斗** | 三段连击、闪避（无敌帧）、Q/E 双技能、鼠标指向的 360° 攻击判定、受击硬直与击退 |
| **搜打撤** | 安全区 → 污染带 → 封闭检验点 → 撤离点；常规撤离 8s、快速撤离 2s、受击是否打断可配置 |
| **背负与拾取** | 主背包 11 格 + 合法口袋，总重量超 70% 降速、达 100% 禁拾；搜刮与背包双栏同构 UI |
| **构筑** | 同名同阶装备自动融合升级、赐福三选一（含全拒）、20 节点三系技能树（剑 / 光 / 盾，含平行双交点） |
| **双轴风险** | 腐化 30% / 60% / 85% / 100% 四档侵蚀与深渊突变；理智档位影响赐福品质权重 |
| **据点经营** | 仓库与商店、工作台强化、佣兵招募 / 疗养院 / 解雇 / 除名，出击前装配 Q/E 与补给 |
| **成长与存档** | 击杀经验 → 技能点；存档 v5（原子写 + 校验和 + 版本迁移），局内结算自动回写据点 |

![地图 A 区](docs/images/map-zone-a.png)

## 操作

| 操作 | 键位 |
|---|---|
| 移动 | `W` `A` `S` `D` |
| 瞄准 | 鼠标位置（A/D 优先于鼠标决定左右朝向） |
| 普通攻击 | 鼠标左键（连点接三段） |
| 闪避 | `空格` 或 `鼠标右键` |
| 奔跑 | 按住 `左 Shift` |
| 技能一 / 技能二 | `Q` / `E` |
| 交互 / 拾取 | `F` |
| 快捷使用补给 | `R` |
| 背包 | `B`（`Esc` 或右上角 × 关闭） |
| 角色 | `C` |
| 暂停 | `Esc` |

![背包与搜刮](docs/images/loot-panel.png)

## 运行

**方式一：直接玩打包版** — 到 [Releases](../../releases) 下载 `Rouge-win64.zip`，解压后运行 `Rouge.exe`。

**方式二：用 Unity 打开工程**

1. 安装 **Unity 2022.3.17f1c1**（LTS）
2. 用 Unity Hub 打开本仓库根目录
3. 打开 `Assets/Scenes/MainMenu.unity`，点 ▶

> 首次打开会重建 `Library/`，约需数分钟。

![背包面板](docs/images/inventory.png)

## 目录结构

```
Assets/
├─ Animators/            状态机（Player / 4 类敌人）
├─ Scenes/               MainMenu · Hub · battle（+ battle_test 测试场景）
├─ Scripts/
│  ├─ Battle/            玩家、敌人、战斗判定、搜刮、赐福、腐化、撤离、Run 仲裁、导航
│  ├─ Hub/               据点 UI 与数据服务（HubDataService）
│  ├─ Core/              数据 SO、输入、服务定位、UI 路由
│  ├─ Save/              原子写存档、校验和、版本迁移
│  └─ MainMenu/          开始界面、设置、存档槽
├─ Prefabs/ ScriptableObjects/ Art/ Sprites/ Audio/
├─ Tests/EditMode/       147+ 单元测试
├─ Editor/               编辑器工具与构建器
docs/                    设计定稿、需求跟踪表、版本记录
Config/                  Excel 配置表与导出的 JSON
```

## 技术要点

- **引擎**：Unity 2022.3.17f1c1，URP 2D（Cinemachine 2D + Confiner2D 相机，像素对齐 `orthographicSize = 5.625`）
- **状态机**：UnityHFSM（玩家 FSM 与 Animator 双轨同步）
- **输入**：Input System 1.7（`.inputactions` + 生成的强类型包装）
- **UI**：UGUI + TextMesh Pro（`cat SDF` 中文静态图集），MVP 分层的弹窗 / 页签 / Toast / 确认框
- **配置流水线**：Excel 单本多 Sheet → Python 导 JSON → Unity `SerializedObject` 原地写 ScriptableObject（保持 GUID 不变）
- **存档**：Newtonsoft.Json + SHA256 校验 + 临时文件原子替换 + `.bak` 自愈 + v1→v5 迁移链
- **AI 导航**：Tilemap 网格 A*（96×64，0.5 单位/格）+ 巡逻 / 追击 / 调查 / 脱战返点
- **质量保障**：5 套 PlayMode 探针（战斗 / 据点 / Phase2.3 / Phase2.4 / UI）合计 **500+ 断言**，加 EditMode 147+ 用例；每轮改动跑全量回归

![技能树](docs/images/skill-tree.png)

## 文档

| 文档 | 说明 |
|---|---|
| [Rouge-GDD-v3.1.md](docs/Rouge-GDD-v3.1.md) | 设计定稿（世界观、系统、数值口径） |
| [10-功能需求跟踪表.xlsx](docs/10-功能需求跟踪表.xlsx) | 需求跟踪与开发规划（10 个 Sheet） |
| [Rouge-版本记录.md](docs/Rouge-版本记录.md) | 版本演进记录 |

> `docs/` 是发布快照；本地更新后可用 `docs/sync-docs.ps1` 同步。

## 已知限制

这是**可玩 Demo**，不是完整产品：

- 无音频（音效与音乐在正式版补齐）
- 美术为第三方免费素材拼装，地图瓦片仅铺了 Marshland 一套
- 键位固定，设置页只读展示，不做重绑
- 背包扩容 / 随身槽扩容在工作台为占位项（置灰）
- 敌人 AI 为简化版（巡逻 / 追击 / 调查），无复杂战术协同

## 版权

代码为本项目原创，可作学习参考。`Assets/` 下的第三方美术、字体与音频素材版权归各自作者所有（见对应目录的 `LICENSE` / `Read Me` 文件），**请勿直接商用**。
