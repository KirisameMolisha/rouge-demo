# -*- coding: utf-8 -*-
import copy
from docx import Document
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.14.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.15.docx"
d = Document(SRC)
ps = d.paragraphs
def idx_head(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1
a,b = idx_head("3.3"), idx_head("3.4")
i_src = -1
for i in range(a,b):
    if ps[i].text.strip().startswith("四类来源"):
        i_src = i; break
print("idx", a, b, i_src)

def set_run(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""

p1 = ps[i_src]
set_run(p1, "本局的 build 有三种形态：build 道具（占背包格）、赐福（不占格）、腐化技能（不占格）。")

newp = copy.deepcopy(p1._p)
p1._p.addnext(newp)
p2 = Paragraph(newp, p1._parent)
set_run(p2, "获取渠道：build 道具由搜刮产出；赐福在进入战场时提供；腐化技能在腐化值达到一定比例后解锁；除各自专有渠道外，特殊事件也可以产出以上三种中的任意一种。")

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.15（草稿）"
            for r in pr.runs[1:]: r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.15", "2026-11-01",
                "3.3 来源拆为「三种形态 + 四条获取渠道」；特殊事件改为跨形态的通用渠道",
                "原写法把形态与渠道混在一张清单里，特殊事件的产物无从说明"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]: r.text = ""
d.save(DST)
print("saved")
