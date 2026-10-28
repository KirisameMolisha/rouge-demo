# -*- coding: utf-8 -*-
"""按 v0.8 的 9 条批注生成 v0.8.1。只改前四节 + 重编号 + 改名 + 删试玩计划。"""
import io, os, re, zipfile
from copy import deepcopy
from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph
from docx.table import Table

SRC = r"B:\Unity\Rouge-GDD-v0.8-用户修改意见版本.docx"
DST = r"B:\Unity\Rouge-GDD-v0.8.1.docx"

doc = Document(SRC)
body = doc.element.body
K = list(body.iterchildren())
log = []


def set_text(p_el, text):
    p = Paragraph(p_el, doc)
    rs = p.runs
    if not rs:
        p.add_run(text)
        return
    rs[0].text = text
    for r in rs[1:]:
        r._r.getparent().remove(r._r)


def clone_after(src_el, text):
    new = deepcopy(src_el)
    set_text(new, text)
    src_el.addnext(new)
    return new


def kill(*els):
    for e in els:
        if e is not None and e.getparent() is not None:
            e.getparent().remove(e)


def cell_set(c, text):
    p = c.paragraphs[0]
    set_text(p._p, text)
    for extra in c.paragraphs[1:]:
        extra._p.getparent().remove(extra._p)


# ---------- 1. 删除整节 ----------
kill(*K[33:37])            # 1. 趣味假设（H1 + 说明 + 表 + 常见错误）
kill(*K[45:48])            # 3. 目标玩家与使用场景
kill(*K[129:143])          # 10. 试玩计划
log.append("删除 §1 趣味假设、§3 目标玩家、§10 试玩计划")

# ---------- 2. §4 内部清理 ----------
kill(K[50])                          # 【本节已重写】
kill(*K[57:60])                      # （三）段内与段末
kill(*K[60:64])                      # （四）回收点
kill(*K[64:67])                      # （五）两条 build 线
kill(*K[67:70])                      # （六）San 决定区域
log.append("§4 删除：段内段末、回收点、两条 build 线、San 决定区域")

# ---------- 3. 摘要表插入趣味假设行 ----------
t0 = Table(K[32], doc)
tr = deepcopy(t0.rows[5]._tr)        # 目标玩家 行
t0.rows[5]._tr.addnext(tr)
newrow = t0.rows[6]
cell_set(newrow.cells[0], "趣味假设")
cell_set(newrow.cells[1], "玩家需要在游戏进程中不断做抉择，面对成长和资源选择更优的策略。"
                          "选最安全的道路，成长速度跟不上怪物的成长；选激进的策略，能拿到更多资源，"
                          "代价可能是角色死在这一局。")
log.append("趣味假设行并入摘要表，位于「目标玩家」下一行")

# ---------- 4. §2 设计支柱 重写 ----------
set_text(K[37], "1. 设计支柱")
set_text(K[38], "三条支柱分别对应三种玩家动机：贪婪、成长渴望、死亡压力。它们作用于不同环节，并且互相约束。")
set_text(K[40], "1.1　三条支柱的分工")
set_text(K[41], "贪婪决定玩家为什么往深处走。高价值物品集中在强敌与深处，玩家为了拿到它们必须往里走。")
set_text(K[42], "成长渴望决定玩家能走多深。战力提升之后，玩家才敢进入更深、敌人更强的区域。")
set_text(K[43], "死亡压力决定玩家最多敢走多深。角色永久死亡，玩家因此不能探索全部区域、不能与所有敌人交战、"
                "不能带走全部物品，也不能同时要所有 build。")
anchor = clone_after(K[43], "回避与战斗是同一压力下的两种应对：打不过就绕开，绕不过就交战。")
clone_after(anchor, "1.2　支柱的用法").getparent().remove(anchor)
# 上面一行只是取样式：真正插入 H3 用 K[44] 的样式
h3src = K[40]
h3new = deepcopy(h3src)
set_text(h3new, "1.2　支柱的用法")
K[44].addprevious(h3new)
set_text(K[44], "拿任何一个功能来问「它服务哪条支柱」。答不出来的功能，删掉。")
log.append("§2 重写为 1.1 分工 / 1.2 用法")

# ---------- 5. §4 核心循环 重写为三层 ----------
set_text(K[48], "2. 核心循环")
set_text(K[49], "循环分三层：瞬时循环、单局循环、多局循环。三层的周期不同，承担的职能不同。")
set_text(K[52], "这一层记录玩家每个动作带来的即时变化。")
set_text(K[54], "（二）单局循环（8 分钟）")
set_text(K[56], "段数按结构划分，不写死时间轴。Demo 先按 3 段做；试玩后如果玩家来不及反应，"
                "就把 A 段压成 1 分钟、C 段拉长。")
set_text(K[70], "（三）多局循环（小时到周）")
set_text(K[72], "（四）决策点清单")

# 瞬时循环表：把「在回收点存包」换成「拾取物品」
t1 = Table(K[53], doc)
cell_set(t1.rows[5].cells[0], "拾取物品")
cell_set(t1.rows[5].cells[1], "物品图标飞入背包 + 占格提示")
cell_set(t1.rows[5].cells[2], "背包占格 +N")
cell_set(t1.rows[5].cells[3], "小于 300ms")

# 单局循环表：去掉回收点与 San 列，改为 5 列
t2 = Table(K[55], doc)
data = [
    ["阶段", "时长", "玩家在做什么", "压力来源", "本段产出"],
    ["A　外围", "2 min", "清杂兵、开低价值容器、攒第一件 build 件", "信息不足，不知道哪条路值得走", "低价值物资与基础 build 件"],
    ["B　污染带", "2.5 min", "打污染敌人、捡腐化 build 件、压低理智开隐藏区", "背包开始满，理智开始下降", "腐化 build 件与隐藏区物资"],
    ["C　深渊", "2.5 min", "精英战、拿成型件、检验两条 build", "死亡风险陡增", "成型 build 件与高价值物资"],
    ["撤离", "1 min", "读条，读条期间敌人会来", "读条被打断则本局收益归零", "本局收益结算入库"],
]
for r, row in enumerate(data):
    for c, val in enumerate(row):
        cell_set(t2.rows[r].cells[c], val)
log.append("§4 重写为瞬时 / 单局 / 多局三层，保留决策点清单")

# ---------- 6. 目录重写 ----------
toc = ["0  一页纸摘要", "1  设计支柱", "2  核心循环", "3  核心机制规格", "4  数值与调参表",
       "5  经济系统：产出与消耗", "6  系统交互矩阵", "7  Demo 内容控制",
       "8  已知风险与未解决问题", "9  附录 A：参考作品拆解", "10  附录 B：版本记录"]
for i, txt in enumerate(toc):
    set_text(K[10 + i], txt)
kill(*K[21:24])
log.append("目录重建为 0–10")

# ---------- 7. 章节重新编号 ----------
h1map = {75: "3. 核心机制规格", 93: "4. 数值与调参表", 97: "5. 经济系统：产出与消耗",
         101: "6. 系统交互矩阵", 105: "7. Demo 内容控制",
         143: "8. 已知风险与未解决问题", 146: "9. 附录 A：参考作品拆解",
         149: "10. 附录 B：版本记录"}
for i, t in h1map.items():
    set_text(K[i], t)

h3map = {78: "3.1　搜刮与背包（方向已定，细则待定）", 80: "3.2　撤离（方向已定，细则待定）",
         82: "3.3　理智与腐化（已定稿）", 84: "3.4　赐福与局内 build（已定稿）",
         86: "3.5　精英怪（已定稿）", 88: "3.6　局外成长（已定稿）",
         90: "3.7　战斗与敌人分层（待审 · 原第 3 章）",
         107: "7.1　三档范围", 112: "7.2　必要件：缺一样，假设就不成立",
         116: "7.3　砍掉的系统", 119: "7.4　分档交付矩阵", 122: "7.5　「做完」的定义"}
for i, t in h3map.items():
    set_text(K[i], t)
log.append("章节号 0–10 与子节 3.x / 7.x 重排")

# ---------- 8. 交叉引用修正 ----------
set_text(K[77], "【本节现状】3.3–3.6 已定稿；3.1、3.2 只定了方向，细则待你拍；"
                "3.7 是原第 3 章的战斗内容，未经你确认，标记为待审。")
set_text(K[102], "【填写说明】行和列都是你的系统，交叉格写三选一：预期内 / 可接受 / 会打架。"
                 "标了「会打架」的格子，必须在第八节写出处理方案。")
set_text(K[110], "第 2 节的核心循环按 A 档描述（3 段 + 撤离）。正文描述产品形态，本节描述交付边界。")
set_text(K[113], "从摘要里的趣味假设反推，下面 5 项没有简化版：要么在，要么换游戏。")
set_text(K[120], "7.3 说明为什么砍，下表说明每一档具体做到哪一步。同一行在 B 档与 C 档之间的差别，"
                 "通常是数量与规则，不是系统在不在。")
set_text(K[127], "试玩中没有出现「每次都直奔撤离点」与「背包长期空一半」这两种行为")
log.append("交叉引用同步修正")

# ---------- 9. 封面版本号 ----------
t3 = Table(K[5], doc)
for row in t3.rows:
    k = row.cells[0].text.strip()
    if k == "文档版本":
        cell_set(row.cells[1], "v0.8.1")
    elif k == "日期":
        cell_set(row.cells[1], "2026-10-28")
log.append("封面版本号 v0.8.1 / 2026-10-28")

# ---------- 10. 版本记录追加 ----------
t4 = Table(K[150], doc)
tr = deepcopy(t4.rows[-1]._tr)
t4.rows[-1]._tr.addnext(tr)
last = t4.rows[-1]
cell_set(last.cells[0], "v0.8.1")
cell_set(last.cells[1], "2026-10-28")
cell_set(last.cells[2], "按批注重构前四节：删除趣味假设、目标玩家两节；趣味假设行并入摘要表；"
                        "设计支柱重写为「分工」与「用法」；核心循环重写为瞬时 / 单局 / 多局三层；"
                        "第 9 节更名为 Demo 内容控制；删除试玩计划；全文重新编号")
cell_set(last.cells[3], "作者批注 0–8")
log.append("版本记录追加 v0.8.1")

doc.save(DST)

# ---------- 11. 清除批注 ----------
tmp = DST + ".tmp"
zin = zipfile.ZipFile(DST, "r")
zout = zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED)
drop = {"word/comments.xml", "word/commentsExtended.xml", "word/people.xml"}
for item in zin.infolist():
    if item.filename in drop:
        continue
    data = zin.read(item.filename)
    if item.filename == "word/document.xml":
        from lxml import etree
        W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
        root = etree.fromstring(data)
        for tag in ("commentRangeStart", "commentRangeEnd", "commentReference"):
            for e in root.findall(".//{%s}%s" % (W, tag)):
                e.getparent().remove(e)
        # 删除只含 commentReference 的空 run
        for r in root.findall(".//{%s}r" % W):
            if len(r) == 0:
                r.getparent().remove(r)
        data = etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)
    elif item.filename == "word/_rels/document.xml.rels":
        txt = data.decode("utf-8")
        txt = re.sub(r'<Relationship[^>]*Target="comments(Extended)?\.xml"[^>]*/>', "", txt)
        data = txt.encode("utf-8")
    elif item.filename == "[Content_Types].xml":
        txt = data.decode("utf-8")
        txt = re.sub(r'<Override[^>]*PartName="/word/comments(Extended)?\.xml"[^>]*/>', "", txt)
        txt = re.sub(r'<Override[^>]*PartName="/word/people\.xml"[^>]*/>', "", txt)
        data = txt.encode("utf-8")
    zout.writestr(item, data)
zout.close(); zin.close()
os.replace(tmp, DST)

print("\n".join("- " + s for s in log))
print("saved:", DST, os.path.getsize(DST), "bytes")
