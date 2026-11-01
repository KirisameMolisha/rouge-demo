from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.19.docx")
out=[]
for i,p in enumerate(d.paragraphs):
    if "永久成长" in p.text:
        out.append(f"P{i:3d} [{p.style.name}] {p.text[:120]}")
for ti,t in enumerate(d.tables):
    for ri,r in enumerate(t.rows):
        for ci,c in enumerate(r.cells):
            if "永久成长" in c.text:
                out.append(f"T{ti} r{ri} c{ci}: {c.text[:100]}")
open(r"B:\Unity\Rouge\tools\find34.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
