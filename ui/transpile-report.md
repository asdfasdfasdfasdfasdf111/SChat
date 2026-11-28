# Compose → WinUI 3 转译报告

- 屏幕数：**18**
- 布局节点映射成功：**523**
- 映射不上的节点：**0**（覆盖率 **100.0%**）
- 行为语句（必须手写 C#）：**346**
- 具体待手写条目：**645**

| 屏幕 | 来源 | 布局节点 | 行为语句 | 待手写 | 映射不上 | 卡住的组件 |
|---|---|---:|---:|---:|---:|---|
| LoginScreen | `app/src/main/java/com/mango/chat/feature/auth/AuthScreen.kt` | 20 | 9 | 21 | 0 | — |
| RegisterScreen | `app/src/main/java/com/mango/chat/feature/auth/AuthScreen.kt` | 31 | 14 | 36 | 0 | — |
| ChatScreen | `app/src/main/java/com/mango/chat/feature/chat/ChatScreen.kt` | 67 | 73 | 111 | 0 | — |
| CreateGroupScreen | `app/src/main/java/com/mango/chat/feature/chat/CreateGroupScreen.kt` | 10 | 9 | 13 | 0 | — |
| GroupInfoScreen | `app/src/main/java/com/mango/chat/feature/chat/GroupInfoScreen.kt` | 62 | 28 | 65 | 0 | — |
| ChatsScreen | `app/src/main/java/com/mango/chat/feature/chats/ChatsScreen.kt` | 123 | 80 | 145 | 0 | — |
| SearchScreen | `app/src/main/java/com/mango/chat/feature/chats/SearchScreen.kt` | 3 | 11 | 13 | 0 | — |
| NewChatScreen | `app/src/main/java/com/mango/chat/feature/contacts/NewChatScreen.kt` | 15 | 15 | 21 | 0 | — |
| RequestsScreen | `app/src/main/java/com/mango/chat/feature/contacts/RequestsScreen.kt` | 3 | 3 | 6 | 0 | — |
| PostScreen | `app/src/main/java/com/mango/chat/feature/feed/PostScreen.kt` | 8 | 9 | 13 | 0 | — |
| ForumScreen | `app/src/main/java/com/mango/chat/feature/forum/ForumScreen.kt` | 43 | 25 | 55 | 0 | — |
| MeScreen | `app/src/main/java/com/mango/chat/feature/profile/MeScreen.kt` | 19 | 13 | 19 | 0 | — |
| ProfilePage | `app/src/main/java/com/mango/chat/feature/profile/ProfilePage.kt` | 37 | 22 | 49 | 0 | — |
| SettingsScreen | `app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt` | 44 | 18 | 43 | 0 | — |
| BlockedPage | `app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt` | 4 | 5 | 9 | 0 | — |
| PersonalisePage | `app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt` | 11 | 5 | 11 | 0 | — |
| NotificationsPage | `app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt` | 8 | 4 | 9 | 0 | — |
| AboutPage | `app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt` | 15 | 3 | 6 | 0 | — |

## 这份报告怎么读

- `布局节点` = 已经机械转成 XAML 的控件数。
- `行为语句` = Compose 的副作用/状态/条件渲染，**转译器不猜**，原样留在 XAML 注释和 .xaml.cs 的 TODO 里。
- `映射不上` = 词汇表里没有这一项。补 `tools/transpile-ui.py` 的 `ELEMENT` / `PROJECT` 表即可，不要手改产物。
