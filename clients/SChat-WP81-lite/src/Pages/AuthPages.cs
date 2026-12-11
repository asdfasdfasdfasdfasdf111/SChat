using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Phone.Controls;

namespace SChat
{
    // ============================================================
    // 登录 / 注册 / 找回密码 V2
    //
    // 直译 app/src/main/java/com/mango/chat/feature/auth/AuthScreen.kt。
    // 安卓那边三个页面是同一个 AuthFlow 里的三个 composable
    // （LoginScreen / RegisterScreen / ForgotScreen），用 AnimatedContent 的
    // metroTurnstile 翻转切换。WP8.1 没有 turnstile 构件（Metro.cs 冻结、也不许手拼），
    // 所以拆成三个独立 PhoneApplicationPage，用 Nav.To(...) 切换：
    //     登录 --「注册」-->  注册
    //     登录 --「忘记密码」--> 找回密码
    //     注册 / 找回 --返回--> 登录
    //     登录 / 注册成功 --> ChatsPage（对应安卓 onLoggedIn → 会话列表）
    //
    // 控件全部来自 Metro.cs（唯一契约见 Metro-API.md）：
    //   字号 → Metro.TitleXl / Caption / Micro / Tiny
    //   间距 → Metro.PageMargin / Metro.Gap / Metro.FieldPaddingH
    //   控件 → Metro.Overline / Metro.TextBox_ / Metro.Button / Metro.ListRow
    // ============================================================

    /// <summary>
    /// 三个 auth 页面共用的小工具。
    ///
    /// 这里只做「布局」：StackPanel / Grid / TextBlock 都是原生控件，
    /// 不模仿任何 Metro 构件（契约第 1 条：需要新构件就进 Metro.cs，页面里不现场拼）。
    /// </summary>
    internal static class AuthLayout
    {
        /// <summary>契约第 5 条：根容器顶部留 20px 让开状态栏，否则大标题被裁。</summary>
        public const double StatusBarInset = 20;

        /// <summary>段落间距：安卓 24dp × 1.333 ≈ 32，正好等于 Metro.PageMargin。</summary>
        public const double BlockGap = Metro.PageMargin;

        /// <summary>建好页面根容器：左右 PageMargin、顶部让开状态栏、整页可滚动。</summary>
        public static StackPanel Body(PhoneApplicationPage page)
        {
            var body = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, StatusBarInset, Metro.PageMargin, 0)
            };
            page.Content = new ScrollViewer
            {
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            return body;
        }

        /// <summary>大标题：对应安卓 Text(52sp, fontFamily = MetroLight)。</summary>
        public static TextBlock Title(string text, double bottom)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.TitleXl,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, bottom)
            };
        }

        /// <summary>副标题：对应安卓 Text(15sp, color = colors.subtle)。</summary>
        public static TextBlock Subtitle(string text, double bottom)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, bottom)
            };
        }

        /// <summary>状态行（错误 / 提示）。空字符串时收起，不占位、不跳动。</summary>
        public static TextBlock StatusLine(Brush color, double size)
        {
            return new TextBlock
            {
                Text = "",
                FontSize = size,
                Foreground = color,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, Metro.Gap, 0, 0)
            };
        }

        /// <summary>写状态行：text 为空即收起（安卓是 if (error.isNotEmpty()) { Text(...) }）。</summary>
        public static void Show(TextBlock line, string text, Brush color)
        {
            if (line == null) return;
            line.Text = text ?? "";
            line.Foreground = color;
            line.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// 行内可点文字，对应安卓 `Text(...).clickable { }`（「注册」「忘记密码」「发送验证码」）。
        /// 用原生 TextBlock 的 MouseLeftButtonUp —— TextBlock 是原生控件，不是手拼的按钮。
        /// 主操作按钮仍然走 Metro.Button（契约第 6 条）。
        /// </summary>
        public static TextBlock Link(string text, Action onTap)
        {
            var t = new TextBlock
            {
                Text = text,
                FontSize = Metro.Caption,
                Foreground = Metro.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Metro.Gap, 0, 0, 0)
            };
            if (onTap != null) t.MouseLeftButtonUp += (s, e) => onTap();
            return t;
        }

        /// <summary>页脚里的灰色说明文字（「还没有账号？」「已有账号？」）。</summary>
        public static TextBlock Muted(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>页脚里的分隔点「·」，对应安卓登录页底部 Row 中间那个 Text("·")。</summary>
        public static TextBlock Dot()
        {
            var t = Muted("·");
            t.Margin = new Thickness(Metro.Gap, 0, 0, 0);
            return t;
        }

        /// <summary>页脚横排容器：安卓底部那一行 Row(verticalAlignment = CenterVertically)。</summary>
        public static StackPanel FooterRow()
        {
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, BlockGap, 0, 0)
            };
        }

        /// <summary>
        /// 返回入口：对应安卓注册 / 找回页顶部的 BackArrow(onBack)。
        /// 用 Metro.ListRow（内部就是原生 Button），不手拼箭头按钮。
        /// </summary>
        public static Button BackRow(Action onBack)
        {
            return Metro.ListRow("← 返回", null, onBack);
        }

        /// <summary>
        /// 验证码行：对应安卓
        /// `Row { MetroField(weight 1f); Spacer(12.dp); Text("发送验证码") }`。
        /// 用两列 Grid（星号 + Auto）承载，属于布局，不算模仿控件。
        /// </summary>
        public static Grid CodeRow(Metro.TextBoxField field, TextBlock send)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(field.Root, 0);
            row.Children.Add(field.Root);

            Grid.SetColumn(send, 1);
            row.Children.Add(send);
            return row;
        }

        /// <summary>
        /// 输入即清错误：安卓每个 MetroField 的 onValueChange 里都有 `error = ""`。
        /// TextBoxField 的 Text / Pass 都是公开字段，直接挂原生事件。
        /// </summary>
        public static void ClearErrorOnEdit(Metro.TextBoxField field, TextBlock error)
        {
            if (field == null || error == null) return;
            if (field.Pass != null)
                field.Pass.PasswordChanged += (s, e) => Show(error, "", Metro.Danger);
            else if (field.Text != null)
                field.Text.TextChanged += (s, e) => Show(error, "", Metro.Danger);
        }

        /// <summary>
        /// 从 auth.php 的返回里取用户，逻辑与 Api.UserFrom 一致
        /// （Api.UserFrom 是 private，页面侧不能调，这里等价复刻一份）。
        /// </summary>
        public static HUser ParseUser(Dictionary<string, object> d)
        {
            if (d == null) return null;
            object uo;
            Dictionary<string, object> u = null;
            if (d.TryGetValue("user", out uo) && uo is Dictionary<string, object>)
                u = (Dictionary<string, object>)uo;
            else if (d.ContainsKey("id"))
                u = d;
            if (u == null) return null;

            return new HUser
            {
                id = Json.Int(u, "id"),
                username = Json.Str(u, "username"),
                avatar = Json.Str(u, "avatar"),
                bio = Json.Str(u, "bio")
            };
        }
    }

    // ============================================================
    // 登录 —— 直译 LoginScreen()
    //
    // 安卓结构（AuthScreen.kt:100-209）：
    //   Text("SChat", 13sp, letterSpacing 2)     ← Metro.Overline
    //   Text("登录", 52sp, MetroLight)            ← AuthLayout.Title
    //   Text("用 H+ 论坛的账号登录。", 15sp)      ← AuthLayout.Subtitle
    //   MetroField("用户名或邮箱")                ← Metro.TextBox_
    //   MetroField("密码", password = true)       ← Metro.TextBox_(password: true)
    //   AuthButton("登录")                        ← Metro.Button
    //   Row { "还没有账号？" "注册" "·" "忘记密码" }
    // ============================================================
    public class LoginPageV2 : PhoneApplicationPage
    {
        private readonly Metro.TextBoxField _account;   // 安卓 account
        private readonly Metro.TextBoxField _password;  // 安卓 password
        private readonly TextBlock _error;              // 安卓 error
        private readonly Button _submit;                // 安卓 AuthButton
        private bool _busy;                             // 安卓 busy

        public LoginPageV2()
        {
            Background = Metro.Bg;
            var body = AuthLayout.Body(this);

            // ---- 页头三行 ----
            body.Children.Add(Metro.Overline("SChat"));
            body.Children.Add(AuthLayout.Title("登录", Metro.Gap));
            body.Children.Add(AuthLayout.Subtitle("用 H+ 论坛的账号登录。", AuthLayout.BlockGap));

            // 错误行先建好，输入框的 TextChanged 要引用它
            _error = AuthLayout.StatusLine(Metro.Danger, Metro.Micro);

            // ---- 账号 / 密码：两个 MetroField ----
            _account = Metro.TextBox_("用户名或邮箱");
            body.Children.Add(_account.Root);

            _password = Metro.TextBox_("密码", password: true);
            body.Children.Add(_password.Root);

            body.Children.Add(_error);

            // ---- 主按钮：安卓 AuthButton（满宽、accent、busy 时置灰） ----
            _submit = Metro.Button("登录", OnSubmit);
            _submit.Margin = new Thickness(0, AuthLayout.BlockGap, 0, 0);
            body.Children.Add(_submit);

            // ---- 页脚：还没有账号？注册 · 忘记密码 ----
            var foot = AuthLayout.FooterRow();
            foot.Children.Add(AuthLayout.Muted("还没有账号？"));
            foot.Children.Add(AuthLayout.Link("注册", GoRegister));
            foot.Children.Add(AuthLayout.Dot());
            foot.Children.Add(AuthLayout.Link("忘记密码", GoForgot));
            body.Children.Add(foot);

            body.Children.Add(Metro.BottomInset());

            // 安卓 onValueChange 里会清错误
            AuthLayout.ClearErrorOnEdit(_account, _error);
            AuthLayout.ClearErrorOnEdit(_password, _error);
        }

        /// <summary>对应安卓 onRegister（busy 时不响应）。</summary>
        private void GoRegister()
        {
            if (_busy) return;
            Nav.To(new RegisterPageV2());
        }

        /// <summary>对应安卓 onForgot（busy 时不响应）。</summary>
        private void GoForgot()
        {
            if (_busy) return;
            Nav.To(new ForgotPageV2());
        }

        /// <summary>
        /// 对应安卓 AuthButton(onClick)：先本地校验，再 HPlus.login。
        /// WP8.1 这边等价于 Api.Login（同样是 auth.php?action=login）。
        /// </summary>
        private void OnSubmit()
        {
            if (_busy) return;

            var account = _account.Value.Trim();
            var password = _password.Value;

            if (account.Length == 0 || password.Length == 0)
            {
                AuthLayout.Show(_error, "账号和密码不能为空", Metro.Danger);
                return;
            }

            SetBusy(true);
            Api.Login(account, password,
                u => Dispatcher.BeginInvoke(() =>
                {
                    SetBusy(false);
                    Nav.To(new ChatsPage());   // 对应 onLoggedIn(user)
                }),
                msg => Dispatcher.BeginInvoke(() =>
                {
                    SetBusy(false);
                    AuthLayout.Show(_error, string.IsNullOrEmpty(msg) ? "登录失败" : msg, Metro.Danger);
                }));
        }

        /// <summary>busy 态：按钮文案「登录中…」并置灰（安卓 text = if (busy) "登录中…" else "登录"）。</summary>
        private void SetBusy(bool busy)
        {
            _busy = busy;
            _submit.Content = busy ? "登录中…" : "登录";
            _submit.IsEnabled = !busy;
            _submit.Background = busy ? Metro.Card : Metro.Accent;
        }
    }

    // ============================================================
    // 注册 —— 直译 RegisterScreen()
    //
    // 安卓结构（AuthScreen.kt:211-385）：
    //   BackArrow(onBack)                         ← AuthLayout.BackRow
    //   Text("SChat") / Text("注册") / Text("注册一个 H+ 论坛账号。")
    //   MetroField("用户名")                      ← 本页叫「昵称」，注册接口字段仍是 username
    //   MetroField("邮箱")
    //   Row { MetroField("6 位验证码"); Text("发送验证码") }
    //   MetroField("密码（至少 6 位）", password)
    //   AuthButton("注册并登录")
    //   Text("已有账号？登录")
    //
    // 字段按任务书取 4 个：邮箱 / 验证码 / 昵称 / 密码
    // （安卓原版另有「确认密码」，任务书没列，故本页不加；如需对齐安卓，加一个
    //  Metro.TextBox_("确认密码", password: true) 再在校验里比一次即可）。
    // ============================================================
    public class RegisterPageV2 : PhoneApplicationPage
    {
        private const int CodeLength = 6;    // 安卓 code.length != 6
        private const int MinPassword = 6;   // 安卓 password.length < 6

        private readonly Metro.TextBoxField _email;      // 安卓 email
        private readonly Metro.TextBoxField _code;       // 安卓 code
        private readonly Metro.TextBoxField _nick;       // 安卓 username（注册接口字段）
        private readonly Metro.TextBoxField _password;   // 安卓 password
        private readonly TextBlock _hint;                // 安卓 hint（验证码已发送）
        private readonly TextBlock _error;               // 安卓 error
        private readonly TextBlock _sendLink;            // 安卓「发送验证码」
        private readonly Button _submit;                 // 安卓 AuthButton
        private bool _sending;                           // 安卓 sending
        private bool _busy;                              // 安卓 busy

        public RegisterPageV2()
        {
            Background = Metro.Bg;
            var body = AuthLayout.Body(this);

            // ---- 返回：安卓顶部 Row { BackArrow(onBack) } ----
            body.Children.Add(AuthLayout.BackRow(GoLogin));

            // ---- 页头 ----
            body.Children.Add(Metro.Overline("SChat"));
            body.Children.Add(AuthLayout.Title("注册", Metro.Gap));
            body.Children.Add(AuthLayout.Subtitle("注册一个 H+ 论坛账号。", AuthLayout.BlockGap));

            // 提示 / 错误行先建好（输入框的 TextChanged 会引用 _error）
            _hint = AuthLayout.StatusLine(Metro.Accent, Metro.Tiny);
            _error = AuthLayout.StatusLine(Metro.Danger, Metro.Micro);

            // ---- 邮箱 ----
            _email = Metro.TextBox_("邮箱");
            body.Children.Add(_email.Root);

            // ---- 验证码 + 发送验证码 ----
            _code = Metro.TextBox_("6 位验证码");
            _sendLink = AuthLayout.Link("发送验证码", OnSendCode);
            body.Children.Add(AuthLayout.CodeRow(_code, _sendLink));

            // ---- 昵称（注册接口的 username 字段） ----
            _nick = Metro.TextBox_("昵称");
            body.Children.Add(_nick.Root);

            // ---- 密码 ----
            _password = Metro.TextBox_("密码（至少 6 位）", password: true);
            body.Children.Add(_password.Root);

            body.Children.Add(_hint);
            body.Children.Add(_error);

            // ---- 主按钮：安卓 AuthButton("注册并登录") ----
            _submit = Metro.Button("注册并登录", OnSubmit);
            _submit.Margin = new Thickness(0, AuthLayout.BlockGap, 0, 0);
            body.Children.Add(_submit);

            // ---- 页脚：已有账号？登录 ----
            var foot = AuthLayout.FooterRow();
            foot.Children.Add(AuthLayout.Muted("已有账号？"));
            foot.Children.Add(AuthLayout.Link("登录", GoLogin));
            body.Children.Add(foot);

            body.Children.Add(Metro.BottomInset());

            AuthLayout.ClearErrorOnEdit(_email, _error);
            AuthLayout.ClearErrorOnEdit(_code, _error);
            AuthLayout.ClearErrorOnEdit(_nick, _error);
            AuthLayout.ClearErrorOnEdit(_password, _error);
        }

        /// <summary>对应安卓 onBack：回登录页。</summary>
        private void GoLogin()
        {
            if (_busy) return;
            Nav.To(new LoginPageV2());
        }

        /// <summary>系统返回键：安卓 BackHandler 也是回登录页。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            GoLogin();
        }

        /// <summary>
        /// 对应安卓「发送验证码」的 clickable：先查邮箱，再 HPlus.sendCode
        /// （WP8.1 这边是 Api.AuthPost("sendCode", { email })）。
        /// </summary>
        private void OnSendCode()
        {
            if (_sending) return;

            var email = _email.Value.Trim();
            if (email.IndexOf('@') < 0)
            {
                AuthLayout.Show(_error, "请先填写有效邮箱", Metro.Danger);
                return;
            }

            SetSending(true);
            Api.AuthPost("sendCode",
                new Dictionary<string, object> { { "email", email } },
                body => Dispatcher.BeginInvoke(() =>
                {
                    SetSending(false);
                    try
                    {
                        var d = Json.ParseObject(body);
                        var err = Json.Str(d, "error");
                        if (!string.IsNullOrEmpty(err))
                        {
                            AuthLayout.Show(_error, err, Metro.Danger);
                            return;
                        }

                        // 开发服务器会直接把 dev_code 回给客户端，安卓就是自动填进去
                        var dev = Json.Str(d, "dev_code");
                        if (!string.IsNullOrEmpty(dev))
                        {
                            _code.Value = dev;
                            AuthLayout.Show(_hint, "开发服务器验证码：" + dev + "（已自动填入）", Metro.Accent);
                        }
                        else
                        {
                            AuthLayout.Show(_hint, "验证码已发送到邮箱，10 分钟内有效。", Metro.Accent);
                        }
                    }
                    catch (Exception ex)
                    {
                        AuthLayout.Show(_error, ex.Message, Metro.Danger);
                    }
                }),
                msg => Dispatcher.BeginInvoke(() =>
                {
                    SetSending(false);
                    AuthLayout.Show(_error, string.IsNullOrEmpty(msg) ? "发送失败" : msg, Metro.Danger);
                }));
        }

        /// <summary>
        /// 对应安卓 AuthButton(onClick) 里的 when 校验链，然后 HPlus.register。
        /// WP8.1 的 Api 没有 Register 封装，直接打 auth.php?action=register。
        /// </summary>
        private void OnSubmit()
        {
            if (_busy) return;

            var nick = _nick.Value.Trim();
            var email = _email.Value.Trim();
            var code = _code.Value.Trim();
            var password = _password.Value;

            if (nick.Length == 0) { AuthLayout.Show(_error, "请填写昵称", Metro.Danger); return; }
            if (email.IndexOf('@') < 0) { AuthLayout.Show(_error, "请填写有效邮箱", Metro.Danger); return; }
            if (code.Length != CodeLength) { AuthLayout.Show(_error, "请填写 6 位验证码", Metro.Danger); return; }
            if (password.Length < MinPassword) { AuthLayout.Show(_error, "密码至少 6 位", Metro.Danger); return; }

            SetBusy(true);
            Api.AuthPost("register",
                new Dictionary<string, object>
                {
                    { "username", nick },   // 安卓 register(username, email, password, code)
                    { "email", email },
                    { "password", password },
                    { "code", code }
                },
                body => Dispatcher.BeginInvoke(() => OnRegisterReply(body)),
                msg => Dispatcher.BeginInvoke(() =>
                {
                    SetBusy(false);
                    AuthLayout.Show(_error, string.IsNullOrEmpty(msg) ? "注册失败" : msg, Metro.Danger);
                }));
        }

        /// <summary>
        /// 注册成功即登录：落 token / 用户，与 Api.Login 成功分支保持同一套落盘动作
        /// （安卓 register 直接返回 user，等价于 onLoggedIn(user)）。
        /// </summary>
        private void OnRegisterReply(string body)
        {
            try
            {
                var d = Json.ParseObject(body);
                var err = Json.Str(d, "error");
                if (!string.IsNullOrEmpty(err))
                {
                    SetBusy(false);
                    AuthLayout.Show(_error, err, Metro.Danger);
                    return;
                }

                var token = Json.Str(d, "token");
                if (!string.IsNullOrEmpty(token))
                {
                    Api.SessionToken = token;
                    Api.SaveToken();
                }

                var user = AuthLayout.ParseUser(d);
                if (user != null)
                {
                    Api.Me = user;
                    Api.PersistCookies();
                }

                SetBusy(false);
                Nav.To(new ChatsPage());   // 对应 onLoggedIn(user)
            }
            catch (Exception ex)
            {
                SetBusy(false);
                AuthLayout.Show(_error, ex.Message, Metro.Danger);
            }
        }

        /// <summary>发送中：链接文案「发送中…」并置灰（安卓 if (sending) "发送中…"）。</summary>
        private void SetSending(bool sending)
        {
            _sending = sending;
            _sendLink.Text = sending ? "发送中…" : "发送验证码";
            _sendLink.Foreground = sending ? Metro.Dim : Metro.Accent;
        }

        /// <summary>busy 态：按钮文案「创建中…」并置灰。</summary>
        private void SetBusy(bool busy)
        {
            _busy = busy;
            _submit.Content = busy ? "创建中…" : "注册并登录";
            _submit.IsEnabled = !busy;
            _submit.Background = busy ? Metro.Card : Metro.Accent;
        }
    }

    // ============================================================
    // 找回密码 —— 直译 ForgotScreen()
    //
    // 安卓结构（AuthScreen.kt:420-596）：
    //   BackArrow(onBack)                         ← AuthLayout.BackRow
    //   Text("SChat") / Text("找回密码")
    //   Text("填注册时用的邮箱，我们会发一个 6 位验证码过去。")
    //   MetroField("邮箱")（autoFocus）
    //   Row { MetroField("6 位验证码"); Text("发送验证码") }
    //   MetroField("新密码（至少 6 位）", password)
    //   MetroField("再输一次新密码", password)
    //   AuthButton("重置密码")
    //   成功后：Text("密码已重置，用新密码登录就行。") + AuthButton("回登录页")
    //
    // 表单整块放在 _formHost 里，重置成功后用 Ui.Swap 原子换成「成功态」，
    // 对应安卓 `if (done) { ... return@Column }`。
    // ============================================================
    public class ForgotPageV2 : PhoneApplicationPage
    {
        private const int CodeLength = 6;    // 安卓 code.length != 6
        private const int MinPassword = 6;   // 安卓 password.length < 6

        /// <summary>表单宿主：整块重渲染（成功态）走 Ui.Swap，不做 Children.Clear。</summary>
        private readonly StackPanel _formHost = new StackPanel();

        private Metro.TextBoxField _email;      // 安卓 email
        private Metro.TextBoxField _code;       // 安卓 code
        private Metro.TextBoxField _password;   // 安卓 password
        private Metro.TextBoxField _confirm;    // 安卓 confirm
        private TextBlock _hint;                // 安卓 hint
        private TextBlock _error;               // 安卓 error
        private TextBlock _sendLink;            // 安卓「发送验证码」
        private Button _submit;                 // 安卓 AuthButton
        private bool _sending;                  // 安卓 sending
        private bool _busy;                     // 安卓 busy

        public ForgotPageV2()
        {
            Background = Metro.Bg;
            var body = AuthLayout.Body(this);

            // ---- 返回 ----
            body.Children.Add(AuthLayout.BackRow(GoLogin));

            // ---- 页头（成功态也保留：安卓 done 分支只换副标题与按钮） ----
            body.Children.Add(Metro.Overline("SChat"));
            body.Children.Add(AuthLayout.Title("找回密码", Metro.Gap));

            body.Children.Add(_formHost);
            body.Children.Add(Metro.BottomInset());

            BuildForm();

            // 安卓 MetroField(autoFocus = true)：等控件进视觉树再要焦点，否则 Focus() 无效
            Loaded += (s, e) =>
            {
                if (_email != null && _email.Text != null) _email.Text.Focus();
            };
        }

        /// <summary>表单态：对应 ForgotScreen 里 `if (done) ...` 之后的那一整段。</summary>
        private void BuildForm()
        {
            Ui.Swap(_formHost, b =>
            {
                b.Children.Add(AuthLayout.Subtitle("填注册时用的邮箱，我们会发一个 6 位验证码过去。", AuthLayout.BlockGap));

                _hint = AuthLayout.StatusLine(Metro.Accent, Metro.Micro);
                _error = AuthLayout.StatusLine(Metro.Danger, Metro.Micro);

                // ---- 邮箱 ----
                _email = Metro.TextBox_("邮箱");
                b.Children.Add(_email.Root);

                // ---- 验证码 + 发送验证码 ----
                _code = Metro.TextBox_("6 位验证码");
                _sendLink = AuthLayout.Link("发送验证码", OnSendCode);
                b.Children.Add(AuthLayout.CodeRow(_code, _sendLink));

                // ---- 新密码 / 再输一次 ----
                _password = Metro.TextBox_("新密码（至少 6 位）", password: true);
                b.Children.Add(_password.Root);

                _confirm = Metro.TextBox_("再输一次新密码", password: true);
                b.Children.Add(_confirm.Root);

                b.Children.Add(_hint);
                b.Children.Add(_error);

                // ---- 主按钮：安卓 AuthButton("重置密码") ----
                _submit = Metro.Button("重置密码", OnSubmit);
                _submit.Margin = new Thickness(0, AuthLayout.BlockGap, 0, 0);
                b.Children.Add(_submit);

                AuthLayout.ClearErrorOnEdit(_email, _error);
                AuthLayout.ClearErrorOnEdit(_code, _error);
                AuthLayout.ClearErrorOnEdit(_password, _error);
                AuthLayout.ClearErrorOnEdit(_confirm, _error);
            });
        }

        /// <summary>成功态：对应安卓 done 分支（一句副标题 + 「回登录页」按钮）。</summary>
        private void BuildDone()
        {
            Ui.Swap(_formHost, b =>
            {
                b.Children.Add(AuthLayout.Subtitle("密码已重置，用新密码登录就行。", AuthLayout.BlockGap));
                b.Children.Add(Metro.Button("回登录页", GoLogin));
            });
        }

        /// <summary>对应安卓 onBack。</summary>
        private void GoLogin()
        {
            if (_busy) return;
            Nav.To(new LoginPageV2());
        }

        /// <summary>系统返回键：安卓 BackHandler 也是回登录页。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            GoLogin();
        }

        /// <summary>
        /// 对应安卓「发送验证码」：HPlus.forgotPassword(email)
        /// → WP8.1 是 Api.AuthPost("forgot", { email })。
        /// </summary>
        private void OnSendCode()
        {
            if (_sending) return;

            var email = _email.Value.Trim();
            if (email.IndexOf('@') < 0)
            {
                AuthLayout.Show(_error, "请先填写有效邮箱", Metro.Danger);
                return;
            }

            SetSending(true);
            Api.AuthPost("forgot",
                new Dictionary<string, object> { { "email", email } },
                body => Dispatcher.BeginInvoke(() =>
                {
                    SetSending(false);
                    try
                    {
                        var d = Json.ParseObject(body);
                        var err = Json.Str(d, "error");
                        if (!string.IsNullOrEmpty(err))
                        {
                            AuthLayout.Show(_error, err, Metro.Danger);
                            return;
                        }

                        var dev = Json.Str(d, "dev_code");
                        if (!string.IsNullOrEmpty(dev))
                        {
                            _code.Value = dev;
                            AuthLayout.Show(_hint, "开发服务器验证码：" + dev + "（已自动填入）", Metro.Accent);
                        }
                        else
                        {
                            AuthLayout.Show(_hint, "验证码已发送，10 分钟内有效", Metro.Accent);
                        }
                    }
                    catch (Exception ex)
                    {
                        AuthLayout.Show(_error, ex.Message, Metro.Danger);
                    }
                }),
                msg => Dispatcher.BeginInvoke(() =>
                {
                    SetSending(false);
                    AuthLayout.Show(_error, string.IsNullOrEmpty(msg) ? "发送失败" : msg, Metro.Danger);
                }));
        }

        /// <summary>
        /// 对应安卓 AuthButton(onClick) 的校验链 + HPlus.resetPassword
        /// → Api.AuthPost("reset", { email, code, password })。
        /// </summary>
        private void OnSubmit()
        {
            if (_busy) return;

            var email = _email.Value.Trim();
            var code = _code.Value.Trim();
            var password = _password.Value;
            var confirm = _confirm.Value;

            if (email.IndexOf('@') < 0) { AuthLayout.Show(_error, "请填写有效邮箱", Metro.Danger); return; }
            if (code.Length != CodeLength) { AuthLayout.Show(_error, "验证码是 6 位数字", Metro.Danger); return; }
            if (password.Length < MinPassword) { AuthLayout.Show(_error, "新密码至少 6 位", Metro.Danger); return; }
            if (password != confirm) { AuthLayout.Show(_error, "两次输入的新密码不一致", Metro.Danger); return; }

            SetBusy(true);
            Api.AuthPost("reset",
                new Dictionary<string, object>
                {
                    { "email", email },
                    { "code", code },
                    { "password", password }
                },
                body => Dispatcher.BeginInvoke(() =>
                {
                    SetBusy(false);
                    try
                    {
                        var d = Json.ParseObject(body);
                        var err = Json.Str(d, "error");
                        if (!string.IsNullOrEmpty(err))
                        {
                            AuthLayout.Show(_error, err, Metro.Danger);
                            return;
                        }
                        BuildDone();   // 安卓：error = ""; hint = ""; done = true
                    }
                    catch (Exception ex)
                    {
                        AuthLayout.Show(_error, ex.Message, Metro.Danger);
                    }
                }),
                msg => Dispatcher.BeginInvoke(() =>
                {
                    SetBusy(false);
                    AuthLayout.Show(_error, string.IsNullOrEmpty(msg) ? "重置失败" : msg, Metro.Danger);
                }));
        }

        /// <summary>发送中：链接文案「发送中…」并置灰。</summary>
        private void SetSending(bool sending)
        {
            _sending = sending;
            _sendLink.Text = sending ? "发送中…" : "发送验证码";
            _sendLink.Foreground = sending ? Metro.Dim : Metro.Accent;
        }

        /// <summary>busy 态：按钮文案「提交中…」并置灰。</summary>
        private void SetBusy(bool busy)
        {
            _busy = busy;
            if (_submit == null) return;
            _submit.Content = busy ? "提交中…" : "重置密码";
            _submit.IsEnabled = !busy;
            _submit.Background = busy ? Metro.Card : Metro.Accent;
        }
    }
}
