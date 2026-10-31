# -*- coding: utf-8 -*-
import copy, zipfile, shutil, os, re
from docx import Document

SRC = r"B:\Unity\Rouge-GDD-v0.9.11.docx"
TMP = r"B:\Unity\Rouge\tools\_v0912_tmp.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.12.docx"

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
        if pred(ps[i]):
            return i
    return -1

i_shou = find(s33,s34, lambda p: p.text.strip().startswith("作用："))
i_ding = find(s33,s34, lambda p: p.text.strip().startswith("定位："))
i_mudi = find(s33,s34, lambda p: p.text.strip().startswith("设计目的："))
i_src  = find(s33,s34, lambda p: p.text.strip().startswith("三类来源"))
i_fuhua= find(s33,s34, lambda p: p.text.strip().startswith("腐化技能可以随时使用"))
i_all  = find(s33,s34, lambda p: p.text.strip().startswith("所有 build 只在本局有效"))
i_lizhi= find(s33,s34, lambda p: p.text.strip().startswith("理智不足时使用腐化技能"))
print("idx", i_shou,i_ding,i_mudi,i_src,i_fuhua,i_all,i_lizhi)

set_run(ps[i_shou], "作用：玩家通过在本局内获取 build 道具、接受赐福、解锁腐化技能来提升本局的战力，决定这一局能打到多深。")
set_run(ps[i_ding], "定位：局内战力层，生命周期为本局局内，撤离或死亡后清空。产出端依赖搜刮，消耗端是战斗。它与 3.4 永久成长并列，后者的生命周期直到佣兵真实死亡为止。")
set_run(ps[i_mudi], "设计目的：不仅仅是提供战斗快感，也要为搜刮服务——玩家越强，能打过的敌人越强，能搜到的物品就越好。它要制造的不只是「变强很爽」，还有「为了打到更好的东西，我必须先变强」。")
set_run(ps[i_src],  "三类来源：搜刮拾取的 build 道具（占背包格）、进入战场时接受的赐福（不占格）、腐化技能（不占格）。")
set_run(ps[i_fuhua],"腐化技能可以随时使用，使用时支付该技能自身的代价。不使用不产生任何代价。")
set_run(ps[i_all],  "所有 build 只在本局有效。撤离时 build 道具随背包带出并存入仓库，赐福与腐化技能随本局结束清空；死亡时全部清空。")
el = ps[i_lizhi]._p; el.getparent().remove(el)

for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            pr = row.cells[1].paragraphs[0]
            pr.runs[0].text = "v0.9.12（草稿）"
            for r in pr.runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.12", "2026-10-31",
                "3.3 按 6 条批注修订作用、定位、设计目的与两条系统规则；删除已失效的理智不足边界情况",
                "作用写成设计目的；定位未用生命周期表述；腐化技能代价写得过死"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""
d.save(TMP)

W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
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

d2 = Document(DST)
print("saved; paragraphs:", len(d2.paragraphs))
print("comments part left:", [n for n in zipfile.ZipFile(DST).namelist() if "comment" in n.lower() or "people" in n.lower()])
