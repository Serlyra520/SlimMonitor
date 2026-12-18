"""将 resources/assets/app.svg 渲染成 Windows 多尺寸图标，依赖 librsvg。"""
import struct
import subprocess
from pathlib import Path

source = Path(__file__).resolve().parents[1] / "resources/assets/app.svg"
sizes = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
frames = [subprocess.check_output(["rsvg-convert", "-w", str(n), "-h", str(n), source]) for n in sizes]
with source.with_suffix(".ico").open("wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + len(frames) * 16
    for n, frame in zip(sizes, frames):
        f.write(struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(frame), offset))
        offset += len(frame)
    f.writelines(frames)
