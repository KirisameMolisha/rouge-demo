# -*- coding: utf-8 -*-
from docx import Document
SRC=r"B:\Unity\Rouge-GDD-v0.9.27.docx"
DST=r"B:\Unity\Rouge-GDD-v0.9.28.docx"
d=Document(SRC); n=0
for p in d.paragraphs:
    if p.text.strip()=="部分边界情况":
        if p.runs:
            p.runs[0].text="边界情况（部分）"
            for r in p.runs[1:]: r.text=""
        else:
            p.add_run("边界情况（部分）")
        n+=1
for t in d.tables:
    for r in t.rows:
        if r.cells[0].text.strip()=="文档版本":
            r.cells[1].paragraphs[0].runs[0].text="v0.9.28（草稿）"
            for x in r.cells[1].paragraphs[0].runs[1:]: x.text=""
d.save(DST)
print("renamed",n)
