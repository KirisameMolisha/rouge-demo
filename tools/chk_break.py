# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn
from docx.table import Table
from docx.text.paragraph import Paragraph
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
body = d.element.body
i=0
for ch in body.iterchildren():
    if 54 <= i <= 62:
        tag = ch.tag.split("}")[1]
        if tag=="p":
            p=Paragraph(ch,d)
            pbb = p.paragraph_format.page_break_before
            kn = p.paragraph_format.keep_with_next
            brs=[b.get(qn("w:type")) for b in ch.iter(qn("w:br"))]
            print(f"{i} P {p.style.name} pbb={pbb} keep={kn} brs={brs} | {p.text[:30]}")
        elif tag=="tbl":
            t=Table(ch,d)
            rows=[]
            for r in t.rows:
                tr=r._tr
                cs = tr.trPr.find(qn("w:cantSplit")) if tr.trPr is not None else None
                kns = [pp.paragraph_format.keep_with_next for pp in r.cells[0].paragraphs]
                rows.append(f"cantSplit={cs is not None} keep={kns}")
            print(f"{i} T {len(t.rows)}x{len(t.columns)}")
            for r in rows: print("    ", r)
    i+=1
