import zipfile
from lxml import etree
W='{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
NS={'w':'http://schemas.openxmlformats.org/wordprocessingml/2006/main'}
f=r"B:\Unity\Rouge-GDD-v0.9.15.docx"
z=zipfile.ZipFile(f)
cm=etree.fromstring(z.read('word/comments.xml'))
doc=etree.fromstring(z.read('word/document.xml'))

# 收集 commentRangeStart 到 End 之间的文本
anchors={}
body=doc.find('w:body',NS)
def collect_text(el):
    return ''.join(t.text or '' for t in el.iter(W+'t'))
# 遍历 body 直接子元素顺序，跟踪打开的 comment
open_ids=[]
for child in body:
    for tag in child.iter():
        if tag.tag==W+'commentRangeStart':
            open_ids.append(tag.get(W+'id'))
        elif tag.tag==W+'commentRangeEnd':
            cid=tag.get(W+'id')
            if cid in open_ids: open_ids.remove(cid)
    txt=collect_text(child)
    for cid in open_ids:
        anchors.setdefault(cid,'')
        anchors[cid]+=txt

lines=[]
for c in cm.findall('w:comment',NS):
    cid=c.get(W+'id'); au=c.get(W+'author'); dt=c.get(W+'date')
    txt=''.join(t.text or '' for t in c.iter(W+'t'))
    lines.append(f"[{cid}] {au} {dt}\n批注: {txt}\n锚点: {anchors.get(cid,'(未找到)')[:200]}\n")
open(r"B:\Unity\Rouge\tools\comments_now.txt","w",encoding="utf-8").write("\n".join(lines))
print("ok", len(lines))
