import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.31.docx")
ps=[p.text.strip() for p in d.paragraphs]
s=[k for k,t in enumerate(ps) if t.startswith("3.4")][0]
e=[k for k,t in enumerate(ps) if t.startswith("3.5")][0]
io.open(r"B:\Unity\Rouge\tools\s34b.txt","w",encoding="utf-8").write("\n".join(f"{k}| {ps[k]}" for k in range(s,e) if ps[k]))
print("ok")
