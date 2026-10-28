# -*- coding: utf-8 -*-
import io
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.1.docx")
lines=[]
for i,el in enumerate(d.element.body):
    tag = el.tag.split("}")[1]
    if tag=="p":
        from docx.text.paragraph import Paragraph
        p=Paragraph(el,d)
        t=p.text.replace("\n"," ")
        lines.append(f"{i:3d} P {p.style.name[:12]:12s}| {t[:95]}")
    elif tag=="tbl":
        from docx.table import Table
        tb=Table(el,d)
        hdr=" || ".join(c.text[:16] for c in tb.rows[0].cells)
        lines.append(f"{i:3d} T {len(tb.rows)}x{len(tb.columns)} | {hdr[:95]}")
io.open(r"B:\Unity\Rouge\tools\v091_blocks.txt","w",encoding="utf-8").write("\n".join(lines))
print(len(lines))
