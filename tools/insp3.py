# -*- coding: utf-8 -*-
import io
from docx import Document
from docx.oxml.ns import qn
d = Document(r"B:\Unity\Rouge-GDD-v0.9.3.docx")
out=[]
for i,el in enumerate(d.element.body):
    if i in (54,55,80,84,85):
        tag=el.tag.split("}")[1]
        if tag=="p":
            p=el
            pPr = p.find(qn("w:pPr"))
            out.append(f"--- idx {i}  pPr={pPr.xml.replace(chr(10),' ') if pPr is not None else None}")
            r = p.find(qn("w:r"))
            if r is not None:
                rPr = r.find(qn("w:rPr"))
                out.append(f"    rPr={rPr.xml.replace(chr(10),' ') if rPr is not None else None}")
styles = [s.name for s in d.styles if s.type is not None]
out.append("STYLES: " + ", ".join(styles))
io.open(r"B:\Unity\Rouge\tools\ppr2.txt","w",encoding="utf-8").write("\n".join(out))
print("ok")
