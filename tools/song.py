# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn
from docx.oxml import OxmlElement
f=r"B:\Unity\Rouge-GDD-v0.9.27.docx"
d=Document(f); ps=d.paragraphs
def song(run):
    run.font.name="宋体"
    rPr=run._element.get_or_add_rPr()
    rf=rPr.find(qn("w:rFonts"))
    if rf is None:
        rf=OxmlElement("w:rFonts"); rPr.insert(0,rf)
    rf.set(qn("w:ascii"),"宋体"); rf.set(qn("w:hAnsi"),"宋体"); rf.set(qn("w:eastAsia"),"宋体")
    run.font.bold=False
cnt=0; paras=0
for i in range(46,191):
    p=ps[i]
    if p.style.name.startswith("Heading"): continue
    for r in p.runs:
        song(r); cnt+=1
    if p.runs: paras+=1
d.save(f)
print("runs",cnt,"paras",paras)
d2=Document(f)
p=d2.paragraphs[90]
print([ (r.font.name, r.bold) for r in p.runs ][:4])
