#!/usr/bin/env python3
# 打 XAP：逐条 CreateEntry，条目名强制正斜杠（CreateFromDirectory 在 Windows 写 \，手机解不开）。
import os, sys, zipfile

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(HERE, "src")
dll, out = sys.argv[1], sys.argv[2]

# (zip 内路径, 本地文件)
entries = [
    # XAP 是 OPC 包：缺 [Content_Types].xml 时 Package.Open 失败，
    # 部署工具就报 "The package does not contain the expected manifest file"。
    # WP8.1 XAP 必须带 AppxManifest.xml，否则 AppDeployCmd 报
    # "The package does not contain the expected manifest file."
    # 让 AppDeployCmd 跳过 MDIL 再编译（见 src/MDILFileList.xml 注释）
    ("AppManifest.xaml", os.path.join(SRC, "AppManifest.xaml")),
    ("WMAppManifest.xml", os.path.join(SRC, "WMAppManifest.xml")),
    ("SChat.dll", dll),
    ("Assets/appbar-new.png", os.path.join(SRC, "Assets", "appbar-new.png")),
    ("Assets/appbar-search.png", os.path.join(SRC, "Assets", "appbar-search.png")),
    ("Assets/appbar-settings.png", os.path.join(SRC, "Assets", "appbar-settings.png")),
    ("Assets/appbar-me.png", os.path.join(SRC, "Assets", "appbar-me.png")),
    ("Assets/ApplicationIcon.png", os.path.join(SRC, "ApplicationIcon.png")),
    ("Assets/FlipCycleTileLarge.png", os.path.join(SRC, "FlipCycleTileLarge.png")),
    ("Assets/FlipCycleTileMedium.png", os.path.join(SRC, "FlipCycleTileMedium.png")),
    ("Assets/FlipCycleTileSmall.png", os.path.join(SRC, "FlipCycleTileSmall.png")),
    # WP8.1 启动必需：没有它应用起不来
    ("SplashScreenImage.jpg", os.path.join(SRC, "SplashScreenImage.jpg")),
]
# 固定时间戳（1980-01-01）让打包本身成为确定性的：
# mcs 出来的 DLL 会带随机 MVID，所以整个 XAP 做不到字节复现，
# 但至少不要额外引入"打包时间"这个变量。
FIXED = (1980, 1, 1, 0, 0, 0)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for arc, path in entries:
        assert os.path.exists(path), "缺文件: " + path
        name = arc.replace("\\", "/")
        data = open(path, "rb").read()
        zi = zipfile.ZipInfo(name, date_time=FIXED)
        zi.external_attr = 0o644 << 16
        zi.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(zi, data)
import hashlib
print("wrote", out, "sha256", hashlib.sha256(open(out, "rb").read()).hexdigest())
