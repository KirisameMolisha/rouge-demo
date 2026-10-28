# -*- coding: utf-8 -*-
from docx import Document
from docx.shared import Cm
from docx.oxml.ns import qn

P = r"B:\Unity\Rouge-GDD-v0.9.3.docx"
d = Document(P)

for t in d.tables:
    if len(t.columns) == 3 and t.rows[0].cells[0].text.strip() == "支柱":
        widths = [Cm(3.4), Cm(5.6), Cm(5.66)]
        t.autofit = False
        tblPr = t._tbl.tblPr
        layout = tblPr.find(qn("w:tblLayout"))
        if layout is None:
            from docx.oxml import OxmlElement
            layout = OxmlElement("w:tblLayout")
            tblPr.append(layout)
        layout.set(qn("w:type"), "fixed")
        grid = t._tbl.find(qn("w:tblGrid"))
        if grid is not None:
            for i, gc in enumerate(grid.findall(qn("w:gridCol"))):
                gc.set(qn("w:w"), str(int(widths[i].twips)))
        for row in t.rows:
            for i, c in enumerate(row.cells):
                c.width = widths[i]
        print("pillar table widths set")

d.save(P)
print("saved")
