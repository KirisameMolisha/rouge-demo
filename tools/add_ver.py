# -*- coding: utf-8 -*-
import copy
from docx import Document

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)
tgt = None
for t in d.tables:
    try:
        if t.rows[0].cells[0].text.strip() == "版本":
            tgt = t; break
    except Exception:
        continue
assert tgt is not None
last = tgt.rows[-1]
new = copy.deepcopy(last._tr)
last._tr.addnext(new)
row = tgt.rows[-1]
vals = ["v0.7", "2026-10-27",
        "按作者批注修订前四节：项目大概补入「领主招募佣兵 / 战斗控制佣兵」框架；删除摘要「一句话结论」行；趣味假设改为「抉择」写法；支柱二改为「不往前走，就打不过后面的东西」；目标玩家去掉年龄并与摘要对齐",
        "作者批注 1–6；批注 7 要求先只改前四节"]
for i, v in enumerate(vals):
    cell = row.cells[i]
    p = cell.paragraphs[0]
    for r in list(p.runs):
        r._element.getparent().remove(r._element)
    run = p.add_run(v)
    run.bold = False
d.save(P)
print("appended version row")
