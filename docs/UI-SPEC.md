# 一套界面清单，两端一起生成

## 为什么要这个

Android 版和 Windows Phone 版说的是同一套设计语言（同一个强调色、同一档标题字号、同样高的行）。
这些数字如果在两个项目里各写一份，改一处忘了另一处，两边就会慢慢长歪。

所以把界面里**会漂的东西**抽成一份清单 `ui/screens.json`，跑一条命令两边的常量一起重新生成。

## 一条命令

```bash
./tools/sync-all.sh          # 生成两端常量 + 校验一致 + 打包 WP 源码
./tools/sync-all.sh --build  # 再加上编 Android APK
```

它做三件事：

1. `tools/gen-ui.py` 读 `ui/screens.json`，生成
   - `app/src/main/java/com/mango/chat/UiSpec.kt`（Android）
   - `~/Downloads/SChat-WP/SChat/UiSpec.cs`（Windows Phone）
2. 校验两边的强调色、标题字号等是否真的一致（不一致直接非零退出）
3. 重新打包 `SChat-WP.zip`

## 清单里有什么

| 键 | 作用 |
|---|---|
| `app.accent` / `app.background` | 两端共用的强调色、底色 |
| `pivots[]` | 分类页（id / 标题 / 对应接口） |
| `screens[]` | 页面（id / 标题 / 路由名） |
| `bubbles` | 气泡配色（自己 / 对方） |
| `metrics` | 标题字号、Pivot 字号、行高、头像尺寸、下划线粗细 |
| `backgrounds[]` | 聊天背景的预设色（Android 的长按选色直接用这个数组） |

## 两端怎么消费

- **Android**：`UiSpec.backgrounds` 已经接进聊天页的背景选择；其它数值可按需替换。
- **WP**：`UiSpec.cs` 是同样的常量，`ChatPage.ApplyBackground()` 等直接引用。

## 两端的分类页现在是同一套

之前 Android 多一个「置顶」，WP 没有——那是结构漂了，已经去掉（置顶会话仍然排在「最近」最前面）。
现在两端都是 **最近 / 联系人 / 动态 / 我**，标题都由 `ui/screens.json` 的 `pivots[]` 出。

剩下来的差异只有**渲染层的 API 名字**（Compose 的 `MetroPivot` vs WinUI 的 `TextBlock` 组合），
那是平台本身的东西，不是设计差异。
