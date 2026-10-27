# -*- coding: utf-8 -*-
"""把 docx 的段落与表格按顺序导出为纯文本，便于比对。"""
import sys
from docx import Document
from docx.table import Table
from docx.text.paragraph import Paragraph
from docx.oxml.ns import qn


def iter_block_items(parent):
    body = parent.element.body
    for child in body.iterchildren():
        if child.tag == qn("w:p"):
            yield Paragraph(child, parent)
        elif child.tag == qn("w:tbl"):
            yield Table(child, parent)


def main(path, out):
    doc = Document(path)
    lines = []
    for block in iter_block_items(doc):
        if isinstance(block, Paragraph):
            txt = block.text.strip()
            if not txt:
                continue
            style = block.style.name if block.style is not None else ""
            lines.append(f"[{style}] {txt}")
        else:
            nrow = len(block.rows)
            ncol = len(block.columns)
            lines.append(f"<TABLE {nrow}x{ncol}>")
            for row in block.rows:
                cells = []
                seen = set()
                for c in row.cells:
                    if id(c._tc) in seen:
                        continue
                    seen.add(id(c._tc))
                    cells.append(c.text.replace("\n", " / ").strip())
                lines.append("  | " + " || ".join(cells))
            lines.append("</TABLE>")
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))
    print("wrote", out, "lines:", len(lines))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
