# -*- coding: utf-8 -*-
"""v0.8.2：回收点改为快速撤离点。"""
import os, shutil
from copy import deepcopy
from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
from docx.table import Table

SRC = r"B:\Unity\Rouge-GDD-v0.8.1.docx"
DST = r"B:\Unity\Rouge-GDD-v0.8.2.docx"
shutil.copyfile(SRC, DST)
doc = Document(DST)
body = doc.element.body
log = []


def cell_set(c, text):
    p = c.paragraphs[0]
    rs = p.runs
    if not rs:
        p.add_run(text)
    else:
        rs[0].text = text
        for r in rs[1:]:
            r._r.getparent().remove(r._r)
    for e in c.paragraphs[1:]:
        e._p.getparent().remove(e._p)


def tables():
    return [Table(e, doc) for e in body.iterchildren() if e.tag == qn("w:tbl")]


def paras():
    return [Paragraph(e, doc) for e in body.iterchildren() if e.tag == qn("w:p")]


# ---------- 1. 找到 3.2 标题与它后面的表 ----------
h32 = None
for p in paras():
    if p.text.strip().startswith("3.2"):
        h32 = p
        break
assert h32 is not None, "3.2 标题未找到"

nxt = h32._p.getnext()
while nxt is not None and nxt.tag != qn("w:tbl"):
    nxt = nxt.getnext()
assert nxt is not None, "3.2 表格未找到"
t32 = Table(nxt, doc)

# 标题改名
h32.runs[0].text = "3.2　撤离（已定）"
for r in h32.runs[1:]:
    r._r.getparent().remove(r._r)
log.append("3.2 标题改为（已定）")

# ---------- 2. 重写 3.2 七字段表 ----------
rows32 = [
    ("目的（服务哪条支柱）", "支柱三「死亡压力」——把「我已经赢了」变成「我还没走成」。撤离点是本局唯一的正向出口，走成了才结算。"),
    ("玩家体验目标", "「现在走能全带走，但要站着等读条；走快点只能带走一半。」"),
    ("输入（什么触发）", "进入撤离点范围，按住交互键启动撤离。"),
    ("输出（系统怎么变）", "撤离完成后，背包内的物品转化为据点资产，本局结束。"),
    ("边界情况", "两种撤离点并存。常规撤离点需要读条，读条期间敌人会来；快速撤离点无需读条，立刻撤离，但只能带走背包中的一部分，超出部分丢失。"),
    ("失败状态", "若任何一种撤离点既没有风险也没有代价，撤离就不产生决策，支柱三失效。"),
    ("仍待你定", "无。撤离点数量、读条时长、快速撤离点能带走多少，均属数值，写入配置表，不进本文档。"),
]
for i, (k, v) in enumerate(rows32, start=1):
    cell_set(t32.rows[i].cells[0], k)
    cell_set(t32.rows[i].cells[1], v)
log.append("3.2 七字段表重写")

# ---------- 3. 插入「两种撤离点」对照表 ----------
proto = None
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "支柱" and t.rows[0].cells[2].text.strip() == "为此我砍掉了什么":
            proto = t
            break
    except Exception:
        pass
assert proto is not None, "样板表未找到"

cap = doc.add_paragraph()
cap_run = cap.add_run("两种撤离点的分工")
cap_run.bold = True
cap_el = cap._p
proto_el = deepcopy(proto._tbl)
t_new = Table(proto_el, doc)
# 4 行 3 列 → 3 行 3 列
t_new.rows[3]._tr.getparent().remove(t_new.rows[3]._tr)
data = [
    ("", "常规撤离点", "快速撤离点"),
    ("读条", "需要。读条期间敌人会来", "不需要。接触即撤离"),
    ("能带走多少", "背包内全部物品", "背包内一部分，超出部分丢失"),
]
for i, row in enumerate(data):
    for j, v in enumerate(row):
        cell_set(t_new.rows[i].cells[j], v)

nxt.addnext(t_new._tbl)
t_new._tbl.addprevious(cap_el)
log.append("插入两种撤离点对照表")

# ---------- 4. 决策点清单新增一行 ----------
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "决策" and t.rows[0].cells[1].text.strip() == "频率":
            last = t.rows[-1]._tr
            new_tr = deepcopy(last)
            last.addnext(new_tr)
            nt = Table(t._tbl, doc).rows[-1]
            cell_set(nt.cells[0], "在哪个撤离点走")
            cell_set(nt.cells[1], "每局 1–2 次")
            cell_set(nt.cells[2], "快速点立刻脱身但丢一部分；常规点能全带走但要读条")
            cell_set(nt.cells[3], "三者共同")
            log.append("决策点清单新增「在哪个撤离点走」")
            break
    except Exception:
        pass

# ---------- 5. 单局循环撤离行 ----------
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "阶段" and t.rows[0].cells[1].text.strip() == "时长":
            for row in t.rows:
                if row.cells[0].text.strip() == "撤离":
                    cell_set(row.cells[2], "走到撤离点，选择常规点读条，或快速点立刻脱身")
                    cell_set(row.cells[3], "常规点读条被打断则本局收益归零；快速点只能带走一部分")
                    cell_set(row.cells[4], "本局收益结算入库")
                    log.append("单局循环撤离行更新")
            break
    except Exception:
        pass

# ---------- 6. 封面版本号 ----------
cover = tables()[0]
for row in cover.rows:
    if row.cells[0].text.strip() == "文档版本":
        cell_set(row.cells[1], "v0.8.2")
        log.append("封面版本 v0.8.2")

# ---------- 7. 版本记录追加 ----------
for t in tables():
    try:
        if t.rows[0].cells[0].text.strip() == "版本" and t.rows[0].cells[1].text.strip() == "日期":
            last = t.rows[-1]._tr
            new_tr = deepcopy(last)
            last.addnext(new_tr)
            nr = Table(t._tbl, doc).rows[-1]
            cell_set(nr.cells[0], "v0.8.2")
            cell_set(nr.cells[1], "2026-10-28")
            cell_set(nr.cells[2], "回收点改为快速撤离点：撤离分为常规撤离点（需读条、可全带走）与快速撤离点（无需读条、只能带走一部分）；决策点清单与单局循环同步更新")
            cell_set(nr.cells[3], "原回收点与撤离点功能重叠，两套 UI 验同一个决策。改为两种撤离点后，风险与承载量互换，仍是撤离这一件事")
            log.append("版本记录追加 v0.8.2")
            break
    except Exception:
        pass

doc.save(DST)
print("\n".join("- " + s for s in log))
print("bytes:", os.path.getsize(DST))
