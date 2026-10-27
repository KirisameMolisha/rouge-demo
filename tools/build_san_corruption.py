# -*- coding: utf-8 -*-
"""生成《Rouge》腐化与理智说明文档"""
from docx import Document
from docx.shared import Pt, Cm, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_LINE_SPACING
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.section import WD_SECTION
from docx.oxml.ns import qn
from docx.oxml import OxmlElement

import sys
OUT = sys.argv[1] if len(sys.argv) > 1 else r"B:\Unity\Rouge-腐化与理智.docx"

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
    p.paragraph_format.space_before = Pt(8)
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.keep_with_next = True
    cjk(p.add_run(text), size=15, bold=True, color=ACCENT)


def h2(text):
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(2)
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

para("本文说明腐化、理智、灵视三项设定的内容，以及它们在游戏中的具体作用。"
     "腐化与理智是跨局累积的负面数值；灵视是跨局累积的信息能力，目前为提案，尚未确定。"
     "三项数值的变动来源部分重叠，作用不同。")

hr()

h1("一、腐化")

h2("1.1　设定")
para("战场受到污染。污染会侵蚀进入者的身体，外在表现为肉体畸变。腐化值是肉体畸变程度的量化。")
para("众神中，正神与邪神都会向进入者赐福。邪神赐福的效果更强，代价是腐化值上升。"
     "腐化值累积到上限时，角色被邪神夺走。")

h2("1.2　机制")
table(2, ["项", "内容"], [
    ["数值变化", "接受邪神赐福、使用污染技能、击杀污染敌人、携带污染装备时上升"],
    ["对战斗的影响", "腐化值越高，污染类技能的伤害越高，邪神赐福的效果越强"],
    ["达到上限", "角色被邪神夺走，本局结束。角色暂时无法使用，可通过救援事件救回"],
    ["跨局", "是。疗养院可降低腐化值，降低幅度小于理智"],
    ["主要上升场景", "精英战。击杀精英敌人后腐化值大幅上升，同时获得更好的装备与更多经验"],
], widths=[18, 82])

h1("二、理智")

h2("2.1　设定")
para("污染同样侵蚀精神。理智值是精神抵抗污染的能力，量化角色当前的精神状态。"
     "理智值降到零时，角色精神崩溃，进入疯狂状态。")

h2("2.2　机制")
table(2, ["项", "内容"], [
    ["数值变化", "收集污染道具、击杀污染敌人、使用污染技能时下降"],
    ["对战斗的影响", "理智值过低时附带负面状态，具体效果未定"],
    ["降到零", "角色精神崩溃，本局结束。角色暂时无法使用，可通过救援事件救回"],
    ["跨局", "是。疗养院可恢复理智，恢复幅度大于腐化"],
    ["附加作用", "当前设定中，理智值越低，可发现的污染区域越多。灵视提案通过后，此项移至灵视"],
], widths=[18, 82])

h1("三、软死亡与真死亡")
para("腐化值达到上限、理智值降到零，都不会使角色永久失去。这两种结果称为软死亡：本局结束，角色暂时无法使用。"
     "血量降到零称为真死亡，角色永久失去。")

table(4, ["", "腐化死亡（篡夺）", "疯狂死亡（疯狂）", "真死亡"], [
    ["触发条件", "腐化值达到上限", "理智值降到零", "血量降到零"],
    ["性质", "软死亡", "软死亡", "真死亡"],
    ["当场结果", "角色被邪神夺走，本局结束", "角色精神崩溃，本局结束", "角色死亡，本局结束"],
    ["角色状态", "暂时无法使用，可通过救援事件救回", "暂时无法使用，可通过救援事件救回", "永久失去，无法挽回"],
    ["清空内容", "本局带出的物资", "本局带出的物资", "经验、等级、腐化值、理智值全部清零"],
    ["救回后", "进入疗养院，降低腐化值", "进入疗养院，恢复理智值", "无"],
], widths=[14, 29, 29, 28])

para("角色暂时无法使用期间，玩家可以招募新佣兵继续游戏，本局流程不中断。"
     "救援成功后，角色需要先在疗养院完成疗养，才能重新上场。")
para("真死亡清空角色的全部成长数据，是三者中唯一的硬性代价。"
     "如果真死亡也可以挽回，腐化值与理智值就不再构成实际损失。")

h1("四、腐化与理智的关系")
table(4, ["项目", "腐化", "理智", "说明"], [
    ["变化来源", "邪神赐福、污染技能、击杀污染敌人、携带污染装备",
     "收集污染道具、击杀污染敌人、使用污染技能",
     "两者来源大量重叠，多数污染行为会同时提高腐化值、降低理智值"],
    ["作用方向", "提高污染类技能与邪神赐福的效果", "过低时附带负面状态", "一个影响输出，一个影响角色状态"],
    ["上限 / 归零", "篡夺（软死亡）", "疯狂（软死亡）", "两者都不是真死亡"],
    ["恢复方式", "疗养院，幅度较小", "疗养院，幅度较大", "腐化由玩家主动换取，因此更难恢复"],
    ["是否跨局", "是", "是", "两者都要求玩家返回据点处理"],
], widths=[14, 26, 24, 36])

para("两者的变化来源重叠，因此玩家接触污染的次数越多，两条数值同时恶化的速度越快。"
     "这是腐化与理智共同构成的限制：污染行为带来的收益越高，角色离软死亡越近。")
para("常规搜打撤作品中，负面数值通常只影响战斗能力。本作中腐化值影响输出，"
     "理智值在灵视提案通过后只影响角色的可用状态，信息获取由灵视承担。")

h1("五、两条 build 线")
para("腐化与理智各自对应一条成长路线。路线强度随对应数值上升，数值接近上限时强度最高，同时软死亡风险最大。")

table(4, ["路线", "对应数值", "增益", "代价"], [
    ["畸变体（物理）", "腐化", "污染类技能伤害提高；肉体畸变后可执行部分原本无法完成的动作",
     "腐化值达到上限时被篡夺；腐化值越高，理智值下降越快"],
    ["疯子学者（知识）", "低理智", "知识类技能与禁忌技能伤害提高；理智值越低，可使用的技能越多",
     "理智值降到零时疯狂；负面状态随理智值下降而增加"],
], widths=[22, 12, 33, 33])

para("两条路线可以同时进行。玩家可以同时提高腐化值、降低理智值，获得两条路线的全部增益，"
     "代价是软死亡的发生频率上升。")
para("疗养院的作用是降低两条路线的强度：恢复理智值、降低腐化值，同时解除对应的软死亡状态。"
     "疗养院不提供任何战斗增益。")

h2("5.1　Demo 范围")
para("Demo 只实现畸变体路线。该路线与精英战、装备系统的关联最紧密。"
     "知识路线写入设计文档，Demo 中保留一个未解锁的技能槽。")

h2("5.2　正面 build（提案）")
para("现有两条路线都以污染为代价。设定中正神同样赐福，效果较弱但不增加腐化值，因此可以支撑一条不依赖污染的路线。")
para("提案采用誓约形式：玩家进入战场时可选择一个誓约，整局有效，不可更改。每个誓约由一条限制和一条补偿组成。")

table(2, ["项", "内容（提案）"], [
    ["示例一", "限制：本局不能使用污染技能。补偿：物理伤害 +30%，受到的污染伤害减半"],
    ["示例二", "限制：背包容量减少 2 格。补偿：血量上限 +50%，理智值不再下降"],
    ["定位", "安全、可预测、上限低于污染路线。不承担软死亡风险，也拿不到极端强度"],
    ["强度约束", "正面路线的强度必须低于污染路线，否则玩家不会选择承担软死亡风险的路线"],
], widths=[18, 82])

para("该路线的作用是提供一个低风险选项，同时给新玩家一个不接触污染的开局方式。是否采用誓约形式，待确认。")

h1("六、灵视（提案）")

h2("6.1　提案要解决的问题")
para("当前设定中，理智值越低，可发现的污染区域越多。这要求玩家主动降低理智值才能获取信息，"
     "而理智值降低本身只带来负面状态，玩家的实际操作是先伤害自己，再看见内容。")
para("灵视提案把「能看见什么」从理智中分离：灵视值决定可发现的内容，理智值只决定角色是否精神崩溃。")

h2("6.2　设定")
para("克苏鲁体系中，接触禁忌知识会提高对世界的认知，同时损害精神。"
     "灵视值是这种认知程度的量化：灵视值越高，角色看见的东西越多；灵视值不因疗养而下降。")

h2("6.3　机制（提案）")
table(2, ["项", "内容（提案）"], [
    ["上升来源", "阅读禁忌文本、目睹诡异事件、进入污染深处、使用污染技能"],
    ["是否可降", "不随疗养院下降。疗养院恢复理智值，但不减少灵视值"],
    ["作用", "灵视值越高，可发现的内容越多：污染区域、隐藏容器、敌人的弱点与意图"],
    ["代价", "灵视值越高，理智值下降越快。每次污染行为的理智消耗乘以一个系数"],
    ["与理智的分工", "灵视决定角色能看见什么，理智决定角色还能承受多少"],
], widths=[18, 82])

h2("6.4　待确认")
for t in [
    "灵视值的积累方式：只升不降、可缓慢下降，还是每局重置",
    "灵视的收益范围：只提供「看得见」，还是同时提供「用得上」，例如显示赐福的真实效果、标记污染装备的风险",
    "灵视值越高、理智值下降越快，是否会造成「看得越多、越容易疯」的循环",
    "灵视值是否每个佣兵独立计算",
]:
    bullet(t)

h1("七、尚未确定")
for t in [
    "腐化值与理智值的上限、每次变动量、阈值，以及理智值过低时的具体负面状态",
    "疗养院降低腐化、恢复理智的成本与效率",
    "救援事件的形式与触发条件",
    "佣兵招募的成本、可持有上限、新佣兵的初始等级",
    "佣兵可替换之后，失去一个高等级佣兵应造成多大损失",
    "两条路线的伤害倍率曲线：腐化值每提高多少点、伤害提高多少，拐点位置",
    "正面路线是否采用誓约形式，还是其他形式",
]:
    bullet(t)

doc.save(OUT)
print("saved:", OUT)
print("paragraphs:", len(doc.paragraphs), "tables:", len(doc.tables))
