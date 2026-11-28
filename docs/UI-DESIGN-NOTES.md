# mango chat

A Windows Phone 8–style chat front end, built with Jetpack Compose on top of
[`io.github.diffechento:metro`](https://github.com/Diffechento/MangoTile) 1.0.1 — the Compose kit
for the Metro design language (tiles, panorama, pivot, LongListSelector, and the WP8 motion).

Front end only: direct chats **and group chats**, simulated replies, no account, no server,
nothing leaves the device. The other side is a small reply engine that answers what you said,
with a typing indicator and the same read-receipt rhythm the phone had.

## What is in it

**Chats.** Direct and group conversations; unread counts, pin, mute, delete; previews that turn
over in place; the other side answers, and a message that arrives while you are elsewhere drops
in as a banner.

**Groups.** Create a group (pick members, name it), group chat with sender names and coloured
sender avatars, system lines ("maya added amara"), a pinned **announcement** strip under the
header, and a full group-info page: edit name and announcement (admins only), add and remove
members, make and remove admins, transfer ownership, mute all, clear history, leave or dissolve —
every action gated by role, and every change announced in the thread.

**Search.** One box over everything: people, groups (name or announcement), and the words inside
messages.

**People.** The LongListSelector with the jump grid and edge scrub, friend requests with
accept/decline (accepting adds them to the address book and opens the chat), profile cards.

**Messages.** Text, photo and voice bubbles, system lines; long-press for copy / forward (to any
chat) / recall / delete; sent → read receipts that turn when the reply lands.

**Moments.** A feed section: posts with a picture block, likes, comments, a post detail page and
a composer — the QQ空间 corner of the app, kept flat and Metro.

**Settings.** Dark/light, the twenty WP8 accents (the whole app crossfades), notification
toggles, reset the demo.

## Screens

| | |
|---|---|
| **messages** — a circular, lazy panorama. `recent` is the conversation list, `pinned` is held conversations as live tiles, `people` is everyone. The next section's header always leans in, and tapping it turns the panorama to that section. | `01`–`03` |
| **conversation** — bubbles with notched corners, day separators, `sent`/`read` receipts, a typing bubble, and a composer with a drawn send arrow. The title is a continuum shared element: it flies out of the row that opened it and back on Back. | `04`–`06` |
| **contact card** — rises from the bottom edge, and a finger can push it back down to put it away. Message, mute, clear. | `07` |
| **the other side** — send a message, leave the conversation: the reply arrives, the unread count climbs, and the banner drops over the status bar to say so. | `14` |
| **settings** — a pivot: `personalise` (dark/light, the twenty WP8 accents — the accent crossfades the whole app), `notifications`, `about`. | `08`–`10`, `13` |
| **new message** — the LongListSelector: alphabetical groups with accent letter tiles, the zoom-out jump grid, a drag down the leading edge to scrub the list, and search on top. | `11` |
| **incoming** — a message that arrives while you are elsewhere drops over the top of everything and leaves by itself. | `14` |
| **groups** — group chat with sender names, announcement strip, photo bubbles; group info with roles, members and actions; create a group; groups tab. | `15`–`21` |
| **search / people** — one search over people, groups and message text; friend requests with accept and decline. | `22`, `23` |
| **moments** — the feed section and a post with its comments. | `24`, `25` |

Hold a conversation for the context menu (pin, mark as read, mute, delete — an action that does
not apply is greyed, not hidden); hold a message for copy/delete. Long-press gestures open the
library's two-beat context menu (`12`).

## The motion, inventory

- **Panorama** — real three-layer parallax, snapping to section boundaries, circular wrap, headers
  leaning in from the next section.
- **Turnstile** page transitions through `MetroNavHost`, reversed on Back.
- **Continuum** — the tapped conversation's name flows into the chat's big header. (Pushes only:
  on a pop the incoming list row may not be placed yet when Compose 1.7's shared-element overlay
  draws, which crashes with "current bounds not set yet", so the pair is disabled while the back
  stack is popping and the turnstile plays on its own.)
- **MetroSwap** — the contact's status turns over in place (`at the studio` → `typing…`), and so
  does each row's preview when a message lands.
- **Typing indicator** — the library's five-dot inertia loader in an incoming bubble.
- **popIn** — a message that arrives settles up into place from just below where it lands.
- **Tilt** — the Metro press response on tiles, rows, avatars and the send button.
- **Accent crossfade** — choosing a colour in settings recolours the entire app with a 420 ms fade.
- **Rising page / dismiss** — the contact card rises out of the bottom edge and follows the finger
  back down.
- **Top banner** — a message that arrives while you are elsewhere drops over the status bar and
  leaves by itself.

## Build and run

Requirements: JDK 17+, Android SDK with platform 36 (see `local.properties`).

```bash
./run.sh          # assembleDebug + install + launch
# or
./gradlew :app:assembleDebug
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

The emulator used for the screenshots is the existing `metroarm` AVD
(`emulator -avd metroarm -no-snapshot`).

## 中文

界面、示例会话、系统提示、设置项都是简体中文（`docs/screens/26`–`31`）。

字体上有一个取舍：组件的 Selawik 只有拉丁字形，中文会回退到系统黑体，大标题会**偏粗**，不像 WP 的细体。所以 App 用**同名资源覆盖**了组件库的三个字体（`res/font/selawik_light.ttf` 等），换成按用字裁剪过的 **Noto Sans SC**（Light / DemiLight / Regular，OFL 授权，各约 235 KB，共 424 个汉字 + 拉丁与标点）。拉丁文本也随之变成 Noto Sans，和 Segoe 同属人文无衬线，观感接近；用字表之外的汉字仍回退系统字体。

## Notes

- **The kit.** `metro` 1.0.1 is vendored at `app/libs/metro-1.0.1.aar` with the Compose BOM
  2024.12.01 declared alongside it. The bytes are the Maven Central ones
  (sha256 `0d101626…9ec3a253`); the published dependency is not used directly only because the
  network here resolves through a mirror that serves the POM but not reliably the AAR. To switch
  back to the coordinate, replace the `implementation(files(...))` line with
  `implementation("io.github.diffechento:metro:1.0.1")` and drop the explicit Compose
  declarations — the kit exposes Compose as `api`.
- **Selawik** ships inside the kit, so the type is Segoe-matched without any app-side font work.
- Everything is in-memory: kill the app and the demo returns to its seed. `settings → about →
  reset the demo` does the same without a restart.
- **A back arrow in the page, not a fake phone button.** Every pushed page carries a drawn back
  arrow (2dp stroke, the kit's line weight) in the overline row, beside the small label — clear of
  the status bar's touch region, where an earlier version sat and swallowed the tap. The big title
  keeps its left alignment; there is no toolbar, no bar behind it and no ✕. The system back keeps
  working alongside it.
- **The kit's own five-dot loader.** `MetroProgressDots`: five dots eased along the track, slow at
  the ends and racing through the middle, exactly as the phone did it. It sits on a wide 132dp
  track so the easing has room; the earlier narrow bubble made the dots look crowded, and an
  intermediate attempt at a constant-speed conveyor was simply wrong.
- **Flat, no decoration.** The panorama's backdrop is the theme's flat black. The gradient and the
  giant quotation mark were a modern flourish, not Metro; they are gone.
- **Press states, not tilt, on list rows.** The 3D tilt is the phone's tile response; list rows
  light up instead (a 90 ms fade to a 7 % wash), which is what a WP8 list actually did. Tiles —
  pinned chats, people, action tiles — still tilt.
- **No avatars inside the thread.** WP8 messaging put the sender's name over a group bubble and
  nothing beside a one-to-one bubble; the contact's picture lives in the header. Sender names are
  quiet grey, so the only colour in a conversation is the accent of your own messages.
- **Icons from the kit.** Likes are the kit's drawn star (`MetroLineIcon`), not a heart typed from
  a fallback font.
- **Page actions in the app bar.** Group info keeps nothing in its header: edit, add a member and
  leave/dissolve are circular buttons in the bottom app bar, the WP8 place for a page's actions.
- **Motion and smoothness.** The kit's measured easings are used as-is. New bubbles settle up with
  `MetroSlideInEasing` over 220 ms; list rows reorder with `animateItem`; press states fade in
  90 ms; the composer border and send button crossfade in 90–110 ms; the accent crossfade is
  320 ms. WP8 transitions are short and decisive, so nothing here springs or overshoots. The
  keyboard no longer recomposes the conversation (insets are not read in composition), which was
  the one real jank source. On the emulator (`-gpu host`) a scripted tour measures ~6.5 % janky
  frames; the median frame cost is the emulator's own GL pipeline.

## Layout

```
app/src/main/java/com/mango/chat/
  MainActivity.kt    activity, theme, nav host, contact-card overlay, incoming banner
  Data.kt            model (direct + group chats), demo data, reply engine, ChatStore
  Ui.kt              avatars, badges, tiles, arrows, the popIn modifier
  ChatsScreen.kt     the panorama: recent / pinned / people, app bar, wallpaper
  ChatScreen.kt      header, bubbles, typing, composer
  NewChatScreen.kt   search + LongListSelector
  SettingsScreen.kt  pivot: personalise / notifications / about
  ProfilePage.kt     the rising contact card
  GroupInfoScreen.kt announcement, roles, members, leave/dissolve
  CreateGroupScreen.kt pick members, name it, create
  SearchScreen.kt    people + groups + message text in one search
  RequestsScreen.kt  friend requests
  PostScreen.kt      a moment and its comments
```

`screens/` — the screenshots in `docs/screens/` are all of this app running on `metroarm`.
