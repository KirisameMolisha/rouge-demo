# -*- coding: utf-8 -*-
"""生成《Rouge》游戏设计文档 GDD 草稿。"""
from docx import Document
from docx.shared import Pt, RGBColor, Cm
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.oxml.ns import qn
from docx.oxml import OxmlElement

OUT = r"B:\Unity\Rouge\docs\Rouge-GDD.docx"
FONT = "微软雅黑"

doc = Document()

for s in doc.sections:
    s.top_margin = Cm(2.54)
    s.bottom_margin = Cm(2.54)
    s.left_margin = Cm(3.17)
    s.right_margin = Cm(3.17)


def style_font(style, name, size=None, bold=None, color=None):
    style.font.name = name
    if size is not None:
        style.font.size = Pt(size)
    if bold is not None:
        style.font.bold = bold
    if color is not None:
        style.font.color.rgb = color
    rpr = style.element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.append(rfonts)
    for attr in ("w:eastAsia", "w:ascii", "w:hAnsi"):
        rfonts.set(qn(attr), name)


style_font(doc.styles["Normal"], FONT, 10.5)
doc.styles["Normal"].paragraph_format.line_spacing = 1.5
doc.styles["Normal"].paragraph_format.space_after = Pt(6)

style_font(doc.styles["Title"], FONT, 30, True, RGBColor(0x1A, 0x1A, 0x1A))
style_font(doc.styles["Heading 1"], FONT, 18, True, RGBColor(0x1A, 0x1A, 0x1A))
style_font(doc.styles["Heading 2"], FONT, 14, True, RGBColor(0x2E, 0x2E, 0x2E))
style_font(doc.styles["Heading 3"], FONT, 12, True, RGBColor(0x2E, 0x2E, 0x2E))

doc.styles["Heading 1"].paragraph_format.space_before = Pt(24)
doc.styles["Heading 1"].paragraph_format.space_after = Pt(12)
doc.styles["Heading 2"].paragraph_format.space_before = Pt(14)
doc.styles["Heading 2"].paragraph_format.space_after = Pt(6)


def cjk(run, name=FONT):
    """确保 run 同时设置中英文字体，避免缺 rFonts 节点。"""
    run.font.name = name
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.append(rfonts)
    for attr in ("w:eastAsia", "w:ascii", "w:hAnsi"):
        rfonts.set(qn(attr), name)
    return run


def add_page_number(paragraph):
    run = paragraph.add_run()
    f1 = OxmlElement("w:fldChar"); f1.set(qn("w:fldCharType"), "begin")
    it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = "PAGE"
    f2 = OxmlElement("w:fldChar"); f2.set(qn("w:fldCharType"), "end")
    run._r.append(f1); run._r.append(it); run._r.append(f2)
    run.font.size = Pt(9)
    run.font.color.rgb = RGBColor(0x88, 0x88, 0x88)


def note(text):
    """灰色斜体提示段落。"""
    p = doc.add_paragraph()
    r = p.add_run(text)
    r.italic = True
    r.font.size = Pt(9.5)
    r.font.color.rgb = RGBColor(0x8A, 0x6D, 0x3B)
    p.paragraph_format.left_indent = Cm(0.6)
    p.paragraph_format.space_before = Pt(4)
    return p


def bullet(text, bold_prefix=None):
    p = doc.add_paragraph(style="List Bullet")
    if bold_prefix:
        r = p.add_run(bold_prefix)
        r.bold = True
    p.add_run(text)
    p.paragraph_format.line_spacing = 1.4
    p.paragraph_format.space_after = Pt(3)
    return p


def body(text, bold=False):
    p = doc.add_paragraph()
    r = p.add_run(text)
    r.bold = bold
    return p


def table(headers, rows, widths=None):
    t = doc.add_table(rows=1, cols=len(headers))
    t.style = "Table Grid"
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    hdr = t.rows[0].cells
    for i, h in enumerate(headers):
        hdr[i].text = ""
        p = hdr[i].paragraphs[0]
        r = p.add_run(h)
        r.bold = True
        r.font.size = Pt(10)
    for row in rows:
        cells = t.add_row().cells
        for i, v in enumerate(row):
            cells[i].text = ""
            p = cells[i].paragraphs[0]
            r = p.add_run(v)
            r.font.size = Pt(9.5)
            p.paragraph_format.line_spacing = 1.2
    if widths:
        for row in t.rows:
            for i, w in enumerate(widths):
                row.cells[i].width = Cm(w)
    doc.add_paragraph().paragraph_format.space_after = Pt(2)
    return t


# ---------------- 封面 ----------------
for _ in range(4):
    doc.add_paragraph()

p = doc.add_paragraph()
p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = p.add_run("《Rouge》")
r.font.size = Pt(36); r.bold = True; r.font.name = FONT
cjk(p.runs[0])

p = doc.add_paragraph()
p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = p.add_run("游戏设计文档")
r.font.size = Pt(22); r.font.name = FONT
cjk(r)

doc.add_paragraph()
p = doc.add_paragraph()
p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = p.add_run("2D 顶视角 · 搜打撤 · 肉鸽")
r.font.size = Pt(12); r.font.color.rgb = RGBColor(0x77, 0x77, 0x77)
cjk(r)

for _ in range(8):
    doc.add_paragraph()

table(
    ["项目", "内容"],
    [
        ["文档版本", "v0.1（草稿）"],
        ["日期", "2026-10-24"],
        ["文档状态", "第 1 章已写，其余章节待补"],
        ["适用对象", "求职作品集 / 面试评审"],
        ["关联文档", "《Rouge》产品需求文档、项目需求表、配置表"],
    ],
    widths=[4.0, 9.0],
)

doc.add_page_break()

# ---------------- 目录 ----------------
doc.add_heading("目录", level=1)

toc = [
    ("第一部分　定义", None),
    ("1　游戏概述", "定位、设计支柱、目标玩家、参考作品、设计约束"),
    ("2　核心循环", "三层循环、单局流程、局外流程、决策点清单"),
    ("第二部分　系统", None),
    ("3　战斗系统", "战斗定位、玩家能力、敌人设计、节奏、反馈"),
    ("4　地图与探索", "地图结构、空间信息、移动与路径"),
    ("5　搜刮与背包", "物资价值、背包规则、搜刮成本、取舍设计"),
    ("6　撤离机制", "撤离点、撤离过程、压力来源"),
    ("7　死亡与风险", "死亡惩罚、风险曲线、风险管理手段"),
    ("8　肉鸽结构", "局内随机、局外成长、随机的边界"),
    ("9　据点与经营", "据点功能、经营玩法、成长曲线"),
    ("第三部分　内容", None),
    ("10　内容规划", "敌人、道具、房间、关卡"),
    ("第四部分　落地", None),
    ("11　数值框架", "数值分层、关键公式、配置表清单"),
    ("12　美术与音频方向", "视觉风格、素材缺口、音频基调"),
    ("13　版本规划", "完整产品与 Demo 对照、裁剪清单"),
    ("14　不做清单", "明确不做什么，以及为什么"),
]

for title, desc in toc:
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(2)
    p.paragraph_format.line_spacing = 1.3
    if desc is None:
        r = p.add_run(title)
        r.bold = True
        r.font.size = Pt(11)
        r.font.color.rgb = RGBColor(0x1A, 0x1A, 0x1A)
        p.paragraph_format.space_before = Pt(10)
    else:
        r = p.add_run(title)
        r.font.size = Pt(10.5)
        p.paragraph_format.left_indent = Cm(0.8)
        r2 = p.add_run("　" + desc)
        r2.font.size = Pt(9)
        r2.font.color.rgb = RGBColor(0x88, 0x88, 0x88)

note("目录为手动维护，新增章节时同步更新本节。")

doc.add_page_break()

# ---------------- 第 1 章 ----------------
doc.add_heading("第一部分　定义", level=1)
doc.add_heading("1　游戏概述", level=1)

doc.add_heading("1.1　一句话定位", level=2)
body("《Rouge》是一款 2D 顶视角的肉鸽 + 搜打撤游戏。玩家在一次次进入中构筑 build、提升战力，用更强的战力换取更深的探索与更高价值的物资；而角色永久死亡，让每一次深入都成为必须权衡的赌注。")

doc.add_heading("1.2　设计支柱", level=2)
body("《Rouge》不是纯搜打撤，而是肉鸽 + 搜打撤。三条支柱分别对应三种玩家动机：贪婪、成长渴望、死亡压力。它们互相拉扯，共同决定一局游戏的张力。")
body("支柱是取舍标准：当某个设计与支柱冲突时，删掉设计，不删支柱。")

table(
    ["支柱", "对应动机", "在系统里的体现", "对设计的要求"],
    [
        [
            "一、贪婪",
            "想要更多",
            "高价值物品的诱惑，叠加有限的背包容量",
            "物资价值密度必须分层；搜刮要有时间成本；背包扩容必须是稀缺资源。",
        ],
        [
            "二、成长渴望",
            "想要变强",
            "肉鸽 build：提升战力以探索更多区域、击杀更强敌人，换取更高价值道具",
            "战力必须能兑换成「打得更深」；区域与敌人要有难度分层；build 的获取要有门槛。",
        ],
        [
            "三、死亡压力",
            "不愿失去",
            "角色永久死亡，迫使玩家对战斗目标、收集目标、乃至肉鸽 build 做取舍",
            "死亡必须真的疼；玩家必须有回避与脱身的手段；取舍必须真实存在，不能样样都拿。",
        ],
    ],
    widths=[2.4, 2.0, 5.0, 5.2],
)

doc.add_heading("1.2.1　三支柱如何咬合", level=3)
body("三条支柱不是并列的三个功能，而是一个互相拉扯的三角：")
bullet("高价值物品是拉力，它决定玩家为什么要往深处走。", "贪婪是拉力。")
bullet("肉鸽 build 是动力，它决定玩家怎么才能走得更深。", "成长是动力。")
bullet("永久死亡是约束，它决定玩家最多能走多深。", "死亡是约束。")

body("三者形成的循环是：")
bullet("高价值物品诱发贪婪，但高价值物品集中在强敌与深处的区域。", "第一步，")
bullet("玩家为获取更多，选择提升战力、构筑 build，这是对成长的渴望。", "第二步，")
bullet("战力提升后，玩家敢往更深处走，遇到更高价值的物品与更强的敌人，循环回到第一步。", "第三步，")

body("死亡压力贯穿整个循环。它不单独构成一个环节，而是给每个环节都加上「代价」：每一次深入都是赌注，玩家必须不断做减法——不能什么区域都探索，不能什么敌人都战斗，不能什么物品都装包，甚至不能什么 build 都要。")
body("回避与战斗因此不是对立的两种玩法，而是同一个压力下的两种应对：打不过就绕，绕不过就打。")

doc.add_heading("1.3　目标玩家与游玩场景", level=2)
bullet("喜欢肉鸽构筑与高风险决策，愿意为一次深入承担失去本局全部收获的玩家。", "核心玩家：")
bullet("单人、键鼠、一次坐下来打 1–2 局，每局 15 分钟左右。", "游玩场景：")
bullet("能接受像素画风，对叙事和美术精度要求不高，更在意循环与 build 是否成立。", "接受度：")

doc.add_heading("1.4　参考作品与差异", level=2)
table(
    ["作品", "借鉴什么", "我们不同在哪"],
    [
        ["《逃离塔科夫》", "搜打撤的核心循环：进入、搜刮、撤离、损失", "改为 2D 顶视角，单局压缩到 15 分钟，惩罚强度降低"],
        ["《死亡细胞》", "局内随机关卡与动作手感", "不做横版动作，改为顶视角；加入撤离与经济循环"],
        ["《星露谷物语》", "顶视角的空间组织方式与据点经营框架", "只借用空间结构与据点形态，不做种田与社交"],
    ],
    widths=[3.6, 5.6, 6.0],
)
note("竞品选择需要你确认。若你心里有更贴近的参考，直接替换这张表。")

doc.add_heading("1.5　设计约束", level=2)
table(
    ["约束", "内容", "对设计的影响"],
    [
        ["工期", "Demo 约 7 天（2026-10-24 至 10-31）", "只做能构成完整循环的最小集合"],
        ["素材", "现有 2D 像素素材包，无四向行走序列，角色仅左右朝向", "不做需要多朝向的动画；镜头与关卡按横向移动设计"],
        ["平台", "Windows 独立运行", "不做多端适配"],
        ["人力", "1 人设计 + AI 辅助开发", "系统数量必须收敛，避免并行开发"],
    ],
    widths=[2.6, 6.4, 6.2],
)

doc.add_heading("1.6　世界观与叙事基调", level=2)

doc.add_heading("1.6.1　一句话世界", level=3)
body("一片被众神注视的深渊战场。")

doc.add_heading("1.6.2　世界", level=3)
body("这里曾是战争的现场，如今只剩下过往战争的遗留：武器、补给、遗物，以及埋在更深处的、更值钱的东西。战场被严重污染——污染附着在物品上，也长在敌人身上，还能被当作力量使用。众神仍在注视这里，他们乐于向进入者施予恩惠，也乐于看他们一步步堕落。")

doc.add_heading("1.6.3　基调", level=3)
table(
    ["关键词", "含义"],
    [
        ["被注视", "玩家始终不是最强者。众神在看着，赐福既是恩惠也是陷阱。"],
        ["污染", "一切有价值的东西都带着代价。想变强，就得离污染更近。"],
        ["遗留", "世界不讲故事，只留下痕迹。玩家从物品与场景里自己拼出发生过什么。"],
    ],
    widths=[2.6, 12.0],
)

doc.add_heading("1.6.4　设定如何支撑机制", level=3)
body("每一条设定都要能回答「它解释了哪个机制」。解释不了的设定，删掉。")
table(
    ["设定", "它解释了哪个机制"],
    [
        ["深渊战场遍布战争遗留", "物资的来源与价值分层"],
        ["战场被污染，污染既是危险也是力量", "战利品、技能、敌人共用同一套污染代价"],
        ["众神注视，正神与邪神都会赐福", "肉鸽 build 的来源；邪神赐福以腐化为代价"],
        ["精神会被侵蚀，也可以被疗养", "理智与腐化两种「另类死亡」，以及据点的疗养院"],
    ],
    widths=[6.6, 8.0],
)

doc.add_heading("1.6.5　叙事边界", level=3)
bullet("主线剧情、对话树、NPC 任务链、编年史。", "不做：")
bullet("物品描述、场景涂鸦、赐福说明文、据点 NPC 的一两句台词。", "只做：")
bullet("叙事是系统的注脚，不是系统的替代。玩家记住的是「这次我为了那件东西把自己逼疯了」，不是「第三章讲了什么」。", "原则：")

# ---------------- 其余章节占位 ----------------
doc.add_page_break()
doc.add_heading("2　核心循环", level=1)
body("本章要回答的问题：这局游戏的时间是怎么被消耗的，玩家每隔多久要做一次有代价的决定。")

doc.add_heading("2.1　三层循环", level=2)
body("循环分三层，每层的周期不同，承担的职能也不同。")
table(
    ["层级", "周期", "内容", "承担的职能"],
    [
        ["宏观循环", "一局到一局", "据点准备 → 进入战场 → 探索/战斗/收集 → 撤离或失去 → 结算 → 回据点成长", "让玩家对「下一次」产生计划"],
        ["中观循环", "一局内 3–5 次", "推进到一个新区域 → 评估 → 决定深入还是回撤", "制造反复的风险决策"],
        ["微观循环", "一局内数十次", "发现目标 → 评估威胁 → 交战或回避 → 收获或损失", "提供操作层面的张力"],
    ],
    widths=[2.2, 3.0, 5.6, 3.8],
)

doc.add_heading("2.2　一局的时间结构", level=2)
body("单局目标时长 15 分钟。时间不是均匀消耗的，而是被压缩成一个「越来越贵」的曲线：越往后，每一分钟的风险越高。")
table(
    ["阶段", "时长", "玩家在做什么", "压力来源"],
    [
        ["进入与定向", "1–2 分钟", "观察地形、确认撤离点、规划路线", "信息不足，不知道哪条路值得走"],
        ["第一层搜刮", "3–4 分钟", "清理杂兵、开容器、攒初始 build", "背包开始变满，理智开始下降"],
        ["深入", "5–6 分钟", "挑战强敌、拿高价值物资、build 成型", "死亡风险陡增，腐化开始累积"],
        ["收尾与撤离", "3–4 分钟", "决定现在走，还是再贪一轮", "时间、理智、腐化三重倒计时同时逼近"],
    ],
    widths=[2.6, 2.2, 5.4, 4.4],
)
note("阶段划分是设计目标，不是硬性脚本。实际节奏需要 Demo 跑通后用数据校准。")

doc.add_heading("2.3　局外流程", level=2)
body("据点不是菜单，是循环的另一半。玩家在这里做的每个决定，都会改变下一局的开局条件。")
table(
    ["步骤", "玩家做什么", "留下什么"],
    [
        ["整理", "清点带回的物资，决定卖、留、还是用来升级", "仓库储备与据点进度"],
        ["疗养", "清除累积的理智损失与腐化", "一个还能继续下潜的角色"],
        ["准备", "选择带进战场的消耗品与初始装备", "下一局的开局强度"],
        ["出发", "接受本局的赐福，进入战场", "本局 build 的起点"],
    ],
    widths=[2.4, 7.0, 5.2],
)

doc.add_heading("2.4　决策点清单", level=2)
body("核心循环的密度，取决于一局里有多少个「有代价的选择」。下表是全部决策点，每一条都必须能追溯到某条支柱。")
table(
    ["决策", "频率", "玩家在权衡什么", "对应支柱"],
    [
        ["这个容器要不要开", "高", "开箱的时间与声响，换里面的东西", "贪婪"],
        ["这波敌人要不要打", "高", "战力够不够，打完还剩多少", "死亡压力"],
        ["这个赐福要不要接", "中", "战力提升，换腐化累积", "成长渴望"],
        ["这个污染技能要不要用", "中", "当下解围，换理智下降", "成长渴望 / 死亡压力"],
        ["要不要再深入一层", "低", "更高价值物资，换更小的生还概率", "贪婪 / 死亡压力"],
        ["背包满了，丢哪个", "高", "价值密度与占格", "贪婪"],
        ["现在撤不撤", "低", "已到手的收益，换可能的更大收益", "三者共同"],
    ],
    widths=[3.6, 1.8, 6.0, 3.2],
)

doc.add_heading("2.5　循环的失败模式", level=2)
body("循环跑不通时，先对照下表定位问题，不要急着加内容。")
table(
    ["症状", "可能的原因", "调整方向"],
    [
        ["玩家总能满载而归", "背包太大、物资太多、风险太低", "压缩背包、提高容器守卫密度"],
        ["玩家永远不敢深入", "死亡惩罚过重、疗养成本过高", "降低恢复成本，或让深层收益更陡"],
        ["玩家不在乎 build", "战力提升不显著，或 build 拿不到", "让 build 直接决定「能不能打穿某类敌人」"],
        ["玩家不在乎物资", "经济不闭环，钱没有去处", "补齐商店与升级的消耗口"],
        ["玩家一局打很久但没决策", "路线单一，没有分支", "增加区域分叉与回撤成本"],
    ],
    widths=[4.2, 5.4, 5.0],
)

doc.add_page_break()
doc.add_heading("第二部分　系统", level=1)

doc.add_heading("3　战斗系统", level=1)

doc.add_heading("3.1　战斗的定位", level=2)
body("战斗在《Rouge》里不是目的，是过路费。玩家打怪是为了通过、为了经验、为了掉落；但每一场战斗都在消耗血量、理智与腐化余量。所以战斗系统的设计目标不是「打起来爽」，而是「打之前要算」。")
body("这不代表手感可以敷衍。Demo 必须做到打得中、打得疼、躲得开，否则玩家不会相信自己正在战斗。但系统深度优先于动作深度——我们没有时间做格挡、弹反和空中连段，也没有必要做。")

doc.add_heading("3.2　玩家的手段", level=2)
body("每一种手段都必须带代价或限制，否则玩家会找到无脑解，决策就消失了。")
table(
    ["手段", "作用", "代价或限制", "设计意图"],
    [
        ["普攻三段", "主要输出", "有前摇，可被打断；第三段后摇长", "建立基础节奏"],
        ["闪避", "拉开距离、躲关键招式", "消耗体力；无敌帧很短", "让「躲」本身有成本"],
        ["污染技能", "高爆发、控场、破防", "大幅消耗理智", "用理智换战力"],
        ["消耗品", "回血、解控、投掷", "占背包格；数量有限", "让背包选择影响战斗"],
        ["走位与地形", "绕后、卡位、拉怪", "需要空间，窄地形失效", "让顶视角的空间有价值"],
    ],
    widths=[2.6, 3.6, 4.4, 4.0],
)

doc.add_heading("3.3　战斗中的四种资源", level=2)
table(
    ["资源", "范围", "恢复方式", "见底后果"],
    [
        ["血量", "本局", "消耗品；极少的回血点", "真死亡，角色不可挽回"],
        ["体力", "单场", "停止消耗后快速回复", "无法闪避，容易被连击"],
        ["理智", "跨局", "疗养院", "疯狂，本局结束，角色可救回"],
        ["腐化", "跨局", "疗养院，且难以清干净", "篡夺，本局结束，角色可救回"],
    ],
    widths=[2.2, 2.0, 5.2, 5.2],
)
note("体力为提案项。如果 Demo 阶段手感调不顺，可以砍掉体力，改为闪避有冷却。")

doc.add_heading("3.4　敌人分层", level=2)
body("敌人不是按「强弱」分层，而是按「它逼玩家做什么决定」分层。")
table(
    ["层级", "密度", "逼玩家做的决定", "玩家应有的反应"],
    [
        ["杂兵", "高", "清不清？清多少？", "顺手清，不纠缠"],
        ["精英", "每层 1–2 个", "打不打？值不值？", "算一算战损与收益"],
        ["环境威胁", "中", "绕不绕？付多少代价绕？", "用路线换安全"],
        ["守关者", "每局 1 个", "我的 build 够不够？", "打不动就是 build 没成型"],
    ],
    widths=[2.2, 2.6, 5.2, 4.6],
)

doc.add_heading("3.5　精英怪：把风险向后平移", level=2)
body("精英怪的设计参考《杀戮尖塔》：打，当下战损大；不打，之后处处吃亏。它把风险从「现在」平移到了「之后」——不打精英怪不是安全的选择，只是把账单推迟到守关者面前再付。")
table(
    ["选择", "当下的代价", "之后的收益或代价"],
    [
        ["打", "战损大，腐化大幅累积，可能当场疯狂", "更好的装备、更多经验，守关者与撤离时有底牌"],
        ["不打", "当下安全", "战力停滞，守关者打不动，撤离时被追上——慢性死亡"],
    ],
    widths=[2.0, 6.4, 6.2],
)
body("这条设计同时解决了两个问题：它让「不能什么敌人都打」不至于退化成「所以都不打」，也让腐化值有了一个主动的、可计算的使用场景——腐化不再只是被动累积的负面条，而是玩家主动花出去买战力的货币。")

doc.add_heading("3.6　战斗节奏", level=2)
table(
    ["战斗类型", "目标时长", "节奏要点"],
    [
        ["杂兵遭遇", "5–10 秒", "快速解决，不打断探索"],
        ["精英战", "40–90 秒", "有明显阶段感，玩家需要读招"],
        ["守关者", "2–3 分钟", "检验 build，失败要能看出差在哪"],
        ["战斗之间", "≥30 秒", "留出搜刮、观察、规划的时间，形成呼吸"],
    ],
    widths=[3.0, 2.6, 9.0],
)

doc.add_heading("3.7　反馈", level=2)
body("Demo 阶段的反馈只做一件事：让玩家确信自己打中了。")
table(
    ["反馈", "做法", "优先级"],
    [
        ["命中停顿", "命中瞬间冻结 30–60 毫秒", "P0"],
        ["受击闪白", "敌人精灵短暂变白", "P0"],
        ["伤害数字", "飘字，暴击加大加色", "P0"],
        ["屏幕震动", "重击与小范围震屏", "P1"],
        ["音效", "挥砍、命中、受击各一条", "P1"],
    ],
    widths=[3.0, 7.6, 4.0],
)

doc.add_heading("3.8　不做清单", level=2)
bullet("格挡、弹反、精准闪避奖励。", "不做：")
bullet("空中连段、多武器切换、处决动画。", "不做：")
bullet("守关者多阶段变身。", "不做：")
bullet("敌人之间的仇恨联动与协同包抄。", "不做：")
body("理由：这些内容提升的是动作深度，而《Rouge》需要的是决策深度。同样的工时投在敌人分层和精英怪设计上，收益高得多。")

pending = [
    ("4　地图与探索", "空间如何组织，玩家如何在信息不完全的情况下规划路线。"),
    ("5　搜刮与背包", "什么值得拿，为什么不能全拿，搜刮的时间成本如何体现。"),
    ("6　撤离机制", "撤离点在哪、需要什么条件、为什么撤离不轻松。"),
    ("7　死亡与风险", "失败要付出什么，风险如何随深入递增，玩家有哪些对冲手段。"),
    ("8　肉鸽结构", "哪些随机、哪些固定，局内与局外如何分工。"),
    ("9　据点与经营", "局外成长如何承接局内收获，经营的长期目标是什么。"),
    ("第三部分　内容", None),
    ("10　内容规划", "需要多少敌人、道具、房间，才够撑起一局。"),
    ("第四部分　落地", None),
    ("11　数值框架", "数值分几层，关键公式是什么。具体数字只出现在配置表。"),
    ("12　美术与音频方向", "视觉风格、素材缺口、音频基调。"),
    ("13　版本规划", "完整产品与 Demo 的差异清单。"),
    ("14　不做清单", "明确不做什么，以及为什么。"),
]

for title, desc in pending:
    if desc is None:
        doc.add_heading(title, level=1)
        continue
    doc.add_heading(title, level=1)
    body("本章要回答的问题：" + desc)
    note("待写。")

# ---------------- 附录 ----------------
doc.add_page_break()
doc.add_heading("附录 A　设计决策记录", level=1)
body("只记录「改了就影响多个系统」的决策。每条决策都能在正文里找到它约束了哪些章节。")
table(
    ["编号", "决策", "依据", "日期"],
    [
        ["D001", "目标岗位：初级系统策划 / 执行策划", "投递方向决定文档深度与侧重", "2026-10-23"],
        ["D002", "项目定位：肉鸽 + 搜打撤，2D 顶视角", "用户明确：不是纯搜打撤项目", "2026-10-24"],
        ["D003", "时间盒：2026-10-24 至 2026-10-31", "8 天内交付可玩 Demo 并投递", "2026-10-23"],
        ["D004", "三条支柱：贪婪 / 成长渴望 / 死亡压力", "用户定义，分别对应拉力、动力、约束", "2026-10-24"],
        ["D005", "三种结束方式：血量归零为真死亡；理智归零为疯狂；腐化满为篡夺。后两者可救回", "让「疯」成为「死」的替代品，制造取舍", "2026-10-24"],
        ["D006", "理智与腐化均为跨局积累", "推动玩家接触疗养院与据点经营", "2026-10-24"],
        ["D007", "肉鸽 build 载体：搜刮拾取的道具 + 进入时获得的赐福", "让贪婪与成长在同一个背包空间里冲突", "2026-10-24"],
        ["D008", "世界观：众神注视的深渊战场，正神与邪神赐福，据点设疗养院", "让每条设定都能解释一个机制", "2026-10-24"],
        ["D009", "角色有跨局成长线：经验 → 等级 → 数值 → 技能。疯狂与篡夺不清零，真死亡全部清零", "让真死亡成为唯一硬代价，堵住「送死洗点」", "2026-10-24"],
        ["D010", "精英怪：打则当下战损与腐化代价高，不打则战力停滞，在守关者与撤离处慢性死亡", "参考《杀戮尖塔》，把风险向后平移；腐化从被动负担变成可主动支出的货币", "2026-10-24"],
    ],
    widths=[1.4, 5.6, 5.4, 2.2],
)

# ---------------- 页脚 ----------------
footer = doc.sections[0].footer
fp = footer.paragraphs[0]
fp.alignment = WD_ALIGN_PARAGRAPH.CENTER
add_page_number(fp)

doc.save(OUT)
print("saved:", OUT)
