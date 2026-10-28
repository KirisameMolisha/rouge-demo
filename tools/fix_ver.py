# -*- coding: utf-8 -*-
from docx import Document
from docx.table import Table
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
def set_cell(cell, text):
    p = cell.paragraphs[0]
    for extra in cell.paragraphs[1:]:
        extra._element.getparent().remove(extra._element)
    rs = p.runs
    if rs:
        rs[0].text = text
        for r in rs[1:]:
            r._element.getparent().remove(r._element)
    else:
        p.add_run(text)
for t in d.tables:
    if len(t.columns)==4 and t.rows[0].cells[0].text.strip()=="版本":
        rows=t.rows
        for i,r in enumerate(rows):
            if r.cells[0].text.strip()=="v0.9" and "回收点" in r.cells[2].text:
                set_cell(r.cells[0], "v0.8.2")
                print("fixed row", i)
d.save(r"B:\Unity\Rouge-GDD-v0.9.docx")
print("ok")
