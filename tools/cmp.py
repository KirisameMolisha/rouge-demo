import io,re
def secs(p):
    out={}; cur='(head)'; buf=[]
    for ln in io.open(p,encoding='utf-8'):
        m=re.match(r'^\[Heading 1\] (.+)',ln.strip())
        if m:
            out[cur]=buf; cur=m.group(1).strip(); buf=[]
        else: buf.append(ln.strip())
    out[cur]=buf; return out
a=secs(r'B:\Unity\Rouge\tools\v05.txt'); b=secs(r'B:\Unity\Rouge\tools\v02.txt')
keys=list(dict.fromkeys(list(a)+list(b)))
for k in keys:
    la=len(a.get(k,[])); lb=len(b.get(k,[]))
    same = (a.get(k)==b.get(k))
    print(f"{'SAME' if same else 'DIFF'}  {la:3d} vs {lb:3d}  {k}")
