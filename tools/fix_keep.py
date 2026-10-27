# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)

def keep_table_together(tbl):
    rows = tbl.rows
    for row in rows[:-1]:
        for cell in row.cells:
            for p in cell.paragraphs:
                p.paragraph_format.keep_with_next = True

n = 0
for tbl in d.tables:
    try:
        first = tbl.rows[0].cells[0].text.strip()
    except Exception:
        continue
    if first == "项目":
        # 小表：趣味假设/支柱等两列说明表
        head = " ".join(c.text for c in tbl.rows[1].cells)[:60]
        if "趣味假设" in head or "支柱" in head:
            keep_table_together(tbl)
            n += 1
d.save(P)
print("tables kept together:", n)
