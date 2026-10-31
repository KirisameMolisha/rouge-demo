# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.8.docx")
out=[]
for j in range(28, 46):
    q=d.paragraphs[j]
    out.append(f"{j} [{q.style.name}] {q.text.strip()}")
io.open(r"B:\Unity\Rouge\tools\ctx2.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
