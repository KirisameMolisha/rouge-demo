import io, zipfile, re
from docx import Document
from docx.oxml.ns import qn
p=r"B:\Unity\Rouge-GDD-v0.9.29.docx"
z=zipfile.ZipFile(p)
print([n for n in z.namelist() if "comment" in n.lower() or "people" in n.lower()])
d=Document(p)
body=d.element.body
tmap={}
for t in body.iter(qn("w:t")):
    tmap[id(t)]=t.text or ""
paras=list(d.paragraphs)
# map paragraph -> text
ptxt={}
for i,pp in enumerate(paras):
    ptxt[i]=pp.text
out=[]
if "word/comments.xml" in z.namelist():
    c=z.read("word/comments.xml").decode("utf-8")
    for m in re.finditer(r'<w:comment [^>]*w:id="(\d+)"[^>]*w:author="([^"]*)"[^>]*w:date="([^"]*)"[^>]*>(.*?)</w:comment>', c, re.S):
        cid,auth,date,inner=m.group(1),m.group(2),m.group(3),m.group(4)
        txt="".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", inner, re.S))
        out.append(f"id={cid} author={auth} date={date} text={txt}")
# anchors
cur={}
for el in body.iter():
    if el.tag==qn("w:commentRangeStart"):
        cur[el.get(qn("w:id"))]=""
    elif el.tag==qn("w:t"):
        pass
io.open(r"B:\Unity\Rouge\tools\cmt29.txt","w",encoding="utf-8").write("\n".join(out) if out else "NO COMMENTS")
print("comments:",len(out))
