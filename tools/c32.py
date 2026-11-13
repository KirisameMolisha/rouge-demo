import io, zipfile, re
from docx import Document
p=r"B:\Unity\Rouge-GDD-v0.9.32.docx"
z=zipfile.ZipFile(p)
print([n for n in z.namelist() if "comment" in n.lower()])
d=Document(p)
out=[]
if "word/comments.xml" in z.namelist():
    c=z.read("word/comments.xml").decode("utf-8")
    for m in re.finditer(r'<w:comment [^>]*w:id="(\d+)"[^>]*w:author="([^"]*)"[^>]*w:date="([^"]*)"[^>]*>(.*?)</w:comment>', c, re.S):
        txt="".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", m.group(4), re.S))
        out.append(f"id={m.group(1)} date={m.group(3)} text={txt}")
# anchors
body=d.element.body
open_ids={}; res={}
for el in body.iter():
    if el.tag.endswith("commentRangeStart"):
        open_ids[el.get("{http://schemas.openxmlformats.org/wordprocessingml/2006/main}id")]=[]
    elif el.tag.endswith("commentRangeEnd"):
        cid=el.get("{http://schemas.openxmlformats.org/wordprocessingml/2006/main}id")
        if cid in open_ids: res[cid]="".join(open_ids.pop(cid))
    elif el.tag.endswith("}t"):
        for k in open_ids: open_ids[k].append(el.text or "")
for r in out:
    cid=r.split()[0].split("=")[1]
    out[out.index(r)]=r+f"\n    ANCHOR={res.get(cid,'(point)')!r}"
io.open(r"B:\Unity\Rouge\tools\cmt32.txt","w",encoding="utf-8").write("\n".join(out) if out else "NO COMMENTS")
print("comments:",len(out))
