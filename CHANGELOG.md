# SChat 更新日志

> 从 `git log` 整理，按日期倒序。**只记做了什么，不写规划**（规划在 `docs/STATUS.md` 的未完成清单里）。
> 三端共用一套后端：Android / Win10+（WinUI 3，Metro·WP 风格）/ Windows 7（WPF，已暂停维护）。


## 2026-11-28

- feat(wp): 补齐安卓有而 WP 没有的 6 项功能
- audit: 双端审查（安卓 + WP）；Win7 暂停维护
- docs: 状态卡刷新（Windows 源码进仓库、CI 全绿、路径分派与配额账）
- fix(ci): bundle job 漏了 checkout，找不到 tools/make-bundle.py
- ci: 按改动路径分派 job，别每次都全量编（省配额）
- ci: 三端 CI 全绿 + 整合包改用 UTF-8 打包脚本
- ci(wp): 启动器用 csc 编，相对路径会被弄丢，改绝对路径
- ci(wp): 别用 -t: 替换 Build，改成完整 Build + 打包开关兜底
- fix(wp): csproj 缺 Microsoft.Data.Sqlite（MessageStore 用），CI 报 CS0234/CS0246
- fix: 修 CI 两个 Windows job 的真实报错
- clients: 恢复两个 Windows 客户端的源码（从本机会话记录重放重建）
- ci: 把 debug.keystore 纳入仓库（官方 debug 密钥，非秘密；CI 签名需要它，签名稳定才能覆盖安装）
- docs: 新增 TAKEOVER.md —— 交接全部上下文
- ci: 去掉 android-actions/setup-android（它默认装 tools 包，新版 SDK 已下线该包）
- ci: 重写 workflow —— job 级 if 不支持 hashFiles，全改 step 级；heredoc 换 printf
- ci: 源码不在仓库时跳过对应 job，bundle 用 always 兼容
- 清理上下文：远控/隧道归档，STATUS 重写成当前实况
- ci: GitHub Actions 三端一起编（Windows runner 自带 VS2022 + Windows SDK）

## 2026-11-08

- docs: 局域网通道的 AI 操作说明（自启已注册）
- 局域网直连通道：不经过服务器、无密码、空闲零流量

## 2026-10-31

- hits 预算：账号被封 24 小时之后的修正
- 隧道多车道：4 进程并行，上传/下载各快 3.3~3.4 倍
- 文件隧道：目标机当文件服务器，15 天保留，掉线暂停、上线自动恢复
- pack: 三个 Windows 工程加了 .git 之后打进源码包了
- clients: 两个 Windows 客户端在真机上编过了（首次真机编译验证）
- remote: 目标机侧全改 GET（POST 被主机边缘层回 400）
- docs: 远控 agent 协议文档 + agent.ps1 修 $args 自动变量
- remote: 选择器入口（无参数=列出来选一台直接控）+ list 单参数修复
- feat: 命令级远控 agent（后端 action=agent + Windows agent.ps1 + 操控方 remote.py）
- docs(wp): 重写 Windows 客户端交接文档，源码包按「一眼能看到」重排

## 2026-10-30

- fix: 冷启动卡 45 秒（端点探测等死路径）+ 清掉启动期重复请求 + csproj 补 MSBuild 命名空间
- build: 打开 R8 + 资源压缩，安装包 8.0MB → 2.25MB（-72%）
- perf: 前台请求数 29→8/分钟（去掉双轮询）+ 头像与聊天图内存降 22%
- feat(win7): 新增 WPF/net48 客户端以支持 Windows 7；修 WP 工程重复成员编译错误
- fix(tools): sync-all.sh 开 pipefail，翻译校验的失败不再被 sed 吞掉
- perf: 冷启动请求数 5→1（好友与版本并入 boot）+ WP 修掉轮询双 sync
- perf: 冷启动 12.1s→2.6s（boot/poll 聚合接口 + 自适应轮询）
- fix: 会话点进去没有消息（chat_blocks 缺表 → sync 500）+ 安卓7图标 + WP 一条命令同步
- release: Beta 2.5 (versionCode 44) 论坛原生页面
- chore: 版本号 44 / Beta 2.5
- feat: 官方论坛做成 App 内原生页面（不再跳浏览器）
- release: Beta 2.4 (versionCode 43) 循环标签栏
- chore: 版本号 43 / Beta 2.4
- feat: 顶部标签栏循环滑动 + 头像入口修正

## 2026-10-29

- release: Beta 2.3 (versionCode 42)
- chore: 版本号 42 / Beta 2.3
- fix: 会话预览显示成字符串 null
- release: Beta 2.2 (versionCode 41) chats 修复 + 日志上传
- chore: 版本号 41 / Beta 2.2
- feat: 诊断日志上传
- fix(critical): 所有人 0 个会话 —— chat_admins 表不存在导致 chats 整条 SQL 报错
- release: Beta 2.1 (versionCode 40)
- chore: 版本号 40 / Beta 2.1
- fix: 联系人不再默认包含全站所有用户
- release: Beta 2.0 (versionCode 39) 修两个 tab 空白
- chore: 版本号 39 / Beta 2.0
- fix(critical): 「最近」「联系人」两个 tab 全空白
- release: Beta 1.9 (versionCode 38) 修更新弹窗
- chore: 版本号 38 / Beta 1.9
- fix: 装了新版还一直提示更新
- release: Beta 1.8 (versionCode 37) 联系人分组
- chore: 版本号 37 / Beta 1.8
- fix: 联系人不再全空 —— 好友与站内其他用户分开列
- release: Beta 1.7 (versionCode 36) 移除自动回复
- chore: 版本号 36 / Beta 1.7
- fix: 彻底移除自动回复/假消息机制（用户反馈仍在自动回复）
- release: Beta 1.6 (versionCode 35)
- chore: 版本号 35 / Beta 1.6
- feat: 官方反馈群 + 附件缓存闸门
- fix: 好友系统修好——不再全员互为好友，且可以删除
- fix(critical): chats 引用了只在 setup 里 ALTER 的 mute_all 列，线上因此 500
- release: Beta 1.5 (versionCode 34) 修复名字显示 you
- chore: 版本号 34 / Beta 1.5
- fix(critical): 所有人名字显示成 you

## 2026-10-28

- docs: 复验尝试记录（adb 坐标点不进 Compose 列表项，留下四步复验法）
- docs: 持久化 0 条的最终澄清——账号服务端无会话，不是代码 bug
- docs: 收尾（Beta 1.4 已发布 + 五项遗留明确记录）
- release: Beta 1.4 (versionCode 33)，含黑名单与撤回同步
- chore: 版本号 33 / Beta 1.4
- feat: 拉黑可撤销（黑名单管理页）
- docs: 记录持久化未通过实测（表在但 0 条，疑似登录态失效）
- docs: 现状快照（30 轮），标注 1.3 早于撤回/黑名单两处修复需再发一版
- fix: 撤回真正传到对端（原来服务端置 deleted=1，sync 过滤掉，对端永远留着原消息）

## 2026-10-27

- release: Beta 1.3 (versionCode 32)，APK 已上传 SChat-bate1.3.apk.bin
- chore: 版本号 32 / Beta 1.3
- feat: 消息本地持久化 + 历史上翻分页（最后一个 P0）
- docs: 更新进度看板（十七~二十二轮）
- fix: 图片/文件也能重发了（原来只有语音有分支，其他 else->null 点了没反应）
- fix: 转发真正发送（原来只本地拷贝一条，对方永远收不到）
- fix: 种子真正续期（原来只 ensureUp + 打日志）
- feat(backend): sync 支持 before 分页 + conv 过滤
- fix: 备注加「清除」入口（有备注时才出现，输入框清空走不到 setRemark("")）
- fix: 通知四个假开关真接线 + 备注名/举报 UI 入口
- feat(voice): 语音完整落地 —— 能放、压缩、走群友分享、落缓存
- chore: release.py 的 APK 远程名跟随 1.3
- feat: 全员禁言真接后端
- feat: 群管理前端接线 + 后端 setbg 放行管理员
- docs: 新增 ARCHITECTURE.md，只描述当前真实结构（无规划内容）
- docs: 进度看板 + chunk_get 已知权衡
- refactor(P6b): 收尾 app/ 目录（Nav 43 + App 570 + Shell 248 + MainActivity 40）
- refactor(P6): MainActivity 732 -> 40 行，拆出 app/{Nav,App,Overlays}
- fix(backend): 拉黑真正拦发送 + chunk 块归属保护
- feat(backend): 群管理权限闭环
- fix(S0): 发送失败/进度/撤回不再静默 + 媒体补 client_id
- refactor(P5): Data.kt 1562 行拆成 store/ 十个文件
- refactor(P4): 12 个页面文件按功能域进 feature 包
- refactor(P3): Ui.kt 663 行拆成 ui/ 六个文件 + AvatarImage/CropDialog 归位
- refactor(P2): 12 个领域模型类型抽到 core/Model.kt
- refactor(P1): infra 层 9 个文件平移进子包，删除死代码 RangeDownloader
- feat: 备注名/举报/服务端消息搜索 前端接线（ChatApi+Data+SearchScreen）
- chore: 版本号 31/Beta1.2，新增 tools/release.py 一键发版
- feat(backend): 新增 remark/remarks/report/search 四个端点
- baseline: v30 在线版本，重构前快照
