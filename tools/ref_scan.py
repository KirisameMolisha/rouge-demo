# -*- coding: utf-8 -*-
import io
from docx import Document
d=Document(r"B:\Unity\Rouge-GDD-v0.9.13.docx")
out=[]
out.append("=== §3 及后续标题结构 ===")
for i,p in enumerate(d.paragraphs):
    if p.style.name.startswith("Heading"):
        out.append(f"{i:3d} [{p.style.name}] {p.text.strip()}")
out.append("")
out.append("=== 提到 灵视/畸变体/疯子学者/双轴/两条路线/知识 的段落 ===")
kw=("灵视","畸变","疯子","双轴","两条路线","知识","禁忌","两条轴","失控","堕落")
for i,p in enumerate(d.paragraphs):
    t=p.text.strip()
    if any(k in t for k in kw):
        out.append(f"{i:3d} [{p.style.name}] {t[:180]}")
out.append("")
out.append("=== 表格中的相关行 ===")
for ti,t in enumerate(d.tables):
    for ri,r in enumerate(t.rows):
        line=" | ".join(c.text.strip().replace("\n","/") for c in r.cells)
        if any(k in line for k in kw):
            out.append(f"T{ti}r{ri} | {line[:220]}")
io.open(r"B:\Unity\Rouge\tools\ref_scan.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
