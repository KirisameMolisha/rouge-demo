# -*- coding: utf-8 -*-
"""第二遍措辞修订：处理第一遍未命中的句子。"""
import io
from docx import Document

DST = r"B:\Unity\Rouge-GDD-v0.6.docx"

PAIRS = [
    ("为一件可能拿不到的东西，押上已经拿到的一切",
     "用已经获得的收益去换取可能拿不到的更高收益"),
    ("「贪还是走」那一刻消失——这是整个游戏的题眼",
     "「继续深入还是撤离」这个决策消失。这一决策是本作的核心"),
    ("依附腐化而生。腐化不在，赐福没有可付的代价，只剩白给数值",
     "依附腐化存在。腐化不在，赐福没有需要支付的代价，只剩无代价的数值提升"),
    ("工期约束下，面试官要看的不是砍了多少，而是按什么顺序验证。原表只有砍与不砍，没有「什么条件下加回来」，读者会理解为放弃，而不是有顺序的取舍",
     "工期约束下，面试官关注的是按什么顺序验证。原表只有砍与不砍，没有「什么条件下加回来」，读者容易理解成放弃"),
    ("原稿多处用比喻替代定义（门票、过路费、能量条、注脚、温床），读者需要猜测具体所指；对偶句把两个不同概念并列，容易混淆",
     "原稿多处用比喻替代定义，读者需要猜测具体所指；对偶句把两个不同概念并列，容易混淆"),
]


def iter_paras(doc):
    def walk(c):
        for p in c.paragraphs:
            yield p
        for t in c.tables:
            for row in t.rows:
                for cell in row.cells:
                    for p in walk(cell):
                        yield p
    yield from walk(doc)


def main():
    doc = Document(DST)
    n = 0
    for p in iter_paras(doc):
        runs = p.runs
        if not runs:
            continue
        full = "".join(r.text for r in runs)
        new = full
        for old, rep in PAIRS:
            if old in new:
                new = new.replace(old, rep)
        if new != full:
            runs[0].text = new
            for r in runs[1:]:
                r._element.getparent().remove(r._element)
            n += 1
    doc.save(DST)
    print("second pass rewritten:", n)


if __name__ == "__main__":
    main()
