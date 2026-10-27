# -*- coding: utf-8 -*-
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)

def iter_paras(doc):
    def walk(c):
        for p in c.paragraphs: yield p
        for t in c.tables:
            for row in t.rows:
                for cell in row.cells:
                    yield from walk(cell)
    yield from walk(doc)

def style(run, bold):
    run.bold = bold
    run.font.size = Pt(10.5)
    run.font.name = "微软雅黑"
    rpr = run._element.get_or_add_rPr()
    rf = rpr.find(qn("w:rFonts"))
    if rf is None:
        rf = rpr.makeelement(qn("w:rFonts"), {}); rpr.insert(0, rf)
    for a in ("w:ascii","w:hAnsi","w:eastAsia","w:cs"):
        rf.set(qn(a), "微软雅黑")

for p in iter_paras(d):
    full = "".join(r.text for r in p.runs)
    if full.startswith("一") and "简要介绍" in full and "经营阶段，你扮演据点领主" in full:
        head = "一　简要介绍"
        body = full.split("简要介绍", 1)[1].lstrip("　 ").strip()
        for r in list(p.runs):
            r._element.getparent().remove(r._element)
        r1 = p.add_run(head); style(r1, True)
        r2 = p.add_run(); r2.add_break()
        r3 = p.add_run(body); style(r3, False)
        print("rebuilt 简要介绍 paragraph")
        break
d.save(P)
