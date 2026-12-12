# 当前进度

## 已完成
- UWP 代码移植（`SChatUwp.cs`，9,945 行，真实类型检查 0 错误）
- 工程文件：`SChat.Uwp.csproj` / `Package.appxmanifest` / `Assets/`
- 构建脚本：`build-uwp.ps1`（自动找 MSBuild、构建、签名）
- 一键出包：`make-release.ps1`（构建→签名→收集→可选推手机）
- PC 安装：`Install.ps1`（自动导入证书 + Add-AppxPackage）
- 手机部署：`deploy-phone.ps1`（推 appx+cer 到 Downloads，带落地校验）

## 进行中
- Win11 (192.168.1.64) 安装 VS Build Tools + UWP 工作负载
  - 网络正常，正在下载 Windows SDK CAB（约 2 GB）
  - 卡点排查记录：
    1. SSH 断开会把子进程一起杀掉 → 改用 WMI `Win32_Process.Create` 脱离会话
    2. `--log` 参数 VS 安装器不认（exit 87）→ 已去掉

## 待办
- 装完 → 跑 `make-release.ps1` 出 ARM appx
- 手机验证安装与自动更新
