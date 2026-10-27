# 当前状态卡（一页看完）

> 给新对话/新 agent 的唯一入口。读完这页 + `~/.dsh/skills/schat-project/SKILL.md` 就能接手。

## 一句话

SChat（H+ 论坛的聊天客户端）已在线上运行，Android v30，服务端 `touch.php`。
代码 9,780 行平铺在一个包里，**正在准备模块化重构**。

## 关键事实

| 项 | 值 |
|---|---|
| 线上版本 | versionCode **30**（`/Users/apple/Desktop/SChat-Beta1.0.apk`，7,903,088 B） |
| 工程 | `/Users/apple/Downloads/111/mangochat` |
| 服务端权威副本 | `<工程>/backend-chat-live.php`（43,860 B）→ 部署为 `touch.php` |
| 编译 | `JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease` |
| 部署 | FTP `ftpupload.net` → `/h-plus.gt.tc/htdocs/`，**必须回读比对** |
| 凭据 | `~/.schat_ftp` |
| 测试账号 | `swim111` / `asd123` |

## 已上线功能（25 项）

登录 · 会话 · 收发 · 后台服务+锁屏通知 · 自动更新（分块下载）· 好友申请/号码/搜索 ·
动态（发/赞/评/配图裁剪）· 语音 · 群管理（改名/公告/踢人/转让/退群）· 撤回 ·
聊天背景 · 公共频道 · 图片压缩(1600px/85) + 内联 + 全屏预览 · 文件分块中转（服务器不长期存）·
上传进度 · 草稿 · 原图/压缩二选一 · 引用回复 · @提及 · 拉黑 · 消息幂等 · 失败重试 · 无网络横幅 · 做种

## 进行中

- **功能子代理**（后台，id `fa7d72f4`）：备注名 / 群文件列表 / 群管理员界面 / 服务端搜索
- **只读侦察子代理**（后台，id `dcdec098`）：产出 `Data.kt` 的拆分地图（带行号）

## 下一步（顺序不能变）

1. 功能子代理报完 → 主代理看 diff、亲跑编译 + ping、统一 commit
2. **P0**：`git init` + 基线提交 + tag `pre-refactor-v30`（没有它不许动代码）
3. 侦察报告回来 → 逐条打开行号核实 → 细化拆分地图
4. 派重构子代理走 P1→P2→P3→P4（见 `REFACTOR_PLAN.md`），每阶段验收+提交

## 明确不做

多人分块上传调度、跨网络手机互传（需 TURN 中继，免费主机做不到）、
DI 容器、Gradle 多模块、UI 代码生成器。

## 三份必读文档

- `~/.dsh/skills/schat-project/SKILL.md` —— 环境、部署、**8 个坑**、委派契约模板
- `docs/REFACTOR_PLAN.md` —— 五阶段重构计划与验收标准
- `docs/NEXT-SESSION.md` —— 详细的交接说明
