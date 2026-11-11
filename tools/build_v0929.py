# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn
from docx.oxml import OxmlElement
SRC=r"B:\Unity\Rouge-GDD-v0.9.28.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.29.docx"
d=Document(SRC); ps=d.paragraphs
def hei(run):
    run.font.name="黑体"
    rPr=run._element.get_or_add_rPr()
    rf=rPr.find(qn("w:rFonts"))
    if rf is None:
        rf=OxmlElement("w:rFonts"); rPr.insert(0,rf)
    rf.set(qn("w:ascii"),"黑体"); rf.set(qn("w:hAnsi"),"黑体"); rf.set(qn("w:eastAsia"),"黑体")
    run.font.bold=False

INLINE=("作用：","定位：","设计目的：","落地相关内容：")
STANDALONE=("系统边界","系统规则","边界情况（部分）")
c1=c2=0
for p in ps:
    t=p.text.strip()
    if any(t.startswith(k) for k in INLINE):
        if p.runs:
            hei(p.runs[0]); c1+=1
    elif t in STANDALONE:
        for r in p.runs: hei(r)
        c2+=1
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            r.cells[1].paragraphs[0].runs[0].text="v0.9.29（草稿）"
            for x in r.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print("inline labels",c1,"standalone",c2)
