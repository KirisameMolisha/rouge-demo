import io
from docx import Document
from docx.oxml.ns import qn
d=Document(r"B:\Unity\Rouge-GDD-v0.6.docx")
def iter_paras(doc):
    def walk(c):
        for p in c.paragraphs: yield p
        for t in c.tables:
            for row in t.rows:
                for cell in row.cells:
                    yield from walk(cell)
    yield from walk(doc)
hits=[]
for p in iter_paras(d):
    t=p.text
    if "\u25b2" in t or "\u25b2" in "".join(r.text for r in p.runs):
        hits.append(repr(t[:80]))
    for r in p.runs:
        for ch in r.text:
            if ch in "\u25b2\u25b3":
                hits.append("RUNCHAR:"+repr(r.text[:60]))
io.open(r"B:\Unity\Rouge\tools\tri.txt","w",encoding="utf-8").write("\n".join(hits))
print("hits", len(hits))
