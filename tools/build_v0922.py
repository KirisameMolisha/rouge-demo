# -*- coding: utf-8 -*-
from docx import Document
SRC=r"B:\Unity\Rouge-GDD-v0.9.21.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.22.docx"
d=Document(SRC); ps=d.paragraphs
def settext(p,new):
    if not p.runs: p.add_run(new); return
    p.runs[0].text=new
    for r in p.runs[1:]: r.text=""
NEW="设计目的：建立跨局投入，并让数值成长改变玩家的策略边界。经验沉淀在单个佣兵身上，使死亡产生可感知的沉没成本；等级提升带来的数值成长扩大可行动范围，原本无法通过的区域与无法击败的敌人变为可行选项，玩家因此获得新的深入与回撤判断依据。"
assert ps[113].text.startswith("设计目的")
settext(ps[113], NEW)
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            settext(r.cells[1].paragraphs[0], "v0.9.22（草稿）")
for t in d.tables:
    if t.rows and t.rows[0].cells[0].text.strip()=="版本":
        row=t.add_row()
        for i,v in enumerate(["v0.9.22","2026-11-04","3.4 设计目的去口语化、精简，补充数值成长对策略边界的影响",""]):
            if i<len(row.cells): row.cells[i].paragraphs[0].add_run(v)
d.save(DST)
print("saved", DST, "len", len(NEW))
