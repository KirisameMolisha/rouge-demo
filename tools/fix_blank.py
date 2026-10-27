# -*- coding: utf-8 -*-
from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)
body = d.element.body
kids = list(body.iterchildren())

def ptext(el):
    return "".join(n.text or "" for n in el.iter(qn("w:t")))

target = None
for i, el in enumerate(kids):
    if not el.tag.endswith("}p"):
        continue
    brs = [b.get(qn("w:type")) for b in el.iter(qn("w:br"))]
    if "page" not in brs or ptext(el).strip() != "":
        continue
    nxt = ptext(kids[i + 1]) if i + 1 < len(kids) else ""
    if nxt.strip().startswith("0.") and "摘要" in nxt:
        target = i
        break

assert target is not None, "not found"
body.remove(kids[target])
np = Paragraph(kids[target + 1], d)
np.paragraph_format.page_break_before = True
d.save(P)
print("fixed; break moved onto:", np.text[:24])
