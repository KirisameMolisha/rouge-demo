# -*- coding: utf-8 -*-
"""按用户批注改前四节（0 摘要 / 1 趣味假设 / 2 设计支柱 / 3 目标玩家）。"""
import io
from docx import Document
from docx.oxml.ns import qn

P = r"B:\Unity\Rouge-GDD-v0.6.docx"
d = Document(P)

LOG = []


def set_para(p, text):
    runs = p.runs
    if not runs:
        LOG.append("SKIP no-runs: " + text[:20])
        return False
    runs[0].text = text
    for r in runs[1:]:
        r._element.getparent().remove(r._element)
    LOG.append("OK " + text[:24])
    return True


def sub_para(p, old, new):
    full = "".join(r.text for r in p.runs)
    if old not in full:
        return False
    return set_para(p, full.replace(old, new))


def all_paras(doc):
    def walk(c):
        for p in c.paragraphs:
            yield p
        for t in c.tables:
            for row in t.rows:
                for cell in row.cells:
                    yield from walk(cell)
    yield from walk(doc)


# ---- 批注 1：项目大概 · 简要介绍，补领主/佣兵框架
for p in all_paras(d):
    if "你扮演一名下潜者，进入" in "".join(r.text for r in p.runs):
        sub_para(p, "你扮演一名下潜者，进入",
                 "经营阶段，你扮演据点领主，招募佣兵、准备装备；战斗阶段，你控制一名佣兵下潜，进入")
        break

# ---- 批注 2：删除摘要「一句话结论」整行
for t in d.tables:
    hit = None
    for row in t.rows:
        first = row.cells[0].text.strip()
        if first == "一句话结论":
            hit = row
            break
    if hit is not None:
        hit._element.getparent().remove(hit._element)
        LOG.append("OK deleted row: 一句话结论")
        break

# ---- 批注 3：趣味假设改为「抉择」
for p in all_paras(d):
    full = "".join(r.text for r in p.runs)
    if full.startswith("这游戏好玩的核心是：玩家在信息不全的情况下"):
        set_para(p, "这游戏好玩的核心是：玩家需要不断做抉择，选更优的策略。"
                    "选最安全的道路，成长速度跟不上怪物的成长；"
                    "选激进的策略，能拿到更多资源，代价可能是角色死在这一局。")
        break

# ---- 批注 4：以下围绕新趣味假设自洽（怎么算被推翻 / 支柱二）
for p in all_paras(d):
    full = "".join(r.text for r in p.runs)
    if full.startswith("如果试玩中玩家每次都直奔撤离点"):
        set_para(p, "如果试玩中玩家永远只选同一条路——要么每次都直奔撤离点，"
                    "要么每次都硬闯到死——说明抉择不成立，风险设计只是摆设。")
        break

for p in all_paras(d):
    full = "".join(r.text for r in p.runs)
    if full.strip() == "「我这套 build 能打穿刚才打不过的东西」":
        set_para(p, "「不往前走，就打不过后面的东西」")
        break

# ---- 批注 5/6：目标玩家对齐摘要、去掉岁数
for p in all_paras(d):
    full = "".join(r.text for r in p.runs)
    if full.startswith("25–35 岁，玩过《逃离塔科夫》"):
        set_para(p, "玩过肉鸽构筑，想要以肉鸽构筑为主，同时希望有养成、经营等复合体验；"
                    "每天能挤出 1 小时，但很少有整块 3 小时。")
        break

d.save(P)
io.open(r"B:\Unity\Rouge\tools\annot_log.txt", "w", encoding="utf-8").write("\n".join(LOG))
print("\n".join(LOG))
