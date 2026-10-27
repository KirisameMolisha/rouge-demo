import zipfile, io
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
P=r"B:\Unity\Rouge-GDD-v0.6.docx"
z=zipfile.ZipFile(P)
for part in z.namelist():
    if not part.endswith(".xml"): continue
    try: root=etree.fromstring(z.read(part))
    except Exception: continue
    refs=[r.get("{%s}id"%W) for r in root.iter("{%s}commentReference"%W)]
    if refs: print(part, "refs:", refs)
root=etree.fromstring(z.read("word/document.xml"))
out=[]
for p in root.iter("{%s}p"%W):
    ids=[r.get("{%s}id"%W) for r in p.iter("{%s}commentReference"%W)]
    if ids:
        txt="".join(t.text or "" for t in p.iter("{%s}t"%W))
        out.append(f"[{ids}] {txt[:120]!r}")
io.open(r"B:\Unity\Rouge\tools\canchor2.txt","w",encoding="utf-8").write("\n".join(out))
print("paras with refs:", len(out))
