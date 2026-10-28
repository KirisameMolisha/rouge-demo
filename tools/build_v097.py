# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.6.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.7.docx"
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
            if t.startswith("3.2"):
                h31 = el
            elif t.startswith("3.3"):
                h32 = el

# ---- 删除 3.1 与 3.2 之间的全部内容 ----
node = h31.getnext()
while node is not None and node is not h32:
    nxt = node.getnext()
    body.remove(node)
    node = nxt

# ---- 重写 3.2 背包 ----
ZY = "玩家通过背包管理本局携带的全部物品。搜刮到的物资、拾取的 build 道具、消耗品都装在这一个容器里；玩家在背包里决定留什么、丢什么、先腾出哪一格。"
DW = ("局内所有物品的唯一存放处，位于搜刮与撤离之间。上游是搜刮——它决定能拿到什么；以及局内肉鸽 build——道具类 build 占格。"
      "下游是撤离——它决定能带走什么；以及死亡结算——它决定会失去什么。")
MD = ("让玩家在有限容量下持续做取舍，产生保管压力：玩家想拿的东西总是多于能拿的，每一次拾取都要挤掉另一件。"
      "这份压力与搜刮引起的收集欲望形成对冲，并随携带量上升而放大，最终在撤离或死亡时释放。")
RULES = [
    "容量按格计算，单件物品占 1–3 格，按价值密度分级。",
    "物资与 build 道具共用同一批格位，没有独立的 build 槽。",
    "消耗品可堆叠，同类堆叠占一格，有堆叠上限；装备与道具类 build 不堆叠，每件各占自己的格。",
    "格位不足时无法拾取，物品留在容器里；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "丢弃随时可做，丢出的物品直接消失，不可找回。",
    "占用格数越多，移动速度越低；满载时速度最低。减速不阻止移动，也不阻止拾取。",
]
EDGE = [
    "背包已满时开箱：箱子能开，物品看得见但拿不走；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "容器被敌人破坏时背包已满：掉在地上的物品同样拿不走，且会在短时间内消失。",
    "一次拾取多件物品时背包被占满：按拾取顺序逐件判定，放不下的留在原地。",
    "死亡时背包内的全部物品随角色失去，见 3.6 死亡机制。",
]
LAND = "初始格数、格位扩容方式、单件物品的占格数、堆叠上限、负重减速的档位与数值。"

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
            row.cells[1].paragraphs[0].runs[0].text = "v0.9.7（草稿）"
            for r in row.cells[1].paragraphs[0].runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.7", "2026-10-28",
                "3.2 背包按新定义重写；补容量不足处理、堆叠规则、负重减速；删除该节失败状态",
                "作用写成定义而非用法；定位混入目的；缺容量与负重规则"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("saved", DST, "renamed", renamed, "blocks", len(list(body)))


