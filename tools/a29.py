import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.9.29.docx")
body=d.element.body
open_ids={}
cur=None
res={}
for el in body.iter():
    tag=el.tag
    if tag==qn("w:commentRangeStart"):
        cid=el.get(qn("w:id")); open_ids[cid]=[]; cur=cid
    elif tag==qn("w:commentRangeEnd"):
        cid=el.get(qn("w:id"))
        if cid in open_ids:
            res[cid]="".join(open_ids.pop(cid))
        cur=None
    elif tag==qn("w:t"):
        if open_ids:
            for k in open_ids: open_ids[k].append(el.text or "")
out=[f"id={k} anchor={v!r}" for k,v in sorted(res.items(), key=lambda x:int(x[0]))]
io.open(r"B:\Unity\Rouge\tools\anc29.txt","w",encoding="utf-8").write("\n".join(out))
print("ok",len(res))
