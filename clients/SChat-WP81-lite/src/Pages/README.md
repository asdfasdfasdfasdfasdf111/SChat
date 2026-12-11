# Pages/ 目录约定

每个文件一个页面类，**文件名 = 类名**，避免多人同时改一个文件。

- 只允许使用 `Metro.cs` 里的构件（见 `../Metro-API.md`）
- 禁止手拼 StackPanel 模仿控件
- 列表渲染用 `Ui.Swap(host, build)` 原子替换
- 控件每次 new，不要复用实例
- 顶部留 20px 让开状态栏
