# WP8.1 XAP 签名

| 文件 | 用途 |
|---|---|
| `SChatDev.cer` | 自签开发者证书（Thumbprint `88DD174CF034AC77231EDF93DF2EF3895B66C35C`，有效期至 2029-12-11） |
| `SChatDev.pfx` | 带私钥的证书，密码 `schat123`。**不入库**（.gitignore 已挡），本机留存 |
| `sign-xap.ps1` | 一键签名+验证脚本（在 Win11 上跑） |

## 签名

```powershell
# 在 Win11 上
& "C:\Program Files (x86)\Microsoft SDKs\Windows Phone\v8.1\Tools\XapSignTool\XapSignTool.exe" sign /v /f SChatDev.pfx /p schat123 /fd sha256 SChat-WP81.xap
```

## 两个必须知道的坑

1. **`.xap` 的签名需要 Silverlight 的 SIP 组件**（`xapauthenticodesip.dll`）。
   微软已全渠道下架 Silverlight，只有 Windows Update CDN 还活着。
   没有它 signtool 报 `This file format cannot be signed because it is not recognized`。
2. 现代 signtool 必须带 `/fd sha256`；verify 时选项顺序是 `verify /v /pa`（不能 `/pa /v`）。

## 验证

自签证书不在受信任根，`verify` 会报链不可信——这是正常的。
临时信任后能验过即说明签名本身正确。
