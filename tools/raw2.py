import io, zipfile, re
from docx import Document
p=r"B:\Unity\Rouge-GDD-v0.9.32.docx"
z=zipfile.ZipFile(p)
c=z.read("word/comments.xml").decode("utf-8")
m=re.search(r'<w:comment [^>]*w:id="2".*?</w:comment>', c, re.S)
io.open(r"B:\Unity\Rouge\tools\raw2.txt","w",encoding="utf-8").write(m.group(0) if m else "none")
d=Document(p)
out=[]
for i,pp in enumerate(d.paragraphs):
    for r in pp.runs:
        if r.font.size and abs(r.font.size.pt-10.5)<0.01:
            out.append(f"p{i} {pp.style.name} run={r.text[:40]!r}")
io.open(r"B:\Unity\Rouge\tools\f105.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
