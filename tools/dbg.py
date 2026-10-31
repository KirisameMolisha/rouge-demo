# -*- coding: utf-8 -*-
from docx import Document
d = Document(r"B:\Unity\Rouge-GDD-v0.9.10.docx")
hits = [ (i, repr(p.text)) for i,p in enumerate(d.paragraphs) if "系统规则" in p.text or "边界情况" in p.text ]
print("LABELS:", hits)
print("EQ:", [p.text == "系统规则" for p in d.paragraphs if "系统规则" in p.text])
print("EQ2:", [p.text == "边界情况" for p in d.paragraphs if "边界情况" in p.text])
tmpl = [(i,p.style.name,repr(p.text[:20])) for i,p in enumerate(d.paragraphs) if p.style.name=="List Bullet"][:3]
print("BULLETS:", tmpl)
