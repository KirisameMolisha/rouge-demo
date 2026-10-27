import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.6.docx")
kids=list(d.element.body.iterchildren())
def ptext(el):
    return "".join(n.text or "" for n in el.iter(qn("w:t")))
out=[]
for i,el in enumerate(kids):
    if el.tag.endswith("}p"):
        brs=[b.get(qn("w:type")) for b in el.iter(qn("w:br"))]
        if "page" in brs:
            ctx=[]
            for j in range(max(0,i-3), min(len(kids), i+3)):
                t=kids[j].tag.split("}")[1]
                ctx.append(f"{j}:{t}:{ptext(kids[j])[:36]!r}")
            out.append(f"idx={i} brs={brs} empty={ptext(el).strip()==''}\n  " + "\n  ".join(ctx))
io.open(r"B:\Unity\Rouge\tools\pg3.txt","w",encoding="utf-8").write("\n\n".join(out))
print("ok", len(out))
