# -*- coding: utf-8 -*-
from docx import Document
P = r"B:\Unity\Rouge-GDD-v0.9.8.docx"
d = Document(P)
# 删除 3.1 边界情况里第三条（与系统规则重复）
target = "灵视不足时隐藏容器完全不可见，无法交互，也不会因为声响或敌人而暴露。"
n = 0
for p in list(d.paragraphs):
    if p.text.strip() == target:
        p._p.getparent().remove(p._p)
        n += 1
d.save(P)
print("removed", n)
