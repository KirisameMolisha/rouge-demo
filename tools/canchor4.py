import zipfile, io, sys
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
P=sys.argv[1]; OUT=sys.argv[2]
z=zipfile.ZipFile(P)
root=etree.fromstring(z.read("word/document.xml"))
lines=[]
for p in root.iter("{%s}p"%W):
    ids=[r.get("{%s}id"%W) for r in p.iter("{%s}commentReference"%W)]
    if ids:
        txt="".join(t.text or "" for t in p.iter("{%s}t"%W))
        lines.append(f"[{','.join(ids)}] {txt}")
io.open(OUT,"w",encoding="utf-8").write("\n\n".join(lines))
print("ok", len(lines))
