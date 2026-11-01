# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.14.docx")
ps=d.paragraphs
a=b=None
for i,p in enumerate(ps):
    if p.style.name.startswith("Heading") and p.text.strip().startswith("3.5"): a=i
    if p.style.name.startswith("Heading") and p.text.strip().startswith("3.6"): b=i
out=[]
for i in range(a,b):
    out.append(f"{i:3d} [{ps[i].style.name}] {ps[i].text}")
io.open(r"B:\Unity\Rouge\tools\sec35_now.txt","w",encoding="utf-8").write("\n".join(out))
print(a,b)

