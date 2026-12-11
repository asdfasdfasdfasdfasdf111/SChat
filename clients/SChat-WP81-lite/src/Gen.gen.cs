// 由 tools/gen-from-tokens.py 从 shared/ui/tokens.json 生成，不要手改。
// 定位：直译保一致（控件顺序/文案/尺寸同源），人工保编译（事件由调用方挂）。
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;

namespace SChat
{
    /// <summary>tokens 里的颜色，供生成页直接用。</summary>
    public static class GenTheme
    {
        public static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        public static readonly Brush Card = new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
        public static readonly Brush Bubble = new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
        public static readonly Brush Accent = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));
        public static readonly Brush Text = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
        public static readonly Brush TextDim = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
        public static readonly Brush Danger = new SolidColorBrush(Color.FromArgb(255, 255, 69, 58));
        public static readonly Brush Success = new SolidColorBrush(Color.FromArgb(255, 50, 215, 75));
    }

    /// <summary>
    /// 生成页：login（登录）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenLoginPage : PhoneApplicationPage
    {
        public event Action Submit;
        public event Action Register;
        public event Action Forgot;
        public GenLoginPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("SChat", "登录", out scroll, out body);
            Content = root;
            var account = new MField("用户名或邮箱", false);
            body.Children.Add(account.Root);
            body.Children.Add(new Border { Height = 12 });
            var password = new MField("密码", true);
            body.Children.Add(password.Root);
            body.Children.Add(new Border { Height = 12 });
            var error = Ui.Label("", 17, Theme.Danger);
            body.Children.Add(error);
            body.Children.Add(Ui.Primary("登录", () => { if (Submit != null) Submit(); }));
            var linkRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                linkRow.Children.Add(Ui.Label("还没有账号？", 19, Theme.Dim));
                linkRow.Children.Add(Ui.Ghost("注册", () => { if (Register != null) Register(); }, 44));
                linkRow.Children.Add(Ui.Ghost("忘记密码", () => { if (Forgot != null) Forgot(); }, 44));
            body.Children.Add(linkRow);
        }
    }

    /// <summary>
    /// 生成页：register（注册）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenRegisterPage : PhoneApplicationPage
    {
        public event Action SendCode;
        public event Action Submit;
        public event Action Login;
        public GenRegisterPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("SChat", "注册", out scroll, out body);
            Content = root;
            var account = new MField("用户名", false);
            body.Children.Add(account.Root);
            body.Children.Add(new Border { Height = 12 });
            var email = new MField("邮箱", false);
            body.Children.Add(email.Root);
            body.Children.Add(new Border { Height = 12 });
            var code = new MField("验证码", false);
            body.Children.Add(code.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Ghost("发送验证码", () => { if (SendCode != null) SendCode(); }));
            var password = new MField("密码", true);
            body.Children.Add(password.Root);
            body.Children.Add(new Border { Height = 12 });
            var error = Ui.Label("", 17, Theme.Danger);
            body.Children.Add(error);
            body.Children.Add(Ui.Primary("注册", () => { if (Submit != null) Submit(); }));
            var linkRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                linkRow.Children.Add(Ui.Label("已有账号？", 19, Theme.Dim));
                linkRow.Children.Add(Ui.Ghost("登录", () => { if (Login != null) Login(); }, 44));
            body.Children.Add(linkRow);
        }
    }

    /// <summary>
    /// 生成页：forgot（找回密码）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenForgotPage : PhoneApplicationPage
    {
        public event Action SendCode;
        public event Action Submit;
        public GenForgotPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("SChat", "找回密码", out scroll, out body);
            Content = root;
            var email = new MField("邮箱", false);
            body.Children.Add(email.Root);
            body.Children.Add(new Border { Height = 12 });
            var code = new MField("验证码", false);
            body.Children.Add(code.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Ghost("发送验证码", () => { if (SendCode != null) SendCode(); }));
            var password = new MField("新密码", true);
            body.Children.Add(password.Root);
            body.Children.Add(new Border { Height = 12 });
            var error = Ui.Label("", 17, Theme.Danger);
            body.Children.Add(error);
            body.Children.Add(Ui.Primary("重设密码", () => { if (Submit != null) Submit(); }));
        }
    }

    /// <summary>
    /// 生成页：chat_list（会话）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenChatListPage : PhoneApplicationPage
    {

        public GenChatListPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("SChat", "会话", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("最近 / 公共频道 / 联系人", 45, Theme.Text, 0));
            body.Children.Add(Ui.Label("（列表：chat_list）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：chat（聊天）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenChatPage : PhoneApplicationPage
    {

        public GenChatPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("", "聊天", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("（列表：chat）", 17, Theme.Dim));
            body.Children.Add(Ui.Label("输入消息", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：contacts（通讯录）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenContactsPage : PhoneApplicationPage
    {

        public GenContactsPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("联系人", "通讯录", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("最近 / 公共频道 / 联系人", 45, Theme.Text, 0));
            body.Children.Add(Ui.Label("（列表：contacts）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：new_chat（新的朋友）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenNewChatPage : PhoneApplicationPage
    {
        public event Action Search;
        public GenNewChatPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("联系人", "新的朋友", out scroll, out body);
            Content = root;
            var query = new MField("用户名或邮箱", false);
            body.Children.Add(query.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Primary("搜索", () => { if (Search != null) Search(); }));
            body.Children.Add(Ui.Label("（列表：new_chat）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：create_group（发起群聊）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenCreateGroupPage : PhoneApplicationPage
    {
        public event Action Create;
        public GenCreateGroupPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("群聊", "发起群聊", out scroll, out body);
            Content = root;
            var title = new MField("群名称", false);
            body.Children.Add(title.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Label("（列表：members）", 17, Theme.Dim));
            body.Children.Add(Ui.Primary("创建", () => { if (Create != null) Create(); }));
            var error = Ui.Label("", 17, Theme.Danger);
            body.Children.Add(error);
        }
    }

    /// <summary>
    /// 生成页：requests（好友申请）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenRequestsPage : PhoneApplicationPage
    {

        public GenRequestsPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("联系人", "好友申请", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("（列表：requests）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：search（搜索）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenSearchPage : PhoneApplicationPage
    {
        public event Action Search;
        public GenSearchPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("搜索", "搜索", out scroll, out body);
            Content = root;
            var query = new MField("搜索消息或联系人", false);
            body.Children.Add(query.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Primary("搜索", () => { if (Search != null) Search(); }));
            body.Children.Add(Ui.Label("（列表：results）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：forum（公共频道）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenForumPage : PhoneApplicationPage
    {
        public event Action Compose;
        public GenForumPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("公共频道", "公共频道", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Primary("发动态", () => { if (Compose != null) Compose(); }));
            body.Children.Add(Ui.Label("（列表：posts）", 17, Theme.Dim));
        }
    }

    /// <summary>
    /// 生成页：post（动态详情）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenPostPage : PhoneApplicationPage
    {
        public event Action Comment;
        public GenPostPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("动态", "动态详情", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("（列表：post）", 17, Theme.Dim));
            body.Children.Add(Ui.Label("写评论", 17, Theme.Dim));
            body.Children.Add(Ui.Primary("发送", () => { if (Comment != null) Comment(); }));
        }
    }

    /// <summary>
    /// 生成页：me（我）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenMePage : PhoneApplicationPage
    {
        public event Action Save;
        public event Action Logout;
        public GenMePage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("个人资料", "我", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Avatar("S", 96));
            var username = new MField("用户名", false);
            body.Children.Add(username.Root);
            body.Children.Add(new Border { Height = 12 });
            var bio = new MField("签名", false);
            body.Children.Add(bio.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.SectionTitle(body, "头像颜色"));
            body.Children.Add(Ui.Label("（头像颜色）", 17, Theme.Dim));
            body.Children.Add(Ui.Primary("保存", () => { if (Save != null) Save(); }));
            body.Children.Add(Ui.Ghost("退出登录", () => { if (Logout != null) Logout(); }));
        }
    }

    /// <summary>
    /// 生成页：group_info（群信息）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenGroupInfoPage : PhoneApplicationPage
    {
        public event Action Save;
        public event Action Leave;
        public GenGroupInfoPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("群聊", "群信息", out scroll, out body);
            Content = root;
            var title = new MField("群名称", false);
            body.Children.Add(title.Root);
            body.Children.Add(new Border { Height = 12 });
            var announce = new MField("群公告", false);
            body.Children.Add(announce.Root);
            body.Children.Add(new Border { Height = 12 });
            body.Children.Add(Ui.Label("（列表：members）", 17, Theme.Dim));
            body.Children.Add(Ui.Primary("保存", () => { if (Save != null) Save(); }));
            body.Children.Add(Ui.Ghost("退出群聊", () => { if (Leave != null) Leave(); }));
        }
    }

    /// <summary>
    /// 生成页：settings（设置）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class GenSettingsPage : PhoneApplicationPage
    {
        public event Action CheckUpdate;
        public GenSettingsPage()
        {
            ScrollViewer scroll;
            StackPanel body;
            var root = Ui.Scaffold("设置", "设置", out scroll, out body);
            Content = root;
            body.Children.Add(Ui.Label("个性化 / 通知 / 黑名单 / 关于", 45, Theme.Text, 0));
            body.Children.Add(Ui.SectionTitle(body, "主题色"));
            body.Children.Add(Ui.Label("（头像颜色）", 17, Theme.Dim));
            body.Children.Add(Ui.SectionTitle(body, "通知"));
            body.Children.Add(Ui.Label("新消息提醒", 20, Theme.Text));
            body.Children.Add(Ui.SectionTitle(body, "关于"));
            body.Children.Add(Ui.Ghost("检查更新", () => { if (CheckUpdate != null) CheckUpdate(); }));
        }
    }

}
