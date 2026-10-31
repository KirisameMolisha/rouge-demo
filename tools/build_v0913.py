# -*- coding: utf-8 -*-
import copy, zipfile, os, re
from docx import Document

SRC = r"B:\Unity\Rouge-GDD-v0.9.12.docx"
TMP = r"B:\Unity\Rouge\tools\_v0913_tmp.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.13.docx"

d = Document(SRC)
ps = d.paragraphs
def idx_head(prefix):
    for i,p in enumerate(ps):
        if p.style.name.startswith("Heading") and p.text.strip().startswith(prefix):
            return i
    return -1
s33, s34 = idx_head("3.3"), idx_head("3.4")

def set_run(p, new):
    if not p.runs:
        p.add_run(new); return
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""

def find(a,b,pred):
    for i in range(a,b):
        if pred(ps[i]): return i
    return -1

i_src = find(s33,s34, lambda p: p.text.strip().startswith("三类来源"))
i_all = find(s33,s34, lambda p: p.text.strip().startswith("所有 build 只在本局有效"))
i_land= find(s33,s34, lambda p: p.text.strip().startswith("落地相关内容"))
print("idx", i_src, i_all, i_land)

set_run(ps[i_src], "四类来源：搜刮拾取的 build 道具（占背包格）、进入战场时接受的赐福（不占格）、腐化技能（不占格）、特殊事件。")
set_run(ps[i_all], "所有 build 只在本局有效。撤离时 build 道具随背包带出并存入仓库，但不可再带入局内；赐福与腐化技能随本局结束清空；死亡时全部清空。")
set_run(ps[i_land], "落地相关内容：build 池规模、赐福出现频率与权重、同名道具的叠加或替换规则、腐化技能的代价、特殊事件的产出形式（是否占格、能否拒绝）。")

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.13（草稿）"
            for r in pr.runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.13", "2026-10-31",
                "3.3 新增第四类来源「特殊事件」；限定撤离带出的 build 道具不可再带入局内",
                "来源只有三类；带出后的用途未限定"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""
d.save(TMP)

zin = zipfile.ZipFile(TMP)
zout = zipfile.ZipFile(DST, "w", zipfile.ZIP_DEFLATED)
drop = {"word/comments.xml","word/commentsExtended.xml","word/commentsIds.xml","word/commentsExtensible.xml","word/people.xml"}
for item in zin.infolist():
    if item.filename in drop: continue
    data = zin.read(item.filename)
    if item.filename == "word/document.xml":
        s = data.decode("utf-8")
        s = re.sub(r'<w:commentRangeStart[^>]*/>', '', s)
        s = re.sub(r'<w:commentRangeEnd[^>]*/>', '', s)
        s = re.sub(r'<w:r>(?:(?!</w:r>).)*?<w:commentReference[^>]*/>(?:(?!</w:r>).)*?</w:r>', '', s, flags=re.S)
        s = re.sub(r'<w:commentReference[^>]*/>', '', s)
        data = s.encode("utf-8")
    if item.filename == "word/_rels/document.xml.rels":
        s = data.decode("utf-8")
        s = re.sub(r'<Relationship[^>]*Target="[^"]*(comments|people)[^"]*"[^>]*/>', '', s)
        data = s.encode("utf-8")
    if item.filename == "[Content_Types].xml":
        s = data.decode("utf-8")
        s = re.sub(r'<Override[^>]*PartName="/word/(comments[^"]*|people[^"]*)"[^>]*/>', '', s)
        data = s.encode("utf-8")
    zout.writestr(item, data)
zout.close(); zin.close()
os.remove(TMP)
print("saved; comments left:", [n for n in zipfile.ZipFile(DST).namelist() if "comment" in n.lower() or "people" in n.lower()])
