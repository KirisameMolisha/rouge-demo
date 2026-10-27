# -*- coding: utf-8 -*-
"""清除 docx 中的全部批注（引用 + 部件 + 关系 + 内容类型声明）。"""
import io
import re
import shutil
import zipfile
from lxml import etree

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
TMP = r"B:\Unity\Rouge\tools\_clean_tmp.docx"
W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
CT = "http://schemas.openxmlformats.org/package/2006/content-types"
REL = "http://schemas.openxmlformats.org/package/2006/relationships"

DROP_PARTS = {"word/comments.xml", "word/commentsExtended.xml", "word/commentsIds.xml"}

zin = zipfile.ZipFile(P)
items = [(i, zin.read(i.filename)) for i in zin.infolist()]
zin.close()

removed_refs = 0
out = []
for info, data in items:
    name = info.filename
    if name in DROP_PARTS:
        continue

    if name == "word/document.xml":
        root = etree.fromstring(data)
        for ref in list(root.iter("{%s}commentReference" % W)):
            run = ref.getparent()
            run.remove(ref)
            if len(run) == 0:
                parent = run.getparent()
                if parent is not None:
                    parent.remove(run)
            removed_refs += 1
        for tag in ("commentRangeStart", "commentRangeEnd"):
            for el in list(root.iter("{%s}%s" % (W, tag))):
                el.getparent().remove(el)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)

    elif name == "[Content_Types].xml":
        root = etree.fromstring(data)
        for ov in list(root.iter("{%s}Override" % CT)):
            if ov.get("PartName", "").lstrip("/") in DROP_PARTS:
                root.remove(ov)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)

    elif name == "word/_rels/document.xml.rels":
        root = etree.fromstring(data)
        for rel in list(root.iter("{%s}Relationship" % REL)):
            tgt = rel.get("Target", "")
            if "comments" in tgt:
                root.remove(rel)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)

    out.append((name, data))

with zipfile.ZipFile(TMP, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in out:
        z.writestr(name, data)

shutil.move(TMP, P)
print("removed comment refs:", removed_refs, "| parts left:", len(out))
