"""One private stdio channel, one CPU session. Never accept image paths from a job."""
import hashlib
import io
import json
import os
import sys
import warnings
from pathlib import Path

import numpy as np
import onnxruntime as ort
from PIL import Image, ImageChops, ImageDraw, ImageEnhance, ImageFilter, ImageOps

ROOT = Path(os.environ["LOCALAPPDATA"]) / "Rawnaq/ImageWorker"
HASH = {"model.onnx": "5600024376f572a557870a5eb0afb1e5961636bef4e1e22132025467d0f03333",
        "model_fp16.onnx": "d39b897ceb16ae654c1731f3dba0cf9b368d9cae74b5a57459b455cc8bfec402"}
LIMIT = 12 * 1024 * 1024
Image.MAX_IMAGE_PIXELS = 12_000_000
warnings.simplefilter("error", Image.DecompressionBombWarning)


def load(name="model.onnx"):
    path = ROOT / "models" / name
    with path.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != HASH[name]:
            raise ValueError("Model integrity check failed")
    options = ort.SessionOptions()
    options.intra_op_num_threads = 2
    options.inter_op_num_threads = 1
    options.add_session_config_entry("session.intra_op.allow_spinning", "0")
    options.enable_cpu_mem_arena = False
    options.enable_mem_pattern = False
    options.log_severity_level = 3
    return ort.InferenceSession(str(path), options, providers=["CPUExecutionProvider"])


def segment(session, rgb):
    x = np.asarray(rgb.resize((1024, 1024), Image.Resampling.BILINEAR), dtype=np.float32) / 255
    x -= [.485, .456, .406]
    x /= [.229, .224, .225]
    y = session.run(["output_image"], {"input_image": x.transpose(2, 0, 1)[None]})[0][0, 0]
    if not np.isfinite(y).all():
        raise ValueError("Invalid mask")
    if y.min() < 0 or y.max() > 1:
        y = 1 / (1 + np.exp(-np.clip(y, -30, 30)))
    if y.max() < .65 or y.mean() > .995:
        raise ValueError("Ambiguous mask")
    mask = Image.fromarray((np.clip((y - .015) / .97, 0, 1) * 255).astype(np.uint8))
    return mask.resize(rgb.size, Image.Resampling.LANCZOS)


def compose(product, size, style, color, end, reflection):
    if style == "studio":
        shade = Image.radial_gradient("L").resize((size, size))
        base = ImageOps.colorize(shade, color, end).convert("RGBA")
    elif style == "gradient":
        base = ImageOps.colorize(Image.linear_gradient("L"), color, end).resize((size, size)).convert("RGBA")
    else:
        base = Image.new("RGBA", (size, size), color)
    x, y = (size-product.width)//2, (size-product.height)//2
    bottom = y + product.height
    if reflection and bottom < size:
        mirror = ImageOps.flip(product).crop((0, 0, product.width, min(size-bottom, product.height)))
        fade = ImageOps.flip(Image.linear_gradient("L")).resize(mirror.size).point(lambda i: i*.15)
        mirror.putalpha(ImageChops.multiply(mirror.getchannel("A"), fade))
        base.alpha_composite(mirror, (x, bottom))
    if style == "studio":
        shadow = Image.new("RGBA", base.size)
        ImageDraw.Draw(shadow).ellipse((x+product.width*.13, bottom-size*.023,
                                       x+product.width*.87, bottom+size*.018), fill=(18, 24, 34, 75))
        base.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(size*.015)))
    base.alpha_composite(product, (x, y))
    return base


def process(session, data, opt):
    if not 0 < len(data) <= LIMIT:
        raise ValueError("Size")
    size, pad, quality = opt["Size"], opt["Padding"], opt["Quality"]
    fmt = {1:"WEBP", 2:"PNG", 3:"JPEG"}[opt["Format"]]
    service = opt["Service"]
    if not (128 <= size <= 2400 and 0 <= pad <= size//4 and 35 <= quality <= 100 and service in (1,2,3,5)):
        raise ValueError("Options")
    with Image.open(io.BytesIO(data), formats=["JPEG","PNG","WEBP"]) as original:
        if max(original.size)>6000 or getattr(original, "n_frames", 1) != 1:
            raise ValueError("Geometry")
        oriented = ImageOps.exif_transpose(original).convert("RGBA")
    oriented.info.clear()
    rgb = oriented.convert("RGB")
    alpha = oriented.getchannel("A")
    if service in (1,5) and alpha.getextrema()[0] == 255:
        alpha = segment(session, rgb)
    if service in (2,3):
        light = opt.get("Brightness") or (4 if service == 3 else 2)
        contrast = opt.get("Contrast") or 3
        rgb = ImageEnhance.Brightness(rgb).enhance(1+light/100)
        rgb = ImageEnhance.Contrast(rgb).enhance(1+contrast/100)
        if service == 2:
            rgb = Image.blend(rgb, rgb.filter(ImageFilter.MedianFilter(3)), .14)
            rgb = rgb.filter(ImageFilter.UnsharpMask(radius=1.1, percent=42, threshold=5))
    bounds = alpha.point(lambda a: 255 if a>4 else 0).getbbox()
    if not bounds:
        raise ValueError("Empty foreground")
    rgb.putalpha(alpha)
    product = rgb.crop(bounds)
    scale = (size-2*pad)/max(product.size)
    product = product.resize(tuple(max(1,round(v*scale)) for v in product.size), Image.Resampling.LANCZOS)
    color = opt.get("Background") or ("white" if fmt=="JPEG" or opt.get("Style") else (0,0,0,0))
    result = compose(product, size, opt.get("Style"), color, opt.get("EndColor") or "#d8e1eb", opt.get("Reflection",False))
    if fmt == "JPEG":
        result = result.convert("RGB")
    stream = io.BytesIO()
    result.save(stream, fmt, quality=quality)
    if not 0 < stream.tell() <= LIMIT:
        raise ValueError("Output size")
    return stream.getvalue()


if __name__ == "__main__":
    session = load()
    print("ready", flush=True)
    while line := sys.stdin.buffer.readline(4096):
        meta = json.loads(line)
        length = meta["Length"]
        if not 0 < length <= LIMIT:
            sys.exit(2)
        data = sys.stdin.buffer.read(length)
        if len(data) != length:
            sys.exit(2)
        try:
            output = process(session, data, meta)
        except (ValueError, OSError, SyntaxError, Image.DecompressionBombError, Image.DecompressionBombWarning):
            output = b""
        print(len(output), flush=True)
        sys.stdout.buffer.write(output)
        sys.stdout.buffer.flush()
        del data, output
