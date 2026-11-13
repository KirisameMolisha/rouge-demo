import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.9.32.docx")
out=[]
for pi,p in enumerate(d.paragraphs):
    txt=""
    hit=[]
    for el in p._p.iter():
        if el.tag==qn("w:t"): txt+=el.text or ""
        if el.tag==qn("w:commentReference"): hit.append((el.get(qn("w:id")),len(txt)))
    if hit:
        out.append(f"para={pi} hits={hit} text={p.text!r}")
# font sizes sample
from collections import Counter
c=Counter()
for p in d.paragraphs:
    for r in p.runs:
        if r.font.size: c[r.font.size.pt]+=1
out.append("FONT SIZES: "+str(c.most_common(8)))
st=Counter(p.style.name for p in d.paragraphs)
out.append("STYLES: "+str(st.most_common(8)))
io.open(r"B:\Unity\Rouge\tools\ref32.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
