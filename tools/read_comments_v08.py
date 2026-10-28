import io, zipfile, re
from lxml import etree

W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
def q(t): return "{%s}%s" % (W, t)

path = r"B:\Unity\Rouge-GDD-v0.8-用户修改意见版本.docx"
z = zipfile.ZipFile(path)
names = z.namelist()
out = []
out.append("== zip entries ==")
out.append("\n".join(n for n in names if n.startswith("word/")))

if "word/comments.xml" in names:
    croot = etree.fromstring(z.read("word/comments.xml"))
    comments = {}
    for c in croot.iter(q("comment")):
        cid = c.get(q("id"))
        author = c.get(q("author"))
        date = c.get(q("date"))
        txt = "".join(t.text or "" for t in c.iter(q("t")))
        comments[cid] = (author, date, txt)
    out.append("\n== comments (%d) ==" % len(comments))
    for cid,(a,d,t) in comments.items():
        out.append("[%s] author=%s date=%s\n    %s" % (cid, a, d, t))
else:
    comments = {}
    out.append("\n== NO comments.xml ==")

doc = etree.fromstring(z.read("word/document.xml"))
# build paragraph text index
paras = []
for p in doc.iter(q("p")):
    txt = "".join(t.text or "" for t in p.iter(q("t")))
    paras.append(txt)

out.append("\n== anchored text ==")
# walk in document order, track open comment ids
body = doc.find(q("body"))
stack = {}
anchors = {}
def walk(el):
    for ch in el:
        tag = ch.tag
        if tag == q("commentRangeStart"):
            cid = ch.get(q("id"))
            stack.setdefault(cid, []).append([])
        elif tag == q("commentRangeEnd"):
            cid = ch.get(q("id"))
            if cid in stack and stack[cid]:
                anchors.setdefault(cid, []).append("".join(stack[cid].pop()))
        elif tag == q("t"):
            for cid in stack:
                if stack[cid]:
                    stack[cid][-1].append(ch.text or "")
        elif tag == q("p") or tag == q("tbl") or tag == q("tr") or tag == q("tc"):
            walk(ch)
        else:
            if len(ch):
                walk(ch)
walk(body)
for cid in sorted(anchors, key=lambda x: int(x)):
    for a in anchors[cid]:
        out.append("[%s] -> %s" % (cid, a[:400]))

io.open(r"B:\Unity\Rouge\tools\comments_v08.txt","w",encoding="utf-8").write("\n".join(out))
print("comments:", len(comments))
