import zipfile
from lxml import etree
W="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
p=r"B:\Unity\Rouge-GDD-v0.9.21.docx"
with zipfile.ZipFile(p) as z:
    names=[n for n in z.namelist() if "comment" in n.lower()]
    root=etree.fromstring(z.read("word/comments.xml"))
    ids=[c.get("{%s}id"%W) for c in root]
    print("comment parts:", names)
    print("remaining ids:", ids)
from docx import Document
d=Document(p)
ps=d.paragraphs
for i in (112,113,118,119,120,124,127,128):
    print(i, ps[i].text[:70])
