import zipfile, io, sys
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
P=sys.argv[1]
z=zipfile.ZipFile(P)
root=etree.fromstring(z.read("word/document.xml"))
out=[]
for p in root.iter("{%s}p"%W):
    ids=[r.get("{%s}id"%W) for r in p.iter("{%s}commentReference"%W)]
    if ids:
        txt="".join(t.text or "" for t in p.iter("{%s}t"%W))
        out.append(f"[{ids}] {txt[:150]!r}")
print("\n".join(out))
print("---- rangeStart:")
for r in root.iter("{%s}commentRangeStart"%W):
    print("start id", r.get("{%s}id"%W))
