from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
P=r"B:\Unity\Rouge-GDD-v0.8.1.docx"
d=Document(P); n=0
els=list(d.element.body.iterchildren())
for i,e in enumerate(els[:-1]):
    if e.tag==qn("w:p") and els[i+1].tag==qn("w:tbl"):
        Paragraph(e,d).paragraph_format.keep_with_next=True; n+=1
d.save(P); print("para-before-table",n)
