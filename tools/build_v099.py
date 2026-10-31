# -*- coding: utf-8 -*-
import copy, io, shutil, zipfile, os, re
from docx import Document
from docx.shared import Pt
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

SRC = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
TMP = r"B:\Unity\Rouge\tools\_v099_tmp.docx"
DST = r"B:\Unity\Rouge-GDD-v0.9.9.docx"

d = Document(SRC)
body = d.element.body

bullet_tmpl = None
for p in d.paragraphs:
    if p.style.name == "List Bullet":
        bullet_tmpl = p._p
        break

def set_text(p, new):
    if not p.runs:
        return False
    p.runs[0].text = new
    for r in p.runs[1:]:
        r.text = ""
    return True

def mkbullet(text):
    el = copy.deepcopy(bullet_tmpl)
    for r in el.findall(qn("w:r")):
        el.remove(r)
    p = Paragraph(el, d)
    p.paragraph_format.space_after = Pt(2)
    p.paragraph_format.line_spacing = 1.25
    r2 = p.add_run(text)
    r2.font.name = "微软雅黑"
    r2._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), "微软雅黑")
    r2.font.size = Pt(11)
    return el

changes = []
for p in d.paragraphs:
    t = p.text.strip()
    if t.startswith("成长渴望决定玩家能走多深"):
        set_text(p, "成长渴望驱动玩家追求更强的战力，引导玩家为了变强去探索更深的区域、挑战更强的敌人。")
        changes.append("成长渴望")
    elif t.startswith("负责局内物品的临时所有权"):
        set_text(p, "负责局内物品的临时所有权、格位/堆叠/丢弃规则，并为死亡机制提供物品集合与清空/锁定/结算接口；"
                    "背包是死亡机制作用域的对象与载体，但不负责制定作用域规则（归 3.8 死亡机制）。"
                    "不负责撤离结算判定（归 3.7 撤离机制）、不负责物品经济定价。"
                    "容量不足的处理归本节，搜刮侧只负责「尝试放入」的接口。")
        changes.append("系统边界")
    elif t.startswith("每次只能拾取一件物品"):
        el = mkbullet("拾取堆叠物品时，先补满背包中已有的同类堆叠格；仍有剩余的，拆堆占用背包的空格；"
                      "背包没有空格时，装不下的部分保留在原容器中。")
        p._p.addnext(el)
        changes.append("堆叠溢出规则")
    elif t.startswith("丢弃随时可做，丢出的物品直接消失"):
        set_text(p, "丢弃随时可做，丢出的物品落在原地，可以重新拾取；离开该区域后消失。")
        changes.append("丢弃规则")
    elif t.startswith("一次拾取多件物品时中途占满"):
        set_text(p, "地上有 5 瓶药水、堆叠上限 3、背包只剩 1 个空格：先补满背包中已有的同类堆叠，剩余拆堆占满空格，最后仍装不下的留在容器里。")
        changes.append("边界情况2")

# 版本
for t in d.tables:
    for row in t.rows:
        if row.cells[0].text.strip() == "文档版本":
            row.cells[1].paragraphs[0].runs[0].text = "v0.9.9（草稿）"
            for r in row.cells[1].paragraphs[0].runs[1:]:
                r.text = ""
    if len(t.columns) == 4 and t.rows[0].cells[0].text.strip() == "版本":
        new_tr = copy.deepcopy(t.rows[-1]._tr)
        t.rows[-1]._tr.addnext(new_tr)
        cells = t.rows[-1].cells
        vals = ["v0.9.9", "2026-10-31",
                "按 4 条批注修订：成长渴望改为驱动/引导；背包系统边界明确为作用域载体；新增堆叠溢出规则；丢弃改为落地可拾回",
                "批注 0–3"]
        for i, v in enumerate(vals):
            for extra in cells[i].paragraphs[1:]:
                extra._p.getparent().remove(extra._p)
            pr = cells[i].paragraphs[0]
            pr.runs[0].text = v
            for r in pr.runs[1:]:
                r.text = ""

d.save(TMP)
print("stage1", changes)

# ---- 清除批注 ----
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
zin = zipfile.ZipFile(TMP, "r")
zout = zipfile.ZipFile(DST, "w", zipfile.ZIP_DEFLATED)
drop = {"word/comments.xml","word/commentsExtended.xml","word/commentsIds.xml","word/commentsExtensible.xml"}
for item in zin.infolist():
    if item.filename in drop:
        continue
    data = zin.read(item.filename)
    if item.filename == "word/document.xml":
        from lxml import etree
        root = etree.fromstring(data)
        n = 0
        for tag in ("commentRangeStart","commentRangeEnd"):
            for el in root.iter(W+tag):
                el.getparent().remove(el); n += 1
        for ref in list(root.iter(W+"commentReference")):
            run = ref.getparent()
            run.getparent().remove(run); n += 1
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename == "word/_rels/document.xml.rels":
        s = data.decode("utf-8")
        s = re.sub(r'<Relationship[^>]*Target="comments[^"]*"[^>]*/>', "", s)
        data = s.encode("utf-8")
    elif item.filename == "[Content_Types].xml":
        s = data.decode("utf-8")
        s = re.sub(r'<Override[^>]*PartName="/word/comments[^"]*"[^>]*/>', "", s)
        data = s.encode("utf-8")
    zout.writestr(item, data)
zout.close(); zin.close()
os.remove(TMP)

# 验证
z = zipfile.ZipFile(DST)
print("comments part left:", [n for n in z.namelist() if "comment" in n.lower()])
d2 = Document(DST)
print("paragraphs", len(d2.paragraphs))
