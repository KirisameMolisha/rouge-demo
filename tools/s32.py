# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.8.docx")
out=[]; on=False
for p in d.paragraphs:
    t=p.text.strip()
    if p.style.name=="Heading 3" and t.startswith("3.2"): on=True
    elif p.style.name=="Heading 3" and t.startswith("3.3"): break
    if on: out.append(f"[{p.style.name}] {t}")
io.open(r"B:\Unity\Rouge\tools\sec32.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
