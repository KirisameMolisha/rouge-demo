import zipfile, io, re
from lxml import etree
P=r"B:\Unity\Rouge-GDD-v0.6.docx"
z=zipfile.ZipFile(P)
xml=z.read("word/comments.xml")
root=etree.fromstring(xml)
ns={"w":"http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
out=[]
for c in root.findall("w:comment", ns):
    cid=c.get("{%s}id"%ns["w"]); au=c.get("{%s}author"%ns["w"]); dt=c.get("{%s}date"%ns["w"])
    txt="".join(t.text or "" for t in c.iter("{%s}t"%ns["w"]))
    out.append(f"id={cid} author={au} date={dt}\n  {txt}")
io.open(r"B:\Unity\Rouge\tools\comments.txt","w",encoding="utf-8").write("\n\n".join(out))
print("count", len(out))
