#!/usr/bin/env python3
# 打 XAP：逐条 CreateEntry，条目名强制正斜杠（CreateFromDirectory 在 Windows 写 \，手机解不开）。
import os, sys, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(HERE, "src")
dll, out = sys.argv[1], sys.argv[2]

# (zip 内路径, 本地文件)
entries = [
    ("AppManifest.xaml", os.path.join(SRC, "AppManifest.xaml")),
    ("WMAppManifest.xml", os.path.join(SRC, "WMAppManifest.xml")),
    ("SChat.dll", dll),
    ("Assets/ApplicationIcon.png", os.path.join(SRC, "ApplicationIcon.png")),
    ("Assets/FlipCycleTileLarge.png", os.path.join(SRC, "FlipCycleTileLarge.png")),
    ("Assets/FlipCycleTileMedium.png", os.path.join(SRC, "FlipCycleTileMedium.png")),
    ("Assets/FlipCycleTileSmall.png", os.path.join(SRC, "FlipCycleTileSmall.png")),
]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for arc, path in entries:
        assert os.path.exists(path), "缺文件: " + path
        z.write(path, arc.replace("\\", "/"))
print("wrote", out)
