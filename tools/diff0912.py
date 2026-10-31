# -*- coding: utf-8 -*-
import difflib, io
from docx import Document
a=[p.text for p in Document(r"B:\Unity\_归档\0.9.x\Rouge-GDD-v0.9.10.docx").paragraphs]
b=[p.text for p in Document(r"B:\Unity\Rouge-GDD-v0.9.12.docx").paragraphs]
out=[]
for line in difflib.unified_diff(a,b,lineterm="",n=0):
    if line.startswith(("+++","---","@@")): out.append(line)
    else: out.append(line[:200])
io.open(r"B:\Unity\Rouge\tools\diff0912.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
