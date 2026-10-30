# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.7.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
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
    elif label in ("系统规则", "系统边界", "边界情况"):
        p.paragraph_format.space_before = Pt(14)
        p.paragraph_format.space_after = Pt(4)
    elif label == "落地相关内容":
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

h31 = h32 = h33 = None
for el in list(body):
    if el.tag.endswith("}p"):
        p = Paragraph(el, d)
        if p.style.name == "Heading 3":
            t = p.text.strip()
            if t.startswith("3.1"):
                h31 = el
            elif t.startswith("3.2"):
                h32 = el
            elif t.startswith("3.3"):
                h33 = el

# ---- 3.1 插入「系统边界」到「边界情况」之前 ----
target = None
node = h31.getnext()
while node is not None and node is not h32:
    if node.tag.endswith("}p"):
        p = Paragraph(node, d)
        if p.text.strip().startswith("边界情况"):
            target = node
            break
    node = node.getnext()
if target is None:
    raise SystemExit("3.1 未找到边界情况")
lab = mk(body_tmpl, "系统边界", None)
txt = mk(body_tmpl, None, "负责「容器→背包入口」的转移与开箱过程规则；不负责容量判定（归 3.2 背包）、不负责掉落规则（归 3.8 死亡机制）、不负责灵视数值本身（归 3.6 灵视，灵视只决定可见性）。")
target.addprevious(lab)
target.addprevious(txt)

# ---- 3.2 整节重写 ----
node = h32.getnext()
while node is not None and node is not h33:
    nxt = node.getnext()
    body.remove(node)
    node = nxt

ZY = "背包是玩家在局内最重要的物品存放处，玩家通过背包管理本局携带、搜刮到的全部物品。"
DW = ("背包系统是搜刮系统的输出端（玩家搜刮到的道具存放在此），同时也是撤离系统的输入端"
      "（玩家撤离时只能把背包内的物品带出）。")
MD = "通过格数、重量、栏位等系统规则，约束「搜刮」行为的无限扩张，让玩家在有限容量下产生取舍压力。"
RULES = [
    "容量按格计算，单件物品占 1–3 格，按价值密度分级。",
    "物资与 build 道具共用同一批格位，没有独立的 build 槽。",
    "消耗品可堆叠，同类堆叠占一格，有堆叠上限；装备与道具类 build 不堆叠，每件各占自己的格。",
    "格位不足时无法拾取，物品留在容器里；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "丢弃随时可做，丢出的物品直接消失，不可找回。",
    "占用格数超过容量的一定比例后，移动速度开始下降；占用越高速度越低。未超过该比例时不受影响，减速不阻止移动，也不阻止拾取。",
    "三种死亡情况（血量归零、理智归零、腐化满）下，背包内的物品全部丢失；丢失的具体作用域归 3.8 死亡机制。",
]
BOUND = ("负责局内物品的临时所有权、格位/堆叠/丢弃规则；不负责死亡掉落作用域（归 3.8 死亡机制）、"
         "不负责撤离结算判定（归 3.7 撤离机制）、不负责经济定价。"
         "容量不足的处理归本节，搜刮侧只负责「尝试放入」的接口。")
EDGE = [
    "背包已满时开箱：箱子能开，物品看得见但拿不走；玩家需要先丢弃物品腾出空间，再回来拾取。",
    "一次拾取多件物品时中途占满：按拾取顺序逐件判定，放不下的留在原地。",
]
LAND = "初始格数、格位扩容方式、单件物品的占格数、堆叠上限、开始降速的占用比例与降速幅度。"

cur = h32
for label, t in [("作用", ZY), ("定位", DW), ("目的", MD)]:
    e = mk(body_tmpl, label, t)
    cur.addnext(e)
    cur = e
e = mk(body_tmpl, "系统规则", None); cur.addnext(e); cur = e
for it in RULES:
    e = mk(bullet_tmpl, None, it, bullet=True); cur.addnext(e); cur = e
e = mk(body_tmpl, "系统边界", None); cur.addnext(e); cur = e
e = mk(body_tmpl, None, BOUND); cur.addnext(e); cur = e
e = mk(body_tmpl, "边界情况", None); cur.addnext(e); cur = e
for it in EDGE:
    e = mk(bullet_tmpl, None, it, bullet=True); cur.addnext(e); cur = e
e = mk(body_tmpl, "落地相关内容", LAND); cur.addnext(e); cur = e

# ---- 全局：「目的：」→「设计目的：」 ----
n_ren = 0
for p in d.paragraphs:
    if p.runs and p.runs[0].text == "目的：":
        p.runs[0].text = "设计目的："
        n_ren += 1

# ---- 顶部【说明】改写 ----
for p in d.paragraphs:
    if p.text.strip().startswith("【说明】每个机制按以下各项分点写"):
        p.runs[0].text = ("【说明】每个机制按以下各项分点写：作用、定位、设计目的、系统规则、系统边界、边界情况、落地相关内容。"
                          "作用是玩家如何使用这个系统；定位是它站在系统的哪个位置、上下游是谁；"
                          "设计目的是设计师希望该系统让玩家产生什么影响；"
                          "系统边界说明它负责什么、不负责什么、与哪些系统交接。"
                          "后两项按机制实际情况取舍，落地相关内容只记录尚未落地的实现细节，不承载设计决策。")
        for r in p.runs[1:]:
            r.text = ""
        break

# ---- 封面与版本记录 ----
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            row.cells[1].paragraphs[0].runs[0].text = "v0.9.8（草稿）"
            for r in row.cells[1].paragraphs[0].runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.8", "2026-10-30",
                "「目的」更名为「设计目的」；3.1 与 3.2 新增「系统边界」；3.2 重写作用/定位/设计目的，补死亡清空规则，负重改为超阈值降速",
                "定位与系统边界职责混淆；负重一刀切不合理；死亡规则误放在边界情况"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("saved", DST, "renamed", n_ren, "blocks", len(list(body)))
