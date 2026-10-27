# -*- coding: utf-8 -*-
"""生成《Rouge》腐化与理智说明文档"""
from docx import Document
from docx.shared import Pt, Cm, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_LINE_SPACING
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.section import WD_SECTION
from docx.oxml.ns import qn
from docx.oxml import OxmlElement

OUT = r"B:\Unity\Rouge-腐化与理智.docx"

FONT = "微软雅黑"
INK = RGBColor(0x1A, 0x1A, 0x1A)
ACCENT = RGBColor(0x1F, 0x3A, 0x5F)
MUTED = RGBColor(0x59, 0x59, 0x59)
RULE = "D9D9D9"
HEADFILL = "EDF1F5"

doc = Document()
sec = doc.sections[0]
sec.page_width, sec.page_height = Cm(21.0), Cm(29.7)
sec.top_margin = sec.bottom_margin = Cm(2.2)
sec.left_margin = sec.right_margin = Cm(3.17)

st = doc.styles["Normal"]
st.font.name = FONT
st.font.size = Pt(10)
st.font.color.rgb = INK
st.element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
st.paragraph_format.line_spacing = 1.35
st.paragraph_format.space_after = Pt(0)


def cjk(run, size=None, bold=None, color=None):
    run.font.name = FONT
    rPr = run._element.get_or_add_rPr()
    rf = rPr.find(qn("w:rFonts"))
    if rf is None:
        rf = OxmlElement("w:rFonts")
        rPr.insert(0, rf)
    for a in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"):
        rf.set(qn(a), FONT)
    if size is not None:
        run.font.size = Pt(size)
    if bold is not None:
        run.font.bold = bold
    if color is not None:
        run.font.color.rgb = color


def title(text):
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(2)
    cjk(p.add_run(text), size=24, bold=True, color=ACCENT)


def subtitle(text):
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(10)
    cjk(p.add_run(text), size=10, color=MUTED)


def h1(text):
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(12)
    p.paragraph_format.space_after = Pt(4)
    p.paragraph_format.keep_with_next = True
    cjk(p.add_run(text), size=15, bold=True, color=ACCENT)


def h2(text):
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(8)
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.keep_with_next = True
    cjk(p.add_run(text), size=11.5, bold=True, color=INK)


def para(text, indent_first=True):
    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(6)
    p.paragraph_format.line_spacing = 1.35
    if indent_first:
        p.paragraph_format.first_line_indent = Cm(0.74)
    cjk(p.add_run(text), size=10)


def bullet(text):
    p = doc.add_paragraph()
    p.paragraph_format.left_indent = Cm(0.9)
    p.paragraph_format.first_line_indent = Cm(-0.45)
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.line_spacing = 1.35
    cjk(p.add_run("· "), size=10, bold=True, color=ACCENT)
    # 支持 **粗体** 片段
    parts = text.split("**")
    for i, seg in enumerate(parts):
        if seg:
            cjk(p.add_run(seg), size=10, bold=(i % 2 == 1))


def quote(text):
    p = doc.add_paragraph()
    p.paragraph_format.left_indent = Cm(0.9)
    p.paragraph_format.space_before = Pt(4)
    p.paragraph_format.space_after = Pt(8)
    p.paragraph_format.line_spacing = 1.35
    pPr = p._element.get_or_add_pPr()
    bdr = OxmlElement("w:pBdr")
    left = OxmlElement("w:left")
    left.set(qn("w:val"), "single")
    left.set(qn("w:sz"), "12")
    left.set(qn("w:space"), "8")
    left.set(qn("w:color"), "1F3A5F")
    bdr.append(left)
    pPr.append(bdr)
    cjk(p.add_run(text), size=10, color=INK)


def table(cols, header, rows, widths):
    tbl = doc.add_table(rows=1, cols=cols)
    tbl.style = "Table Grid"
    tbl.alignment = WD_TABLE_ALIGNMENT.CENTER
    tbl.autofit = False
    tblPr = tbl._tbl.tblPr
    lay = OxmlElement("w:tblLayout")
    lay.set(qn("w:type"), "fixed")
    tblPr.append(lay)
    grid = tbl._tbl.find(qn("w:tblGrid"))
    for gc, w in zip(grid.findall(qn("w:gridCol")), widths):
        gc.set(qn("w:w"), str(int(w * 83.12)))

    def cell(c, text, bold=False, head=False):
        c.width = Cm(widths[0])
        p = c.paragraphs[0]
        p.paragraph_format.space_before = Pt(2)
        p.paragraph_format.space_after = Pt(2)
        p.paragraph_format.line_spacing = 1.15
        if head:
            shd = OxmlElement("w:shd")
            shd.set(qn("w:val"), "clear")
            shd.set(qn("w:fill"), HEADFILL)
            c._tc.get_or_add_tcPr().append(shd)
        cjk(p.add_run(text), size=9, bold=bold, color=INK)

    hdr = tbl.rows[0]
    for i, h in enumerate(header):
        cell(hdr.cells[i], h, bold=True, head=True)
    trPr = OxmlElement("w:trPr")
    trPr.append(OxmlElement("w:tblHeader"))
    trPr.append(OxmlElement("w:cantSplit"))
    hdr._tr.insert(0, trPr)
    for row in rows:
        tr = tbl.add_row()
        _p = OxmlElement("w:trPr")
        _p.append(OxmlElement("w:cantSplit"))
        tr._tr.insert(0, _p)
        for i, v in enumerate(row):
            cell(tr.cells[i], v, bold=(i == 0))
    # 列宽
    for row in tbl.rows:
        for i, c in enumerate(row.cells):
            c.width = Cm(widths[i])
    # 整表不跨页
    rows_list = list(tbl.rows)
    for row in rows_list[:-1]:
        for c in row.cells:
            for p in c.paragraphs:
                p.paragraph_format.keep_with_next = True
    doc.add_paragraph().paragraph_format.space_after = Pt(2)


def hr():
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(2)
    p.paragraph_format.space_after = Pt(2)
    pPr = p._element.get_or_add_pPr()
    bdr = OxmlElement("w:pBdr")
    bot = OxmlElement("w:bottom")
    bot.set(qn("w:val"), "single")
    bot.set(qn("w:sz"), "6")
    bot.set(qn("w:space"), "1")
    bot.set(qn("w:color"), RULE)
    bdr.append(bot)
    pPr.append(bdr)


# ============ 页脚页码 ============
footer_p = sec.footer.paragraphs[0]
footer_p.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = footer_p.add_run()
cjk(r, size=9, color=MUTED)
fld = OxmlElement("w:fldSimple")
fld.set(qn("w:instr"), "PAGE")
footer_p._p.append(fld)

# ============ 正文 ============
title("《Rouge》腐化与理智")
subtitle("设定与机制说明　·　2026-10-27　·　供设计文档引用")

para("这份说明讲三件事：腐化、理智，以及一个还没定下来的灵视。"
     "两者是同一个东西（污染）的两种表现，但作用方向相反：一个决定你能看见多少，一个决定你能打出多少。"
     "归零都不是真正的死亡——角色会被暂时扣住，等一次救援；真正的死亡只有血量归零那一种。")

hr()

h1("一、腐化")

h2("1.1　设定背景")
para("污染不只是危险，也是力量。战场被污染之后，众神仍在注视这里：正神赐福，邪神也赐福。"
     "邪神给得更狠、更快，代价是腐化。")
para("腐化是污染在身体里的沉积。它让你变强，也让你越来越像它们的东西。"
     "沉积到极限，你就不再属于自己了。")

h2("1.2　游戏实际内容")
table(2, ["项", "内容"], [
    ["上升来源", "接受邪神赐福、使用污染技能、击杀污染敌人、携带污染装备"],
    ["核心作用", "腐化越高，污染技能越强、赐福越猛。它是一条能量条。"],
    ["满值后果", "篡夺：本局结束，角色被邪神夺走，临时失去，可通过事件救回（软死亡）；经验与等级不清零。救回后到疗养院疗养，降低腐化"],
    ["是否跨局", "是。疗养院能降，但比理智更难清干净"],
    ["主要支出场景", "精英怪。打完精英腐化大幅上涨，换来更好的装备与经验——这是玩家主动「花腐化买战力」的主要场景"],
], widths=[18, 82])

h1("二、理智（San）")

h2("2.1　设定背景")
para("污染侵蚀的不只是身体，还有精神。清醒的人只能看见战场本来的样子：废墟、残骸、几件值钱的遗留。"
     "但污染最重的地方，只有精神被压到极限的人才看得见。")
para("所以想拿更多，就得先让自己不太清醒。代价是，压过头就回不来了。")

h2("2.2　游戏实际内容")
table(2, ["项", "内容"], [
    ["下降来源", "收集污染道具、击杀污染敌人、使用污染技能"],
    ["核心作用", "理智越低，能看见的污染区域越多。高价值容器只在低理智状态下显形。它是一张门票。"],
    ["归零后果", "疯狂：本局结束，角色临时失去，可通过事件救回（软死亡）。救回后到疗养院疗养，恢复理智"],
    ["是否跨局", "是。疗养院可清"],
    ["附带影响", "理智过低会附带负面状态（具体效果待定）"],
], widths=[18, 82])

h1("三、三种结束方式")
para("腐化和理智归零都不是「死」。它们会结束本局、把角色暂时扣住，但角色还在，只是需要一次救援。"
     "真正的死亡只有一种：血量归零。")
table(4, ["", "腐化死亡（篡夺）", "疯狂死亡（疯狂）", "真实死亡"], [
    ["触发条件", "腐化值满", "理智归零", "血量归零"],
    ["性质", "软死亡", "软死亡", "真死亡"],
    ["当场结果", "角色被邪神夺走，本局结束", "精神崩溃，本局结束", "角色死亡，本局结束"],
    ["角色状态", "临时失去，可通过事件救回", "临时失去，可通过事件救回", "永久丧失，不可挽回"],
    ["会清掉什么", "本局带出的物资；经验与等级保留", "同左", "经验、等级、腐化值、理智值全部清零"],
], widths=[14, 29, 29, 28])

para("两种软死亡的共同点：角色不是没了，是被扣住了。玩家接下来要做的不是重开一局，而是想办法把人捞回来。"
     "这条设计的意义在于——失败有代价，但代价不是「从零开始」，一次失误不会让几十局的积累全部蒸发。")
para("真死亡是唯一的硬代价。它存在的意义不是惩罚，而是让另外两种死亡有分量："
     "如果连真死亡都能挽回，腐化和理智就只是两条会自己回满的进度条。")

para("角色被扣住期间，玩家不会无事可做——可以招募新佣兵，用新佣兵继续下潜。"
     "软死亡因此不中断游戏，只是换一个人继续。")
para("被救回的角色先到疗养院疗养，降低腐化、恢复理智，疗养完成后才能重新上阵。")

h1("四、两者一起看")
table(4, ["", "理智", "腐化", "为什么这样分"], [
    ["是什么", "门票", "能量条", "一个换机会，一个换战力"],
    ["决定什么", "你能看见什么", "你能打出什么", "信息 vs 火力"],
    ["归零 / 满值", "疯狂（可救回）", "篡夺（可救回）", "两条软死亡，都不是立刻完蛋"],
    ["清理难度", "疗养院，较容易", "疗养院，较难", "腐化是主动换来的，代价要更贵"],
    ["是否跨局", "是", "是", "两者都逼玩家回据点"],
], widths=[14, 24, 24, 38])

para("设计上的关键：两者由同一批行为推动——碰污染。玩家每碰一次污染，"
     "就同时往「看得更多」和「离死更近」走了一步。")
para("这是本作和常规搜打撤最大的区别。常规作品里，资源只影响战力；"
     "这里，资源同时影响「你能看到多少内容」和「你还能活多久」。")

quote("想拿更多，就得先不太清醒；想变得更强，就得先不太像人。")

h1("五、灵视（提案，待确认）")
para("这一节是顺着克苏鲁神话的 san 体系提出来的，还没定。它若通过，第四节的对比表要改："
     "「看见多少」从理智挪到灵视，理智退成纯承受力。")

h2("5.1　它想解决什么问题")
para("现在的写法是「理智越低，能看见的污染区域越多」。问题是：玩家要主动伤害自己才能看见内容，"
     "体验上像纯惩罚——我为了拿东西，得先把自己搞残。")
para("把「看见」从理智里拆出来、交给灵视，就变成：看得多是灵视的功劳（积累下来的资产），"
     "疯是理智的代价（可以恢复的消耗）。玩家做的事没变，但感受从「我必须自残」变成「我在用承受力换知识」。")

h2("5.2　设定背景")
para("在克苏鲁神话里，看见真相的代价是失去理智。你不是「学会」了那些东西，你只是再也无法假装没看见。"
     "灵视就是「你已经看见了多少」。")

h2("5.3　游戏实际内容（提案）")
table(2, ["项", "内容（提案）"], [
    ["上升来源", "阅读禁忌文本、目睹诡异事件、进入污染深处、使用污染技能"],
    ["是否可降", "不随疗养院下降。疗养院恢复理智，但抹不掉你见过的东西"],
    ["核心作用", "灵视越高，能看见的隐藏内容越多：污染区域、隐藏容器、敌人的弱点与意图"],
    ["代价", "灵视越高，理智掉得越快（每次污染行为的理智损耗 × 系数）"],
    ["与理智的分工", "灵视是「你看见了多少」，理智是「你还扛得住多少」"],
], widths=[18, 82])

h2("5.4　需要你定的")
for t in [
    "灵视是永久积累（只升不降）、可以缓慢下降，还是每局重置",
    "灵视的收益：只给「看得见」，还是也给「用得上」",
    "灵视高是否加速理智下降。会的话形成螺旋：看得越多越容易疯",
    "灵视是否每个佣兵独立计算",
]:
    bullet(t)

h1("六、尚未确定")
for t in [
    "理智与腐化的上限、变动量、阈值，以及理智过低的具体负面状态",
    "疗养院清理的成本与效率",
    "是否需要中间档位（如理智分三档，每档解锁一层区域）",
    "腐化是否提供可见的正面收益面板（让玩家能算「再涨多少会满」）",
    "救回事件的形式与触发条件（救回之后进疗养院，这点已定）",
    "佣兵招募的成本、可持有上限、新佣兵从几级开始",
    "真死亡的重量：佣兵可替换之后，失去一个老佣兵要疼到什么程度",
]:
    bullet(t)

doc.save(OUT)
print("saved:", OUT)
print("paragraphs:", len(doc.paragraphs), "tables:", len(doc.tables))
