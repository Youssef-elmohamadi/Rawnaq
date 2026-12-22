import json
import os
import sys
import time
import urllib.request
from pathlib import Path
import psutil
from PIL import Image, ImageDraw, ImageOps
from inference import load, process, ROOT

review = Path(sys.argv[1]) / Path(sys.argv[2]).stem
review.mkdir(parents=True, exist_ok=True)
proc = psutil.Process()
started = time.perf_counter()
session = load(sys.argv[2])
load_time = time.perf_counter() - started
print("Load", load_time, flush=True)
rows = []
sheet = Image.new("RGB",(880,1050),"#eff2f6")
samples = [
    "1505740420928-5e560c06d30e", "1526170375885-4d8ecf77b99f", "1542291026-7eec264c27ff",
    "1546868871-7041f2a55e12", "1548036328-c9fa89d128fa", "1583394838336-acd977736f90",
    "1584917865442-de89df76afd3", "1586495777744-4413f21062fa", "1600185365483-26d7a4cc7519",
    "1602143407151-7111542de6e8",
]
(ROOT/"samples").mkdir(exist_ok=True)
for i, name in enumerate(samples):
    path = ROOT/"samples"/(name+".jpg")
    if not path.exists():
        with urllib.request.urlopen(f"https://images.unsplash.com/photo-{name}?w=900&q=85&fit=max", timeout=30) as response:
            sample = response.read(12*1024*1024+1)
        if len(sample)>12*1024*1024:
            raise ValueError("Oversized benchmark sample")
        path.write_bytes(sample)
    data = path.read_bytes()
    start = time.perf_counter()
    cpu = sum(proc.cpu_times()[:2])
    try:
        options = dict(Format=1, Size=1200, Padding=80, Quality=88, Service=1)
        if i % 3 == 1:
            options.update(Style="studio",Reflection=True)
        elif i % 3 == 2:
            options.update(Style="gradient",Background="#ffffff",EndColor="#d1e3fa")
        result = process(session,data,options)
        duration = time.perf_counter()-start
        used = (sum(proc.cpu_times()[:2])-cpu)*100/duration/os.cpu_count()
        out = review/f"{i:02}-after.webp"
        out.write_bytes(result)
        (review/f"{i:02}-before.jpg").write_bytes(data)
        processed = Image.open(out)
        processed.load()
        assert processed.size==(1200,1200)
        row = dict(source=path.name,seconds=duration,cpu=used,bytes=len(result),size=processed.size)
        for k,im in enumerate((Image.open(path), processed)):
            im=ImageOps.contain(im.convert("RGBA"),(206,198))
            sheet.paste(im,((i%2)*440+k*212+(210-im.width)//2,(i//2)*210+(210-im.height)//2),im)
        sheet.save(review/"comparison.jpg",quality=92)
    except Exception as error:
        if not rows:
            import traceback
            traceback.print_exc()
        row = dict(source=path.name,error=type(error).__name__)
    rows.append(row)
    print(row,flush=True)
    (review/"results.json").write_text(json.dumps(dict(load=load_time, peakMiB=proc.memory_info().peak_wset/1048576,rows=rows),indent=2))
if any("error" in row for row in rows):
    sys.exit(1)
