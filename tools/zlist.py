import zipfile
z=zipfile.ZipFile(r"B:\Unity\Rouge-GDD-v0.6.docx")
print("\n".join(z.namelist()))
