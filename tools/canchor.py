import zipfile, io
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
P=r"B:\Unity\Rouge-GDD-v0.6.docx"
z=zipfile.ZipFile(P)
root=etree.fromstring(z.read("word/document.xml"))
body=root.find("{%s}body"%W)
out=[]
def ptext(p):
    return "".join(t.text or "" for t in p.iter("{%s}t"%W))
def walk(el, depth=0):
    for child in el:
        tag=etree.QName(child).localname
        if tag=="p":
            ids=[r.get("{%s}id"%W) for r in child.iter("{%s}commentReference"%W)]
            if ids:
                out.append(f"[comment {ids}] in P: {ptext(child)[:100]!r}")
        elif tag=="tbl":
            for tr in child.iter("{%s}tr"%W):
                for tc in tr.iter("{%s}tc"%W):
                    for p in tc.iter("{%s}p"%W):
                        ids=[r.get("{%s}id"%W) for r in p.iter("{%s}commentReference"%W)]
                        if ids:
                            out.append(f"[comment {ids}] in CELL: {ptext(p)[:100]!r}")
walk(body)
io.open(r"B:\Unity\Rouge\tools\canchor.txt","w",encoding="utf-8").write("\n".join(out))
print("anchors", len(out))
