from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.9.25.docx")
body=d.element.body
out=[]
for i,el in enumerate(body):
    tag=el.tag.split("}")[-1]
    if tag=="p":
        txt="".join(t.text or "" for t in el.iter(qn("w:t")))
        st=el.find(qn("w:pPr"))
        sty=""
        if st is not None:
            s=st.find(qn("w:pStyle"))
            if s is not None: sty=s.get(qn("w:val"))
        if 225 <= i <= 250: out.append(f"{i} P[{sty}] {txt[:70]}")
    else:
        if 225 <= i <= 250: out.append(f"{i} <{tag}>")
open(r"B:\Unity\Rouge\tools\tail25.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
