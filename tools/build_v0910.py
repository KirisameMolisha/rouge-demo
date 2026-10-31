# -*- coding: utf-8 -*-
import copy
from docx import Document

SRC = r"B:\Unity\Rouge-GDD-v0.9.9.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.10.docx"

d = Document(SRC)
changed = []

def set_text(p, new):
    if not p.runs:
        return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""

for p in d.paragraphs:
    t = p.text.strip()
    if t.startswith("负责「容器→背包入口」"):
        set_text(p, "负责「容器→背包入口」的转移与开箱过程规则；不负责容量判定（归 3.2 背包）、"
                    "不负责死亡结算（归 3.8 死亡机制）、不负责灵视数值本身（归 3.6 灵视，灵视只决定可见性）。")
        changed.append("3.1 系统边界")
    elif t.startswith("容器被破坏"):
        set_text(p, "容器被破坏（含开箱过程中）：读条中断，容器内的物品直接散落在地上，其中部分物品为损毁状态，无法拾取。")
        changed.append("3.1 边界情况")
    elif t.startswith("三种死亡情况"):
        set_text(p, "三种死亡情况（血量归零、理智归零、腐化满）下，对局立即结束，背包内的物品全部清空；清空的具体范围归 3.8 死亡机制。")
        changed.append("3.2 死亡规则")

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.10（草稿）"
            for r in pr.runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.10", "2026-10-31",
                "区分容器散落与死亡清空：3.1 系统边界改为不负责死亡结算；容器被破坏改为「散落在地上」；3.2 死亡规则补「对局立即结束」",
                "「掉落」一词同时指两件事，易混"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(DST)
print("changed:", changed)
