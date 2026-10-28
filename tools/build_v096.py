# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.5.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.6.docx"
d = Document(SRC)
body = d.element.body

body_tmpl = None
bullet_tmpl = None
for p in d.paragraphs:
    if body_tmpl is None and p.style.name == "Normal" and p.text.startswith("据点经营是局外循环"):
        body_tmpl = p._p
    if bullet_tmpl is None and p.style.name == "List Bullet":
        bullet_tmpl = p._p


def mk(tmpl, label, text, bullet=False):
    el = copy.deepcopy(tmpl)
    for r in el.findall(qn("w:r")):
        el.remove(r)
    pPr = el.find(qn("w:pPr"))
    if pPr is not None:
        for tag in ("w:keepNext", "w:keepLines"):
            n = pPr.find(qn(tag))
            if n is not None:
                pPr.remove(n)
    p = Paragraph(el, d)
    if bullet:
        p.paragraph_format.space_after = Pt(2)
        p.paragraph_format.line_spacing = 1.25
    elif label in ("系统规则", "边界情况"):
        p.paragraph_format.space_before = Pt(14)
        p.paragraph_format.space_after = Pt(4)
    elif label in ("失败状态", "落地相关内容"):
        p.paragraph_format.space_before = Pt(8)
    if label:
        r1 = p.add_run(label + ("：" if text else ""))
        r1.bold = True
        r1.font.name = "微软雅黑"
        r1._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), "微软雅黑")
        r1.font.size = Pt(11)
    if text:
        r2 = p.add_run(text)
        r2.font.name = "微软雅黑"
        r2._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), "微软雅黑")
        r2.font.size = Pt(11)
    return el


# ---- 定位 3.1 与 3.2 的 H3 ----
h31 = h32 = None
for el in list(body):
    if el.tag.endswith("}p"):
        p = Paragraph(el, d)
        if p.style.name == "Heading 3":
            t = p.text.strip()
            if t.startswith("3.1"):
                h31 = el
            elif t.startswith("3.2"):
                h32 = el

# ---- 删除 3.1 与 3.2 之间的全部内容 ----
node = h31.getnext()
while node is not None and node is not h32:
    nxt = node.getnext()
    body.remove(node)
    node = nxt

# ---- 重写 3.1 ----
ZY = "是玩家在局内收集容器物资的唯一系统——玩家只能通过它把容器里的东西收进背包。"
DW = ("位于循环的入口。上游是地图与敌人——它们决定容器在哪里、由谁守着；以及灵视——它决定隐藏容器是否可见。"
      "下游是背包（装不装得下）、局内 build（道具类 build 从容器里来）与撤离（能不能带回去）。")
MD = ("通过可收集的珍稀掉落物引起玩家的收集欲望，从而引导玩家接触其他系统——道具 build、背包空间管理；"
      "并通过已搜集的物品增加玩家本局内的失败沉没成本与保管压力，使情绪在成功撤离、撤离失败、角色死亡时得到完整释放。")
RULES = [
    "容器按发现方式分两类：普通容器直接可见；隐藏容器需要灵视达到阈值才可见。",
    "上锁容器属于打开条件，不属于发现条件：可见，但需要撬锁器才能打开。",
    "开箱需要读条，读条期间角色不能移动，也不能攻击。",
    "开箱可被打断：受击打断，或玩家主动取消。",
    "开箱产生声响，会吸引范围内的敌人。",
    "容器可以被破坏。",
    "敌人尸体按容器规则处理，不单独另立一套。",
    "容器被搜刮后，一局内不再生成新的物品。",
    "搜刮得到的物品直接进入背包，受背包容量限制；容量不足时的处理规则写在 3.2 背包。",
]
EDGE = [
    "读条期间被击杀：按死亡机制结算，正在开的容器状态重置。",
    "容器被破坏（含开箱过程中）：读条中断，容器内的物品直接掉落出来，其中部分物品为被损毁状态，无法拾取。",
    "灵视不足时隐藏容器完全不可见，无法交互，也不会因为声响或敌人而暴露。",
]
LAND = "开箱时长、声响范围、容器类型与掉落表、撬锁器的获取与消耗。"

cur = h31
for label, txt in [("作用", ZY), ("定位", DW), ("目的", MD)]:
    e = mk(body_tmpl, label, txt)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "系统规则", None)
cur.addnext(e)
cur = e
for it in RULES:
    e = mk(bullet_tmpl, None, it, bullet=True)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "边界情况", None)
cur.addnext(e)
cur = e
for it in EDGE:
    e = mk(bullet_tmpl, None, it, bullet=True)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "落地相关内容", LAND)
cur.addnext(e)
cur = e

# ---- 全文档「仍待你定」改名为「落地相关内容」 ----
renamed = 0
for p in d.paragraphs:
    if p.text.strip().startswith("仍待你定：") and p.runs:
        p.runs[0].text = "落地相关内容："
        renamed += 1

# ---- 顶部格式说明改写 ----
for p in d.paragraphs:
    if p.text.strip().startswith("【说明】每个机制按七项分点写"):
        p.runs[0].text = ("【说明】每个机制按以下各项分点写：作用、定位、目的、系统规则、边界情况、失败状态、落地相关内容。"
                          "作用是玩家如何使用这个系统；定位是它站在系统的哪个位置、上下游是谁；"
                          "目的是设计师希望它让玩家产生什么影响。后三项按机制实际情况取舍，"
                          "落地相关内容只记录尚未落地的实现细节，不承载设计决策。")
        for r in p.runs[1:]:
            r.text = ""
        break

# ---- 封面与版本记录 ----
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            row.cells[1].paragraphs[0].runs[0].text = "v0.9.6（草稿）"
            for r in row.cells[1].paragraphs[0].runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.6", "2026-10-28",
                "3.1 搜刮补「唯一收集途径」、容器可破坏规则、与背包的交互接口；容器破坏后部分物品损毁",
                "作用未写清它是唯一途径；破坏规则与边界描述不一致；满包处理应归背包系统"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("saved", DST, "renamed", renamed, "blocks", len(list(body)))

