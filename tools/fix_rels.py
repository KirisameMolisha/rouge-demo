import re, zipfile, os, shutil
p=r"B:\Unity\Rouge-GDD-v0.8.1.docx"; tmp=p+".t"
zin=zipfile.ZipFile(p); zout=zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED)
for it in zin.infolist():
    data=zin.read(it.filename)
    if it.filename=="word/_rels/document.xml.rels":
        s=data.decode("utf-8")
        s=re.sub(r'<Relationship[^>]*Target="people\.xml"[^>]*/>','',s)
        data=s.encode("utf-8")
    zout.writestr(it,data)
zout.close(); zin.close(); os.replace(tmp,p)
print("patched")
