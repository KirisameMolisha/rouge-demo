# -*- coding: utf-8 -*-
from docx import Document
SRC = r"B:\Unity\Rouge-GDD-v0.9.15.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.15.docx"
d = Document(SRC)
ps = d.paragraphs
def idx_head(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1
a,b = idx_head("3.3"), idx_head("3.4")
def set_run(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""
for i in range(a,b):
    t = ps[i].text.strip()
    if t.startswith("赐福在进入战场时提供"):
        set_run(ps[i], "赐福可以拒绝；接受后不可丢弃，不占背包格，只在本局有效。")
    if t.startswith("落地相关内容"):
        set_run(ps[i], "落地相关内容：build 池规模、赐福出现频率与权重、同名道具的叠加或替换规则、腐化技能的代价、特殊事件的出现频率与产出权重。")
d.save(DST)
print("ok")
