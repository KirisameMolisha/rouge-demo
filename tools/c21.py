import io, zipfile, re
p=r"B:\Unity\_归档\0.9.x\Rouge-GDD-v0.9.21.docx"
z=zipfile.ZipFile(p)
c=z.read("word/comments.xml").decode("utf-8")
out=[]
for m in re.finditer(r'<w:comment [^>]*w:id="(\d+)"[^>]*w:author="([^"]*)"[^>]*w:date="([^"]*)"[^>]*>(.*?)</w:comment>', c, re.S):
    txt="".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", m.group(4), re.S))
    out.append(f"id={m.group(1)} date={m.group(3)} text={txt}")
io.open(r"B:\Unity\Rouge\tools\cmt21.txt","w",encoding="utf-8").write("\n".join(out))
print(len(out))
