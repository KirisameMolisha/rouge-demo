# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.8.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if "成长渴望决定" in t or "成长渴望" in t:
        out.append(f"--- idx={i} [{p.style.name}] {t}")
        for j in range(max(0,i-3), min(len(d.paragraphs), i+4)):
            q=d.paragraphs[j]
            out.append(f"   {j} [{q.style.name}] {q.text.strip()[:120]}")
        break
io.open(r"B:\Unity\Rouge\tools\ctx.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
