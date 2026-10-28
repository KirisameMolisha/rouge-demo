# -*- coding: utf-8 -*-
from docx import Document
from docx.text.paragraph import Paragraph
d = Document(r"B:\Unity\Rouge-GDD-v0.9.docx")
n=0
for p in d.paragraphs:
    if p.style.name == "Heading 1":
        nxt = p._p.getnext()
        if nxt is not None and nxt.tag.endswith("}p"):
            np = Paragraph(nxt, d)
            if np.style.name == "Normal" and not np.paragraph_format.keep_with_next:
                np.paragraph_format.keep_with_next = True
                n += 1
d.save(r"B:\Unity\Rouge-GDD-v0.9.docx")
print("kept", n)
