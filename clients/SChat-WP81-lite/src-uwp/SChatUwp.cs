// ============================================================================
// SChat —— UWP (Windows 10 Mobile) 移植版
// UI 构建逻辑与控件结构完全保留（TextBlock/StackPanel/Grid/Border/Button/
// TextBox/ScrollViewer/Thickness/CornerRadius 等在 UWP 同名同义），
// 仅替换命名空间与 14 个平台专有类型。
// ============================================================================
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Xml.Dom;
using Windows.ApplicationModel.Activation;
// Windows.ApplicationModel.Core 在 Windows 8.1 上不存在；
// 全项目并未使用 CoreApplication，故该 using 直接去掉即可。
using Windows.Foundation;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Notifications;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace SChat
{



// ============================================================================
// 平台任务适配层
// ----------------------------------------------------------------------------
// WP8.1 的 WebBrowserTask / ShellToast / PhotoChooserTask / VibrateController
// 在 UWP 里分别对应 Launcher / ToastNotification / FileOpenPicker / VibrationDevice。
// ============================================================================
public static class UwpCompat
{
	/// 同一时刻 UWP 只允许一个 ContentDialog，重复 ShowAsync 会抛。
	private static bool _dialogBusy;

	/// 替代 UwpCompat.Alert(title, msg); —— 只有确定键。
	public static void Alert(string title, string msg)
	{
		ShowDialog(title, msg, "确定", null, null, null);
	}

	/// 替代 UwpCompat.Alert("", ...OKCancel); 且只在「确定」时做事的场景。
	public static void Confirm(string title, string msg, Action onOk)
	{
		ShowDialog(title, msg, "确定", "取消", onOk, null);
	}

	/// 需要区分确定/取消两条分支时用。
	public static void Choice(string title, string msg, Action onOk, Action onCancel)
	{
		ShowDialog(title, msg, "确定", "取消", onOk, onCancel);
	}

	private static async void ShowDialog(string title, string msg, string okText,
		string cancelText, Action onOk, Action onCancel)
	{
		if (_dialogBusy)
		{
			Api.Diag("dialog busy, dropped: " + title);
			return;
		}
		_dialogBusy = true;
		try
		{
			// ---- WP 原生确认框 ----
			// 之前用 ContentDialog：桌面 UWP 的灰底大圆角对话框，在手机上非常突兀。
			// WP 的样式：全屏遮罩 + 中央白底黑字面板，标题居中加粗，
			// 按钮横排铺满、无边框，主按钮 Accent 底白字。
			Popup popup = new Popup();
			Grid shade = new Grid();
			shade.Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0));

			Grid panel = new Grid();
			panel.Background = Theme.Bg;
			panel.VerticalAlignment = VerticalAlignment.Center;
			panel.Margin = new Thickness(24.0, 0.0, 24.0, 0.0);
			panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Auto) });
			panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Auto) });
			panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Auto) });

			TextBlock t = new TextBlock();
			t.Text = title ?? "";
			t.FontSize = 25.0;
			t.FontWeight = Windows.UI.Text.FontWeights.SemiBold;
			t.Foreground = Theme.Text;
			t.HorizontalAlignment = HorizontalAlignment.Center;
			t.TextWrapping = (TextWrapping)2;
			t.Margin = new Thickness(24.0, 28.0, 24.0, 0.0);
			Grid.SetRow((FrameworkElement)(object)t, 0);
			((Panel)panel).Children.Add((UIElement)(object)t);

			TextBlock m = new TextBlock();
			m.Text = msg ?? "";
			m.FontSize = 17.0;
			m.Foreground = Theme.Text;
			m.TextWrapping = (TextWrapping)2;
			m.Margin = new Thickness(24.0, 12.0, 24.0, 0.0);
			Grid.SetRow((FrameworkElement)(object)m, 1);
			((Panel)panel).Children.Add((UIElement)(object)m);

			Grid btns = new Grid();
			btns.Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
			// 列宽 1*:1* —— 两个按钮等分铺满（之前列是 Auto，按钮被 Button 默认
			// MinWidth 撑开、面板跟着内容走，"取消"被挤成一小条）
			btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			if (cancelText != null)
			{
				btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			}
			Button ok = new Button();
			ok.Content = okText ?? "确定";
			ok.MinWidth = 0.0;
			ok.HorizontalContentAlignment = HorizontalAlignment.Center;
			ok.Height = 62.0;
			ok.FontSize = 19.0;
			ok.Background = Theme.Accent;
			ok.Foreground = Theme.Text;
			ok.BorderThickness = new Thickness(0.0);
			Grid.SetColumn((FrameworkElement)(object)ok, cancelText != null ? 1 : 0);
			ok.Click += delegate
			{
				popup.IsOpen = false;
				if (onOk != null) { onOk(); }
			};
			((Panel)btns).Children.Add((UIElement)(object)ok);
			if (cancelText != null)
			{
				Button cc = new Button();
				cc.Content = cancelText;
				cc.MinWidth = 0.0;
				cc.HorizontalContentAlignment = HorizontalAlignment.Center;
				cc.Height = 62.0;
				cc.FontSize = 19.0;
				cc.Background = Theme.Transparent;
				cc.Foreground = Theme.Accent;
				cc.BorderThickness = new Thickness(0.0);
				Grid.SetColumn((FrameworkElement)(object)cc, 0);
				cc.Click += delegate
				{
					popup.IsOpen = false;
					if (onCancel != null) { onCancel(); }
				};
				((Panel)btns).Children.Add((UIElement)(object)cc);
			}
			Grid.SetRow((FrameworkElement)(object)btns, 2);
			((Panel)panel).Children.Add((UIElement)(object)btns);

			((Panel)shade).Children.Add((UIElement)(object)panel);
			// 遮罩点击不关闭（WP 行为：必须显式选择）
			popup.Child = (UIElement)(object)shade;
			popup.IsOpen = true;
		}
		catch (Exception ex)
		{
			Api.Diag("dialog failed: " + ex.Message);
		}
		finally
		{
			_dialogBusy = false;
		}
	}

	/// 缓存 UI 线程的 CoreDispatcher。	/// 缓存 UI 线程的 CoreDispatcher。
	///
	/// 注意：这里**不能**用 DispatcherQueue.GetForCurrentThread()。
	/// 实测这台 W10M 上它直接抛：
	///   System.InvalidCastException: Unable to cast object of type
	///   'System.__ComObject' to type 'Windows.System.IDispatcherQueueStats'
	/// 这是 WinRT 投影在该 OS 版本上的互操作缺陷。
	/// CoreDispatcher（Windows.UI.Core）从 Windows 8 起就稳定存在，改用它。
	public static Windows.UI.Core.CoreDispatcher UiDispatcher;

	/// 确保拿到 UI 调度器
	public static Windows.UI.Core.CoreDispatcher Ui()
	{
		if (UiDispatcher == null)
		{
			try
			{
				if (Window.Current != null && Window.Current.CoreWindow != null)
				{
					UiDispatcher = Window.Current.CoreWindow.Dispatcher;
				}
			}
			catch (Exception ex)
			{
				Api.Diag("Ui() failed: " + ex.Message);
			}
		}
		return UiDispatcher;
	}

	/// 替代 ((DependencyObject)x).Dispatcher.BeginInvoke(...)
	public static void UiPost(Action a)
	{
		if (a == null)
		{
			return;
		}
		Windows.UI.Core.CoreDispatcher d = Ui();
		if (d == null || d.HasThreadAccess)
		{
			a();
			return;
		}
		d.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
			delegate { a(); });
	}

	/// 替代 Dispatcher.CheckAccess()
	public static bool UiAccess()
	{
		Windows.UI.Core.CoreDispatcher d = Ui();
		return d == null || d.HasThreadAccess;
	}

	/// 打开外部链接（替代 WebBrowserTask）
	public static void OpenUrl(string url)
	{
		try
		{
			Launcher.LaunchUriAsync(new Uri(url, UriKind.Absolute));
		}
		catch (Exception ex)
		{
			Api.Diag("OpenUrl failed: " + ex.Message);
		}
	}

	/// 系统级 toast（替代 ShellToast）。UWP 的 toast 前后台都会显示，
	/// 不像 WP8.1 的 ShellToast 在前台会被系统抑制。
	public static void ShowToast(string title, string content)
	{
		try
		{
			XmlDocument doc = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
			XmlNodeList texts = doc.GetElementsByTagName("text");
			if (texts.Length > 0)
			{
				texts[0].InnerText = title;
			}
			if (texts.Length > 1)
			{
				texts[1].InnerText = content;
			}
			ToastNotification notif = new ToastNotification(doc);
			ToastNotificationManager.CreateToastNotifier().Show(notif);
		}
		catch (Exception ex)
		{
			Api.Diag("ShowToast failed: " + ex.Message);
		}
	}

	/// 震动（替代 VibrateController）
	public static void Vibrate(int ms)
	{
		try
		{
			// Windows.Phone.Devices.Notification 在 PhoneContract 里，
			// 通用 UWP 工程默认不引用，直接写会 CS1069。
			// 反射调用：有就震，没有就静默跳过。
			Type vt = Type.GetType("Windows.Phone.Devices.Notification.VibrationDevice, Windows.Phone.PhoneContract");
			if (vt != null)
			{
				object dev = vt.GetMethod("GetDefault").Invoke(null, null);
				vt.GetMethod("Vibrate").Invoke(dev, new object[] { TimeSpan.FromMilliseconds(ms) });
			}
		}
		catch
		{
			// 桌面/无马达设备会抛，忽略
		}
	}
}

// ============================================================================
// 存储适配层
// ----------------------------------------------------------------------------
// WP8.1 用 IsolatedStorageSettings / IsolatedStorageFile；UWP 用 ApplicationData。
// 这里做一个同名同形的包装，让业务代码几乎不用改：
//   AppSettings.ApplicationSettings[k]        -> AppSettings.ApplicationSettings[k]
//   ...TryGetValue<T>(k, out v) / .Contains / .Remove / .Save()
//   new IsolatedStorageFileStream(name, mode, isf)        -> AppFs.Open(name, mode)
// ============================================================================
public static class AppSettings
{
	/// C# 不允许静态类声明索引器，所以做成「实例 + 静态只读单例」，
	/// 调用写法仍是 AppSettings.ApplicationSettings[key]，与原来的 WP8.1 代码一致。
	public sealed class SettingsStore
	{
		private static Windows.Storage.ApplicationDataContainer C
		{
			get { return Windows.Storage.ApplicationData.Current.LocalSettings; }
		}

		public object this[string key]
		{
			get
			{
				Windows.Foundation.Collections.IPropertySet v = C.Values;
				return v.ContainsKey(key) ? v[key] : null;
			}
			set
			{
				C.Values[key] = value;
			}
		}

		public bool Contains(string key)
		{
			return C.Values.ContainsKey(key);
		}

		public void Remove(string key)
		{
			if (C.Values.ContainsKey(key))
			{
				C.Values.Remove(key);
			}
		}

		/// UWP 的 LocalSettings 是即时落盘的，Save() 只是保持接口一致。
		public void Save()
		{
		}

		public bool TryGetValue<T>(string key, out T value)
		{
			value = default(T);
			Windows.Foundation.Collections.IPropertySet vals = C.Values;
			if (!vals.ContainsKey(key))
			{
				return false;
			}
			object o = vals[key];
			if (o == null)
			{
				return false;
			}
			if (o is T)
			{
				value = (T)o;
				return true;
			}
			try
			{
				value = (T)Convert.ChangeType(o, typeof(T));
				return true;
			}
			catch
			{
				return false;
			}
		}
	}

	public static readonly SettingsStore ApplicationSettings = new SettingsStore();
}

/// 文件 IO：直接用 LocalFolder 的真实路径配 System.IO（同步），
/// 避免把 Log()/CaptureScreen() 这类同步函数改成 async。
public static class AppFs
{
	public static string Dir
	{
		get { return Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
	}

	public static FileStream Open(string name, FileMode mode)
	{
		string full = System.IO.Path.Combine(Dir, name);
		if (mode == FileMode.Append)
		{
			return new FileStream(full, FileMode.Append, FileAccess.Write);
		}
		return new FileStream(full, mode, FileAccess.ReadWrite);
	}

	public static bool Exists(string name)
	{
		return File.Exists(System.IO.Path.Combine(Dir, name));
	}
}

public static class Aes128
{
	private static readonly byte[] S = new byte[256]
	{
		99, 124, 119, 123, 242, 107, 111, 197, 48, 1,
		103, 43, 254, 215, 171, 118, 202, 130, 201, 125,
		250, 89, 71, 240, 173, 212, 162, 175, 156, 164,
		114, 192, 183, 253, 147, 38, 54, 63, 247, 204,
		52, 165, 229, 241, 113, 216, 49, 21, 4, 199,
		35, 195, 24, 150, 5, 154, 7, 18, 128, 226,
		235, 39, 178, 117, 9, 131, 44, 26, 27, 110,
		90, 160, 82, 59, 214, 179, 41, 227, 47, 132,
		83, 209, 0, 237, 32, 252, 177, 91, 106, 203,
		190, 57, 74, 76, 88, 207, 208, 239, 170, 251,
		67, 77, 51, 133, 69, 249, 2, 127, 80, 60,
		159, 168, 81, 163, 64, 143, 146, 157, 56, 245,
		188, 182, 218, 33, 16, 255, 243, 210, 205, 12,
		19, 236, 95, 151, 68, 23, 196, 167, 126, 61,
		100, 93, 25, 115, 96, 129, 79, 220, 34, 42,
		144, 136, 70, 238, 184, 20, 222, 94, 11, 219,
		224, 50, 58, 10, 73, 6, 36, 92, 194, 211,
		172, 98, 145, 149, 228, 121, 231, 200, 55, 109,
		141, 213, 78, 169, 108, 86, 244, 234, 101, 122,
		174, 8, 186, 120, 37, 46, 28, 166, 180, 198,
		232, 221, 116, 31, 75, 189, 139, 138, 112, 62,
		181, 102, 72, 3, 246, 14, 97, 53, 87, 185,
		134, 193, 29, 158, 225, 248, 152, 17, 105, 217,
		142, 148, 155, 30, 135, 233, 206, 85, 40, 223,
		140, 161, 137, 13, 191, 230, 66, 104, 65, 153,
		45, 15, 176, 84, 187, 22
	};

	private static readonly byte[] Si = new byte[256]
	{
		82, 9, 106, 213, 48, 54, 165, 56, 191, 64,
		163, 158, 129, 243, 215, 251, 124, 227, 57, 130,
		155, 47, 255, 135, 52, 142, 67, 68, 196, 222,
		233, 203, 84, 123, 148, 50, 166, 194, 35, 61,
		238, 76, 149, 11, 66, 250, 195, 78, 8, 46,
		161, 102, 40, 217, 36, 178, 118, 91, 162, 73,
		109, 139, 209, 37, 114, 248, 246, 100, 134, 104,
		152, 22, 212, 164, 92, 204, 93, 101, 182, 146,
		108, 112, 72, 80, 253, 237, 185, 218, 94, 21,
		70, 87, 167, 141, 157, 132, 144, 216, 171, 0,
		140, 188, 211, 10, 247, 228, 88, 5, 184, 179,
		69, 6, 208, 44, 30, 143, 202, 63, 15, 2,
		193, 175, 189, 3, 1, 19, 138, 107, 58, 145,
		17, 65, 79, 103, 220, 234, 151, 242, 207, 206,
		240, 180, 230, 115, 150, 172, 116, 34, 231, 173,
		53, 133, 226, 249, 55, 232, 28, 117, 223, 110,
		71, 241, 26, 113, 29, 41, 197, 137, 111, 183,
		98, 14, 170, 24, 190, 27, 252, 86, 62, 75,
		198, 210, 121, 32, 154, 219, 192, 254, 120, 205,
		90, 244, 31, 221, 168, 51, 136, 7, 199, 49,
		177, 18, 16, 89, 39, 128, 236, 95, 96, 81,
		127, 169, 25, 181, 74, 13, 45, 229, 122, 159,
		147, 201, 156, 239, 160, 224, 59, 77, 174, 42,
		245, 176, 200, 235, 187, 60, 131, 83, 153, 97,
		23, 43, 4, 126, 186, 119, 214, 38, 225, 105,
		20, 99, 85, 33, 12, 125
	};

	private static readonly byte[] Rcon = new byte[11]
	{
		0, 1, 2, 4, 8, 16, 32, 64, 128, 27,
		54
	};

	private static byte Mul(byte a, byte b)
	{
		int num = 0;
		int num2 = a;
		int num3 = b;
		for (int i = 0; i < 8; i++)
		{
			if (((uint)num3 & (true ? 1u : 0u)) != 0)
			{
				num ^= num2;
			}
			bool flag = (num2 & 0x80) != 0;
			num2 = (byte)((num2 << 1) & 0xFF);
			if (flag)
			{
				num2 ^= 0x1B;
			}
			num3 >>= 1;
		}
		return (byte)num;
	}

	public static byte[] ExpandKey(byte[] key)
	{
		byte[] array = new byte[176];
		Array.Copy(key, 0, array, 0, 16);
		int num = 16;
		int num2 = 1;
		byte[] array2 = new byte[4];
		while (num < 176)
		{
			for (int i = 0; i < 4; i++)
			{
				array2[i] = array[num - 4 + i];
			}
			if (num % 16 == 0)
			{
				byte b = array2[0];
				array2[0] = (byte)(S[array2[1]] ^ Rcon[num2++]);
				array2[1] = S[array2[2]];
				array2[2] = S[array2[3]];
				array2[3] = S[b];
			}
			for (int j = 0; j < 4; j++)
			{
				array[num] = (byte)(array[num - 16] ^ array2[j]);
				num++;
			}
		}
		return array;
	}

	public static byte[] DecryptBlock(byte[] input, byte[] w)
	{
		byte[] array = (byte[])input.Clone();
		AddRoundKey(array, w, 10);
		for (int num = 9; num >= 1; num--)
		{
			InvShiftRows(array);
			InvSubBytes(array);
			AddRoundKey(array, w, num);
			InvMixColumns(array);
		}
		InvShiftRows(array);
		InvSubBytes(array);
		AddRoundKey(array, w, 0);
		return array;
	}

	private static void AddRoundKey(byte[] s, byte[] w, int round)
	{
		for (int i = 0; i < 4; i++)
		{
			for (int j = 0; j < 4; j++)
			{
				s[j + 4 * i] ^= w[round * 16 + j + 4 * i];
			}
		}
	}

	private static void InvShiftRows(byte[] s)
	{
		for (int i = 1; i < 4; i++)
		{
			byte[] array = new byte[4];
			for (int j = 0; j < 4; j++)
			{
				array[j] = s[i + 4 * j];
			}
			for (int k = 0; k < 4; k++)
			{
				s[i + 4 * ((k + i) % 4)] = array[k];
			}
		}
	}

	private static void InvSubBytes(byte[] s)
	{
		for (int i = 0; i < 16; i++)
		{
			s[i] = Si[s[i]];
		}
	}

	private static void InvMixColumns(byte[] s)
	{
		for (int i = 0; i < 4; i++)
		{
			int num = 4 * i;
			byte a = s[num];
			byte a2 = s[num + 1];
			byte a3 = s[num + 2];
			byte a4 = s[num + 3];
			s[num] = (byte)(Mul(a, 14) ^ Mul(a2, 11) ^ Mul(a3, 13) ^ Mul(a4, 9));
			s[num + 1] = (byte)(Mul(a, 9) ^ Mul(a2, 14) ^ Mul(a3, 11) ^ Mul(a4, 13));
			s[num + 2] = (byte)(Mul(a, 13) ^ Mul(a2, 9) ^ Mul(a3, 14) ^ Mul(a4, 11));
			s[num + 3] = (byte)(Mul(a, 11) ^ Mul(a2, 13) ^ Mul(a3, 9) ^ Mul(a4, 14));
		}
	}

	public static byte[] DecryptCbc(byte[] key, byte[] iv, byte[] cipher)
	{
		byte[] w = ExpandKey(key);
		byte[] array = new byte[cipher.Length];
		byte[] array2 = (byte[])iv.Clone();
		for (int i = 0; i < cipher.Length; i += 16)
		{
			byte[] array3 = new byte[16];
			Array.Copy(cipher, i, array3, 0, 16);
			byte[] array4 = DecryptBlock(array3, w);
			for (int j = 0; j < 16; j++)
			{
				array[i + j] = (byte)(array4[j] ^ array2[j]);
			}
			array2 = array3;
		}
		return array;
	}
}
/// 响应缓存：按 action 缓存原始 JSON。
/// 进页面先用缓存渲染一帧（立刻有内容），再后台拉新数据覆盖。
/// 之前只有聊表有缓存，好友/动态/公共频道每次进页面都要等网络，
/// 所以切页看起来是"全都在转圈"。
/// 动态磁贴：大/中磁贴显示未读数与最新一条消息，小磁贴靠角标。
/// WP 的磁贴是系统级 UI（不是应用内自绘），所以用 TileUpdateManager + Badge。
public static class Tiles
{
	/// 更新磁贴。unread<=0 时清空角标并显示"暂无新消息"。
	public static void Update(int unread, string latestText, string latestWho)
	{
		try
		{
			string head = (unread > 0) ? (unread + " 条未读") : "暂无新消息";
			string body = string.IsNullOrEmpty(latestText) ? "打开查看会话" : latestText;
			if (!string.IsNullOrEmpty(latestWho)) { body = latestWho + "：" + body; }
			if (body.Length > 40) { body = body.Substring(0, 40) + "…"; }

			// 小磁贴：只显示未读数（角标由 Badge 负责），文字给一句概括
			string xml =
				"<tile><visual version='3'>" +
				"<binding template='TileSmall' branding='name'>" +
				"<text>" + Escape(head) + "</text>" +
				"</binding>" +
				"<binding template='TileMedium' branding='name'>" +
				"<text>" + Escape(head) + "</text>" +
				"<text>" + Escape(body) + "</text>" +
				"</binding>" +
				"<binding template='TileWide' branding='name'>" +
				"<text>" + Escape(head) + "</text>" +
				"<text>" + Escape(body) + "</text>" +
				"</binding>" +
				"<binding template='TileLarge' branding='name'>" +
				"<text>" + Escape(head) + "</text>" +
				"<text>" + Escape(body) + "</text>" +
				"</binding>" +
				"</visual></tile>";

			Windows.Data.Xml.Dom.XmlDocument doc = new Windows.Data.Xml.Dom.XmlDocument();
			doc.LoadXml(xml);
			Windows.UI.Notifications.TileNotification tn =
				new Windows.UI.Notifications.TileNotification(doc);
			Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication().Update(tn);

			// 角标：未读数（0 则清除）
			Windows.Data.Xml.Dom.XmlDocument badgeDoc =
				new Windows.Data.Xml.Dom.XmlDocument();
			if (unread > 0)
			{
				int v = unread > 99 ? 99 : unread;
				badgeDoc.LoadXml("<badge value='" + v + "'/>");
			}
			else
			{
				badgeDoc.LoadXml("<badge value='none'/>");
			}
			Windows.UI.Notifications.BadgeNotification bn =
				new Windows.UI.Notifications.BadgeNotification(badgeDoc);
			Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication().Update(bn);

			try { Api.Diag("磁贴更新 unread=" + unread); } catch { }
		}
		catch (Exception ex)
		{
			try { Api.Diag("磁贴更新失败: " + ex.Message); } catch { }
		}
	}

	private static string Escape(string t)
	{
		if (string.IsNullOrEmpty(t)) { return ""; }
		return t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
			.Replace("\"", "&quot;").Replace("'", "&apos;");
	}
}

/// 磁盘缓存：把关键列表落到 LocalFolder，冷启动时先读它渲染一帧。
///
/// 【为什么用 System.IO 同步读写】
/// 之前用 ApplicationData 的 CreateFileAsync/GetFileAsync（async void），
/// 结果冷启动时"首页已经建好、缓存还没读完"——竞态导致缓存等于没生效。
/// LocalFolder.Path 是真实文件系统路径，用 System.IO 同步读写，ms 级且无时序问题。
public static class DiskCache
{
	private static string _dir;

	private static string Dir()
	{
		if (_dir == null)
		{
			try
			{
				_dir = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
			}
			catch
			{
				_dir = "";
			}
		}
		return _dir;
	}

	private static string PathOf(string key)
	{
		string d = Dir();
		if (string.IsNullOrEmpty(d)) { return null; }
		return System.IO.Path.Combine(d, key + ".cache.json");
	}

	/// 同步写（失败静默，不影响功能）
	public static void Save(string key, string json)
	{
		if (string.IsNullOrEmpty(json)) { return; }
		try
		{
			string p = PathOf(key);
			if (p == null) { return; }
			System.IO.File.WriteAllText(p, json);
		}
		catch (Exception ex)
		{
			try { Api.Diag("DiskCache.Save " + key + " 失败: " + ex.Message); } catch { }
		}
	}

	/// 同步读；没有缓存或失败返回 null
	public static string Load(string key)
	{
		try
		{
			string p = PathOf(key);
			if (p == null || !System.IO.File.Exists(p)) { return null; }
			string t = System.IO.File.ReadAllText(p);
			return string.IsNullOrEmpty(t) ? null : t;
		}
		catch
		{
			return null;
		}
	}

	/// 清掉所有磁盘缓存（退出登录时用）
	public static void Clear()
	{
		try
		{
			foreach (string k in new string[] { "chats", "friends", "hot", "posts", "sync" })
			{
				string p = PathOf(k);
				if (p != null && System.IO.File.Exists(p)) { System.IO.File.Delete(p); }
			}
		}
		catch { }
	}
}

public static class Cache
{
	private static readonly Dictionary<string, string> _d = new Dictionary<string, string>();
	private static readonly Dictionary<string, long> _t = new Dictionary<string, long>();

	public static bool Has(string k)
	{
		string v;
		return _d.TryGetValue(k, out v) && !string.IsNullOrEmpty(v);
	}

	public static string Get(string k)
	{
		string v;
		return _d.TryGetValue(k, out v) ? v : null;
	}

	/// 冷启动预加载：把磁盘缓存读回内存，让所有页面的 `Cache.Has(...)` 首次即可命中。
	/// 不预加载的话，进程刚起时内存字典是空的，每个页面第一次进来都得等网络。
	private static readonly string[] _keys = new string[] { "chats", "friends", "hot", "posts", "sync", "boot" };
	private static int _preloadLeft;

	public static void PreloadAll(Action done)
	{
		// 同步预加载：System.IO 读本地小文件是 ms 级，不存在竞态。
		int n = 0;
		foreach (string k in _keys)
		{
			try
			{
				string json = DiskCache.Load(k);
				if (!string.IsNullOrEmpty(json))
				{
					_d[k] = json;
					n++;
				}
			}
			catch
			{
			}
		}
		try { Api.Diag("预加载磁盘缓存: 命中 " + n + "/" + _keys.Length); } catch { }
		if (done != null) { done(); }
	}

	public static void Put(string k, string v)
	{
		if (string.IsNullOrEmpty(v))
		{
			return;
		}
		// 出错响应不写缓存，免得把一次失败固化下来
		if (v.IndexOf("\"error\"", StringComparison.Ordinal) >= 0 && v.Length < 300)
		{
			return;
		}
		// 校验通过才落盘：之前写在最前面，错误响应也会被写进磁盘
		DiskCache.Save(k, v);
		_d[k] = v;
		try { _t[k] = DateTime.Now.Ticks; } catch { }
	}

	/// 缓存是否过期（秒）
	public static bool Stale(string k, int seconds)
	{
		long t;
		if (!_t.TryGetValue(k, out t))
		{
			return true;
		}
		return (DateTime.Now.Ticks - t) > (long)seconds * 10000000L;
	}

	public static void Clear()
	{
		_d.Clear();
		_t.Clear();
	}
}

public static class Json
{
	public static Dictionary<string, object> ParseObject(string s)
	{
		int i = 0;
		return (Dictionary<string, object>)ParseValue(s, ref i);
	}

	public static List<object> ParseArray(string s)
	{
		int i = 0;
		return (List<object>)ParseValue(s, ref i);
	}

	private static object ParseValue(string s, ref int i)
	{
		SkipWs(s, ref i);
		if (i >= s.Length)
		{
			return null;
		}
		switch (s[i])
		{
		case '{':
			return ParseObj(s, ref i);
		case '[':
			return ParseArr(s, ref i);
		case '"':
			return ParseStr(s, ref i);
		case 't':
			i += 4;
			return true;
		case 'f':
			i += 5;
			return false;
		case 'n':
			i += 4;
			return null;
		default:
			return ParseNum(s, ref i);
		}
	}

	private static void SkipWs(string s, ref int i)
	{
		while (i < s.Length && char.IsWhiteSpace(s[i]))
		{
			i++;
		}
	}

	private static Dictionary<string, object> ParseObj(string s, ref int i)
	{
		Dictionary<string, object> dictionary = new Dictionary<string, object>();
		i++;
		SkipWs(s, ref i);
		if (i < s.Length && s[i] == '}')
		{
			i++;
			return dictionary;
		}
		while (i < s.Length)
		{
			SkipWs(s, ref i);
			string key = ParseStr(s, ref i);
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ':')
			{
				i++;
			}
			dictionary[key] = ParseValue(s, ref i);
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ',')
			{
				i++;
				continue;
			}
			if (i < s.Length && s[i] == '}')
			{
				i++;
			}
			break;
		}
		return dictionary;
	}

	private static List<object> ParseArr(string s, ref int i)
	{
		List<object> list = new List<object>();
		i++;
		SkipWs(s, ref i);
		if (i < s.Length && s[i] == ']')
		{
			i++;
			return list;
		}
		while (i < s.Length)
		{
			list.Add(ParseValue(s, ref i));
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ',')
			{
				i++;
				continue;
			}
			if (i < s.Length && s[i] == ']')
			{
				i++;
			}
			break;
		}
		return list;
	}

	private static string ParseStr(string s, ref int i)
	{
		if (i < s.Length && s[i] == '"')
		{
			i++;
			StringBuilder stringBuilder = new StringBuilder();
			while (i < s.Length && s[i] != '"')
			{
				if (s[i] == '\\' && i + 1 < s.Length)
				{
					i++;
					char c = s[i];
					switch (c)
					{
					case 'n':
						stringBuilder.Append('\n');
						break;
					case 't':
						stringBuilder.Append('\t');
						break;
					case 'r':
						stringBuilder.Append('\r');
						break;
					case 'b':
						stringBuilder.Append('\b');
						break;
					case 'f':
						stringBuilder.Append('\f');
						break;
					case 'u':
						if (i + 4 < s.Length)
						{
							int num = Convert.ToInt32(s.Substring(i + 1, 4), 16);
							stringBuilder.Append((char)num);
							i += 4;
						}
						break;
					default:
						stringBuilder.Append(c);
						break;
					}
					i++;
				}
				else
				{
					stringBuilder.Append(s[i++]);
				}
			}
			i++;
			return stringBuilder.ToString();
		}
		int num2 = i;
		while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']')
		{
			i++;
		}
		return s.Substring(num2, i - num2).Trim();
	}

	private static object ParseNum(string s, ref int i)
	{
		int num = i;
		while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0)
		{
			i++;
		}
		string s2 = s.Substring(num, i - num);
		if (double.TryParse(s2, out var result))
		{
			return result;
		}
		return 0.0;
	}

	public static string Esc(string v)
	{
		if (v == null)
		{
			return "";
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (char c in v)
		{
			switch (c)
			{
			case '\n':
				stringBuilder.Append("\\n");
				continue;
			case '\r':
				stringBuilder.Append("\\r");
				continue;
			case '\t':
				stringBuilder.Append("\\t");
				continue;
			}
			if (c != '"')
			{
				if (c == '\\')
				{
					stringBuilder.Append("\\\\");
				}
				else if (c < ' ')
				{
					int num = c;
					stringBuilder.Append("\\u" + num.ToString("x4"));
				}
				else
				{
					stringBuilder.Append(c);
				}
			}
			else
			{
				stringBuilder.Append("\\\"");
			}
		}
		return stringBuilder.ToString();
	}

	public static string Str(Dictionary<string, object> d, string k)
	{
		object value;
		return (d == null || !d.TryGetValue(k, out value) || value == null) ? "" : value.ToString();
	}

	public static int Int(Dictionary<string, object> d, string k)
	{
		if (d == null || !d.TryGetValue(k, out var value) || value == null)
		{
			return 0;
		}
		double result;
		return double.TryParse(value.ToString(), out result) ? ((int)result) : 0;
	}

	public static long Long(Dictionary<string, object> d, string k)
	{
		if (d == null || !d.TryGetValue(k, out var value) || value == null)
		{
			return 0L;
		}
		double result;
		return (!double.TryParse(value.ToString(), out result)) ? 0 : ((long)result);
	}

	public static bool Bool(Dictionary<string, object> d, string k)
	{
		if (d == null || !d.TryGetValue(k, out var value) || value == null)
		{
			return false;
		}
		if (value is bool)
		{
			return (bool)value;
		}
		string text = value.ToString();
		return text == "true" || text == "1";
	}

	public static List<object> Arr(Dictionary<string, object> d, string k)
	{
		object value;
		return (d == null || !d.TryGetValue(k, out value) || !(value is List<object>)) ? new List<object>() : ((List<object>)value);
	}
}
public static class Api
{
	public const string BASE = "https://schat.app.workbuddy.host";

	public const string TOUCH = "https://schat.app.workbuddy.host/touch.php";

	public const string AUTH = "https://schat.app.workbuddy.host/backend/auth.php";

	public const string SHARECODE = "XCKN4N4XCB";

	private static readonly Dictionary<string, string> _cookies = new Dictionary<string, string>();

	private static readonly object _lock = new object();

	private const string PREF_COOKIE = "schat_cookies";

	public static string SessionToken = "";

	private const string PREF_TOKEN = "schat_token";

	public static HUser Me;

	public static readonly Dictionary<int, string> Remarks = new Dictionary<int, string>();

	private static string Q(string action)
	{
		return "?action=" + action + "&sharecode=XCKN4N4XCB";
	}

	/// 把底层英文异常翻译成用户能看懂的中文提示。
	/// 之前直接把 ex.Message 显示在红字里（"The remote server returned an error:
	/// NotFound." 这种），用户完全不知道发生了什么。
	public static string FriendlyNetError(Exception ex)
	{
		string m = (ex == null) ? "" : (ex.Message ?? "");
		string low = m.ToLowerInvariant();
		if (low.Contains("timeout") || low.Contains("timed out") || low.Contains("超时"))
		{
			return "网络超时，请检查网络后重试";
		}
		if (low.Contains("notfound") || low.Contains("not found") || low.Contains("404"))
		{
			return "服务器找不到该接口（可能服务未更新）";
		}
		if (low.Contains("name resolution") || low.Contains("dns") || low.Contains("host"))
		{
			return "无法解析服务器地址，请检查网络";
		}
		if (low.Contains("connect") || low.Contains("network") || low.Contains("unreachable"))
		{
			return "连不上服务器，请检查网络";
		}
		if (low.Contains("401") || low.Contains("403") || low.Contains("unauthorized"))
		{
			return "登录已过期，请重新登录";
		}
		if (low.Contains("500") || low.Contains("502") || low.Contains("503"))
		{
			return "服务器暂时不可用，请稍后重试";
		}
		// 兜底：保留原始信息，但标明是网络错误
		return "网络错误：" + (m.Length > 80 ? m.Substring(0, 80) : m);
	}

	/// 最近几条 Diag，供屏幕诊断叠层显示（这样截图就能看到 HTTP 到底发生了什么）
	public static readonly StringBuilder DiagTail = new StringBuilder();

	/// 常开错误环：**不受**日志总开关影响，只记异常/失败。
	/// 总开关默认关闭时 DiagTail 永远是空的，导致「上传日志」传上去是空串
	/// （线上 diag_logs 里 payload 长度为 0 就是这么来的）。
	/// 错误必须永远留证，否则出问题只能靠猜。
	public static readonly StringBuilder ErrTail = new StringBuilder();

	/// 记一条「必须留下」的错误。不受 Verbose 影响。
	public static void Err(string msg)
	{
		try
		{
			ErrTail.Append(DateTime.Now.ToString("HH:mm:ss")).Append(' ').Append(msg).Append('\n');
			if (ErrTail.Length > 6000)
			{
				ErrTail.Remove(0, ErrTail.Length - 6000);
			}
		}
		catch
		{
		}
	}

	/// 上传诊断用的快照：环境 + 常开错误环 + 详细日志（若开关打开）。
	public static string Snapshot()
	{
		StringBuilder sb = new StringBuilder();
		try
		{
			string ver = "?";
			try { ver = Package.Current.Id.Version.Major + "." + Package.Current.Id.Version.Minor + "." + Package.Current.Id.Version.Build; } catch { }
			sb.Append("== SChat UWP ").Append(ver).Append(" ==\n");
			sb.Append("time: ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
			sb.Append("verbose: ").Append(Verbose ? "on" : "off").Append('\n');
			try
			{
				sb.Append("bounds: ").Append(Window.Current.Bounds.Width).Append('x').Append(Window.Current.Bounds.Height).Append('\n');
			}
			catch
			{
			}
			sb.Append("\n-- 错误环 --\n");
			sb.Append(ErrTail.Length == 0 ? "(无)\n" : ErrTail.ToString());
			if (Verbose)
			{
				sb.Append("\n-- 详细日志 --\n").Append(DiagTail.ToString());
			}
		}
		catch
		{
		}
		return sb.ToString();
	}

	/// 日志推送专用客户端：与业务 HttpClient 完全隔离，
	/// 即使业务请求全部挂死，这条通道也能独立工作。
	private static readonly HttpClient _logHttp = CreateLogHttp();
	private static DateTime _lastPush = DateTime.MinValue;

	private static HttpClient CreateLogHttp()
	{
		HttpClient h = new HttpClient();
		try { h.Timeout = TimeSpan.FromSeconds(5.0); } catch { }
		return h;
	}

	/// 把当前日志 POST 到电脑上的接收服务器（局域网直连）。
	/// 这条通道也是网络诊断的一部分：能连局域网说明网络栈没坏。
	public static async void PushLog()
	{
		try
		{
			if ((DateTime.Now - _lastPush).TotalMilliseconds < 1200.0)
			{
				return;
			}
			_lastPush = DateTime.Now;
			StringContent c = new StringContent(DiagTail.ToString(), Encoding.UTF8, "text/plain");
			await _logHttp.PostAsync("http://192.168.1.27:8099/log", c);
		}
		catch
		{
		}
	}

	private static HttpClient CreateHttp()
	{
		HttpClient h = new HttpClient();
		try
		{
			h.Timeout = TimeSpan.FromSeconds(15.0);
		}
		catch
		{
		}
		return h;
	}

	/// 日志总开关：正式版置 false —— 不写文件、不推局域网、不截图。
	private static bool _verbose;

	/// 诊断日志开关：**默认关闭**，在「我」页面可以打开，选择会持久化。
	/// 关闭时 Diag / MarkStage / PushLog 全部直接返回，不写文件、不发网络。
	public static bool Verbose
	{
		get
		{
			return _verbose;
		}
		set
		{
			_verbose = value;
			try
			{
				AppSettings.ApplicationSettings["diag_log"] = value;
				AppSettings.ApplicationSettings.Save();
			}
			catch
			{
			}
		}
	}

	/// 启动时读回上次的选择（没有记录就是关闭）
	public static void LoadVerbose()
	{
		try
		{
			bool v = false;
			if (AppSettings.ApplicationSettings.TryGetValue<bool>("diag_log", out v))
			{
				_verbose = v;
			}
		}
		catch
		{
			_verbose = false;
		}
	}

	public static void Diag(string msg)
	{
		// 开关关闭时也把「看起来是错误」的记进常开环，其余直接返回
		if (!Verbose)
		{
			if (msg != null &&
				(msg.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0 ||
				 msg.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
				 msg.IndexOf("失败", StringComparison.Ordinal) >= 0 ||
				 msg.IndexOf("异常", StringComparison.Ordinal) >= 0 ||
				 msg.IndexOf("EX ", StringComparison.Ordinal) >= 0 ||
				 msg.IndexOf("超时", StringComparison.Ordinal) >= 0))
			{
				Err(msg);
			}
			return;
		}
		try
		{
			try
			{
				DiagTail.Append(msg).Append("\n");
				if (DiagTail.Length > 4000)
				{
					DiagTail.Remove(0, DiagTail.Length - 4000);
				}
				// 全量覆盖写到图片库：MTP 直接可读，且覆盖写不存在并发追加冲突
				try
				{
					string dpath = System.IO.Path.Combine(KnownFolders.PicturesLibrary.Path, "schat-diag.txt");
					System.IO.File.WriteAllText(dpath, DiagTail.ToString(), Encoding.UTF8);
				}
				catch
				{
				}
				// 局域网推送：电脑端实时可见
				try
				{
					PushLog();
				}
				catch
				{
				}
			}
			catch
			{
			}
			using (FileStream stream = AppFs.Open("crash.txt", FileMode.Append))
			using (StreamWriter streamWriter = new StreamWriter(stream))
			{
				streamWriter.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
			}
		}
		catch
		{
		}
	}

	public static void SaveToken()
	{
		try
		{
			if (string.IsNullOrEmpty(SessionToken))
			{
				// UWP 的 LocalSettings 不接受 null，必须 Remove
				AppSettings.ApplicationSettings.Remove("schat_token");
				App.MarkStage("SaveToken: empty -> removed");
				return;
			}
			AppSettings.ApplicationSettings["schat_token"] = SessionToken;
			AppSettings.ApplicationSettings.Save();
			// LocalSettings 落盘是延迟的，进程被强杀会丢。
			// 再同步写一份文件，确保立即持久化。
			WriteTokenFile(SessionToken);

			// 立刻回读，确认真的写进去了（不再静默失败）
			string back;
			bool okRead = AppSettings.ApplicationSettings.TryGetValue<string>("schat_token", out back);
			App.MarkStage("SaveToken: write=" + SessionToken.Length +
				" readback=" + (okRead ? back.Length : -1));
		}
		catch (Exception ex)
		{
			Diag("SaveToken FAILED: " + ex);
			App.MarkStage("SaveToken FAILED: " + ex.GetType().Name + " " + ex.Message);
		}
	}

	/// token 落盘路径：LocalFolder\schat_token.txt（同步 IO，立即持久化）
	private static string TokenFilePath()
	{
		try
		{
			return System.IO.Path.Combine(
				Windows.Storage.ApplicationData.Current.LocalFolder.Path, "schat_token.txt");
		}
		catch
		{
			return null;
		}
	}

	private static void WriteTokenFile(string token)
	{
		try
		{
			string path = TokenFilePath();
			if (path == null)
			{
				return;
			}
			System.IO.File.WriteAllText(path, token, Encoding.UTF8);
			string back = System.IO.File.ReadAllText(path, Encoding.UTF8);
			App.MarkStage("tokenfile write=" + token.Length + " readback=" + back.Length);
		}
		catch (Exception ex)
		{
			App.MarkStage("tokenfile FAILED " + ex.GetType().Name + ":" + ex.Message);
		}
	}

	private static string ReadTokenFile()
	{
		try
		{
			string path = TokenFilePath();
			if (path != null && System.IO.File.Exists(path))
			{
				string t = System.IO.File.ReadAllText(path, Encoding.UTF8);
				return (t == null) ? "" : t.Trim();
			}
		}
		catch (Exception ex)
		{
			App.MarkStage("tokenfile read FAILED " + ex.Message);
		}
		return "";
	}

	private static void LoadToken()
	{
		try
		{
			string text = default(string);
			bool hit = AppSettings.ApplicationSettings.TryGetValue<string>("schat_token", out text);
			if (hit)
			{
				SessionToken = text ?? "";
			}
			// 设置里没有就去文件里找（文件是同步写入的，更可靠）
			if (string.IsNullOrEmpty(SessionToken))
			{
				string fromFile = ReadTokenFile();
				if (!string.IsNullOrEmpty(fromFile))
				{
					SessionToken = fromFile;
					App.MarkStage("LoadToken: 从文件恢复 len=" + fromFile.Length);
				}
			}
			App.MarkStage("LoadToken: hit=" + hit + " len=" + ((SessionToken == null) ? -1 : SessionToken.Length));
		}
		catch
		{
		}
	}

	public static void LoadRemarks()
	{
		Action("remarks", delegate(string body)
		{
			try
			{
				Dictionary<string, object> dictionary = Json.ParseObject(body);
				if (!dictionary.TryGetValue("remarks", out var value) || !(value is Dictionary<string, object> dictionary2))
				{
					return;
				}
				lock (Remarks)
				{
					Remarks.Clear();
					foreach (KeyValuePair<string, object> item in dictionary2)
					{
						if (int.TryParse(item.Key, out var result) && item.Value != null)
						{
							Remarks[result] = Convert.ToString(item.Value);
						}
					}
				}
			}
			catch
			{
			}
		}, null);
	}

	private static void StorePair(string name, string value)
	{
		if (string.IsNullOrEmpty(name))
		{
			return;
		}
		lock (_lock)
		{
			_cookies[name] = value ?? "";
		}
	}

	private static void StoreCookieHeader(string header)
	{
		if (string.IsNullOrEmpty(header))
		{
			return;
		}
		string[] array = header.Split(new char[1] { ',' });
		foreach (string text in array)
		{
			string text2 = text.Split(new char[1] { ';' })[0].Trim();
			int num = text2.IndexOf('=');
			if (num > 0)
			{
				StorePair(text2.Substring(0, num).Trim(), text2.Substring(num + 1).Trim());
			}
		}
	}

	/// 取任意资源字节（头像/附件）。必须带和 API 一样的 UA/token/cookie，
	/// 否则平台层会把静态文件当成"没通过慢速挑战"直接 403。
	public static async Task<byte[]> FetchBytes(string url)
	{
		try
		{
			HttpClient h = new HttpClient();
			try { h.Timeout = TimeSpan.FromSeconds(20.0); } catch { }
			HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
			req.Headers.TryAddWithoutValidation("User-Agent", "SChat/1.0 (UWP)");
			req.Headers.TryAddWithoutValidation("X-Client", "schat");
			if (!string.IsNullOrEmpty(SessionToken))
			{
				req.Headers.TryAddWithoutValidation("X-SChat-Token", SessionToken);
			}
			string ck = CookieHeader();
			if (!string.IsNullOrEmpty(ck))
			{
				req.Headers.TryAddWithoutValidation("Cookie", ck);
			}
			HttpResponseMessage r = await h.SendAsync(req);
			if (!r.IsSuccessStatusCode)
			{
				Diag("fetchBytes " + (int)r.StatusCode + " " + url);
				return null;
			}
			return await r.Content.ReadAsByteArrayAsync();
		}
		catch (Exception ex)
		{
			Diag("fetchBytes EX " + ex.Message + " " + url);
			return null;
		}
	}

	private static string CookieHeader()
	{
		lock (_lock)
		{
			StringBuilder stringBuilder = new StringBuilder();
			foreach (KeyValuePair<string, string> cookie in _cookies)
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append("; ");
				}
				stringBuilder.Append(cookie.Key).Append('=').Append(cookie.Value);
			}
			return stringBuilder.ToString();
		}
	}

	public static void PersistCookies()
	{
		try
		{
			StringBuilder stringBuilder = new StringBuilder();
			lock (_lock)
			{
				foreach (KeyValuePair<string, string> cookie in _cookies)
				{
					stringBuilder.Append(cookie.Key).Append('=').Append(cookie.Value)
						.Append('\n');
				}
			}
			AppSettings.ApplicationSettings["schat_cookies"] = stringBuilder.ToString();
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
	}

	/// 自动登录（token 恢复）之后必须调一次。
	/// RestoreCookies 只恢复了 token，没有恢复 Api.Me；
	/// 而 Msg.Mine() 依赖 Api.Me.id，为 null 时恒 false，
	/// 结果就是自己的消息也被画在左边灰色（表现成「收发反了」）。
	/// 把消息里的 file_path 变成可直接加载的绝对地址。
	/// 实测 /dl/blob/N 不带 sharecode 返回 403（3174 字节拦截页），
	/// 带上 ?sharecode= 才是 200 + image/jpeg。
	public static string BlobUrl(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return "";
		}
		string url = path;
		if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
		    !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			if (!url.StartsWith("/"))
			{
				url = "/" + url;
			}
			url = BASE + url;
		}
		if (url.IndexOf("sharecode=", StringComparison.OrdinalIgnoreCase) < 0)
		{
			url = url + ((url.IndexOf('?') >= 0) ? "&" : "?") + "sharecode=" + SHARECODE;
		}
		return url;
	}

	public static void LoadMe()
	{
		Action("me", delegate(string body)
		{
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				HUser hUser = UserFrom(d);
				if (hUser != null && hUser.id > 0)
				{
					Me = hUser;
					Diag("me loaded id=" + hUser.id + " name=" + hUser.username);
				}
				else
				{
					Diag("me load empty: " + (body ?? ""));
				}
			}
			catch (Exception ex)
			{
				Diag("LoadMe failed: " + ex.Message);
			}
		}, delegate(string err)
		{
			Diag("LoadMe error: " + err);
		});
	}

	public static bool RestoreCookies()
	{
		LoadToken();
		Diag("restore token len=" + ((SessionToken != null) ? SessionToken.Length : 0));
		if (string.IsNullOrEmpty(SessionToken))
		{
			// 隔离存储是空的（通常是卸载重装后被清空），
			// 从照片库保险箱里取回上次的 token，并回写隔离存储。
			string vaultToken = TokenVault.Load();
			if (!string.IsNullOrEmpty(vaultToken))
			{
				SessionToken = vaultToken;
				SaveToken();
				Diag("token restored from vault len=" + vaultToken.Length);
			}
		}
		if (!string.IsNullOrEmpty(SessionToken))
		{
			return true;
		}
		try
		{
			string text = default(string);
			if (!AppSettings.ApplicationSettings.TryGetValue<string>("schat_cookies", out text) || string.IsNullOrEmpty(text))
			{
				return false;
			}
			lock (_lock)
			{
				_cookies.Clear();
				string[] array = text.Split(new char[1] { '\n' });
				foreach (string text2 in array)
				{
					int num = text2.IndexOf('=');
					if (num > 0)
					{
						_cookies[text2.Substring(0, num)] = text2.Substring(num + 1);
					}
				}
				return _cookies.Count > 0;
			}
		}
		catch
		{
			return false;
		}
	}

	public static void ClearCookies()
	{
		lock (_lock)
		{
			_cookies.Clear();
		}
		try
		{
			AppSettings.ApplicationSettings.Remove("schat_cookies");
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
	}

	private static string Grab(string html, string marker)
	{
		int num = html.IndexOf(marker, StringComparison.Ordinal);
		if (num < 0)
		{
			return null;
		}
		num = html.IndexOf('"', num);
		if (num < 0)
		{
			return null;
		}
		int num2 = html.IndexOf('"', num + 1);
		return (num2 >= 0) ? html.Substring(num + 1, num2 - num - 1) : null;
	}

	private static byte[] Hex(string s)
	{
		byte[] array = new byte[s.Length / 2];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = (byte)((Convert.ToInt32(s[i * 2].ToString(), 16) << 4) + Convert.ToInt32(s[i * 2 + 1].ToString(), 16));
		}
		return array;
	}

	private static bool SolveChallenge(string html)
	{
		try
		{
			string text = Grab(html, "var a=toNumbers");
			string text2 = Grab(html, "b=toNumbers");
			string text3 = Grab(html, "c=toNumbers");
			if (text == null || text2 == null || text3 == null)
			{
				return false;
			}
			byte[] array = Aes128.DecryptCbc(Hex(text), Hex(text2), Hex(text3));
			StringBuilder stringBuilder = new StringBuilder();
			byte[] array2 = array;
			foreach (byte b in array2)
			{
				stringBuilder.Append(b.ToString("x2"));
			}
			lock (_lock)
			{
				_cookies["__test"] = stringBuilder.ToString();
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	// 必须显式设超时：默认 100 秒，断网时会静默挂住很久，
// 期间既不回调成功也不回调失败，界面上就像「什么都没发生」。
	private static readonly HttpClient _http = CreateHttp();

	private static void Http(string method, string url, string json, Action<string> ok, Action<string> fail)
	{
		HttpAsync(method, url, json, ok, fail, 0);
	}

	/// UWP 版 HTTP：
	/// WP8.1 用的 HttpWebRequest + BeginGetRequestStream/BeginGetResponse 在 UWP 上
	/// 已经半残（CookieContainer 直接抛 NotImplementedException），
	/// 所以整体改用 HttpClient，回调签名保持不变，上层一行都不用动。
	private static async void HttpAsync(string method, string url, string json,
		Action<string> ok, Action<string> fail, int attempt)
	{
		try
		{
			Diag("HTTP " + method + " " + url + " token=" +
				((SessionToken == null) ? -1 : SessionToken.Length));
			HttpMethod m = (method == "POST") ? HttpMethod.Post : HttpMethod.Get;
			HttpRequestMessage req = new HttpRequestMessage(m, new Uri(url, UriKind.Absolute));
			req.Headers.TryAddWithoutValidation("X-Client", "schat");
			req.Headers.TryAddWithoutValidation("User-Agent", "SChat/1.0 (UWP)");
			if (!string.IsNullOrEmpty(SessionToken))
			{
				req.Headers.TryAddWithoutValidation("X-SChat-Token", SessionToken);
			}
			string ck = CookieHeader();
			if (!string.IsNullOrEmpty(ck))
			{
				req.Headers.TryAddWithoutValidation("Cookie", ck);
			}
			if (json != null)
			{
				req.Content = new StringContent(json, Encoding.UTF8, "application/json");
			}
			HttpResponseMessage resp = await _http.SendAsync(req);
			// 收 Set-Cookie
			IEnumerable<string> setCookies;
			if (resp.Headers.TryGetValues("Set-Cookie", out setCookies))
			{
				foreach (string one in setCookies)
				{
					StoreCookieHeader(one);
				}
			}
			Diag("RESP-HEAD " + (int)resp.StatusCode);
			string text = await resp.Content.ReadAsStringAsync();
			Diag("RESP-LEN " + text.Length);
			Diag("RESP " + ((text.Length <= 300) ? text : text.Substring(0, 300)));
			if (text.Contains("slowAES.decrypt") && attempt < 2 && SolveChallenge(text))
			{
				string url2 = url.Contains("i=1") ? url
					: (url + (url.Contains("?") ? "&" : "?") + "i=1");
				HttpAsync(method, url2, json, ok, fail, attempt + 1);
				return;
			}
			if (ok != null)
			{
				ok(text);
			}
		}
		catch (Exception ex)
		{
			Diag("HTTP EX " + ex.GetType().Name + ": " + ex.Message);
			// 冷启动超时 / 瞬时断连很常见，自动重试一次
			if (attempt < 1)
			{
				Diag("retry after: " + ex.Message);
				await Task.Delay(300);
				HttpAsync(method, url, json, ok, fail, attempt + 1);
				return;
			}
			if (fail != null)
			{
				fail(FriendlyNetError(ex));
			}
		}
	}

	public static void Action(string name, Action<string> ok, Action<string> fail)
	{
		Http("GET", "https://schat.app.workbuddy.host/touch.php" + Q(name), null, ok, fail);
	}

	public static void Recalls(int convId, Action<List<long>> ok, Action<string> fail)
	{
		if (convId <= 0)
		{
			if (ok != null)
			{
				ok(new List<long>());
			}
			return;
		}
		Action("recalls&conv=" + convId, delegate(string body)
		{
			List<long> list = new List<long>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "recalled"))
				{
					if (long.TryParse(Convert.ToString(item), out var result))
					{
						list.Add(result);
					}
				}
			}
			catch
			{
			}
			if (ok != null)
			{
				ok(list);
			}
		}, fail);
	}

	public static void Sync(long since, Action<List<Msg>> ok, Action<string> fail)
	{
		Action("sync&since=" + since, delegate(string body)
		{
			List<Msg> list = new List<Msg>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				List<object> list2 = Json.Arr(d, "messages");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "msgs");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Msg.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			if (ok != null)
			{
				ok(list);
			}
		}, fail);
	}

	public static void UploadAttachment(byte[] data, string fileName, Action<string, long> ok, Action<string> fail)
	{
		UploadAttachment(data, fileName, ok, fail, null);
	}

	/// 带进度回调的上传：progress 传 0~100，null 表示收到但还没发出去。
	public static void UploadAttachment(byte[] data, string fileName, Action<string, long> ok, Action<string> fail, Action<int> progress)
	{
		string boundary = "----SChat" + DateTime.UtcNow.Ticks;
		string text = ((!string.IsNullOrEmpty(fileName)) ? fileName.Replace("\"", "").Replace("/", "_") : "file");
		string s = "--" + boundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + text + "\"\r\nContent-Type: application/octet-stream\r\n\r\n";
		string s2 = "\r\n--" + boundary + "--\r\n";
		byte[] bytes = Encoding.UTF8.GetBytes(s);
		byte[] bytes2 = Encoding.UTF8.GetBytes(s2);
		byte[] body = new byte[bytes.Length + data.Length + bytes2.Length];
		System.Buffer.BlockCopy(bytes, 0, body, 0, bytes.Length);
		System.Buffer.BlockCopy(data, 0, body, bytes.Length, data.Length);
		System.Buffer.BlockCopy(bytes2, 0, body, bytes.Length + data.Length, bytes2.Length);

		UploadAttachmentAsync(body, boundary, ok, fail, progress);
	}

	/// UWP 版上传：HttpWebRequest -> HttpClient（ByteArrayContent 直接带 multipart 字节）。
	private static async void UploadAttachmentAsync(byte[] body, string boundary,
		Action<string, long> ok, Action<string> fail, Action<int> progress)
	{
		try
		{
			HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post,
				new Uri("https://schat.app.workbuddy.host/backend/api.php?r=upload-attachment&sharecode=XCKN4N4XCB", UriKind.Absolute));
			req.Headers.TryAddWithoutValidation("X-Client", "schat");
			req.Headers.TryAddWithoutValidation("User-Agent", "SChat/1.0 (UWP)");
			if (!string.IsNullOrEmpty(SessionToken))
			{
				req.Headers.TryAddWithoutValidation("X-SChat-Token", SessionToken);
			}
			string ck = CookieHeader();
			if (!string.IsNullOrEmpty(ck))
			{
				req.Headers.TryAddWithoutValidation("Cookie", ck);
			}
			ByteArrayContent content = new ByteArrayContent(body);
			content.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
			req.Content = content;
			// 进度：System.Net.Http 的 SendAsync 没有进度机制，
			// 上传改走 Windows.Web.Http.HttpClient（WinRT 原生），
			// SendRequestAsync 返回 IAsyncOperationWithProgress，自带 BytesSent 回调。
			long total = Math.Max(1, body.Length);
			HttpResponseMessage resp = null;
			Windows.Web.Http.HttpClient whc = new Windows.Web.Http.HttpClient();
			try
			{
				Windows.Web.Http.HttpRequestMessage wreq =
					new Windows.Web.Http.HttpRequestMessage(Windows.Web.Http.HttpMethod.Post, req.RequestUri);
				wreq.Headers.TryAppendWithoutValidation("X-Client", "schat");
				wreq.Headers.TryAppendWithoutValidation("User-Agent", "SChat/1.0 (UWP)");
				if (!string.IsNullOrEmpty(SessionToken))
				{
					wreq.Headers.TryAppendWithoutValidation("X-SChat-Token", SessionToken);
				}
				string ck2 = CookieHeader();
				if (!string.IsNullOrEmpty(ck2))
				{
					wreq.Headers.TryAppendWithoutValidation("Cookie", ck2);
				}
				// 【必须显式设 multipart 的 Content-Type】不设的话服务端 parseMultipart
				// 拿不到 boundary，直接回"没有收到文件"，表现就是图片永远发不出去。
				Windows.Web.Http.HttpBufferContent wcontent =
					new Windows.Web.Http.HttpBufferContent(body.AsBuffer());
				wcontent.Headers.TryAppendWithoutValidation("Content-Type",
					"multipart/form-data; boundary=" + boundary);
				wreq.Content = wcontent;

				Windows.Foundation.IAsyncOperationWithProgress<Windows.Web.Http.HttpResponseMessage,
					Windows.Web.Http.HttpProgress> op = whc.SendRequestAsync(wreq);
				op.Progress = delegate(Windows.Foundation.IAsyncOperationWithProgress<Windows.Web.Http.HttpResponseMessage,
					Windows.Web.Http.HttpProgress> o, Windows.Web.Http.HttpProgress p)
				{
					try
					{
						ulong sent = p.BytesSent;
						int pct = (int)(sent * 100 / (ulong)total);
						if (progress != null)
						{
							UwpCompat.UiPost(delegate { progress(Math.Min(100, pct)); });
						}
					}
					catch
					{
					}
				};
				Windows.Web.Http.HttpResponseMessage wresp = await op;
				resp = new HttpResponseMessage((System.Net.HttpStatusCode)(int)wresp.StatusCode);
				resp.Content = new StringContent(await wresp.Content.ReadAsStringAsync(), Encoding.UTF8, "application/json");
			}
			catch (Exception wex)
			{
				Diag("upload WHC EX " + wex.Message);
			}
			if (resp == null)
			{
				resp = await _http.SendAsync(req);
			}
			IEnumerable<string> setCookies;
			if (resp.Headers.TryGetValues("Set-Cookie", out setCookies))
			{
				foreach (string one in setCookies)
				{
					StoreCookieHeader(one);
				}
			}
			string s3 = await resp.Content.ReadAsStringAsync();
			string text4 = null;
			long arg = 0L;
			try
			{
				Dictionary<string, object> d0 = Json.ParseObject(s3);
				if (Json.Str(d0, "error") == "")
				{
					text4 = Json.Str(d0, "path");
					if (text4 == "")
					{
						text4 = Json.Str(d0, "file_path");
					}
					arg = Json.Long(d0, "size");
				}
			}
			catch
			{
			}
			if (ok != null)
			{
				ok(text4, arg);
			}
		}
		catch (Exception ex)
		{
			Diag("UPLOAD EX " + ex.GetType().Name + ": " + ex.Message);
			if (fail != null)
			{
				fail(ex.Message);
			}
		}
	}

	public static void SendMedia(int convId, string kind, string filePath, string fileName, long fileSize, Action<string> ok, Action<string> fail)
	{
		ActionPost("send", new Dictionary<string, object>
		{
			{ "conv_id", convId },
			{ "kind", kind },
			{ "text", "" },
			{ "file_path", filePath },
			{ "file_name", fileName },
			{ "file_size", fileSize },
			{
				"client_id",
				Guid.NewGuid().ToString()
			}
		}, ok, fail);
	}

	public static void ActionPost(string name, Dictionary<string, object> fields, Action<string> ok, Action<string> fail)
	{
		StringBuilder stringBuilder = new StringBuilder("{");
		bool flag = true;
		foreach (KeyValuePair<string, object> field in fields)
		{
			if (!flag)
			{
				stringBuilder.Append(',');
			}
			flag = false;
			stringBuilder.Append('"').Append(field.Key).Append("\":");
			if (field.Value == null)
			{
				stringBuilder.Append("null");
			}
			else if (field.Value is bool)
			{
				stringBuilder.Append((!(bool)field.Value) ? "false" : "true");
			}
			else if (field.Value is int || field.Value is long || field.Value is double)
			{
				stringBuilder.Append(field.Value);
			}
			else
			{
				stringBuilder.Append('"').Append(Json.Esc(field.Value.ToString())).Append('"');
			}
		}
		stringBuilder.Append('}');
		Http("POST", "https://schat.app.workbuddy.host/touch.php" + Q(name), stringBuilder.ToString(), ok, fail);
	}

	public static void AuthPost(string name, Dictionary<string, object> fields, Action<string> ok, Action<string> fail)
	{
		StringBuilder stringBuilder = new StringBuilder("{");
		bool flag = true;
		foreach (KeyValuePair<string, object> field in fields)
		{
			if (!flag)
			{
				stringBuilder.Append(',');
			}
			flag = false;
			stringBuilder.Append('"').Append(field.Key).Append("\":");
			if (field.Value == null)
			{
				stringBuilder.Append("null");
			}
			else if (field.Value is bool)
			{
				stringBuilder.Append((!(bool)field.Value) ? "false" : "true");
			}
			else if (field.Value is int || field.Value is long || field.Value is double)
			{
				stringBuilder.Append(field.Value);
			}
			else
			{
				stringBuilder.Append('"').Append(Json.Esc(field.Value.ToString())).Append('"');
			}
		}
		stringBuilder.Append('}');
		Http("POST", "https://schat.app.workbuddy.host/backend/auth.php" + Q(name), stringBuilder.ToString(), ok, fail);
	}

	public static void Logout()
	{
		try
		{
			lock (_lock)
			{
				_cookies.Clear();
			}
			if (AppSettings.ApplicationSettings.Contains("schat_cookies"))
			{
				AppSettings.ApplicationSettings.Remove("schat_cookies");
			}
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
		Me = null;
		SessionToken = "";
		try
		{
			AppSettings.ApplicationSettings.Remove("schat_token");
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
	}

	public static void Login(string user, string pass, Action<HUser> ok, Action<string> fail)
	{
		AuthPost("login", new Dictionary<string, object>
		{
			{ "login", user },
			{ "password", pass }
		}, delegate(string body)
		{
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				if (Json.Str(d, "error") != "")
				{
					if (fail != null)
					{
						fail(Json.Str(d, "error"));
					}
				}
				else
				{
					HUser hUser = UserFrom(d);
					string text = Json.Str(d, "token");
					if (!string.IsNullOrEmpty(text))
					{
						SessionToken = text;
						SaveToken();
						// 同时写一份到照片库：隔离存储会随卸载清空，
						// 照片库不会，这样卸载重装后仍能自动登录。
						TokenVault.Save(text);
						Diag("token saved " + text.Substring(0, Math.Min(8, text.Length)));
					}
					if (hUser != null)
					{
						Me = hUser;
						PersistCookies();
						if (ok != null)
						{
							ok(hUser);
						}
					}
					else if (fail != null)
					{
						fail("返回里没人");
					}
				}
			}
			catch (Exception ex)
			{
				if (fail != null)
				{
					fail(ex.Message);
				}
			}
		}, fail);
	}

	private static HUser UserFrom(Dictionary<string, object> d)
	{
		Dictionary<string, object> dictionary = null;
		// 登录返回 {"user":{...}}，me 接口返回 {"me":{...}}，两种都要认。
		if (d.TryGetValue("user", out var value) && value is Dictionary<string, object>)
		{
			dictionary = (Dictionary<string, object>)value;
		}
		else if (d.TryGetValue("me", out var value2) && value2 is Dictionary<string, object>)
		{
			dictionary = (Dictionary<string, object>)value2;
		}
		else if (d.ContainsKey("id"))
		{
			dictionary = d;
		}
		if (dictionary == null)
		{
			return null;
		}
		HUser hUser = new HUser();
		hUser.id = Json.Int(dictionary, "id");
		hUser.username = Json.Str(dictionary, "username");
		hUser.avatar = Json.Str(dictionary, "avatar");
		hUser.bio = Json.Str(dictionary, "bio");
		return hUser;
	}

	public static void Boot(long since, Action<Dictionary<string, object>> ok, Action<string> fail)
	{
		Action("boot&since=" + since, delegate(string body)
		{
			try
			{
				// 缓存 boot：好友申请数量、requests 列表都从它取
				Cache.Put("boot", body);
				Dictionary<string, object> obj = Json.ParseObject(body);
				if (ok != null)
				{
					ok(obj);
				}
			}
			catch (Exception ex)
			{
				if (fail != null)
				{
					fail(ex.Message);
				}
			}
		}, fail);
	}
}
public class HUser
{
	public int id;

	public string username = "";

	public string avatar = "";

	public string bio = "";
}
public partial class App : Application
	{
		private Page _start;

		public static Page CurrentPage;

		public Frame RootFrame { get; private set; }

		/// 静态访问器：Nav 等静态方法需要拿到根 Frame
		public static Frame Frame_
		{
			get
			{
				App a = Application.Current as App;
				return (a == null) ? null : a.RootFrame;
			}
		}

		public App()
		{
			// UWP 的 App 构造函数跑在 Window.Current 还不存在的时候，
			// 所以真正的初始化必须搬到 OnLaunched。这里只挂全局异常钩子。
			// 最先读回诊断日志开关（默认关闭），后面所有 Diag 才有意义
			try { Api.LoadVerbose(); } catch { }
			Log("=== App ctor enter ===");
			MarkStage("A. App ctor 开始");

			// 全局异常捕获：任何未处理异常都写进日志文件，电脑端可直接取
			try
			{
				this.UnhandledException += delegate(object us, Windows.UI.Xaml.UnhandledExceptionEventArgs ue)
				{
					Api.Diag("!! UNHANDLED " + ue.Message + " | " + ue.Exception);
					ue.Handled = true;
				};
				TaskScheduler.UnobservedTaskException += delegate(object ts, UnobservedTaskExceptionEventArgs te)
				{
					Api.Diag("!! UNOBSERVED " + te.Exception);
					te.SetObserved();
				};
			}
			catch (Exception exH)
			{
				Log("hook exceptions failed: " + exH.Message);
			}
			Api.Diag("=== SChat UWP 启动，日志开始 ===");
			Api.Diag("包版本 " + Windows.ApplicationModel.Package.Current.Id.Version.Major + "." +
				Windows.ApplicationModel.Package.Current.Id.Version.Minor + "." +
				Windows.ApplicationModel.Package.Current.Id.Version.Build);
			try
			{
				InitializeComponent();
				MarkStage("B. InitializeComponent OK");
			}
			catch (Exception exI)
			{
				Log("InitializeComponent failed: " + exI.Message);
			}
			UnhandledException += delegate(object s2, Windows.UI.Xaml.UnhandledExceptionEventArgs e2)
			{
				Exception ex = e2.Exception;
				Log("UNHANDLED: " + ((ex != null) ? ex.ToString() : "null"));
				e2.Handled = true;
			};
			Log("=== App ctor leave ===");
		}

		// ---- 诊断面包屑：往「图片库」写文本，MTP 直接可读 ----
		// 连 App 构造函数都能写，所以即使 OnLaunched 没跑到也能证明 CLR 起来了。
		internal static async void MarkStage(string stage)
		{
			// 诊断总开关关闭时，任何截图路径都必须直接返回
			if (!Api.Verbose)
			{
				return;
			}
			try
			{
				StorageFolder lib = KnownFolders.PicturesLibrary;
				StorageFile f = await lib.CreateFileAsync("schat-stage.txt", CreationCollisionOption.OpenIfExists);
				string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + stage + "\n";
				// 必须用 AppendTextAsync：之前是「读全文+写回」，
				// 多个 MarkStage 并发时会互相覆盖，日志只剩最后一行。
				await FileIO.AppendTextAsync(f, line);
			}
			catch (Exception ex)
			{
				try { Log("MarkStage failed: " + ex.Message); } catch { }
			}
		}

		// ---- 诊断用：开机日志直接画在屏幕上 ----
		private static TextBlock _bootLog;
		private static int _bootLines;
		private static readonly StringBuilder _bootBuf = new StringBuilder();

		private static async void ShootAfter(int ms, string name)
		{
			// 诊断总开关关闭时，任何截图路径都必须直接返回
			if (!Api.Verbose)
			{
				return;
			}
			try
			{
				await Task.Delay(ms);
				CaptureToCameraRoll(name);
			}
			catch
			{
			}
		}

		private static void Boot(string msg)
		{
			try
			{
				Log("[boot] " + msg);
				MarkStage("[boot] " + msg);
				if (_bootLog == null)
				{
					return;
				}
				_bootLines++;
				string line = _bootLines.ToString("00") + ". " + msg + "\n";
				_bootLog.Text = _bootLog.Text + line;
				_bootBuf.Append(line);
			}
			catch
			{
			}
		}

		/// 只用最原始的控件建一个日志页，绝不碰 Theme/Ui 等静态构造器，
		/// 保证在其它东西全部失败时这个页面仍然能显示出来。
		private void ShowBootLogPage(string first)
		{
			try
			{
				Page p = new Page();
				StackPanel sp = new StackPanel();
				sp.Margin = new Thickness(8, 28, 8, 8);
				TextBlock tb = new TextBlock();
				tb.FontSize = 13;
				tb.TextWrapping = TextWrapping.Wrap;
				tb.Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
				tb.Text = first + "\n";
				sp.Children.Add(tb);
				ScrollViewer sv = new ScrollViewer();
		sv.HorizontalScrollMode = ScrollMode.Disabled;
		sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		sv.VerticalScrollMode = ScrollMode.Auto;
				sv.Content = sp;
				p.Content = sv;
				p.Background = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
				_bootLog = tb;
				RootFrame.Content = p;
			}
			catch (Exception ex)
			{
				Log("ShowBootLogPage failed: " + ex);
			}
		}


		private TextBlock _diagText;
		private Grid _contentHost;

		/// 把真实布局数值画到屏幕上，供自动截图取证（不再靠推算）。
		private void RefreshDiag()
		{
			try
			{
				if (_diagText == null)
				{
					return;
				}
				Windows.Graphics.Display.DisplayInformation di =
					Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
				double bW = Window.Current.Bounds.Width;
				double bH = Window.Current.Bounds.Height;
				double cW = (_contentHost == null) ? -1 : _contentHost.ActualWidth;
				double cH = (_contentHost == null) ? -1 : _contentHost.ActualHeight;
				double cvW = (_canvasRef == null) ? -1 : _canvasRef.ActualWidth;
				double cvH = (_canvasRef == null) ? -1 : _canvasRef.ActualHeight;
				_diagText.Text =
					"bounds " + bW + "x" + bH + "\n" +
					"host " + cW.ToString("F0") + "x" + cH.ToString("F0") + "\n" +
					"canvas " + cvW.ToString("F0") + "x" + cvH.ToString("F0") + "\n" +
					"scale " + _scaleRef.ToString("F3") + "  canvasH " + _canvasHRef.ToString("F0") + "\n" +
					"pxPerView " + di.RawPixelsPerViewPixel + "\n" +
					"token " + ((Api.SessionToken == null) ? -1 : Api.SessionToken.Length) + "\n" +
					"--- diag ---\n" + Api.DiagTail.ToString();
			}
			catch (Exception ex)
			{
				if (_diagText != null)
				{
					_diagText.Text = "diag err " + ex.Message;
				}
			}
		}

		/// 把 UI 装进 480x853 的设计画布，再等比缩放到真实视口。
		///
		/// 【实测数据（从设备诊断叠层读出，不要再猜）】
		///   Window.Current.Bounds = 360 x 640
		///   CoreWindow.Bounds     = 360 x 640
		///   RawPixelsPerViewPixel = 3
		///   LogicalDpi            = 288
		///   物理分辨率             = 1080 x 1920
		///
		/// 而 WP8.1 Silverlight 在同一台机器上是 480 x 853（缩放 2.25）。
		/// 所以 UWP 的画布比设计基准小 360/480 = 0.75 倍，
		/// 不缩放的话 480x853 的内容会整体放大 1.33 倍并溢出右下角
		/// （表现：标签巨大、内容被截断、按钮跑出屏幕）。
		private const double DesignWidth = 480.0;

		/// 上一版失败的教训：480 宽的元素放进 360 宽的 Grid，
		/// 默认 Stretch 会把它居中到 x=-60，再按自身左上角缩放，
		/// 结果整体左移、右侧留黑 —— 看起来就是「右边完全不渲染」。
		/// 必须显式 Left/Top 对齐，让它在父容器左上角就位。
		private void AttachScaledContent(UIElement content)
		{
			_contentHost = null;

			double vw = 360.0;
			double vh = 640.0;
			try
			{
				if (Window.Current != null && Window.Current.Bounds.Width > 0.0)
				{
					vw = Window.Current.Bounds.Width;
					vh = Window.Current.Bounds.Height;
				}
			}
			catch
			{
			}

			double scale = vw / DesignWidth;
			double canvasW = DesignWidth;
			double canvasH = (scale > 0.0) ? (vh / scale) : 853.0;

			// 设计画布：内部坐标仍是 480 宽，整体按 scale 缩小
			Grid canvas = new Grid();
			canvas.Width = canvasW;
			canvas.Height = canvasH;
			canvas.HorizontalAlignment = HorizontalAlignment.Left;
			canvas.VerticalAlignment = VerticalAlignment.Top;
			ScaleTransform st = new ScaleTransform();
			st.ScaleX = scale;
			st.ScaleY = scale;
			canvas.RenderTransform = st;
			canvas.RenderTransformOrigin = new Point(0.0, 0.0);
			if (content != null)
			{
				canvas.Children.Add(content);
			}

			if (RootFrame != null)
			{
				RootFrame.Width = canvasW;
				RootFrame.Height = canvasH;
			}

			// 外层固定视口尺寸，保证 canvas 不被父容器拉伸/居中
			Grid host = new Grid();
			host.Width = vw;
			host.Height = vh;
			host.Background = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
			host.HorizontalAlignment = HorizontalAlignment.Left;
			host.VerticalAlignment = VerticalAlignment.Top;
			host.Children.Add(canvas);

			// 屏幕红字叠层已移除：日志改走局域网推送到电脑（见 Api.PushLog）,
			// 不再需要在界面上叠加调试文字。
			_diagText = null;

			Window.Current.Content = host;
			_contentHost = host;
			_canvasRef = canvas;
			_scaleRef = scale;
			_canvasHRef = canvasH;
			RefreshDiag();
			MarkStage("[attach] vw=" + vw + " vh=" + vh + " scale=" + scale.ToString("F3") +
				" canvas=" + canvasW + "x" + canvasH.ToString("F1"));
		}

		private Grid _canvasRef;
		private double _scaleRef;
		private double _canvasHRef;

		protected override void OnLaunched(LaunchActivatedEventArgs e)
		{
			Log("=== OnLaunched enter ===");

			// 主题偏好必须在建任何界面之前读回，否则先按默认深色画一遍再变会闪。
			try { Theme.Load(); } catch (Exception exTheme) { Log("[boot] Theme.Load 失败: " + exTheme.Message); }

			// 1) 先把窗口挂上并激活 —— 这三行不做任何可能失败的事
			try
			{
				RootFrame = new Frame();
				AttachScaledContent(RootFrame);
				Window.Current.Activate();
				Log("[boot] window activated");

				// 网络状态探测：这一条就能断定设备到底有没有外网
				try
				{
					Windows.Networking.Connectivity.ConnectionProfile prof =
						Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
					if (prof == null)
					{
						Api.Diag("NET profile=NULL 设备无网络连接");
					}
					else
					{
						Api.Diag("NET profile=" + prof.ProfileName +
							" level=" + prof.GetNetworkConnectivityLevel() +
							" cost=" + prof.GetConnectionCost().NetworkCostType);
					}
				}
				catch (Exception exNet)
				{
					Api.Diag("NET probe failed: " + exNet.GetType().Name + " " + exNet.Message);
				}

				// 诊断叠层持续刷新，保证截图里是布局稳定后的数值

			}
			catch (Exception exW)
			{
				Log("FATAL window: " + exW);
				return;
			}

			// 2) 立刻显示开机日志页
			ShowBootLogPage("SChat 启动中…");
			Boot("window activated");

			// 【诊断】截图调度必须放在最前面：放在末尾的话，
			// 一旦前面抛异常就永远走不到，什么也留不下来。
			ShootAfter(800,  "schat-t1s.png");
			ShootAfter(2500, "schat-t3s.png");
			ShootAfter(6000, "schat-t7s.png");
			// 默认超时是 100 秒，网络挂住时前 7 秒什么都看不到。
			// 补两个更晚的时间点，确保能拍到超时后的异常。
			ShootAfter(20000, "schat-t20s.png");
			ShootAfter(40000, "schat-t40s.png");

			try
			{
				// 抓一次 UI 线程队列，供全应用 Post 回主线程
				UwpCompat.UiDispatcher = Window.Current.CoreWindow.Dispatcher;
				Boot("dispatcher queue ok");

				RootFrame.Background = Theme.Bg;
				Boot("theme ok");

				ApplyGlobalStyles();
				Boot("global styles ok");

				// 系统返回键：UWP 用 SystemNavigationManager，不再有 BackKeyPress
				// ---- 左边缘右滑返回（手势）----
				// W10M 的系统返回手势在「手动换 RootFrame.Content」的页面结构里
				// 不一定能触发 BackRequested，所以自己识别一次边缘滑动。
				try
				{
					bool _edgeDown = false;
					Point _edgeStart = new Point(0.0, 0.0);
					// 绑在最外层 Window.Content：绑在 RootFrame 上会被页面内部
					// 控件（ScrollViewer/气泡）抢先处理，边缘滑动到不了这里。
					UIElement gestureHost = (UIElement)Window.Current.Content;
					if (gestureHost == null) { gestureHost = RootFrame; }
					gestureHost.PointerPressed += delegate(object gs, PointerRoutedEventArgs ge)
					{
						try
						{
							Point pt = ge.GetCurrentPoint(RootFrame).Position;
							if (pt.X <= 32.0)
							{
								_edgeDown = true;
								_edgeStart = pt;
							}
							else
							{
								_edgeDown = false;
							}
						}
						catch { }
					};
					gestureHost.PointerReleased += delegate(object gs, PointerRoutedEventArgs ge)
					{
						try
						{
							if (!_edgeDown) { return; }
							_edgeDown = false;
							Point pt = ge.GetCurrentPoint(gestureHost).Position;
							double dx = pt.X - _edgeStart.X;
							double dy = Math.Abs(pt.Y - _edgeStart.Y);
							// 横向位移够大、纵向别太偏，才当成返回手势
							if (dx > 70.0 && dy < 120.0 && Nav.CanGoBack())
							{
								Nav.Back();
							}
						}
						catch { }
					};
					Boot("edge-swipe back gesture ok");
				}
				catch (Exception exG)
				{
					Log("edge gesture failed: " + exG.Message);
				}

				SystemNavigationManager.GetForCurrentView().BackRequested += delegate(object s2, BackRequestedEventArgs e2)
				{
					// Nav 是静态类，没有实例可转型；直接问它的导航栈
					if (Nav.CanGoBack())
					{
						e2.Handled = true;
						Nav.Back();
					}
				};

				Boot("hooks ok");
				Log("try restore cookies");
				bool flag = false;
				try
				{
					flag = Api.RestoreCookies();
				}
				catch (Exception ex)
				{
					Log("RestoreCookies threw: " + ex);
				}
				Log("restored=" + flag);
				Boot("restore=" + flag);
				if (flag)
				{
					// 【冷启动预加载】先把磁盘缓存读回内存再建首页。
					// 不预加载的话：首页和聊天页第一次进来都只能等网络（白屏/黑屏），
					// 用户看到的"第一次没缓存、第二次才有"就是这个原因。
					try
					{
						Boot("preloading disk cache");
						Cache.PreloadAll(delegate
						{
							// 首页建好后再后台预热解析，别和首页抢 UI 线程
							try { ChatPage.PreparseSyncInBackground(); } catch { }
							try
							{
								UwpCompat.UiPost(delegate
								{
									Log("building ChatListPage (after preload)");
									_start = (Page)(object)new ChatListPage();
									Api.LoadMe();
									RootFrame.Content = _start;
									CurrentPage = _start;
									Boot("content set OK -> 启动完成");
								});
							}
							catch (Exception exPl)
							{
								Log("preload page build failed: " + exPl.Message);
							}
						});
						// 预加载是异步的，首页在上面回调里建，这里提前返回
						return;
					}
					catch (Exception exPr)
					{
						Log("preload failed, fallback: " + exPr.Message);
					}
					Log("building ChatListPage");
					Boot("building ChatListPage");
					_start = (Page)(object)new ChatListPage();
					// 自动登录路径必须补拉 me，否则 Api.Me 为 null，
					// 聊天页所有消息都会判定成「不是我发的」（全在左边灰色）。
					Api.LoadMe();
				}
				else
				{
					Log("building LoginPage");
					Boot("building LoginPage");
					_start = (Page)(object)new LoginPage();
				}
				Log("page built: " + ((object)_start).GetType().Name);
				RootFrame.Content = _start;
				CurrentPage = _start;
				Log("content set OK");
				Boot("content set OK -> 启动完成");

			}
			catch (Exception ex2)
			{
				Log("FATAL: " + ex2);
				try
				{
					RootFrame.Content = ErrorPage(ex2);
					Window.Current.Activate();
					ShootAfter(500, "schat-error.png");
				}
				catch (Exception ex3)
				{
					Log("even ErrorPage failed: " + ex3);
				}
			}
		}

	private static void Log(string msg)
	{
		try
		{
			using (FileStream stream = AppFs.Open("crash.txt", FileMode.Append))
			using (StreamWriter streamWriter = new StreamWriter(stream))
			{
				streamWriter.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
			}
		}
		catch
		{
		}
	}

	private static void ApplyGlobalStyles()
	{
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0010: Expected O, but got Unknown
		try
		{
			ResourceDictionary val = (ResourceDictionary)XamlReader.Load("<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>\n  <!-- UWP 版全局样式。\n       目的：把 UWP 默认控件的「按下变白 / 默认内边距撑大 / 行高松散」全部去掉，\n       回到 Metro 的扁平紧凑观感。\n       注意 UWP 的 TextBox 没有 CaretBrush / SelectionForeground 这两个属性，\n       带上它们会让整份 ResourceDictionary 被 XamlReader.Load 拒绝（静默失效），\n       所以这里一个都不能出现。 -->\n  <Style TargetType='Button'>\n    <Setter Property='Background' Value='Transparent' />\n    <Setter Property='BorderThickness' Value='0' />\n    <Setter Property='MinWidth' Value='0' />\n    <Setter Property='MinHeight' Value='0' />\n    <Setter Property='Padding' Value='0' />\n    <Setter Property='HorizontalContentAlignment' Value='Center' />\n    <Setter Property='VerticalContentAlignment' Value='Center' />\n    <Setter Property='Template'>\n      <Setter.Value>\n        <ControlTemplate TargetType='Button'>\n          <Grid Background='{TemplateBinding Background}'>\n            <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'\n                              VerticalAlignment='{TemplateBinding VerticalContentAlignment}'\n                              Margin='{TemplateBinding Padding}' />\n          </Grid>\n        </ControlTemplate>\n      </Setter.Value>\n    </Setter>\n  </Style>\n  <Style TargetType='TextBox'>\n    <Setter Property='Background' Value='Transparent' />\n    <Setter Property='BorderThickness' Value='0' />\n    <Setter Property='MinWidth' Value='0' />\n    <Setter Property='MinHeight' Value='0' />\n    <Setter Property='Padding' Value='0' />\n    <Setter Property='Foreground' Value='#FFFFFFFF' />\n    <Setter Property='Template'>\n      <Setter.Value>\n        <ControlTemplate TargetType='TextBox'>\n          <Grid Background='Transparent'>\n            <Border Background='Transparent' BorderThickness='0' Padding='{TemplateBinding Padding}'>\n              <ContentControl x:Name='ContentElement' IsTabStop='False'\n                              HorizontalContentAlignment='Stretch'\n                              VerticalContentAlignment='Center'\n                              Foreground='{TemplateBinding Foreground}'\n                              Background='Transparent' />\n            </Border>\n          </Grid>\n        </ControlTemplate>\n      </Setter.Value>\n    </Setter>\n  </Style>\n  <Style TargetType='PasswordBox'>\n    <Setter Property='Background' Value='Transparent' />\n    <Setter Property='BorderThickness' Value='0' />\n    <Setter Property='MinWidth' Value='0' />\n    <Setter Property='MinHeight' Value='0' />\n    <Setter Property='Padding' Value='0' />\n    <Setter Property='Foreground' Value='#FFFFFFFF' />\n    <Setter Property='Template'>\n      <Setter.Value>\n        <ControlTemplate TargetType='PasswordBox'>\n          <Grid Background='Transparent'>\n            <Border Background='Transparent' BorderThickness='0' Padding='{TemplateBinding Padding}'>\n              <ContentControl x:Name='ContentElement' IsTabStop='False'\n                              HorizontalContentAlignment='Stretch'\n                              VerticalContentAlignment='Center'\n                              Foreground='{TemplateBinding Foreground}'\n                              Background='Transparent' />\n            </Border>\n          </Grid>\n        </ControlTemplate>\n      </Setter.Value>\n    </Setter>\n  </Style>\n  <Style TargetType='ListBox'>\n    <Setter Property='Background' Value='Transparent' />\n    <Setter Property='BorderThickness' Value='0' />\n    <Setter Property='Padding' Value='0' />\n    <Setter Property='MinHeight' Value='0' />\n  </Style>\n  <Style TargetType='CheckBox'>\n    <Setter Property='MinWidth' Value='0' />\n    <Setter Property='MinHeight' Value='0' />\n    <Setter Property='Padding' Value='0' />\n  </Style>\n</ResourceDictionary>");
			Application.Current.Resources.MergedDictionaries.Add(val);
			Log("global styles applied");
		}
		catch (Exception ex)
		{
			Log("ApplyGlobalStyles failed: " + ex.Message);
		}
	}

	public static void CaptureScreen(string name)
	{
			// 诊断总开关关闭时，任何截图路径都必须直接返回
			if (!Api.Verbose)
			{
				return;
			}
		// UWP 没有 Silverlight 的 new WriteableBitmap(UIElement) 和 SaveJpeg 扩展，
		// 改用 RenderTargetBitmap 渲染 + BitmapEncoder 编码。整体是异步的，
		// 这里 fire-and-forget：截图只是调试辅助，失败不影响业务。
		CaptureScreenAsync(name);
	}

	/// 把当前窗口渲染成 PNG 存到「相册」，方便从电脑端 MTP 直接取回。
	/// manifest 已声明 picturesLibrary，所以不需要额外权限。
	private static async void CaptureToCameraRoll(string name)
	{
			// 诊断总开关关闭时，任何截图路径都必须直接返回
			if (!Api.Verbose)
			{
				return;
			}
		try
		{
			UIElement root = (Window.Current == null) ? null : (Window.Current.Content as UIElement);
			if (root == null)
			{
				Log("shotsave: no content");
				return;
			}
			RenderTargetBitmap rtb = new RenderTargetBitmap();
			await rtb.RenderAsync(root);
			IBuffer buf = await rtb.GetPixelsAsync();
			byte[] px = buf.ToArray();

			// 两处都存：相册 + 图片库根，哪个能被 MTP 看到就用哪个
			try
			{
				StorageFolder lib = KnownFolders.PicturesLibrary;
				StorageFile lf = await lib.CreateFileAsync("lib-" + name, CreationCollisionOption.ReplaceExisting);
				using (IRandomAccessStream raf0 = await lf.OpenAsync(FileAccessMode.ReadWrite))
				{
					BitmapEncoder enc0 = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, raf0);
					enc0.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
						(uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96.0, 96.0, px);
					await enc0.FlushAsync();
				}
				Log("shotsave lib ok -> lib-" + name);
			}
			catch (Exception exL)
			{
				Log("shotsave lib failed: " + exL.Message);
			}

			StorageFolder cam = KnownFolders.CameraRoll;
			StorageFile file = await cam.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
			using (IRandomAccessStream raf = await file.OpenAsync(FileAccessMode.ReadWrite))
			{
				BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, raf);
				enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
					(uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96.0, 96.0, px);
				await enc.FlushAsync();
			}
			Log("shotsave ok -> " + name + " " + rtb.PixelWidth + "x" + rtb.PixelHeight);
		}
		catch (Exception ex)
		{
			Log("shotsave failed: " + ex.Message);
		}
	}

	private static async void CaptureScreenAsync(string name)
	{
			// 诊断总开关关闭时，任何截图路径都必须直接返回
			if (!Api.Verbose)
			{
				return;
			}
		try
		{
			UIElement root = null;
			Window w = Window.Current;
			if (w != null && w.Content is UIElement)
			{
				root = (UIElement)w.Content;
			}
			if (root == null)
			{
				Log("capture: Content null");
				return;
			}
			RenderTargetBitmap rtb = new RenderTargetBitmap();
			await rtb.RenderAsync(root);
			IBuffer buf = await rtb.GetPixelsAsync();
			byte[] px = buf.ToArray();
			StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
				name, CreationCollisionOption.ReplaceExisting);
			using (IRandomAccessStream raf = await file.OpenAsync(FileAccessMode.ReadWrite))
			{
				BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, raf);
				enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
					(uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96.0, 96.0, px);
				await enc.FlushAsync();
			}
			Log("capture ok " + rtb.PixelWidth + "x" + rtb.PixelHeight + " -> " + name);
		}
		catch (Exception ex)
		{
			Log("capture failed: " + ex.Message);
		}
	}

	private static Page ErrorPage(Exception ex)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Expected O, but got Unknown
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_005c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Expected O, but got Unknown
		Page val = new Page();
		TextBlock val2 = new TextBlock();
		val2.TextWrapping = (TextWrapping)2;
		val2.FontSize = 14.0;
		((FrameworkElement)val2).Margin = new Thickness(12.0);
		val2.Text = "SChat 启动失败\n\n" + ex.GetType().FullName + "\n\n" + ex.Message +
			"\n\n--- 启动日志 ---\n" + _bootBuf.ToString() +
			"\n--- StackTrace ---\n" + ex.StackTrace;
		// 明确设置颜色，避免在浅色主题下白字看不见
		val2.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue));
		val2.IsTextSelectionEnabled = true;
		ScrollViewer val3 = new ScrollViewer();
		val3.HorizontalScrollMode = ScrollMode.Disabled;
		val3.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val3.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val3).Content = val2;
		((UserControl)val).Content = (UIElement)(object)val3;
		val.Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 0, 0, 0));
		return val;
	}
}
public static class GenTheme
{
	public static readonly Brush Bg = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)0, (byte)0, (byte)0));
	public static Brush Card = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)28, (byte)28, (byte)30));

	public static Brush Bubble = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)38, (byte)38, (byte)40));

	public static readonly Brush Accent = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)27, (byte)161, (byte)226));

	public static Brush Text = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue));

	public static readonly Brush TextDim = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)134, (byte)134, (byte)139));

	public static readonly Brush Danger = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, (byte)69, (byte)58));

	public static readonly Brush Success = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)50, (byte)215, (byte)75));
}
public class GenLoginPage : Page
{
	public event Action Submit;

	public event Action Register;

	public event Action Forgot;

	public GenLoginPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Expected O, but got Unknown
		//IL_0100: Unknown result type (might be due to invalid IL or missing references)
		//IL_0107: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("SChat", "登录", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("用户名或邮箱", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		MField mField2 = new MField("密码", secret: true);
		((Panel)body).Children.Add((UIElement)(object)mField2.Root);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children2.Add((UIElement)(object)val);
		TextBlock val2 = Ui.Label("", 17.0, Theme.Danger);
		((Panel)body).Children.Add((UIElement)(object)val2);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("登录", delegate
		{
			if (this.Submit != null)
			{
				this.Submit();
			}
		}));
		StackPanel val3 = new StackPanel();
		val3.Orientation = (Orientation)1;
		StackPanel val4 = val3;
		((Panel)val4).Children.Add((UIElement)(object)Ui.Label("还没有账号？", 19.0, Theme.Dim));
		((Panel)val4).Children.Add((UIElement)(object)Ui.Ghost("注册", delegate
		{
			if (this.Register != null)
			{
				this.Register();
			}
		}, 44.0));
		((Panel)val4).Children.Add((UIElement)(object)Ui.Ghost("忘记密码", delegate
		{
			if (this.Forgot != null)
			{
				this.Forgot();
			}
		}, 44.0));
		((Panel)body).Children.Add((UIElement)(object)val4);
	}
}
public class GenRegisterPage : Page
{
	public event Action SendCode;

	public event Action Submit;

	public event Action Login;

	public GenRegisterPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Expected O, but got Unknown
		//IL_00cb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d2: Expected O, but got Unknown
		//IL_0138: Unknown result type (might be due to invalid IL or missing references)
		//IL_013f: Expected O, but got Unknown
		//IL_01b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b7: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("SChat", "注册", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("用户名", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		MField mField2 = new MField("邮箱", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField2.Root);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children2.Add((UIElement)(object)val);
		MField mField3 = new MField("验证码", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField3.Root);
		UIElementCollection children3 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children3.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.CountdownButton("发送验证码", 30, delegate
		{
			if (this.SendCode != null)
			{
				this.SendCode();
			}
		}));
		MField mField4 = new MField("密码", secret: true);
		((Panel)body).Children.Add((UIElement)(object)mField4.Root);
		UIElementCollection children4 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children4.Add((UIElement)(object)val);
		TextBlock val2 = Ui.Label("", 17.0, Theme.Danger);
		((Panel)body).Children.Add((UIElement)(object)val2);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("注册", delegate
		{
			if (this.Submit != null)
			{
				this.Submit();
			}
		}));
		StackPanel val3 = new StackPanel();
		val3.Orientation = (Orientation)1;
		StackPanel val4 = val3;
		((Panel)val4).Children.Add((UIElement)(object)Ui.Label("已有账号？", 19.0, Theme.Dim));
		((Panel)val4).Children.Add((UIElement)(object)Ui.Ghost("登录", delegate
		{
			if (this.Login != null)
			{
				this.Login();
			}
		}, 44.0));
		((Panel)body).Children.Add((UIElement)(object)val4);
	}
}
public class GenForgotPage : Page
{
	public event Action SendCode;

	public event Action Submit;

	public GenForgotPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Expected O, but got Unknown
		//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fc: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("SChat", "找回密码", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("邮箱", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		MField mField2 = new MField("验证码", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField2.Root);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children2.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.CountdownButton("发送验证码", 30, delegate
		{
			if (this.SendCode != null)
			{
				this.SendCode();
			}
		}));
		MField mField3 = new MField("新密码", secret: true);
		((Panel)body).Children.Add((UIElement)(object)mField3.Root);
		UIElementCollection children3 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children3.Add((UIElement)(object)val);
		TextBlock val2 = Ui.Label("", 17.0, Theme.Danger);
		((Panel)body).Children.Add((UIElement)(object)val2);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("重设密码", delegate
		{
			if (this.Submit != null)
			{
				this.Submit();
			}
		}));
	}
}
public class GenChatListPage : Page
{
	public GenChatListPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("SChat", "会话", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("最近 / 公共频道 / 联系人", 45.0, Theme.Text));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：chat_list）", 17.0, Theme.Dim));
	}
}
public class GenChatPage : Page
{
	public GenChatPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("", "聊天", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：chat）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("输入消息", 17.0, Theme.Dim));
	}
}
public class GenContactsPage : Page
{
	public GenContactsPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", "通讯录", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("最近 / 公共频道 / 联系人", 45.0, Theme.Text));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：contacts）", 17.0, Theme.Dim));
	}
}
public class GenNewChatPage : Page
{
	public event Action Search;

	public GenNewChatPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", "新的朋友", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("用户名或邮箱", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("搜索", delegate
		{
			if (this.Search != null)
			{
				this.Search();
			}
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：new_chat）", 17.0, Theme.Dim));
	}
}
public class GenCreateGroupPage : Page
{
	public event Action Create;

	public GenCreateGroupPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("群聊", "发起群聊", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("群名称", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：members）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("创建", delegate
		{
			if (this.Create != null)
			{
				this.Create();
			}
		}));
		TextBlock val2 = Ui.Label("", 17.0, Theme.Danger);
		((Panel)body).Children.Add((UIElement)(object)val2);
	}
}
public class GenRequestsPage : Page
{
	public GenRequestsPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", "好友申请", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：requests）", 17.0, Theme.Dim));
	}
}
public class GenSearchPage : Page
{
	public event Action Search;

	public GenSearchPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("搜索", "搜索", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("搜索消息或联系人", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("搜索", delegate
		{
			if (this.Search != null)
			{
				this.Search();
			}
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：results）", 17.0, Theme.Dim));
	}
}
public class GenForumPage : Page
{
	public event Action Compose;

	public GenForumPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("公共频道", "公共频道", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("发动态", delegate
		{
			if (this.Compose != null)
			{
				this.Compose();
			}
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：posts）", 17.0, Theme.Dim));
	}
}
public class GenPostPage : Page
{
	public event Action Comment;

	public GenPostPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("动态", "动态详情", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：post）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("写评论", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("发送", delegate
		{
			if (this.Comment != null)
			{
				this.Comment();
			}
		}));
	}
}
public class GenMePage : Page
{
	public event Action Save;

	public event Action Logout;

	public GenMePage()
	{
		//IL_0064: Unknown result type (might be due to invalid IL or missing references)
		//IL_006b: Expected O, but got Unknown
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ae: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("个人资料", "我", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Avatar("S", 96.0));
		MField mField = new MField("用户名", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		MField mField2 = new MField("签名", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField2.Root);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children2.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.SectionTitle(body, "头像颜色"));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（头像颜色）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("保存", delegate
		{
			if (this.Save != null)
			{
				this.Save();
			}
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("退出登录", delegate
		{
			if (this.Logout != null)
			{
				this.Logout();
			}
		}));
	}
}
public class GenGroupInfoPage : Page
{
	public event Action Save;

	public event Action Leave;

	public GenGroupInfoPage()
	{
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Expected O, but got Unknown
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Expected O, but got Unknown
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("群聊", "群信息", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		MField mField = new MField("群名称", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField.Root);
		UIElementCollection children = ((Panel)body).Children;
		Border val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children.Add((UIElement)(object)val);
		MField mField2 = new MField("群公告", secret: false);
		((Panel)body).Children.Add((UIElement)(object)mField2.Root);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new Border();
		((FrameworkElement)val).Height = 12.0;
		children2.Add((UIElement)(object)val);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（列表：members）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("保存", delegate
		{
			if (this.Save != null)
			{
				this.Save();
			}
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("退出群聊", delegate
		{
			if (this.Leave != null)
			{
				this.Leave();
			}
		}));
	}
}
public class GenSettingsPage : Page
{
	public event Action CheckUpdate;

	public GenSettingsPage()
	{
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("设置", "设置", out scroll, out body);
		((UserControl)this).Content = (UIElement)(object)content;
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("个性化 / 通知 / 黑名单 / 关于", 45.0, Theme.Text));
		((Panel)body).Children.Add((UIElement)(object)Ui.SectionTitle(body, "主题色"));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("（头像颜色）", 17.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)Ui.SectionTitle(body, "通知"));
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("新消息提醒", 20.0, Theme.Text));
		((Panel)body).Children.Add((UIElement)(object)Ui.SectionTitle(body, "关于"));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("检查更新", delegate
		{
			if (this.CheckUpdate != null)
			{
				this.CheckUpdate();
			}
		}));
	}
}
public static class Metro
{
	public class TextBoxField
	{
		public readonly Border Root;

		public readonly TextBox Text;

		public readonly PasswordBox Pass;

		private readonly TextBlock _ph;

		public string Value
		{
			get
			{
				return (Pass != null) ? Pass.Password : ((Text != null) ? Text.Text : "");
			}
			set
			{
				if (Pass != null)
				{
					Pass.Password = value ?? "";
				}
				else if (Text != null)
				{
					Text.Text = value ?? "";
				}
			}
		}

		public TextBoxField(string placeholder, bool password = false)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			//IL_000d: Expected O, but got Unknown
			//IL_0022: Unknown result type (might be due to invalid IL or missing references)
			//IL_005c: Unknown result type (might be due to invalid IL or missing references)
			//IL_008b: Unknown result type (might be due to invalid IL or missing references)
			//IL_009b: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a1: Expected O, but got Unknown
			//IL_012a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0130: Expected O, but got Unknown
			//IL_0154: Unknown result type (might be due to invalid IL or missing references)
			//IL_018b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0195: Expected O, but got Unknown
			//IL_00a8: Unknown result type (might be due to invalid IL or missing references)
			//IL_00ae: Expected O, but got Unknown
			//IL_00d2: Unknown result type (might be due to invalid IL or missing references)
			//IL_0109: Unknown result type (might be due to invalid IL or missing references)
			//IL_0113: Expected O, but got Unknown
			//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
			//IL_01ae: Expected O, but got Unknown
			Border val = new Border();
			val.BorderBrush = Dim;
			val.BorderThickness = new Thickness(2.0);
			val.Background = Bg;
			val.Padding = new Thickness(19.0, 16.0, 19.0, 16.0);
			((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 16.0);
			Root = val;
			Grid val2 = new Grid();
			if (password)
			{
				PasswordBox val3 = new PasswordBox();
				((Control)val3).FontSize = 25.0;
				((Control)val3).Background = Transparent;
				((Control)val3).BorderThickness = new Thickness(0.0);
				((Control)val3).Foreground = Fg;
				((FrameworkElement)val3).Height = 44.0;
				Pass = val3;
				Pass.PasswordChanged += (RoutedEventHandler)delegate
				{
					Sync();
				};
				((Panel)val2).Children.Add((UIElement)(object)Pass);
			}
			else
			{
				TextBox val4 = new TextBox();
				((Control)val4).FontSize = 25.0;
				((Control)val4).Background = Transparent;
				((Control)val4).BorderThickness = new Thickness(0.0);
				((Control)val4).Foreground = Fg;
				((FrameworkElement)val4).Height = 44.0;
				Text = val4;
				Text.TextChanged += (TextChangedEventHandler)delegate
				{
					Sync();
				};
				((Panel)val2).Children.Add((UIElement)(object)Text);
			}
			TextBlock val5 = new TextBlock();
			val5.Text = placeholder;
			val5.FontSize = 25.0;
			val5.Foreground = Dim;
			((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
			((UIElement)val5).IsHitTestVisible = false;
			_ph = val5;
			((Panel)val2).Children.Add((UIElement)(object)_ph);
			Root.Child = (UIElement)(object)val2;
			Sync();
		}

		private void Sync()
		{
			// 与前两处同源错误：有内容时应当隐藏占位符
			((UIElement)_ph).Visibility = string.IsNullOrEmpty(Value) ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	public class AppBarSpec
	{
		public string IconUri;

		public string Text;

		public Action OnClick;

		public AppBarSpec(string iconUri, string text, Action onClick)
		{
			IconUri = iconUri;
			Text = text;
			OnClick = onClick;
		}
	}

	public static readonly Brush Bg = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)0, (byte)0, (byte)0));

	public static readonly Brush Card = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)28, (byte)28, (byte)30));

	public static readonly Brush Bubble = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)38, (byte)38, (byte)40));

	public static readonly Brush Accent = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)27, (byte)161, (byte)226));

	public static readonly Brush Fg = (Brush)new SolidColorBrush(Colors.White);

	public static Brush Dim = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)134, (byte)134, (byte)139));

	public static readonly Brush Danger = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, (byte)69, (byte)58));

	public static readonly Brush Success = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)50, (byte)215, (byte)75));

	public static readonly Brush Transparent = (Brush)new SolidColorBrush(Colors.Transparent);

	public const double TitleXl = 69.0;

	public const double Title = 48.0;

	public const double Headline = 34.0;

	public const double Body = 25.0;

	public const double Caption = 20.0;

	public const double Micro = 17.0;

	public const double Tiny = 16.0;

	public const double PageMargin = 32.0;

	public const double Gap = 16.0;

	public const double ButtonHeight = 72.0;

	public const double FieldPaddingV = 19.0;

	public const double FieldPaddingH = 16.0;

	private static readonly Color[] Palette = (Color[])(object)new Color[12]
	{
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)171, (byte)169),
		Color.FromArgb(byte.MaxValue, (byte)96, (byte)169, (byte)23),
		Color.FromArgb(byte.MaxValue, (byte)170, (byte)0, byte.MaxValue),
		Color.FromArgb(byte.MaxValue, (byte)250, (byte)104, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)138, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)216, (byte)0, (byte)115),
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)80, (byte)239),
		Color.FromArgb(byte.MaxValue, (byte)106, (byte)0, byte.MaxValue),
		Color.FromArgb(byte.MaxValue, (byte)229, (byte)20, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)240, (byte)163, (byte)10),
		Color.FromArgb(byte.MaxValue, (byte)244, (byte)114, (byte)208),
		Color.FromArgb(byte.MaxValue, (byte)100, (byte)118, (byte)135)
	};

	public static int JavaHash(string s)
	{
		int num = 0;
		if (s == null)
		{
			return 0;
		}
		for (int i = 0; i < s.Length; i++)
		{
			num = 31 * num + s[i];
		}
		return num;
	}

	public static Brush ColorFor(string key)
	{
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Unknown result type (might be due to invalid IL or missing references)
		//IL_003b: Expected O, but got Unknown
		if (string.IsNullOrEmpty(key))
		{
			key = "?";
		}
		return (Brush)new SolidColorBrush(Palette[(JavaHash(key) & 0x7FFFFFFF) % Palette.Length]);
	}

	public static Page Page(string title, string subtitle, UIElement content)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0013: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Expected O, but got Unknown
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_005b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Expected O, but got Unknown
		//IL_008d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0097: Expected O, but got Unknown
		//IL_00bd: Unknown result type (might be due to invalid IL or missing references)
		//IL_00df: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e6: Expected O, but got Unknown
		//IL_0138: Unknown result type (might be due to invalid IL or missing references)
		//IL_015c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0163: Expected O, but got Unknown
		Page val = new Page();
		((Control)val).Background = Bg;
		Page val2 = val;
		StackPanel val3 = new StackPanel();
		((FrameworkElement)val3).Margin = new Thickness(12.0, 14.0, 12.0, 0.0);
		StackPanel val4 = val3;
		if (!string.IsNullOrEmpty(title))
		{
			UIElementCollection children = ((Panel)val4).Children;
			TextBlock val5 = new TextBlock();
			val5.Text = title;
			val5.FontSize = 69.0;
			val5.Foreground = Fg;
			val5.FontFamily = new FontFamily("Segoe UI Light");
			((FrameworkElement)val5).Margin = new Thickness(0.0, 0.0, 0.0, 2.0);
			children.Add((UIElement)(object)val5);
		}
		if (!string.IsNullOrEmpty(subtitle))
		{
			UIElementCollection children2 = ((Panel)val4).Children;
			TextBlock val5 = new TextBlock();
			val5.Text = subtitle;
			val5.FontSize = 20.0;
			val5.Foreground = Dim;
			val5.TextWrapping = (TextWrapping)2;
			((FrameworkElement)val5).Margin = new Thickness(0.0, 0.0, 0.0, 22.0);
			children2.Add((UIElement)(object)val5);
		}
		if (content != null)
		{
			((Panel)val4).Children.Add(content);
		}
		ScrollViewer val6 = new ScrollViewer();
		val6.HorizontalScrollMode = ScrollMode.Disabled;
		val6.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val6.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val6).Content = val4;
		val6.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		((UserControl)val2).Content = (UIElement)(object)val6;
		return val2;
	}

	public static Button Button(string text, Action onClick, bool enabled = true)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_009c: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a6: Expected O, but got Unknown
		Button val = new Button();
		((ContentControl)val).Content = text;
		((FrameworkElement)val).Height = 72.0;
		// UWP 里 Button 靠 HorizontalAlignment=Stretch 在这条链路上不生效
		// （父级是 ScrollViewer > StackPanel），会退化成内容宽度，
		// 表现就是按钮只有「登录」两个字那么宽。直接给确定宽度：
		// 设计画布 480 - 左右各 12 = 456。
		((FrameworkElement)val).Width = 456.0;
		((FrameworkElement)val).HorizontalAlignment = HorizontalAlignment.Left;
		((Control)val).FontSize = 25.0;
		((Control)val).Background = ((!enabled) ? Card : Accent);
		((Control)val).Foreground = Fg;
		((Control)val).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)3;
		((Control)val).HorizontalContentAlignment = (HorizontalAlignment)1;
		((Control)val).IsEnabled = enabled;
		Button val2 = val;
		if (onClick != null)
		{
			((ButtonBase)val2).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val2;
	}

	public static TextBoxField TextBox_(string placeholder, bool password = false)
	{
		return new TextBoxField(placeholder, password);
	}

	public static CheckBox Toggle(string label, bool isOn, Action<bool> onChange)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		//IL_008e: Expected O, but got Unknown
		//IL_0096: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a0: Expected O, but got Unknown
		CheckBox val = new CheckBox();
		((ContentControl)val).Content = label;
		((ToggleButton)val).IsChecked = isOn;
		((Control)val).FontSize = 20.0;
		((Control)val).Foreground = Fg;
		((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 8.0);
		CheckBox val2 = val;
		if (onChange != null)
		{
			((ToggleButton)val2).Checked += (RoutedEventHandler)delegate
			{
				onChange(obj: true);
			};
			((ToggleButton)val2).Unchecked += (RoutedEventHandler)delegate
			{
				onChange(obj: false);
			};
		}
		return val2;
	}

	public static Button ListRow(string title, string subtitle, Action onClick, FrameworkElement trailing = null, FrameworkElement leading = null)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Expected O, but got Unknown
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_006d: Expected O, but got Unknown
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_008e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0094: Expected O, but got Unknown
		//IL_0095: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ca: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d1: Expected O, but got Unknown
		//IL_0106: Unknown result type (might be due to invalid IL or missing references)
		//IL_011b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0122: Expected O, but got Unknown
		//IL_0183: Unknown result type (might be due to invalid IL or missing references)
		//IL_018a: Expected O, but got Unknown
		//IL_0202: Unknown result type (might be due to invalid IL or missing references)
		//IL_0209: Expected O, but got Unknown
		//IL_0228: Unknown result type (might be due to invalid IL or missing references)
		//IL_023d: Unknown result type (might be due to invalid IL or missing references)
		//IL_026f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0279: Expected O, but got Unknown
		Grid val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
		Grid val2 = val;
		ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
		ColumnDefinition val3 = new ColumnDefinition();
		val3.Width = GridLength.Auto;
		columnDefinitions.Add(val3);
		ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val3);
		ColumnDefinitionCollection columnDefinitions3 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = GridLength.Auto;
		columnDefinitions3.Add(val3);
		int num = 0;
		if (leading != null)
		{
			Grid.SetColumn(leading, num++);
			((Panel)val2).Children.Add((UIElement)(object)leading);
		}
		StackPanel val4 = new StackPanel();
		((FrameworkElement)val4).VerticalAlignment = (VerticalAlignment)1;
		((FrameworkElement)val4).Margin = new Thickness((double)((leading != null) ? 16 : 0), 0.0, 0.0, 0.0);
		StackPanel val5 = val4;
		UIElementCollection children = ((Panel)val5).Children;
		TextBlock val6 = new TextBlock();
		val6.Text = title ?? "";
		val6.FontSize = 34.0;
		val6.Foreground = Fg;
		val6.TextTrimming = (TextTrimming)2;
		((FrameworkElement)val6).MaxHeight = 44.0;
		children.Add((UIElement)(object)val6);
		if (!string.IsNullOrEmpty(subtitle))
		{
			UIElementCollection children2 = ((Panel)val5).Children;
			val6 = new TextBlock();
			val6.Text = subtitle;
			val6.FontSize = 17.0;
			val6.Foreground = Dim;
			val6.TextTrimming = (TextTrimming)2;
			((FrameworkElement)val6).MaxHeight = 26.0;
			children2.Add((UIElement)(object)val6);
		}
		Grid.SetColumn((FrameworkElement)(object)val5, num++);
		((Panel)val2).Children.Add((UIElement)(object)val5);
		if (trailing != null)
		{
			Grid.SetColumn(trailing, num);
			((Panel)val2).Children.Add((UIElement)(object)trailing);
		}
		Button val7 = new Button();
		((ContentControl)val7).Content = val2;
		((Control)val7).Background = Transparent;
		((Control)val7).BorderThickness = new Thickness(0.0);
		((Control)val7).Padding = new Thickness(0.0);
		((Control)val7).HorizontalContentAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val7).HorizontalAlignment = (HorizontalAlignment)3;
		Button val8 = val7;
		if (onClick != null)
		{
			((ButtonBase)val8).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val8;
	}

	public static Border Avatar(string initials, double size = 48.0, string colorKey = null, string avatarPath = null)
	{
		Border box = new Border();
		((FrameworkElement)box).Width = size;
		((FrameworkElement)box).Height = size;
		box.CornerRadius = new CornerRadius(0.0);
		box.Background = ColorFor(colorKey ?? initials);

		Grid stack = new Grid();
		TextBlock letters = new TextBlock();
		letters.Text = ((!string.IsNullOrEmpty(initials)) ? initials : "?");
		letters.FontSize = size * 0.36;
		letters.Foreground = Fg;
		letters.FontFamily = new FontFamily("Segoe UI Light");
		((FrameworkElement)letters).HorizontalAlignment = HorizontalAlignment.Center;
		((FrameworkElement)letters).VerticalAlignment = VerticalAlignment.Center;
		((Panel)stack).Children.Add((UIElement)(object)letters);

		// 有头像地址就叠一层 Image，加载成功才盖住字母，失败自然露出字母
		if (!string.IsNullOrEmpty(avatarPath))
		{
			try
			{
				Image pic = new Image();
				pic.Stretch = Stretch.UniformToFill;
				pic.Visibility = Visibility.Collapsed;
				((Panel)stack).Children.Add((UIElement)(object)pic);
				LoadAvatarAsync(pic, avatarPath);
			}
			catch (Exception exAv)
			{
				Api.Diag("avatar cell 失败: " + exAv.Message);
			}
		}

		box.Child = (UIElement)(object)stack;
		return box;
	}

	private static readonly Dictionary<string, BitmapImage> _avatarCache = new Dictionary<string, BitmapImage>();

	/// 用带鉴权的请求把头像取回来再喂给 Image。
	/// 不能直接把 Uri 塞给 Image.Source —— 系统自己做请求，不带我们的 UA/cookie，必然 403。
	public static async void LoadAvatarAsync(Image target, string path)
	{
		try
		{
			if (target == null || string.IsNullOrEmpty(path))
			{
				return;
			}
			string url = path;
			if (url.IndexOf("http", StringComparison.OrdinalIgnoreCase) != 0)
			{
				url = Api.BASE + "/" + url.TrimStart('/');
			}
			BitmapImage bi;
			if (_avatarCache.TryGetValue(url, out bi))
			{
				target.Source = (ImageSource)(object)bi;
				target.Visibility = Visibility.Visible;
				return;
			}
			byte[] buf = await Api.FetchBytes(url);
			if (buf == null || buf.Length < 64)
			{
				return;
			}
			InMemoryRandomAccessStream ms = new InMemoryRandomAccessStream();
			await ms.WriteAsync(buf.AsBuffer());
			ms.Seek(0UL);
			bi = new BitmapImage();
			await bi.SetSourceAsync(ms);
			if (_avatarCache.Count > 200)
			{
				_avatarCache.Clear();
			}
			_avatarCache[url] = bi;
			target.Source = (ImageSource)(object)bi;
			target.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			Api.Diag("avatar 失败 " + path + " : " + ex.Message);
		}
	}

	public static CommandBar AppBar(params AppBarSpec[] buttons)
	{
		// UWP 的 CommandBar 用 PrimaryCommands（IList<ICommandBarElement>），
		// 不是 WP8.1 的 Buttons；图标也从 IconUri 改成 IconElement。
		CommandBar bar = new CommandBar();
		bar.IsOpen = false;
		bar.ClosedDisplayMode = AppBarClosedDisplayMode.Minimal;
		if (buttons == null)
		{
			return bar;
		}
		foreach (AppBarSpec spec in buttons)
		{
			if (spec == null)
			{
				continue;
			}
			AppBarButton btn = new AppBarButton();
			if (!string.IsNullOrEmpty(spec.IconUri))
			{
				BitmapIcon icon = new BitmapIcon();
				icon.UriSource = new Uri(spec.IconUri, UriKind.RelativeOrAbsolute);
				btn.Icon = icon;
			}
			btn.Label = spec.Text;
			Action cb = spec.OnClick;
			if (cb != null)
			{
				btn.Click += delegate
				{
					cb();
				};
			}
			bar.PrimaryCommands.Add(btn);
		}
		return bar;
	}

	public static FrameworkElement BottomInset(double extra = 0.0)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		Border val = new Border();
		((FrameworkElement)val).Height = 96.0 + extra;
		return (FrameworkElement)(object)val;
	}

	public static TextBlock Overline(string text)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Expected O, but got Unknown
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		TextBlock val = new TextBlock();
		val.Text = text ?? "";
		val.FontSize = 16.0;
		val.Foreground = Fg;
		val.FontFamily = new FontFamily("Segoe UI Semilight");
		((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 6.0);
		return val;
	}

	public static Border UnreadBadge(int count, bool muted = false)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_005a: Expected O, but got Unknown
		Border val = new Border();
		((FrameworkElement)val).Width = 28.0;
		((FrameworkElement)val).Height = 28.0;
		val.CornerRadius = new CornerRadius(0.0);
		val.Background = ((!muted) ? Accent : Dim);
		TextBlock val2 = new TextBlock();
		val2.Text = ((count <= 9) ? count.ToString() : "9+");
		val2.FontSize = 15.0;
		val2.Foreground = ((!muted) ? Fg : Bg);
		((FrameworkElement)val2).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val2).VerticalAlignment = (VerticalAlignment)1;
		val.Child = (UIElement)(object)val2;
		return val;
	}

	public static ProgressBar ProgressRing()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		ProgressBar val = new ProgressBar();
		val.IsIndeterminate = true;
		((FrameworkElement)val).Height = 4.0;
		((Control)val).Foreground = Accent;
		((Control)val).Background = Card;
		return val;
	}

	public static Border Hairline()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Expected O, but got Unknown
		//IL_0040: Unknown result type (might be due to invalid IL or missing references)
		Border val = new Border();
		((FrameworkElement)val).Height = 1.0;
		val.Background = (Brush)new SolidColorBrush(Color.FromArgb((byte)40, byte.MaxValue, byte.MaxValue, byte.MaxValue));
		((FrameworkElement)val).Margin = new Thickness(0.0);
		return val;
	}
}
public class ChatItem
{
	/// 头像相对路径或绝对 URL（单聊取 peer_avatar）
	public string avatar = "";

	public int conv_id;

	public string kind = "single";

	public string title = "";

	public string last_text = "";

	public string last_kind = "text";

	public string last_at = "";

	public int unread;

	public int peer_id;

	/// 群成员 id / 名字（仅群聊会话有；单聊为空）
	public readonly List<int> memberIds = new List<int>();
	public readonly List<string> memberNames = new List<string>();

	public bool pinned;

	public bool muted;

	public string Initial()
	{
		if (string.IsNullOrEmpty(title))
		{
			return "?";
		}
		string text = title.Trim();
		return (text.Length != 0) ? text.Substring(0, 1).ToUpperInvariant() : "?";
	}

	public static ChatItem FromJson(Dictionary<string, object> d)
	{
		ChatItem chatItem = new ChatItem();
		chatItem.conv_id = PickInt(d, "conv_id", "id");
		chatItem.kind = PickStr(d, "kind", "type");
		if (chatItem.kind == "")
		{
			chatItem.kind = "single";
		}
		// 后端对单聊返回 title=""，真正的对方名字在 peer_name 里；
		// 群聊才有 title。只读 title 会导致单聊行和聊天页标题都空白/显示"会话 N"。
		chatItem.title = PickStr(d, "title", "name");
		if (chatItem.title == "")
		{
			string peerName = PickStr(d, "peer_name");
			chatItem.title = (peerName != "") ? peerName : ("会话 " + chatItem.conv_id);
		}
		chatItem.avatar = PickStr(d, "peer_avatar", "avatar");
		chatItem.last_text = PickStr(d, "last_text", "last", "preview");
		chatItem.last_kind = PickStr(d, "last_kind");
		if (chatItem.last_kind == "")
		{
			chatItem.last_kind = "text";
		}
		chatItem.last_at = PickStr(d, "last_at", "last_time", "updated_at");
		chatItem.unread = PickInt(d, "unread", "unread_count");
		chatItem.peer_id = PickInt(d, "peer_id", "user_id");
		// 群成员：boot/chats 的群聊会话里带 members[{id,admin,avatar,username}]，
		// @ 补全要用它（群聊里能 @ 的是群员，不是好友）
		try
		{
			foreach (object mo in Json.Arr(d, "members"))
			{
				if (mo is Dictionary<string, object> md)
				{
					int mid = PickInt(md, "id", "user_id");
					if (mid > 0)
					{
						chatItem.memberIds.Add(mid);
						chatItem.memberNames.Add(PickStr(md, "username", "name", "nickname"));
					}
				}
			}
		}
		catch { }
		chatItem.pinned = PickBool(d, "pinned", "is_pinned");
		chatItem.muted = PickBool(d, "muted", "is_muted");
		return chatItem;
	}

	internal static string PickStr(Dictionary<string, object> d, params string[] keys)
	{
		foreach (string k in keys)
		{
			string text = Json.Str(d, k);
			if (text != "")
			{
				return text;
			}
		}
		return "";
	}

	internal static int PickInt(Dictionary<string, object> d, params string[] keys)
	{
		foreach (string k in keys)
		{
			int num = Json.Int(d, k);
			if (num != 0)
			{
				return num;
			}
		}
		return 0;
	}

	internal static bool PickBool(Dictionary<string, object> d, params string[] keys)
	{
		foreach (string text in keys)
		{
			if (d.ContainsKey(text) && Json.Bool(d, text))
			{
				return true;
			}
		}
		return false;
	}
}
public class Msg
{
	public int msg_id;

	public int conv_id;

	public int from_id;

	public string from_name = "";

	public string kind = "text";

	public string text = "";

	public string file_name = "";

	/// 图片/文件的 blob 地址（服务端 upload-attachment 返回的 /dl/blob/N）。
	/// 之前 Msg 完全没这个字段，所以图片消息只剩「图片」两个字。
	public string file_path = "";

	public long file_size;

	public long quote_id = 0;         // 被引用消息的 id
	public string created_at = "";

	public string quote_who = "";    // 被引用消息的作者
	public string quote_text = "";   // 被引用消息摘要

	public bool Mine()
	{
		return Api.Me != null && from_id == Api.Me.id;
	}

	public string DisplayText()
	{
		switch (kind)
		{
		case "text":
			return text;
		case "photo":
			return "[图片]";
		case "image":
			return "[图片]";
		case "file":
			return "\ud83d\udcce " + ((!(file_name != "")) ? "文件" : file_name);
		case "voice":
			return "\ud83c\udfa4 语音";
		case "audio":
			return "\ud83c\udfa4 语音";
		case "system":
			return text;
		default:
			return (!(text != "")) ? ("[" + kind + "]") : text;
		}
	}

	public static Msg FromJson(Dictionary<string, object> d)
	{
		Msg msg = new Msg();
		msg.msg_id = ChatItem.PickInt(d, "msg_id", "id");
		msg.conv_id = ChatItem.PickInt(d, "conv_id");
		msg.from_id = ChatItem.PickInt(d, "from_id", "user_id", "sender_id");
		msg.from_name = ChatItem.PickStr(d, "from_name", "sender", "username", "nickname");
		msg.kind = ChatItem.PickStr(d, "kind", "type");
		if (msg.kind == "")
		{
			msg.kind = "text";
		}
		msg.text = ChatItem.PickStr(d, "text", "content", "body");
		msg.file_name = ChatItem.PickStr(d, "file_name", "filename");
		msg.file_path = ChatItem.PickStr(d, "file_path", "path", "url");
		msg.file_size = Json.Long(d, "file_size");
		msg.created_at = ChatItem.PickStr(d, "created_at", "time", "at");
		msg.quote_id = ChatItem.PickInt(d, "quote_id");
		msg.quote_who = ChatItem.PickStr(d, "quote_who", "quote_username");
		msg.quote_text = ChatItem.PickStr(d, "quote_text");
		return msg;
	}
}
public class Friend
{
	/// 头像相对路径或绝对 URL
	public string avatar = "";

	public int user_id;

	public string username = "";

	public string nickname = "";

	public string bio = "";

	public string remark = "";

	public string DisplayName()
	{
		if (remark != "")
		{
			return remark;
		}
		if (nickname != "")
		{
			return nickname;
		}
		if (Api.Remarks.ContainsKey(user_id) && !string.IsNullOrEmpty(Api.Remarks[user_id]))
		{
			return Api.Remarks[user_id];
		}
		return (!(username != "")) ? ("用户" + user_id) : username;
	}

	public string Initial()
	{
		string text = DisplayName().Trim();
		return (text.Length != 0) ? text.Substring(0, 1).ToUpperInvariant() : "?";
	}

	public static Friend FromJson(Dictionary<string, object> d)
	{
		Friend friend = new Friend();
		friend.user_id = ChatItem.PickInt(d, "user_id", "id", "friend_id");
		friend.username = ChatItem.PickStr(d, "username", "name");
		friend.nickname = ChatItem.PickStr(d, "nickname", "display_name");
		friend.avatar = ChatItem.PickStr(d, "avatar", "peer_avatar");
		friend.bio = ChatItem.PickStr(d, "bio", "signature");
		friend.remark = ChatItem.PickStr(d, "remark", "alias");
		return friend;
	}
}
public class FriendRequest
{
	public int id;

	public int from_id;

	public string from_name = "";

	public string note = "";

	public static FriendRequest FromJson(Dictionary<string, object> d)
	{
		FriendRequest friendRequest = new FriendRequest();
		friendRequest.id = ChatItem.PickInt(d, "id", "request_id", "req_id");
		friendRequest.from_id = ChatItem.PickInt(d, "from_id", "user_id");
		friendRequest.from_name = ChatItem.PickStr(d, "from_name", "username", "nickname", "name");
		friendRequest.note = ChatItem.PickStr(d, "note", "message", "hello");
		return friendRequest;
	}
}
public class HotItem
{
	public int id;

	public string title = "";

	public string subtitle = "";

	public int heat;

	public static HotItem FromJson(Dictionary<string, object> d)
	{
		HotItem hotItem = new HotItem();
		hotItem.id = ChatItem.PickInt(d, "id", "post_id", "channel_id");
		hotItem.title = ChatItem.PickStr(d, "title", "name");
		hotItem.subtitle = ChatItem.PickStr(d, "subtitle", "desc", "description");
		hotItem.heat = ChatItem.PickInt(d, "heat", "hot", "count", "members");
		return hotItem;
	}
}
public class Post
{
	public int post_id;

	public int user_id;

	public string author = "";

	public string text = "";

	public string created_at = "";

	public int likes;

	public int comments;

	public bool liked;

	public static Post FromJson(Dictionary<string, object> d)
	{
		Post post = new Post();
		post.post_id = ChatItem.PickInt(d, "post_id", "id");
		post.user_id = ChatItem.PickInt(d, "user_id", "author_id");
		post.author = ChatItem.PickStr(d, "author", "username", "nickname", "name");
		post.text = ChatItem.PickStr(d, "text", "content", "body");
		post.created_at = ChatItem.PickStr(d, "created_at", "time", "at");
		post.likes = ChatItem.PickInt(d, "likes", "like_count");
		post.comments = ChatItem.PickInt(d, "comments", "comment_count");
		post.liked = ChatItem.PickBool(d, "liked", "is_liked");
		return post;
	}
}
public static class Notify
{
	private const string P_NOTIFY = "notify_enabled";

	private const string P_SOUND = "notify_sound";

	private const string P_CURSOR = "notify_cursor";

	private static DispatcherTimer _timer;

	private static int _intervalSec = 20;

	private static int _idleTicks;

	private static bool _running;

	private static bool _busy;

	public static int OpenConv = 0;

	public static Panel BannerHost;

	public static bool Enabled
	{
		get
		{
			try
			{
				bool flag = default(bool);
				return !AppSettings.ApplicationSettings.TryGetValue<bool>("notify_enabled", out flag) || flag;
			}
			catch
			{
				return true;
			}
		}
		set
		{
			Set("notify_enabled", value);
		}
	}

	public static bool Sound
	{
		get
		{
			try
			{
				bool flag = default(bool);
				return !AppSettings.ApplicationSettings.TryGetValue<bool>("notify_sound", out flag) || flag;
			}
			catch
			{
				return true;
			}
		}
		set
		{
			Set("notify_sound", value);
		}
	}

	private static long Cursor
	{
		get
		{
			try
			{
				long num = default(long);
				return (!AppSettings.ApplicationSettings.TryGetValue<long>("notify_cursor", out num)) ? 0 : num;
			}
			catch
			{
				return 0L;
			}
		}
		set
		{
			Set("notify_cursor", value);
		}
	}

	private static void Set(string key, object v)
	{
		try
		{
			AppSettings.ApplicationSettings[key] = v;
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
	}

	public static void Start()
	{
		if (!_running)
		{
			// 【Bug】_timer 只有声明从未实例化，直接 _timer.Interval 就是空引用。
			// 它在 ChatListPage.Loaded 里被调用，异常一出，同一个回调后面的
			// ReloadCurrent() / CheckUpdate() 全都不执行 —— 页面看起来是空的。
			if (_timer == null)
			{
				_timer = new DispatcherTimer();
			}
			_running = true;
			_intervalSec = 20;
			_idleTicks = 0;
			_timer.Interval = TimeSpan.FromSeconds(_intervalSec);
			_timer.Tick += delegate(object tickS, object tickE)
			{
				Tick();
			};
			_timer.Start();
			Tick();
		}
	}

	public static void Stop()
	{
		_running = false;
		_timer.Stop();
	}

	private static void Tick()
	{
		if (_busy || !Enabled)
		{
			return;
		}
		_busy = true;
		// 首次同步时 Cursor 还是 0，服务端会把全部历史消息都返回，
		// 于是每一条都被当成「新消息」弹通知（实测一启动就弹 29 条）。
		// 首次只推进游标、不弹通知。
		bool firstSync = (Cursor == 0);
		Api.Action("poll&since=" + Cursor, delegate(string body)
		{
			_busy = false;
			List<Msg> list = new List<Msg>();
			long num = Cursor;
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "messages"))
				{
					if (item is Dictionary<string, object> d2)
					{
						Msg msg = Msg.FromJson(d2);
						if (msg.msg_id > num)
						{
							num = msg.msg_id;
						}
						if (msg.msg_id > Cursor && !msg.Mine() && msg.kind != "system")
						{
							list.Add(msg);
						}
					}
				}
			}
			catch
			{
			}
			if (num > Cursor)
			{
				Cursor = num;
			}
			if (list.Count > 0)
			{
				_idleTicks = 0;
				SetInterval(20);
				if (!firstSync)
				{
					Raise(list);
				}
			}
			else
			{
				_idleTicks++;
				if (_idleTicks == 3)
				{
					SetInterval(60);
				}
				else if (_idleTicks == 8)
				{
					SetInterval(120);
				}
				else if (_idleTicks >= 15)
				{
					SetInterval(210);
				}
			}
		}, delegate
		{
			_busy = false;
			SetInterval(300);
		});
	}

	private static void SetInterval(int sec)
	{
		if (sec == _intervalSec)
		{
			return;
		}
		_intervalSec = sec;
		DispatcherTimer t = _timer;
		if (t == null)
		{
			return;
		}
		if (UwpCompat.UiAccess())
		{
			t.Interval = TimeSpan.FromSeconds(sec);
			return;
		}
		UwpCompat.UiPost(delegate
		{
			try
			{
				t.Interval = TimeSpan.FromSeconds(sec);
			}
			catch
			{
			}
		});
	}

	private static void Raise(List<Msg> fresh)
	{
		List<Msg> list = new List<Msg>();
		foreach (Msg item in fresh)
		{
			if (item.conv_id != OpenConv)
			{
				list.Add(item);
			}
		}
		if (list.Count == 0)
		{
			return;
		}
		string from_name = list[0].from_name;
		string text = ((list.Count != 1) ? (((!string.IsNullOrEmpty(from_name)) ? (from_name + " 等 ") : "") + list.Count + " 条新消息") : (((!string.IsNullOrEmpty(from_name)) ? (from_name + "：") : "新消息") + list[0].DisplayText()));
		if (text.Length > 60)
		{
			text = text.Substring(0, 60) + "…";
		}
		// 只用 WP8.1 原生的 ShellToast（系统从顶部滑下，样式与系统一致）。
		// 之前另外还调了一个自绘的 ShowBanner(Border 拼的横幅)，既不是原生控件，
		// 又和 ShellToast 重复弹两次。
		ShowToast(text);
		if (!Sound)
		{
			return;
		}
		try
		{
			UwpCompat.Vibrate((int)Math.Round(220.0));
		}
		catch
		{
		}
	}

	private static void ShowToast(string text)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		try
		{
			UwpCompat.ShowToast("SChat", text);
		}
		catch
		{
		}
	}

	private static void ShowBanner(string text, Msg first)
	{
		// 轮询回调在后台线程，创建 Border/TextBlock 这类 DependencyObject 必须回 UI 线程，
		// 否则抛 UnauthorizedAccessException: Invalid cross-thread access。
		if (!UwpCompat.UiAccess())
		{
			UwpCompat.UiPost(delegate { ShowBanner(text, first); });
			return;
		}
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Expected O, but got Unknown
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_0083: Unknown result type (might be due to invalid IL or missing references)
		//IL_0097: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a8: Expected O, but got Unknown
		//IL_0117: Unknown result type (might be due to invalid IL or missing references)
		//IL_0121: Expected O, but got Unknown
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_014e: Expected O, but got Unknown
		Panel host = BannerHost;
		if (host != null)
		{
			Border val = new Border();
			val.Background = Theme.Accent;
			val.CornerRadius = new CornerRadius(0.0, 0.0, 12.0, 12.0);
			val.Padding = new Thickness(14.0, 10.0, 14.0, 12.0);
			((FrameworkElement)val).Margin = new Thickness(0.0);
			TextBlock val2 = new TextBlock();
			val2.Text = text;
			val2.FontSize = 14.0;
			val2.Foreground = Theme.Text;
			val2.TextWrapping = (TextWrapping)2;
			val2.TextTrimming = (TextTrimming)2;
			((FrameworkElement)val2).MaxHeight = 54.0;
			val.Child = (UIElement)(object)val2;
			Border bar = val;
			int convId = first.conv_id;
			string title = first.from_name;
			((UIElement)bar).PointerReleased += (PointerEventHandler)delegate
			{
				host.Children.Remove((UIElement)(object)bar);
				ChatPage.CurrentConv = convId;
				ChatPage.CurrentTitle = ((!string.IsNullOrEmpty(title)) ? title : ("会话 " + convId));
				Nav.To((Page)(object)new ChatPage());
			};
			host.Children.Clear();
			host.Children.Add((UIElement)(object)bar);
			DispatcherTimer val3 = new DispatcherTimer();
			val3.Interval = TimeSpan.FromSeconds(2.6);
			DispatcherTimer life = val3;
			life.Tick += delegate(object tickS, object tickE)
			{
				life.Stop();
				host.Children.Remove((UIElement)(object)bar);
			};
			life.Start();
		}
	}
}
public static class Theme
{
	// 深/浅需要可切换，所以 Bg/Card/Bubble/Text/Dim 都不能是 readonly。
	// 切换后必须重建页面：旧 Brush 已被现有控件持有，改字段不会回溯生效。
	public static bool IsDark = true;

	public static Brush Bg = (Brush)new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));

	public static void SetDark(bool dark)
	{
		IsDark = dark;
		if (dark)
		{
			Bg     = (Brush)new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
			Card   = (Brush)new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
			Bubble = (Brush)new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
			Text   = (Brush)new SolidColorBrush(Colors.White);
			Dim    = (Brush)new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
		}
		else
		{
			Bg     = (Brush)new SolidColorBrush(Color.FromArgb(255, 243, 243, 243));
			Card   = (Brush)new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
			Bubble = (Brush)new SolidColorBrush(Color.FromArgb(255, 232, 232, 236));
			Text   = (Brush)new SolidColorBrush(Color.FromArgb(255, 20, 20, 20));
			Dim    = (Brush)new SolidColorBrush(Color.FromArgb(255, 96, 96, 100));
		}
		try
		{
			Windows.Storage.ApplicationData.Current.LocalSettings.Values["theme.dark"] = dark ? 1 : 0;
		}
		catch
		{
		}
		// 切换后刷新当前页：Brush 是新建的对象，已挂到控件上的引用不会自己变。
		// 不刷新的话，浅色模式下标题仍是切换前持有的白字 Brush（用户报的 bug）。
		try
		{
			Page cur = App.CurrentPage;
			if (cur != null)
			{
				Nav.Replace((Page)(object)Activator.CreateInstance(cur.GetType()) as Page);
			}
		}
		catch
		{
		}
	}

	public static void Load()
	{
		try
		{
			object v = Windows.Storage.ApplicationData.Current.LocalSettings.Values["theme.dark"];
			SetDark(!(v != null && (int)v == 0));
		}
		catch
		{
			SetDark(true);
		}
	}

	public static Brush Card = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)28, (byte)28, (byte)30));

	public static Brush Bubble = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)38, (byte)38, (byte)40));

	public static readonly Brush Accent = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)27, (byte)161, (byte)226));

	public static Brush Text = (Brush)new SolidColorBrush(Colors.White);

	public static Brush Dim = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)134, (byte)134, (byte)139));

	public static readonly Brush Danger = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, byte.MaxValue, (byte)69, (byte)58));

	public static readonly Brush Success = (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, (byte)50, (byte)215, (byte)75));

	public static readonly Brush Transparent = (Brush)new SolidColorBrush(Colors.Transparent);

	public const double TitleXl = 64.0;

	public const double Title = 48.0;

	public const double Headline = 34.0;

	public const double Body = 20.0;

	public const double Caption = 13.0;

	public const double Micro = 12.0;
}
public static class Nav
{
	/// 自己的导航栈。
	/// 之前 To() 只是把 RootFrame.Content 换掉，完全没接入系统的导航历史，
	/// 后果是：按系统返回键时框架找不到上一页，直接把应用退出到桌面
	/// （聊天页里按返回回不到聊天列表）。
	private static readonly System.Collections.Generic.Stack<Page> _history =
		new System.Collections.Generic.Stack<Page>();

	/// 替换当前页：栈顶的旧页出栈，新页入栈。用于"原地刷新"类跳转，
	/// 保证按返回键回到的是进入本页之前的页面，而不是本页的旧状态。
	public static void Replace(Page page)
	{
		try { Ui.ClosePopups(); } catch { }
		if (page == null) { return; }
		if (_history.Count > 0) { _history.Pop(); }
		if (App.CurrentPage != null && !object.ReferenceEquals(App.CurrentPage, page))
		{
			_history.Push(page);
		}
		Show(page);
	}

	/// 当前是否还有可返回的页面
	public static bool CanGoBack()
	{
		return _history.Count > 0;
	}

	/// 清空历史（登录成功、退出登录时用，避免返回键退到登录页）
	public static void Reset()
	{
		_history.Clear();
	}

	public static void To(Page page)
	{
		// 切换页面前统一关掉所有弹层，避免半透明层残留挡住新页面
		try { Ui.ClosePopups(); } catch { }
			try { Api.Diag("NAV -> " + ((page == null) ? "null" : page.GetType().Name)); } catch {}

		if (page == null)
		{
			return;
		}
		if (App.CurrentPage != null && !object.ReferenceEquals(App.CurrentPage, page))
		{
			_history.Push(App.CurrentPage);
		}
		Show(page);
	}

	/// 在可视化树里递归找 Frame（兜底用）
	private static Frame FindFrame(DependencyObject root)
	{
		if (root == null)
		{
			return null;
		}
		Frame f = root as Frame;
		if (f != null)
		{
			return f;
		}
		int n = VisualTreeHelper.GetChildrenCount(root);
		for (int i = 0; i < n; i++)
		{
			Frame hit = FindFrame(VisualTreeHelper.GetChild(root, i));
			if (hit != null)
			{
				return hit;
			}
		}
		return null;
	}

	private static void Show(Page page)
	{
		// 【Bug】这里原先假设 Window.Current.Content 就是 Frame。
		// 但为了 480x853 设计画布缩放，Window.Current.Content 已经换成了
		// 一个 host Grid，Frame 被埋在里面 —— is Frame 判定失败，
		// val 为 null，于是每次导航都静默什么都不做。
		// 表现就是：点击打点全部正常（HOLDROW-TAP / CHATTAP / NAV -> ChatPage 都有），
		// 但界面永远停在原处，进不去任何聊天。
		Frame val = App.Frame_;
		if (val == null)
		{
			val = FindFrame(Window.Current.Content);
		}
		if (val != null)
		{
			((ContentControl)val).Content = page;
		}
		else
		{
			Api.Diag("Nav.Show FAILED: 找不到 RootFrame，导航被丢弃 page=" +
				((page == null) ? "null" : page.GetType().Name));
		}
		App.CurrentPage = page;

		// 返回键不在这里挂：UWP 没有 BackKeyPress，统一在 App.OnLaunched 里
		// 通过 SystemNavigationManager.BackRequested 处理（见那边注释）。
	}

	public static void Back()
	{
		if (_history.Count > 0)
		{
			Show(_history.Pop());
		}
		else
		{
			// 没有历史了，回主界面（而不是把应用退掉）
			Show((Page)(object)new ChatListPage());
		}
	}
}
public static class Ui
{
	private static readonly Color[] Palette = (Color[])(object)new Color[12]
	{
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)171, (byte)169),
		Color.FromArgb(byte.MaxValue, (byte)96, (byte)169, (byte)23),
		Color.FromArgb(byte.MaxValue, (byte)170, (byte)0, byte.MaxValue),
		Color.FromArgb(byte.MaxValue, (byte)250, (byte)104, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)138, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)216, (byte)0, (byte)115),
		Color.FromArgb(byte.MaxValue, (byte)0, (byte)80, (byte)239),
		Color.FromArgb(byte.MaxValue, (byte)106, (byte)0, byte.MaxValue),
		Color.FromArgb(byte.MaxValue, (byte)229, (byte)20, (byte)0),
		Color.FromArgb(byte.MaxValue, (byte)240, (byte)163, (byte)10),
		Color.FromArgb(byte.MaxValue, (byte)244, (byte)114, (byte)208),
		Color.FromArgb(byte.MaxValue, (byte)100, (byte)118, (byte)135)
	};

	/// 清空列表内容但保留指定控件。
	/// 各 Section 的 status TextBlock 在构造时就挂进了 body，直接 Clear 会把它一起摘掉，
	/// 之后 _xxxStatus.Text = "加载中…" 就写到脱离界面的控件上 ——
	/// 表现为「加载提示不动」「报错看不见」。
	public static void ClearKeep(StackPanel body, params FrameworkElement[] keep)
	{
		if (body == null)
		{
			return;
		}
		for (int i = ((Panel)body).Children.Count - 1; i >= 0; i--)
		{
			UIElement child = ((Panel)body).Children[i];
			bool kept = false;
			for (int k = 0; k < keep.Length; k++)
			{
				if (ReferenceEquals(keep[k], child))
				{
					kept = true;
					break;
				}
			}
			if (!kept)
			{
				((Panel)body).Children.RemoveAt(i);
			}
		}
	}

	public static void Swap(StackPanel host, Action<StackPanel> build, params FrameworkElement[] keep)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		if (host == null || build == null)
		{
			return;
		}
		StackPanel val = new StackPanel();
		try
		{
			build(val);
		}
		catch (Exception ex)
		{
			// 之前只写日志就 return：诊断开关一关，界面一片空白且毫无解释。
			// 现在把异常直接画进 host，"最近"页至少能看到错在哪。
			try
			{
				Api.Err("Swap build failed: " + ex.GetType().Name + " " + ex.Message + " @ " + (ex.StackTrace ?? ""));
			}
			catch
			{
			}
			try
			{
				TextBlock err = new TextBlock();
				err.Text = "渲染失败：" + ex.Message + "\n" +
					(ex.StackTrace ?? "").Replace("   at ", "").Replace("\r", "");
				err.FontSize = 11.0;
				err.Foreground = Theme.Danger;
				err.TextWrapping = TextWrapping.Wrap;
				err.Margin = new Thickness(12.0, 24.0, 12.0, 0.0);
				((Panel)host).Children.Add(err);
			}
			catch
			{
			}
			return;
		}
		// 关键：不能直接把 val.Children[i] 挂到 host —— 它们此时还属于 val，
		// 再 Add 会抛 "Element is already the child of another element"。
		// 必须先把它们从 val 上摘下来（收集后 Clear），再挂到 host。
		List<UIElement> items = new List<UIElement>();
		for (int i = 0; i < ((Panel)val).Children.Count; i++)
		{
			items.Add(((Panel)val).Children[i]);
		}
		((Panel)val).Children.Clear();
		ClearKeep(host, keep);
		for (int j = 0; j < items.Count; j++)
		{
			((Panel)host).Children.Add(items[j]);
		}
	}

	public static void Detach(FrameworkElement e)
	{
		if (e == null)
		{
			return;
		}
		DependencyObject parent = e.Parent;
		Panel val = (Panel)(object)((parent is Panel) ? parent : null);
		if (val != null)
		{
			val.Children.Remove((UIElement)(object)e);
			return;
		}
		DependencyObject parent2 = e.Parent;
		ContentControl val2 = (ContentControl)(object)((parent2 is ContentControl) ? parent2 : null);
		if (val2 != null && object.ReferenceEquals(val2.Content, e))
		{
			val2.Content = null;
			return;
		}
		DependencyObject parent3 = e.Parent;
		Border val3 = (Border)(object)((parent3 is Border) ? parent3 : null);
		if (val3 != null && object.ReferenceEquals(val3.Child, e))
		{
			val3.Child = null;
		}
	}

	public static TextBlock Label(string t, double size, Brush b, double top = 0.0)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		TextBlock val = new TextBlock();
		val.Text = t;
		val.FontSize = size;
		val.Foreground = b;
		((FrameworkElement)val).Margin = new Thickness(0.0, top, 0.0, 0.0);
		val.TextWrapping = (TextWrapping)2;
		return val;
	}

	public static TextBlock Micro(string t, Brush b)
	{
		TextBlock val = Label(t, 12.0, b);
		val.TextTrimming = (TextTrimming)2;
		return val;
	}

	private static int JavaHash(string s)
	{
		int num = 0;
		for (int i = 0; i < s.Length; i++)
		{
			num = 31 * num + s[i];
		}
		return num;
	}

	public static Border Avatar(string initial, double size = 48.0, Brush bg = null, string avatarPath = null)
	{
		string text = ((!string.IsNullOrEmpty(initial)) ? initial : "?");
		Border val = new Border();
		((FrameworkElement)val).Width = size;
		((FrameworkElement)val).Height = size;
		val.CornerRadius = new CornerRadius(0.0);
		val.Background = (Brush)(((object)bg) ?? ((object)new SolidColorBrush(Palette[(JavaHash(text) & 0x7FFFFFFF) % Palette.Length])));

		Grid stack = new Grid();
		TextBlock val2 = new TextBlock();
		val2.Text = text;
		val2.FontSize = size * 0.36;
		val2.Foreground = Theme.Text;
		((FrameworkElement)val2).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val2).VerticalAlignment = (VerticalAlignment)1;
		((Panel)stack).Children.Add((UIElement)(object)val2);

		// 有头像地址就叠一层真实图片，加载失败自然露出首字母
		if (!string.IsNullOrEmpty(avatarPath))
		{
			try
			{
				Image pic = new Image();
				pic.Stretch = Stretch.UniformToFill;
				pic.Visibility = Visibility.Collapsed;
				((Panel)stack).Children.Add((UIElement)(object)pic);
				Metro.LoadAvatarAsync(pic, avatarPath);
			}
			catch (Exception exAv)
			{
				Api.Diag("avatar cell 失败: " + exAv.Message);
			}
		}

		val.Child = (UIElement)(object)stack;
		return val;
	}

	public static Button Row(UIElement content, Action onClick)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Unknown result type (might be due to invalid IL or missing references)
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		//IL_009f: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Expected O, but got Unknown
		Button val = new Button();
		((ContentControl)val).Content = content;
		((Control)val).Background = Theme.Transparent;
		((Control)val).BorderThickness = new Thickness(0.0);
		((Control)val).Padding = new Thickness(0.0);
		((Control)val).HorizontalContentAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 1.0);
		Button val2 = val;
		if (onClick != null)
		{
			((ButtonBase)val2).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val2;
	}

	public static Border Card(Brush bg = null, double radius = 14.0)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_001b: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0079: Unknown result type (might be due to invalid IL or missing references)
		Border val = new Border();
		val.Background = bg ?? Theme.Card;
		val.CornerRadius = new CornerRadius(radius);
		val.Padding = new Thickness(14.0, 12.0, 14.0, 12.0);
		((FrameworkElement)val).Margin = new Thickness(0.0, 4.0, 0.0, 4.0);
		return val;
	}

	public static TextBox Input(string placeholder, bool password = false)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		TextBox val = new TextBox();
		((FrameworkElement)val).Height = 64.0;
		((Control)val).FontSize = 20.0;
		((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		return val;
	}

	public static PasswordBox Secret()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		PasswordBox val = new PasswordBox();
		((FrameworkElement)val).Height = 64.0;
		((Control)val).FontSize = 20.0;
		((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		return val;
	}

	public static Button Primary(string text, Action onClick, double height = 68.0)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0050: Unknown result type (might be due to invalid IL or missing references)
		//IL_007f: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00af: Expected O, but got Unknown
		Button val = new Button();
		((FrameworkElement)val).HorizontalAlignment = HorizontalAlignment.Left;
		((FrameworkElement)val).Width = 444.0;
		((ContentControl)val).Content = text;
		((FrameworkElement)val).Height = height;
		((Control)val).FontSize = 20.0;
		((Control)val).Background = Theme.Accent;
		((Control)val).Foreground = Theme.Text;
		((Control)val).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val).Margin = new Thickness(0.0, 14.0, 0.0, 0.0);
		((Control)val).HorizontalContentAlignment = (HorizontalAlignment)1;
		Button val2 = val;
		if (onClick != null)
		{
			((ButtonBase)val2).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val2;
	}

	/// 点一下就灰掉并倒计时，防止重复点击（验证码按钮的标准行为）。
	public static Button CountdownButton(string text, int seconds, Action onClick, double height = 56.0)
	{
		Button b = Ghost(text, null, height);
		int left = 0;
		Windows.UI.Xaml.DispatcherTimer t = null;
		b.Click += delegate
		{
			if (left > 0)
			{
				return;
			}
			if (onClick != null)
			{
				onClick();
			}
			left = seconds;
			b.IsEnabled = false;
			b.Content = left + " 秒后重发";
			t = new Windows.UI.Xaml.DispatcherTimer();
			t.Interval = TimeSpan.FromSeconds(1.0);
			t.Tick += delegate
			{
				left--;
				if (left <= 0)
				{
					t.Stop();
					b.Content = text;
					b.IsEnabled = true;
				}
				else
				{
					b.Content = left + " 秒后重发";
				}
			};
			t.Start();
		};
		return b;
	}

	public static Button Ghost(string text, Action onClick, double height = 56.0)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0050: Unknown result type (might be due to invalid IL or missing references)
		//IL_007f: Unknown result type (might be due to invalid IL or missing references)
		//IL_009e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a8: Expected O, but got Unknown
		Button val = new Button();
		((FrameworkElement)val).HorizontalAlignment = HorizontalAlignment.Stretch;
		((ContentControl)val).Content = text;
		// 关键：WP8.1 的 Button 默认 MinWidth=109、Padding=(6,6,6,6)。
		// 只设 Width=56 会被 MinWidth 撑到 109 —— 聊天页顶栏的「←」返回键
		// 就是这样被挤到列中间、看起来「没有渲染」，其实点得到。
		((FrameworkElement)val).MinWidth = 0.0;
		((Control)val).Padding = new Thickness(0.0);
		((FrameworkElement)val).Height = height;
		((Control)val).FontSize = 15.0;
		((Control)val).Background = Theme.Transparent;
		((Control)val).Foreground = Theme.Accent;
		((Control)val).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		Button val2 = val;
		if (onClick != null)
		{
			((ButtonBase)val2).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val2;
	}

	public static Grid Scaffold(string overline, string title, out ScrollViewer scroll, out StackPanel body, FrameworkElement bottom = null)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Expected O, but got Unknown
		//IL_0013: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Expected O, but got Unknown
		//IL_003a: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Expected O, but got Unknown
		//IL_0075: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Unknown result type (might be due to invalid IL or missing references)
		//IL_0087: Expected O, but got Unknown
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ae: Expected O, but got Unknown
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_014b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0152: Expected O, but got Unknown
		//IL_0198: Unknown result type (might be due to invalid IL or missing references)
		//IL_019f: Expected O, but got Unknown
		//IL_01e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0216: Unknown result type (might be due to invalid IL or missing references)
		//IL_021c: Expected O, but got Unknown
		//IL_0241: Unknown result type (might be due to invalid IL or missing references)
		//IL_024e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0255: Expected O, but got Unknown
		//IL_0122: Unknown result type (might be due to invalid IL or missing references)
		//IL_012c: Expected O, but got Unknown
		Grid val = new Grid();
		RowDefinitionCollection rowDefinitions = val.RowDefinitions;
		RowDefinition val2 = new RowDefinition();
		val2.Height = GridLength.Auto;
		rowDefinitions.Add(val2);
		RowDefinitionCollection rowDefinitions2 = val.RowDefinitions;
		val2 = new RowDefinition();
		val2.Height = new GridLength(1.0, (GridUnitType)2);
		rowDefinitions2.Add(val2);
		StackPanel val3 = new StackPanel();
		((FrameworkElement)val3).Margin = new Thickness(12.0, 32.0, 12.0, 0.0);
		StackPanel val4 = val3;
		val3 = new StackPanel();
		val3.Orientation = (Orientation)1;
		((FrameworkElement)val3).Height = 58.0;
		((FrameworkElement)val3).VerticalAlignment = (VerticalAlignment)1;
		StackPanel val5 = val3;
		// 【这里不要加返回键】返回键由下面的 setHdr 统一提供，只加一次。
		// 曾经这里也加了一个，导致每个页面出现两个返回键：
		// 一个贴在标题左侧（把 overline 挤到右边），另一个外层的还往上飘到状态栏，
		// 表现就是「公共帖子 / 帖子」上下错位 + 两个返回箭头。
		TextBlock val6 = null;
		// 【overline 一律不画】用户明确要求去掉返回键上面那行小字（面包屑）。
		// WP 风格：返回键 + 大标题，没有第二行。参数保留只是兼容既有调用。
		if (false && !string.IsNullOrEmpty(overline) && overline != title)
		{
		UIElementCollection children = ((Panel)val5).Children;
		val6 = new TextBlock();
		val6.Text = overline;
		val6.FontSize = 17.0;
		val6.Foreground = Theme.Text;
		((FrameworkElement)val6).VerticalAlignment = (VerticalAlignment)1;
		children.Add((UIElement)(object)val6);
		}
		((Panel)val4).Children.Add((UIElement)(object)val5);
		UIElementCollection children2 = ((Panel)val4).Children;
		val6 = new TextBlock();
		val6.Text = title;
		val6.FontSize = 69.0;
		val6.Foreground = Theme.Text;
		((FrameworkElement)val6).Margin = new Thickness(22.0, 0.0, 0.0, 20.0);
		val6.TextWrapping = (TextWrapping)2;
		children2.Add((UIElement)(object)val6);
		// 设置页原来只有底部一个「← 返回」，样式和其它页面不一致。
		// 改成头部统一的 Ui.BackButton + 标题横向排列。
		StackPanel setHdr = new StackPanel();
		setHdr.Orientation = Orientation.Horizontal;
		((FrameworkElement)setHdr).Margin = new Thickness(0.0);
		((FrameworkElement)val4).Margin = new Thickness(0.0);
		((Panel)setHdr).Children.Add((UIElement)(object)Ui.BackButton(delegate
		{
			Nav.Back();
		}));
		((Panel)setHdr).Children.Add((UIElement)(object)val4);
		Grid.SetRow((FrameworkElement)(object)setHdr, 0);
		((Panel)val).Children.Add((UIElement)(object)setHdr);
		val3 = new StackPanel();
		((FrameworkElement)val3).Margin = new Thickness(18.0, 0.0, 18.0, 12.0);
		body = val3;
		ScrollViewer val8 = new ScrollViewer();
		val8.HorizontalScrollMode = ScrollMode.Disabled;
		val8.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val8.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val8).Content = body;
		val8.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		((Control)val8).Background = Theme.Bg;
		scroll = val8;
		Grid.SetRow((FrameworkElement)(object)scroll, 1);
		((Panel)val).Children.Add((UIElement)(object)scroll);
		if (bottom != null)
		{
			Grid.SetRow(bottom, 2);
			((Panel)val).Children.Add((UIElement)(object)bottom);
		}
		return val;
	}

	/// 长按菜单（QQ / Telegram 风格的紧凑气泡）。
	///
	/// 【为什么重做】之前的版本：FontSize 25、左右 Margin 64、行距 18，
	/// 整个菜单又大又空；而且 Popup 没有登记到 TrackPopup，切页后遮罩会残留。
	/// 现在：固定宽 240、字号 19、行高 52、居中显示、危险项标红、登记追踪。
	/// 点菜单外的遮罩关闭。
	public static void ShowMenu(string[] items, Action<int> onSelect, int disabledIndex = -1)
	{
		ShowMenu(items, onSelect, disabledIndex, null);
	}

	/// 带危险项下标的版本：dangerIdx 里的项用红色字（删除 / 撤回）
	public static void ShowMenu(string[] items, Action<int> onSelect, int disabledIndex, int[] dangerIdx)
	{
		Grid mask = new Grid();
		((Panel)mask).Background = (Brush)new SolidColorBrush(Color.FromArgb((byte)96, (byte)0, (byte)0, (byte)0));
		StackPanel menu = new StackPanel();
		// 用 Border 包一层才能有圆角；StackPanel 没有 CornerRadius
		Border menuBox = new Border();
		menuBox.CornerRadius = new CornerRadius(8.0);
		menuBox.Background = Theme.Card;
		menuBox.BorderBrush = new SolidColorBrush(Color.FromArgb((byte)40, byte.MaxValue, byte.MaxValue, byte.MaxValue));
		menuBox.BorderThickness = new Thickness(1.0);
		menuBox.Child = menu;
		((FrameworkElement)menuBox).Width = 240.0;
		((FrameworkElement)menuBox).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)menuBox).VerticalAlignment = (VerticalAlignment)2;
		((FrameworkElement)menuBox).Margin = new Thickness(0.0, 0.0, 0.0, 120.0);
		((Panel)mask).Children.Add((UIElement)(object)menuBox);
		Popup popup = new Popup();
		popup.Child = (UIElement)(object)mask;
		for (int i = 0; i < items.Length; i++)
		{
			int idx = i;
			bool flag = idx == disabledIndex;
			bool danger = (dangerIdx != null && Array.IndexOf(dangerIdx, idx) >= 0);
			Grid row = new Grid();
			((Panel)row).Background = Theme.Transparent;
			((FrameworkElement)row).Height = 52.0;
			TextBlock tx = new TextBlock();
			tx.Text = items[i];
			tx.FontSize = 19.0;
			tx.Foreground = (danger ? Theme.Danger : (flag ? Theme.Dim : Theme.Text));
			((FrameworkElement)tx).Margin = new Thickness(20.0, 0.0, 20.0, 0.0);
			((FrameworkElement)tx).VerticalAlignment = (VerticalAlignment)1;
			tx.TextTrimming = (TextTrimming)2;
			row.Children.Add((UIElement)(object)tx);
			// 分隔线：最后一行不画
			if (i < items.Length - 1)
			{
				Border hl = new Border();
				((FrameworkElement)hl).Height = 1.0;
				hl.Background = (Brush)new SolidColorBrush(Color.FromArgb((byte)31, byte.MaxValue, byte.MaxValue, byte.MaxValue));
				((FrameworkElement)hl).Margin = new Thickness(20.0, 0.0, 0.0, 0.0);
				((FrameworkElement)hl).VerticalAlignment = (VerticalAlignment)2;
				row.Children.Add((UIElement)(object)hl);
			}
			// 行用 Tapped 而不是 PointerReleased：Pointe rReleased 在滚动/滑动手势后也会触发
			row.Tapped += delegate(object ts, TappedRoutedEventArgs te)
			{
				te.Handled = true;
				if (flag) { return; }
				popup.IsOpen = false;
				if (onSelect != null) { onSelect(idx); }
			};
			menu.Children.Add((UIElement)(object)row);
		}
		// 点菜单外的遮罩关闭。行的 Tapped 已 Handled，所以不会冒泡到这里。
		mask.Tapped += delegate(object ms, TappedRoutedEventArgs me)
		{
			popup.IsOpen = false;
		};
		TrackPopup(popup);
		popup.IsOpen = true;
	}

	/// 把一行内容包成「可点 / 可长按」的容器。
	///
	/// 【为什么重写】之前用 Button + DispatcherTimer 自己判长按：
	/// Button 内部会吞掉 PointerReleased，计时器停不下来，
	/// 550ms 后 held=true，点击一律被当成"长按" -> 任何一个聊天都点不进去。
	/// 改用 UWP 原生 Tapped / Holding，语义正确且互不干扰。
	// ---- 弹层追踪：Popup 挂在整个应用之上，切页面不会自动消失，
	//      必须自己记账，在导航时统一关掉。否则会出现
	//      「任何界面下都有个半透明层挡着」的情况。
	private static readonly List<Popup> _openPopups = new List<Popup>();

	public static void TrackPopup(Popup p)
	{
		if (p == null)
		{
			return;
		}
		_openPopups.Add(p);
		p.Closed += delegate
		{
			_openPopups.Remove(p);
		};
	}

	public static void ClosePopups()
	{
		for (int i = _openPopups.Count - 1; i >= 0; i--)
		{
			try
			{
				_openPopups[i].IsOpen = false;
			}
			catch
			{
			}
		}
		_openPopups.Clear();
	}

	/// 统一的返回键：52x52 按钮 + Segoe MDL2 原生返回字形。
	/// 各页面必须都用这一个，否则会出现「聊天页的返回键长得跟别处不一样」。
	public static Button BackButton(Action onBack)
	{
		Button b = new Button();
		((Control)b).Background = Theme.Transparent;
		((Control)b).BorderThickness = new Thickness(0.0);
		((Control)b).Padding = new Thickness(0.0);
		((FrameworkElement)b).MinWidth = 0.0;
		((FrameworkElement)b).Width = 52.0;
		((FrameworkElement)b).Height = 52.0;
		((FrameworkElement)b).Margin = new Thickness(4.0, 0.0, 10.0, 0.0);
		((FrameworkElement)b).VerticalAlignment = VerticalAlignment.Center;
		((Control)b).HorizontalContentAlignment = HorizontalAlignment.Center;
		((Control)b).VerticalContentAlignment = VerticalAlignment.Center;
		FontIcon ico = new FontIcon();
		ico.Glyph = "\uE72B";
		ico.FontSize = 22.0;
		((IconElement)ico).Foreground = Theme.Text;
		((ContentControl)b).Content = ico;
		if (onBack != null)
		{
			b.Click += delegate
			{
				onBack();
			};
		}
		return b;
	}


	public static FrameworkElement HoldRow(UIElement content, Action onTap, Action onHold)
	{
		Grid host = new Grid();
		// 透明背景是必须的：没有背景的 Grid 不参与命中测试，Tapped 不会触发
		host.Background = Theme.Transparent;
		if (content != null)
		{
			(host.Children).Add(content);
		}
		if (onHold != null)
		{
			// 【务必用 += 而不是 AddHandler】
			// UIElement.AddHandler(RoutedEvent, object, bool) 要求运行期委托类型
			// 与 RoutedEvent 期望的处理程序类型**完全一致**；传匿名委托进去会在
			// AddHandler 内部抛 "Value does not fall within the expected range"。
			// 8036d77 已经踩过一次（整个 RenderChats 第一行就中断、所有数据页空白），
			// 9.5.2 又加回去重犯了。+= 走匿名方法到目标委托的按签名转换，没有这个限制。
			host.Holding += delegate(object hs, HoldingRoutedEventArgs he)
			{
				if (he.HoldingState == Windows.UI.Input.HoldingState.Started)
				{
					he.Handled = true;
					onHold();
				}
			};
			// 触摸长按在某些机型上需要显式开启
			try { ((UIElement)host).IsHoldingEnabled = true; } catch { }
		}
		if (onTap != null)
		{
			host.Tapped += delegate(object ts, TappedRoutedEventArgs te)
			{
				onTap();
			};
		}
		// 按下高亮，纯视觉反馈，不影响 Tapped
		SolidColorBrush tint = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
		host.PointerPressed += delegate(object ps, PointerRoutedEventArgs pe)
		{
			host.Background = tint;
		};
		host.PointerReleased += delegate(object rs, PointerRoutedEventArgs re)
		{
			host.Background = Theme.Transparent;
		};
		host.PointerExited += delegate(object es, PointerRoutedEventArgs ee)
		{
			host.Background = Theme.Transparent;
		};
		return host;
	}

	public static void PopIn(UIElement el)
	{
		// 【非线性流畅动画】带 BackEase（轻微回弹）的缩放 + 淡入 + 上移。
		// 线性动画显得机械；BackEase(0.35) 幅度温和，"正常不夸张"。
		var val = new TranslateTransform();
		val.Y = 14.0;
		var scale = new ScaleTransform();
		scale.ScaleX = 0.92;
		scale.ScaleY = 0.92;
		var grp = new TransformGroup();
		grp.Children.Add(val);
		grp.Children.Add(scale);
		el.RenderTransform = grp;
		// 变换中心：气泡自己的方向（右对齐 = 右下角）
		el.RenderTransformOrigin = new Point(0.5, 1.0);
		el.Opacity = 0.0;

		var sb = new Storyboard();
		var fade = new DoubleAnimation { From = 0.0, To = 1.0, Duration = new Duration(TimeSpan.FromMilliseconds(200.0)) };
		fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
		Storyboard.SetTarget(fade, el);
		Storyboard.SetTargetProperty(fade, "Opacity");

		var move = new DoubleAnimation { From = 14.0, To = 0.0, Duration = new Duration(TimeSpan.FromMilliseconds(260.0)) };
		move.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
		Storyboard.SetTarget(move, val);
		Storyboard.SetTargetProperty(move, "Y");

		var sx = new DoubleAnimation { From = 0.92, To = 1.0, Duration = new Duration(TimeSpan.FromMilliseconds(260.0)) };
		var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
		sx.EasingFunction = ease;
		Storyboard.SetTarget(sx, scale);
		Storyboard.SetTargetProperty(sx, "ScaleX");
		var sy = new DoubleAnimation { From = 0.92, To = 1.0, Duration = new Duration(TimeSpan.FromMilliseconds(260.0)) };
		sy.EasingFunction = ease;
		Storyboard.SetTarget(sy, scale);
		Storyboard.SetTargetProperty(sy, "ScaleY");

		sb.Children.Add(fade);
		sb.Children.Add(move);
		sb.Children.Add(sx);
		sb.Children.Add(sy);
		sb.Begin();
	}

	public static Border Hairline()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Expected O, but got Unknown
		Border val = new Border();
		((FrameworkElement)val).Height = 1.0;
		val.Background = (Brush)new SolidColorBrush(Color.FromArgb((byte)31, byte.MaxValue, byte.MaxValue, byte.MaxValue));
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)3;
		return val;
	}

	public static UIElement SkeletonRow()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_003d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Expected O, but got Unknown
		//IL_004d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0063: Unknown result type (might be due to invalid IL or missing references)
		//IL_0069: Expected O, but got Unknown
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		//IL_008b: Expected O, but got Unknown
		//IL_00cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Expected O, but got Unknown
		//IL_00fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_010f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Expected O, but got Unknown
		//IL_0158: Unknown result type (might be due to invalid IL or missing references)
		//IL_015f: Expected O, but got Unknown
		//IL_01b9: Unknown result type (might be due to invalid IL or missing references)
		Grid val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(12.0, 12.0, 12.0, 12.0);
		Grid val2 = val;
		ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
		ColumnDefinition val3 = new ColumnDefinition();
		val3.Width = new GridLength(61.0);
		columnDefinitions.Add(val3);
		ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val3);
		Border val4 = new Border();
		((FrameworkElement)val4).Width = 61.0;
		((FrameworkElement)val4).Height = 61.0;
		val4.Background = Theme.Card;
		Border val5 = val4;
		Grid.SetColumn((FrameworkElement)(object)val5, 0);
		((Panel)val2).Children.Add((UIElement)(object)val5);
		StackPanel val6 = new StackPanel();
		((FrameworkElement)val6).Margin = new Thickness(17.0, 8.0, 0.0, 0.0);
		StackPanel val7 = val6;
		UIElementCollection children = ((Panel)val7).Children;
		val4 = new Border();
		((FrameworkElement)val4).Height = 20.0;
		((FrameworkElement)val4).Width = 180.0;
		val4.Background = Theme.Card;
		((FrameworkElement)val4).HorizontalAlignment = (HorizontalAlignment)0;
		children.Add((UIElement)(object)val4);
		UIElementCollection children2 = ((Panel)val7).Children;
		val4 = new Border();
		((FrameworkElement)val4).Height = 14.0;
		((FrameworkElement)val4).Width = 240.0;
		val4.Background = Theme.Card;
		((FrameworkElement)val4).HorizontalAlignment = (HorizontalAlignment)0;
		((FrameworkElement)val4).Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		children2.Add((UIElement)(object)val4);
		Grid.SetColumn((FrameworkElement)(object)val7, 1);
		((Panel)val2).Children.Add((UIElement)(object)val7);
		return (UIElement)(object)val2;
	}

	public static TextBlock Status(StackPanel body)
	{
		TextBlock val = Label("", 12.0, Theme.Dim, 8.0);
		((Panel)body).Children.Add((UIElement)(object)val);
		return val;
	}

	public static TextBlock SectionTitle(StackPanel body, string text)
	{
		((Panel)body).Children.Add((UIElement)(object)Hairline());
		TextBlock val = Label(text, 13.0, Theme.Dim, 14.0);
		((Panel)body).Children.Add((UIElement)(object)val);
		return val;
	}
}
public class MField
{
	public readonly Grid Root = new Grid();

	public TextBox Text;

	public PasswordBox Pass;

	private readonly Border _border;

	private readonly TextBlock _ph;

	public string Value => (Pass != null) ? Pass.Password : ((Text == null) ? "" : Text.Text);

	public MField(string placeholder, bool secret)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_000b: Expected O, but got Unknown
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected O, but got Unknown
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_0077: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Expected O, but got Unknown
		//IL_0106: Unknown result type (might be due to invalid IL or missing references)
		//IL_010c: Expected O, but got Unknown
		//IL_0130: Unknown result type (might be due to invalid IL or missing references)
		//IL_0167: Unknown result type (might be due to invalid IL or missing references)
		//IL_0171: Expected O, but got Unknown
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		//IL_008a: Expected O, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ef: Expected O, but got Unknown
		//IL_0183: Unknown result type (might be due to invalid IL or missing references)
		//IL_018a: Expected O, but got Unknown
		//IL_0222: Unknown result type (might be due to invalid IL or missing references)
		Border val = new Border();
		val.BorderBrush = Theme.Dim;
		val.BorderThickness = new Thickness(2.0);
		val.Background = Theme.Bg;
		val.Padding = new Thickness(19.0, 14.0, 19.0, 14.0);
		_border = val;
		Grid val2 = new Grid();
		if (secret)
		{
			PasswordBox val3 = new PasswordBox();
			((Control)val3).FontSize = 25.0;
			((Control)val3).Background = Theme.Transparent;
			((Control)val3).BorderThickness = new Thickness(0.0);
			((Control)val3).Foreground = Theme.Text;
			((FrameworkElement)val3).Height = 44.0;
			Pass = val3;
			Pass.PasswordChanged += (RoutedEventHandler)delegate
			{
				Sync();
			};
			((Panel)val2).Children.Add((UIElement)(object)Pass);
		}
		else
		{
			TextBox val4 = new TextBox();
			((Control)val4).FontSize = 25.0;
			((Control)val4).Background = Theme.Transparent;
			((Control)val4).BorderThickness = new Thickness(0.0);
			((Control)val4).Foreground = Theme.Text;
			((FrameworkElement)val4).Height = 44.0;
			Text = val4;
			Text.TextChanged += (TextChangedEventHandler)delegate
			{
				Sync();
			};
			((Panel)val2).Children.Add((UIElement)(object)Text);
		}
		TextBlock val5 = new TextBlock();
		val5.Text = placeholder;
		val5.FontSize = 25.0;
		val5.Foreground = Theme.Dim;
		((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
		((UIElement)val5).IsHitTestVisible = false;
		_ph = val5;
		((Panel)val2).Children.Add((UIElement)(object)_ph);
		_border.Child = (UIElement)(object)val2;
		((Panel)Root).Children.Add((UIElement)(object)_border);
		((FrameworkElement)Root).Margin = new Thickness(0.0, 0.0, 0.0, 16.0);
	}

	private void Sync()
	{
		// flag = 输入为空。占位符应该在「空」的时候显示、有内容时隐藏。
		// 原代码写成了 (!flag)，正好反过来：一输入文字占位符反而冒出来盖在上面。
		bool flag = ((Pass == null) ? string.IsNullOrEmpty(Text.Text) : (Pass.Password.Length == 0));
		((UIElement)_ph).Visibility = flag ? Visibility.Visible : Visibility.Collapsed;
	}

	public void Clear()
	{
		if (Pass != null)
		{
			Pass.Password = "";
		}
		else if (Text != null)
		{
			Text.Text = "";
		}
		Sync();
	}
}
public class LoginPage : Page
{
	private readonly StackPanel _root;

	private readonly TextBlock _status;

	public LoginPage()
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Expected O, but got Unknown
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_005e: Expected O, but got Unknown
		//IL_008a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0090: Expected O, but got Unknown
		//IL_00cf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0102: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(12.0, 62.0, 12.0, 0.0);
		_root = val;
		((Control)this).Background = Theme.Bg;
		UIElementCollection children = ((Panel)_root).Children;
		TextBlock val2 = new TextBlock();
		val2.Text = "SChat";
		val2.FontSize = 17.0;
		val2.Foreground = Theme.Text;
		children.Add((UIElement)(object)val2);
		val2 = new TextBlock();
		val2.FontSize = 17.0;
		val2.Foreground = Theme.Danger;
		((FrameworkElement)val2).Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		val2.TextWrapping = (TextWrapping)2;
		_status = val2;
		((Panel)_root).Children.Add((UIElement)(object)_status);
		ScrollViewer val3 = new ScrollViewer();
		val3.HorizontalScrollMode = ScrollMode.Disabled;
		val3.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val3.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val3).Content = _root;
		val3.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		ScrollViewer content = val3;
		((UserControl)this).Content = (UIElement)(object)content;
		ShowLogin();
	}

	private void Clear()
	{
		while (((Panel)_root).Children.Count > 2)
		{
			((Panel)_root).Children.RemoveAt(2);
		}
	}

	private void Head(string title, string subtitle)
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Expected O, but got Unknown
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		//IL_007a: Expected O, but got Unknown
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		UIElementCollection children = ((Panel)_root).Children;
		TextBlock val = new TextBlock();
		val.Text = title;
		val.FontSize = 69.0;
		val.Foreground = Theme.Text;
		((FrameworkElement)val).Margin = new Thickness(0.0, 2.0, 0.0, 6.0);
		children.Insert(1, (UIElement)(object)val);
		UIElementCollection children2 = ((Panel)_root).Children;
		val = new TextBlock();
		val.Text = subtitle;
		val.FontSize = 20.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 34.0);
		val.TextWrapping = (TextWrapping)2;
		children2.Insert(2, (UIElement)(object)val);
	}

	private void DropHead()
	{
		while (((Panel)_root).Children.Count > 2)
		{
			((Panel)_root).Children.RemoveAt(2);
		}
	}

	private Button BigButton(string text, Action onClick)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_008e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Expected O, but got Unknown
		Button val = new Button();
		((ContentControl)val).Content = text;
		((FrameworkElement)val).Height = 72.0;
		// UWP 里这条链路上（ScrollViewer > StackPanel > Button）
		// HorizontalAlignment=Stretch 不生效，Button 会退化成内容宽度，
		// 表现就是按钮只有「登录」两个字那么宽。直接给确定宽度：
		// 设计画布 480 - 左右各 12 = 456。
		((FrameworkElement)val).Width = 456.0;
		((FrameworkElement)val).HorizontalAlignment = HorizontalAlignment.Left;
		((Control)val).FontSize = 25.0;
		((Control)val).Background = Theme.Accent;
		((Control)val).Foreground = Theme.Text;
		((Control)val).BorderThickness = new Thickness(0.0);
		((Control)val).HorizontalContentAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val).Margin = new Thickness(0.0, 32.0, 0.0, 0.0);
		Button val2 = val;
		if (onClick != null)
		{
			((ButtonBase)val2).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val2;
	}

	private UIElement InlineLinks(params string[][] items)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0032: Unknown result type (might be due to invalid IL or missing references)
		//IL_009d: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Expected O, but got Unknown
		//IL_00e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ea: Expected O, but got Unknown
		//IL_010a: Unknown result type (might be due to invalid IL or missing references)
		//IL_011f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0146: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Expected O, but got Unknown
		//IL_0156: Unknown result type (might be due to invalid IL or missing references)
		//IL_015d: Expected O, but got Unknown
		//IL_005f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0066: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		val.Orientation = (Orientation)1;
		((FrameworkElement)val).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
		StackPanel val2 = val;
		for (int i = 0; i < items.Length; i++)
		{
			TextBlock val3;
			if (i > 0)
			{
				UIElementCollection children = ((Panel)val2).Children;
				val3 = new TextBlock();
				val3.Text = " · ";
				val3.FontSize = 20.0;
				val3.Foreground = Theme.Dim;
				((FrameworkElement)val3).VerticalAlignment = (VerticalAlignment)1;
				children.Add((UIElement)(object)val3);
			}
			val3 = new TextBlock();
			val3.Text = items[i][1];
			val3.FontSize = 20.0;
			val3.Foreground = Theme.Accent;
			((FrameworkElement)val3).VerticalAlignment = (VerticalAlignment)1;
			TextBlock content = val3;
			string action = items[i][0];
			Button val4 = new Button();
			((ContentControl)val4).Content = content;
			((Control)val4).Background = Theme.Transparent;
			((Control)val4).BorderThickness = new Thickness(0.0);
			((Control)val4).Padding = new Thickness(0.0);
			((FrameworkElement)val4).MinWidth = 0.0;
			Button val5 = val4;
			((ButtonBase)val5).Click += (RoutedEventHandler)delegate
			{
				if (action == "register")
				{
					ShowRegister();
				}
				else if (action == "forgot")
				{
					ShowForgot();
				}
				else
				{
					ShowLogin();
				}
			};
			UIElementCollection children2 = ((Panel)val2).Children;
			val3 = new TextBlock();
			val3.Text = items[i][1] + "";
			val3.FontSize = 20.0;
			val3.Foreground = Theme.Accent;
			children2.Add((UIElement)(object)val3);
			((Panel)val2).Children.Remove((UIElement)(object)val5);
		}
		return (UIElement)(object)val2;
	}

	private TextBlock Link(string text, Action onClick)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004f: Expected O, but got Unknown
		TextBlock val = new TextBlock();
		val.Text = text;
		val.FontSize = 20.0;
		val.Foreground = Theme.Accent;
		((FrameworkElement)val).VerticalAlignment = (VerticalAlignment)1;
		TextBlock val2 = val;
		((UIElement)val2).PointerReleased += (PointerEventHandler)delegate
		{
			onClick();
		};
		return val2;
	}

	private void ShowLoginWithNotice(string notice)
	{
		ShowLogin();
		_status.Foreground = Theme.Success;
		_status.Text = notice;
	}

	private void ShowLogin()
	{
		//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b8: Expected O, but got Unknown
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fc: Expected O, but got Unknown
		//IL_014f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0155: Expected O, but got Unknown
		Clear();
		_status.Text = "";
		Head("登录", "用 H+ 论坛的账号登录。");
		MField acc = new MField("用户名或邮箱", secret: false);
		MField pwd = new MField("密码", secret: true);
		((Panel)_root).Children.Add((UIElement)(object)acc.Root);
		((Panel)_root).Children.Add((UIElement)(object)pwd.Root);
		((Panel)_root).Children.Add((UIElement)(object)BigButton("登录", delegate
		{
			string text = acc.Value.Trim();
			string value = pwd.Value;
			if (text.Length == 0 || value.Length == 0)
			{
				_status.Text = "账号和密码不能为空";
			}
			else
			{
				_status.Text = "";
				_status.Foreground = Theme.Dim;
				_status.Text = "登录中…";
				Api.Login(text, value, delegate
				{
					UwpCompat.UiPost(delegate
					{
						_status.Text = "";
						// 登录成功后清空导航历史：否则按返回会退回登录页
						Nav.Reset();
						Nav.To((Page)(object)new ChatListPage());
					});
				}, delegate(string err)
				{
					UwpCompat.UiPost(delegate
					{
						_status.Foreground = Theme.Danger;
						_status.Text = err;
					});
				});
			}
		}));
		StackPanel val = new StackPanel();
		val.Orientation = (Orientation)1;
		((FrameworkElement)val).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
		StackPanel val2 = val;
		UIElementCollection children = ((Panel)val2).Children;
		TextBlock val3 = new TextBlock();
		val3.Text = "还没有账号？ ";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Dim;
		children.Add((UIElement)(object)val3);
		((Panel)val2).Children.Add((UIElement)(object)Link("注册", ShowRegister));
		UIElementCollection children2 = ((Panel)val2).Children;
		val3 = new TextBlock();
		val3.Text = " · ";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Dim;
		children2.Add((UIElement)(object)val3);
		((Panel)val2).Children.Add((UIElement)(object)Link("忘记密码", ShowForgot));
		((Panel)_root).Children.Add((UIElement)(object)val2);
	}

	private void ShowRegister()
	{
		//IL_00be: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c4: Expected O, but got Unknown
		//IL_00ca: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d0: Expected O, but got Unknown
		//IL_00db: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f7: Expected O, but got Unknown
		//IL_00f8: Unknown result type (might be due to invalid IL or missing references)
		//IL_012f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0136: Expected O, but got Unknown
		//IL_018c: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ab: Expected O, but got Unknown
		//IL_022c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0233: Expected O, but got Unknown
		//IL_0261: Unknown result type (might be due to invalid IL or missing references)
		//IL_0276: Unknown result type (might be due to invalid IL or missing references)
		//IL_027d: Expected O, but got Unknown
		Clear();
		_status.Text = "";
		Head("注册", "注册一个 H+ 论坛账号。");
		MField u = new MField("用户名", secret: false);
		MField e = new MField("邮箱", secret: false);
		MField c = new MField("6 位验证码", secret: false);
		MField p = new MField("密码（至少 6 位）", secret: true);
		MField p2 = new MField("确认密码", secret: true);
		((Panel)_root).Children.Add((UIElement)(object)u.Root);
		((Panel)_root).Children.Add((UIElement)(object)e.Root);
		Grid val = new Grid();
		ColumnDefinitionCollection columnDefinitions = val.ColumnDefinitions;
		ColumnDefinition val2 = new ColumnDefinition();
		val2.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions.Add(val2);
		ColumnDefinitionCollection columnDefinitions2 = val.ColumnDefinitions;
		val2 = new ColumnDefinition();
		val2.Width = GridLength.Auto;
		columnDefinitions2.Add(val2);
		Grid.SetColumn((FrameworkElement)(object)c.Root, 0);
		((Panel)val).Children.Add((UIElement)(object)c.Root);
		TextBlock val3 = new TextBlock();
		val3.Text = "发送验证码";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Accent;
		((FrameworkElement)val3).VerticalAlignment = (VerticalAlignment)1;
		((FrameworkElement)val3).Margin = new Thickness(14.0, 0.0, 0.0, 16.0);
		TextBlock val4 = val3;
		// 发验证码必须有反馈：点完立刻灰掉并倒计时 30 秒，否则用户会一直点。
		Windows.UI.Xaml.DispatcherTimer _codeTimer = null;
		int _codeLeft = 0;
		((UIElement)val4).PointerReleased += (PointerEventHandler)delegate
		{
			if (_codeLeft > 0)
			{
				return;
			}
			string text2 = e.Value.Trim();
			if (text2.Length == 0)
			{
				_status.Text = "先填邮箱";
			}
			else
			{
				_status.Text = "发送中…";
				Api.AuthPost("sendCode", new Dictionary<string, object> { { "email", text2 } }, delegate(string body)
				{
					UwpCompat.UiPost(delegate
					{
						Dictionary<string, object> d2 = Json.ParseObject(body);
						string text3 = Json.Str(d2, "dev_code");
						string text4 = Json.Str(d2, "error");
						_status.Foreground = ((!(text4 != "")) ? Theme.Dim : Theme.Danger);
						_status.Text = ((text4 != "") ? text4 : ((!(text3 != "")) ? "已发送，请查邮箱" : ("验证码（开发模式）：" + text3)));
						if (text4 == "")
						{
							_codeLeft = 30;
							val4.Foreground = Theme.Dim;
							val4.Text = "30 秒后重发";
							_codeTimer = new Windows.UI.Xaml.DispatcherTimer();
							_codeTimer.Interval = TimeSpan.FromSeconds(1.0);
							_codeTimer.Tick += delegate
							{
								_codeLeft--;
								if (_codeLeft <= 0)
								{
									_codeTimer.Stop();
									val4.Foreground = Theme.Accent;
									val4.Text = "发送验证码";
								}
								else
								{
									val4.Text = _codeLeft + " 秒后重发";
								}
							};
							_codeTimer.Start();
						}
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate
					{
						_status.Foreground = Theme.Danger;
						_status.Text = "发送失败：" + err2;
					});
				});
			}
		};
		Grid.SetColumn((FrameworkElement)(object)val4, 1);
		((Panel)val).Children.Add((UIElement)(object)val4);
		((Panel)_root).Children.Add((UIElement)(object)val);
		((Panel)_root).Children.Add((UIElement)(object)p.Root);
		((Panel)_root).Children.Add((UIElement)(object)p2.Root);
		((Panel)_root).Children.Add((UIElement)(object)BigButton("注册并登录", delegate
		{
			if (p.Value != p2.Value)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "两次密码不一致";
			}
			else if (u.Value.Trim().Length == 0 || p.Value.Length < 6)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "用户名必填，密码至少 6 位";
			}
			else
			{
				_status.Text = "注册中…";
				Api.AuthPost("register", new Dictionary<string, object>
				{
					{
						"username",
						u.Value.Trim()
					},
					{
						"email",
						e.Value.Trim()
					},
					{ "password", p.Value },
					{
						"code",
						c.Value.Trim()
					}
				}, delegate(string body)
				{
					UwpCompat.UiPost(delegate
					{
						Dictionary<string, object> d = Json.ParseObject(body);
						string text = Json.Str(d, "error");
						if (text != "")
						{
							_status.Foreground = Theme.Danger;
							_status.Text = text;
						}
						else
						{
							ShowLogin();
						}
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate
					{
						_status.Foreground = Theme.Danger;
						_status.Text = err2;
					});
				});
			}
		}));
		StackPanel val5 = new StackPanel();
		val5.Orientation = (Orientation)1;
		((FrameworkElement)val5).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
		StackPanel val6 = val5;
		UIElementCollection children = ((Panel)val6).Children;
		val3 = new TextBlock();
		val3.Text = "已有账号？ ";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Dim;
		children.Add((UIElement)(object)val3);
		((Panel)val6).Children.Add((UIElement)(object)Link("登录", ShowLogin));
		((Panel)_root).Children.Add((UIElement)(object)val6);
	}

	private void ShowForgot()
	{
		//IL_0092: Unknown result type (might be due to invalid IL or missing references)
		//IL_0098: Expected O, but got Unknown
		//IL_009e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Expected O, but got Unknown
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Expected O, but got Unknown
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0103: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Expected O, but got Unknown
		//IL_0160: Unknown result type (might be due to invalid IL or missing references)
		//IL_0175: Unknown result type (might be due to invalid IL or missing references)
		//IL_017f: Expected O, but got Unknown
		//IL_0200: Unknown result type (might be due to invalid IL or missing references)
		//IL_0207: Expected O, but got Unknown
		//IL_0235: Unknown result type (might be due to invalid IL or missing references)
		//IL_024a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0251: Expected O, but got Unknown
		Clear();
		_status.Text = "";
		Head("找回密码", "填注册时用的邮箱，我们会发一个 6 位验证码过去。");
		MField e = new MField("邮箱", secret: false);
		MField c = new MField("6 位验证码", secret: false);
		MField p = new MField("新密码（至少 6 位）", secret: true);
		MField p2 = new MField("再输一次新密码", secret: true);
		((Panel)_root).Children.Add((UIElement)(object)e.Root);
		Grid val = new Grid();
		ColumnDefinitionCollection columnDefinitions = val.ColumnDefinitions;
		ColumnDefinition val2 = new ColumnDefinition();
		val2.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions.Add(val2);
		ColumnDefinitionCollection columnDefinitions2 = val.ColumnDefinitions;
		val2 = new ColumnDefinition();
		val2.Width = GridLength.Auto;
		columnDefinitions2.Add(val2);
		Grid.SetColumn((FrameworkElement)(object)c.Root, 0);
		((Panel)val).Children.Add((UIElement)(object)c.Root);
		TextBlock val3 = new TextBlock();
		val3.Text = "发送验证码";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Accent;
		((FrameworkElement)val3).VerticalAlignment = (VerticalAlignment)1;
		((FrameworkElement)val3).Margin = new Thickness(14.0, 0.0, 0.0, 16.0);
		TextBlock val4 = val3;
		((UIElement)val4).PointerReleased += (PointerEventHandler)delegate
		{
			string text3 = e.Value.Trim();
			if (text3.Length == 0 || text3.IndexOf('@') < 0)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "请先填写有效邮箱";
			}
			else
			{
				_status.Text = "发送中…";
				Api.AuthPost("forgot", new Dictionary<string, object> { { "email", text3 } }, delegate(string body)
				{
					UwpCompat.UiPost(delegate
					{
						Dictionary<string, object> d2 = Json.ParseObject(body);
						string text4 = Json.Str(d2, "dev_code");
						string text5 = Json.Str(d2, "error");
						_status.Foreground = ((!(text5 != "")) ? Theme.Dim : Theme.Danger);
						_status.Text = ((text5 != "") ? text5 : ((!(text4 != "")) ? "验证码已发送，10 分钟内有效" : ("开发服务器验证码：" + text4)));
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate
					{
						_status.Foreground = Theme.Danger;
						_status.Text = "发送失败：" + err2;
					});
				});
			}
		};
		Grid.SetColumn((FrameworkElement)(object)val4, 1);
		((Panel)val).Children.Add((UIElement)(object)val4);
		((Panel)_root).Children.Add((UIElement)(object)val);
		((Panel)_root).Children.Add((UIElement)(object)p.Root);
		((Panel)_root).Children.Add((UIElement)(object)p2.Root);
		((Panel)_root).Children.Add((UIElement)(object)BigButton("重置密码", delegate
		{
			string text = e.Value.Trim();
			if (text.Length == 0 || text.IndexOf('@') < 0)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "请填写有效邮箱";
			}
			else if (c.Value.Trim().Length != 6)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "验证码是 6 位数字";
			}
			else if (p.Value.Length < 6)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "新密码至少 6 位";
			}
			else if (p.Value != p2.Value)
			{
				_status.Foreground = Theme.Danger;
				_status.Text = "两次输入的新密码不一致";
			}
			else
			{
				_status.Text = "提交中…";
				Api.AuthPost("reset", new Dictionary<string, object>
				{
					{ "email", text },
					{
						"code",
						c.Value.Trim()
					},
					{ "password", p.Value }
				}, delegate(string body)
				{
					UwpCompat.UiPost(delegate
					{
						Dictionary<string, object> d = Json.ParseObject(body);
						string text2 = Json.Str(d, "error");
						if (text2 != "")
						{
							_status.Foreground = Theme.Danger;
							_status.Text = text2;
						}
						else
						{
							_status.Foreground = Theme.Success;
							_status.Text = "密码已重置，用新密码登录就行。";
							ShowLoginWithNotice("密码已重置，用新密码登录就行。");
						}
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate
					{
						_status.Foreground = Theme.Danger;
						_status.Text = err2;
					});
				});
			}
		}));
		StackPanel val5 = new StackPanel();
		val5.Orientation = (Orientation)1;
		((FrameworkElement)val5).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
		StackPanel val6 = val5;
		UIElementCollection children = ((Panel)val6).Children;
		val3 = new TextBlock();
		val3.Text = "想起密码了？ ";
		val3.FontSize = 20.0;
		val3.Foreground = Theme.Dim;
		children.Add((UIElement)(object)val3);
		((Panel)val6).Children.Add((UIElement)(object)Link("登录", ShowLogin));
		((Panel)_root).Children.Add((UIElement)(object)val6);
	}
}
public class ChatListPage : Page
{
	private readonly Pivot _pivot = new Pivot();

	/// 会话列表缓存：进页面先用它立刻渲染一帧，避免每次都白屏等网络。
	/// 网络回来后再覆盖。这样「最近」不会再隔几秒才出现。
	internal static List<ChatItem> _chatsCache;

	/// 上次渲染的列表签名：内容没变就不重绘。
	/// 日志实测一次进入会触发 4 次重绘（ReloadChats 调 2 次 × 缓存+网络各渲染 1 次），
	/// 每次 Ui.Swap 都清空重建 —— 用户看到的就是"闪一下、所有人先出来再变正常"。
	private static string _chatsRenderedSig;

	private readonly StackPanel _chatsBody = new StackPanel();

	private readonly StackPanel _hotBody = new StackPanel();

	private readonly StackPanel _peopleBody = new StackPanel();

	private readonly StackPanel _feedBody = new StackPanel();

	private readonly StackPanel _meBody = new StackPanel();

	private readonly TextBlock _chatsStatus;

	private readonly TextBlock _hotStatus;

	private readonly TextBlock _peopleStatus;

	private readonly TextBlock _feedStatus;

	private readonly TextBlock _meStatus;

	private readonly StackPanel _bannerHost;

	private bool _loaded;

	private readonly TextBlock _recentLeft;

	private readonly TextBlock _recentRight;

	public ChatListPage()
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_000b: Expected O, but got Unknown
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0016: Expected O, but got Unknown
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Expected O, but got Unknown
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_002c: Expected O, but got Unknown
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Expected O, but got Unknown
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_0042: Expected O, but got Unknown
		//IL_0043: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Expected O, but got Unknown
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0070: Expected O, but got Unknown
		//IL_00a1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Expected O, but got Unknown
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00de: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e4: Expected O, but got Unknown
		//IL_00e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0101: Expected O, but got Unknown
		//IL_010c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0122: Unknown result type (might be due to invalid IL or missing references)
		//IL_0128: Expected O, but got Unknown
		//IL_0129: Unknown result type (might be due to invalid IL or missing references)
		//IL_013a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Expected O, but got Unknown
		//IL_01d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e3: Expected O, but got Unknown
		//IL_027d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0287: Expected O, but got Unknown
		//IL_02a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ab: Expected O, but got Unknown
		//IL_02bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_02c6: Expected O, but got Unknown
		//IL_031b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0322: Expected O, but got Unknown
		//IL_0377: Unknown result type (might be due to invalid IL or missing references)
		//IL_037e: Expected O, but got Unknown
		//IL_03d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_03da: Expected O, but got Unknown
		//IL_0435: Unknown result type (might be due to invalid IL or missing references)
		//IL_043f: Expected O, but got Unknown
		//IL_044e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0458: Expected O, but got Unknown
		TextBlock val = new TextBlock();
		val.FontSize = 17.0;
		val.Foreground = Theme.Dim;
		_recentLeft = val;
		val = new TextBlock();
		val.FontSize = 17.0;
		val.Foreground = Theme.Dim;
		_recentRight = val;
		((Control)this).Background = Theme.Bg;
		Grid val2 = new Grid();
		// 顶部 20 不足以让开系统状态栏（约 32px），Pivot 大标题会被裁掉一截。
		((FrameworkElement)val2).Margin = new Thickness(0.0, 32.0, 0.0, 0.0);
		Grid val3 = val2;
		RowDefinitionCollection rowDefinitions = val3.RowDefinitions;
		RowDefinition val4 = new RowDefinition();
		val4.Height = GridLength.Auto;
		rowDefinitions.Add(val4);
		RowDefinitionCollection rowDefinitions2 = val3.RowDefinitions;
		val4 = new RowDefinition();
		val4.Height = new GridLength(1.0, (GridUnitType)2);
		rowDefinitions2.Add(val4);
		RowDefinitionCollection rowDefinitions3 = val3.RowDefinitions;
		val4 = new RowDefinition();
		val4.Height = GridLength.Auto;
		rowDefinitions3.Add(val4);
		StackPanel val5 = new StackPanel();
		((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)0;
		_bannerHost = val5;
		Grid.SetRow((FrameworkElement)(object)_bannerHost, 0);
		((Panel)val3).Children.Add((UIElement)(object)_bannerHost);
		_chatsStatus = Ui.Status(_chatsBody);
		_hotStatus = Ui.Status(_hotBody);
		_peopleStatus = Ui.Status(_peopleBody);
		_feedStatus = Ui.Status(_feedBody);
		_meStatus = Ui.Status(_meBody);
		((ItemsControl)_pivot).Items.Add((object)MakeTab("最近", _chatsBody, new ScrollViewer()));
		((ItemsControl)_pivot).Items.Add((object)MakeTab("公共频道", _hotBody, null));
		((ItemsControl)_pivot).Items.Add((object)MakeTab("联系人", _peopleBody, null));
		((ItemsControl)_pivot).Items.Add((object)MakeTab("动态", _feedBody, null));
		((ItemsControl)_pivot).Items.Add((object)MakeTab("我", _meBody, null));
		_pivot.SelectionChanged += (SelectionChangedEventHandler)delegate
		{
			ReloadCurrent();
		};
		Grid.SetRow((FrameworkElement)(object)_pivot, 1);
		((Panel)val3).Children.Add((UIElement)(object)_pivot);
		CommandBar val6 = new CommandBar();
		val6.IsOpen = false;
		val6.ClosedDisplayMode = AppBarClosedDisplayMode.Minimal;
		CommandBar val7 = val6;
		AppBarButton val8 = new AppBarButton();
			val8.Icon = new SymbolIcon(Symbol.Message);
			val8.Label = "新消息";
		AppBarButton val9 = val8;
		val9.Click += delegate
		{
			Nav.To((Page)(object)new NewChatPage());
		};
		val7.PrimaryCommands.Add(val9);
		val8 = new AppBarButton();
		val8.Icon = new SymbolIcon(Symbol.Find);
		val8.Label = "搜索";
		AppBarButton val10 = val8;
		val10.Click += delegate
		{
			Nav.To((Page)(object)new SearchPage());
		};
		val7.PrimaryCommands.Add(val10);
		val8 = new AppBarButton();
		val8.Icon = new SymbolIcon(Symbol.Setting);
		val8.Label = "设置";
		AppBarButton val11 = val8;
		val11.Click += delegate
		{
			Nav.To((Page)(object)new SettingsPage());
		};
		val7.PrimaryCommands.Add(val11);
		val8 = new AppBarButton();
		val8.Icon = new SymbolIcon(Symbol.Contact);
		val8.Label = "我";
		AppBarButton val12 = val8;
		val12.Click += delegate
		{
			_pivot.SelectedIndex = 4;
		};
		val7.PrimaryCommands.Add(val12);
		((Page)this).BottomAppBar = val7;
		((UserControl)this).Content = (UIElement)(object)val3;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			// 每一步独立 try：任何一步抛异常都不应该拖垮后面的加载。
			// 之前 Notify.Start() 空引用，直接把 ReloadCurrent/CheckUpdate 全带走了。
			try { Notify.BannerHost = (Panel)(object)_bannerHost; } catch (Exception e1) { Api.Diag("Loaded BannerHost: " + e1.Message); }
			try { Notify.OpenConv = 0; } catch (Exception e2) { Api.Diag("Loaded OpenConv: " + e2.Message); }
			try { Notify.Start(); } catch (Exception e3) { Api.Diag("Loaded Notify.Start: " + e3.Message); }
			try { ReloadCurrent(); } catch (Exception e4) { Api.Diag("Loaded ReloadCurrent: " + e4.Message); }
			try { CheckUpdate(); } catch (Exception e5) { Api.Diag("Loaded CheckUpdate: " + e5.Message); }
		};
		((FrameworkElement)this).Unloaded += (RoutedEventHandler)delegate
		{
			Notify.Stop();
			Notify.BannerHost = null;
		};
	}

	private void DoPin(int convId, bool on) { DoConvAction("pin", convId, on, on ? "已置顶" : "已取消置顶"); }
	private void DoMute(int convId, bool on) { DoConvAction("mute", convId, on, on ? "已静音" : "已取消静音"); }
	private void DoDelete(int convId)
	{
		UwpCompat.Confirm("删除会话", "删除后聊天记录不再显示，确定？", delegate
		{
			Api.ActionPost("deletechat", new Dictionary<string, object> { { "conv_id", convId } }, delegate
			{
				UwpCompat.UiPost(delegate { ReloadChats(); });
			}, null);
		});
	}

	/// 复制消息文本到剪贴板
	private void CopyMessage(ChatItem c)
	{
		try
		{
			var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
			dp.SetText(c.last_text ?? "");
			Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
			_chatsStatus.Text = "已复制";
		}
		catch (Exception ex) { _chatsStatus.Text = "复制失败：" + ex.Message; }
	}

	private void DoConvAction(string kind, int convId, bool on, string okText)
	{
		Api.ActionPost(kind, new Dictionary<string, object>
		{
			{ "conv_id", convId },
			{ "on", on }
		}, delegate
		{
			UwpCompat.UiPost(delegate
			{
				ReloadChats();
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_chatsStatus.Text = "操作失败：" + err;
			});
		});
	}

	private static string ShortTime(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		if (s.Length >= 16)
		{
			return s.Substring(5, 11);
		}
		return s;
	}

	private static Button AppBarBtn(string glyph, string label, Action onClick)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Expected O, but got Unknown
		//IL_0063: Unknown result type (might be due to invalid IL or missing references)
		//IL_0069: Expected O, but got Unknown
		//IL_00b6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Expected O, but got Unknown
		//IL_00ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_0101: Unknown result type (might be due to invalid IL or missing references)
		//IL_0133: Unknown result type (might be due to invalid IL or missing references)
		//IL_013d: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val).VerticalAlignment = (VerticalAlignment)1;
		StackPanel val2 = val;
		UIElementCollection children = ((Panel)val2).Children;
		TextBlock val3 = new TextBlock();
		val3.Text = glyph;
		val3.FontSize = 26.0;
		val3.Foreground = Theme.Text;
		((FrameworkElement)val3).HorizontalAlignment = (HorizontalAlignment)1;
		children.Add((UIElement)(object)val3);
		UIElementCollection children2 = ((Panel)val2).Children;
		val3 = new TextBlock();
		val3.Text = label;
		val3.FontSize = 13.0;
		val3.Foreground = Theme.Dim;
		((FrameworkElement)val3).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val3).Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		children2.Add((UIElement)(object)val3);
		Button val4 = new Button();
		((ContentControl)val4).Content = val2;
		((Control)val4).Background = Theme.Transparent;
		((Control)val4).BorderThickness = new Thickness(0.0);
		((Control)val4).Padding = new Thickness(0.0);
		((FrameworkElement)val4).Height = 64.0;
		Button val5 = val4;
		if (onClick != null)
		{
			((ButtonBase)val5).Click += (RoutedEventHandler)delegate
			{
				onClick();
			};
		}
		return val5;
	}

	private PivotItem MakeTab(string header, StackPanel body, ScrollViewer _)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected O, but got Unknown
		ScrollViewer val = new ScrollViewer();
		val.HorizontalScrollMode = ScrollMode.Disabled;
		val.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val).Content = body;
		val.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		// 「最近」的行以头像开头，贴最左是设计上要的；
		// 其余四个 tab 是纯文字，贴到屏幕最左边会失去视觉平衡，
		// 所以额外内缩 8（叠加行自身的 12 = 20），比全局 32 窄、比最近宽。
		if (header != "最近")
		{
			((FrameworkElement)body).Margin = new Thickness(8.0, 0.0, 8.0, 0.0);
		}
		// WP8.1 Pivot 的默认模板给内容留了「左 24、右 12」的内边距（不对称），
		// 叠加行自己的 12 之后左边 36、右边 24，看起来就是「整页被缩小、头像推不到边」。
		// 原本用负 margin 抵 WP8.1 Pivot 的内部留白，但 UWP 的 Pivot 留白不同，
		// 负值把内容整体推出左边界 —— 表现就是「全部已读」贴在屏幕左边外面。
		((FrameworkElement)val).Margin = new Thickness(0.0);
		ScrollViewer content = val;
		PivotItem val2 = new PivotItem();
		// 用默认字号，不做任何压缩。
		// 顶上 5 个标签在 480 宽下本来就放不全、最后一两个要横向滑动才看到 ——
		// 原始版本就是这个样子，不是缺陷。
		// 之前为了「塞下 5 个」把字号压到 15，乘 0.75 缩放后只剩 11，
		// 反而变成「非常非常小」，属于过度修正。
		val2.Header = header;
		((ContentControl)val2).Content = content;
		return val2;
	}

	private void ReloadCurrent()
	{
		switch (_pivot.SelectedIndex)
		{
		case 0:
			ReloadChats();
			break;
		case 1:
			ReloadHot();
			break;
		case 2:
			ReloadPeople();
			break;
		case 3:
			ReloadFeed();
			break;
		case 4:
			ReloadMe();
			break;
		}
	}

	/// 渲染会话列表（网络回来、缓存命中都用这一条路径，保证表现一致）
	private void RenderChats(List<ChatItem> list, string err3)
	{
		Ui.Swap(_chatsBody, delegate(StackPanel host)
		{
			//IL_0032: Unknown result type (might be due to invalid IL or missing references)
			//IL_0038: Expected O, but got Unknown
			//IL_005d: Unknown result type (might be due to invalid IL or missing references)
			//IL_006f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0076: Expected O, but got Unknown
			//IL_0082: Unknown result type (might be due to invalid IL or missing references)
			//IL_0099: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a0: Expected O, but got Unknown
			//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b3: Unknown result type (might be due to invalid IL or missing references)
			//IL_00ba: Expected O, but got Unknown
			//IL_0113: Unknown result type (might be due to invalid IL or missing references)
			//IL_011a: Expected O, but got Unknown
			//IL_01a2: Unknown result type (might be due to invalid IL or missing references)
			//IL_01a9: Expected O, but got Unknown
			//IL_020a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0232: Unknown result type (might be due to invalid IL or missing references)
			//IL_0239: Expected O, but got Unknown
			//IL_0287: Unknown result type (might be due to invalid IL or missing references)
			int num = 0;
			for (int i = 0; i < list.Count; i++)
			{
				num += list[i].unread;
			}
			Grid val2 = new Grid();
			((FrameworkElement)val2).Margin = new Thickness(0.0, 0.0, 0.0, 8.0);
			Grid val3 = val2;
			ColumnDefinitionCollection columnDefinitions = val3.ColumnDefinitions;
			ColumnDefinition val4 = new ColumnDefinition();
			val4.Width = new GridLength(1.0, (GridUnitType)2);
			columnDefinitions.Add(val4);
			ColumnDefinitionCollection columnDefinitions2 = val3.ColumnDefinitions;
			val4 = new ColumnDefinition();
			val4.Width = GridLength.Auto;
			columnDefinitions2.Add(val4);
			TextBlock val5 = new TextBlock();
			val5.Text = ((num <= 0) ? "全部已读" : (num + " 条未读"));
			val5.FontSize = 12.0;
			val5.Foreground = ((num <= 0) ? Theme.Dim : Theme.Accent);
			TextBlock val6 = val5;
			val5 = new TextBlock();
			val5.Text = list.Count + " 个会话";
			val5.FontSize = 12.0;
			val5.Foreground = Theme.Dim;
			TextBlock val7 = val5;
			Grid.SetColumn((FrameworkElement)(object)val6, 0);
			((Panel)val3).Children.Add((UIElement)(object)val6);
			Grid.SetColumn((FrameworkElement)(object)val7, 1);
			((Panel)val3).Children.Add((UIElement)(object)val7);
			((Panel)host).Children.Add((UIElement)(object)val3);

			// 好友申请入口 + 数量：之前申请只能去联系人页碰运气，
			// 用户根本不知道有人发了申请（"收不到好友申请"）。
			Action<string> renderReqEntry = delegate(string bootJson)
			{
				try
				{
					if (string.IsNullOrEmpty(bootJson)) { return; }
					Dictionary<string, object> bd = Json.ParseObject(bootJson);
					int reqCount = Json.Arr(bd, "requests").Count;
					if (reqCount <= 0) { return; }
					Button reqBtn = new Button();
					((ContentControl)reqBtn).Content = reqCount + " 条好友申请待处理（点击查看）";
					((FrameworkElement)reqBtn).Height = 46.0;
					((FrameworkElement)reqBtn).HorizontalAlignment = HorizontalAlignment.Stretch;
					((Control)reqBtn).FontSize = 16.0;
					((Control)reqBtn).Background = Theme.Accent;
					((Control)reqBtn).Foreground = Theme.Text;
					((Control)reqBtn).BorderThickness = new Thickness(0.0);
					((FrameworkElement)reqBtn).Margin = new Thickness(0.0, 8.0, 0.0, 4.0);
					reqBtn.Click += delegate
					{
						Nav.To((Page)(object)new RequestsPage());
					};
					((Panel)host).Children.Add((UIElement)(object)reqBtn);
				}
				catch { }
			};
			// 缓存有就先画一版，再拉一次最新的
			string cachedBoot = Cache.Get("boot");
			if (!string.IsNullOrEmpty(cachedBoot)) { renderReqEntry(cachedBoot); }
			Api.Action("boot&since=0", delegate(string bootBody)
			{
				Cache.Put("boot", bootBody);
				UwpCompat.UiPost(delegate { renderReqEntry(bootBody); });
			}, delegate { });
			try
			{
				Dictionary<string, object> rd = Json.ParseObject(Cache.Get("friends") ?? "{}");
				int reqCount = 0;
				try
				{
					Dictionary<string, object> bd = Json.ParseObject(Cache.Get("boot") ?? "{}");
					reqCount = Json.Arr(bd, "requests").Count;
				}
				catch { }
				if (reqCount > 0)
				{
					Button reqBtn = new Button();
					((ContentControl)reqBtn).Content = reqCount + " 条好友申请待处理（点击查看）";
					((FrameworkElement)reqBtn).Height = 46.0;
					((FrameworkElement)reqBtn).HorizontalAlignment = HorizontalAlignment.Stretch;
					((Control)reqBtn).FontSize = 16.0;
					((Control)reqBtn).Background = Theme.Accent;
					((Control)reqBtn).Foreground = Theme.Text;
					((Control)reqBtn).BorderThickness = new Thickness(0.0);
					((FrameworkElement)reqBtn).Margin = new Thickness(0.0, 8.0, 0.0, 4.0);
					reqBtn.Click += delegate
					{
						Nav.To((Page)(object)new RequestsPage());
					};
					((Panel)host).Children.Add((UIElement)(object)reqBtn);
				}
			}
			catch { }
			// 关键：Json.Str 在没有 error 字段时返回 ""（空串），不是 null。
			// 写成 err3 != null 恒为真，于是永远走「载入失败」分支并 return，
			// 会话列表一条都渲染不出来 —— 日志里 err= 空、count=8 就是这个原因。
			if (!string.IsNullOrEmpty(err3))
			{
				UIElementCollection children2 = ((Panel)host).Children;
				val5 = new TextBlock();
				val5.Text = "载入失败：" + err3;
				val5.FontSize = 13.0;
				val5.Foreground = Theme.Danger;
				val5.TextWrapping = (TextWrapping)2;
				((FrameworkElement)val5).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
				children2.Add((UIElement)(object)val5);
			}
			else if (list.Count == 0)
			{
				UIElementCollection children3 = ((Panel)host).Children;
				val5 = new TextBlock();
				val5.Text = "还没有会话";
				val5.FontSize = 13.0;
				val5.Foreground = Theme.Dim;
				((FrameworkElement)val5).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
				children3.Add((UIElement)(object)val5);
			}
			else
			{
				List<ChatItem> list2 = new List<ChatItem>(list);
				list2.Sort((ChatItem a, ChatItem b) => (b.pinned ? 1 : 0).CompareTo(a.pinned ? 1 : 0));
				for (int j = 0; j < list2.Count; j++)
				{
					// 一行渲染失败不能把整个「最近」列表清空：
					// 之前任何一个 ChatRowUi 抛异常，整页就是空白
					// （WinRT 的 "Value does not fall within the expected range" 就是这样）。
					try
					{
						((Panel)host).Children.Add(ChatRowUi(list2[j]));
					}
					catch (Exception exRow)
					{
						// 取证：把堆栈第一帧也带上，屏幕上直接能看出是哪个方法炸的
						string where = "";
						try
						{
							string st2 = exRow.StackTrace ?? "";
							int cut = st2.IndexOf('\n');
							where = (cut > 0 ? st2.Substring(0, cut) : st2).Trim();
						}
						catch
						{
						}
						Api.Err("ChatRowUi 失败 conv=" + list2[j].conv_id + " : " +
							exRow.GetType().Name + " " + exRow.Message + " @ " + where);
						try
						{
							TextBlock bad = new TextBlock();
							bad.Text = "会话 " + list2[j].conv_id + " 渲染失败\n" + exRow.Message +
								(where.Length > 0 ? ("\n" + where) : "");
							bad.FontSize = 12.0;
							bad.Foreground = Theme.Danger;
							bad.TextWrapping = TextWrapping.Wrap;
							bad.Margin = new Thickness(12.0, 6.0, 12.0, 6.0);
							((Panel)host).Children.Add(bad);
						}
						catch
						{
						}
					}
				}
			}
		}, _chatsStatus);
	}

	private void ReloadChats()
	{
		// 先用内存缓存渲染一帧（同一进程内二次进入时命中）
		if (_chatsCache != null && _chatsCache.Count > 0)
		{
			// 已是过滤后的最终列表，直接画；签名会挡住后续重复绘制
			RenderChats(_chatsCache, null);
		}
		else
		{
			// 【冷启动】内存缓存是空的（进程刚起），读磁盘缓存先画一帧，
			// 否则第一次启动必然是白屏等网络 —— 用户报的就是这个。
			try
			{
				string json = DiskCache.Load("chats");
				if (!string.IsNullOrEmpty(json))
				{
					Dictionary<string, object> dc = Json.ParseObject(json);
					List<ChatItem> rawCached = new List<ChatItem>();
					foreach (object it in Json.Arr(dc, "chats"))
					{
						if (it is Dictionary<string, object> d2c) { rawCached.Add(ChatItem.FromJson(d2c)); }
					}
					if (rawCached.Count > 0)
					{
						// 【关键】冷启动也要过滤 + 补好友，否则先画出全部原始会话
						// （含非好友），网络回来再变少 —— 用户看到的就是"所有人先出来再变正常"。
						string fjson = DiskCache.Load("friends");
						if (string.IsNullOrEmpty(fjson)) { fjson = Cache.Get("friends"); }
						List<ChatItem> first = ChatPage.BuildFinalChats(rawCached, fjson);
						_chatsCache = first;
						Api.Diag("冷启动：磁盘缓存渲染 原始" + rawCached.Count + " -> 最终" + first.Count + " 条");
						RenderChats(first, null);
					}
				}
			}
			catch (Exception exDc)
			{
				Api.Err("读磁盘缓存失败: " + exDc.Message);
			}
		}
		Api.LoadRemarks();
		Api.Action("chats", delegate(string body)
		{
			Cache.Put("chats", body);
			DiskCache.Save("chats", body);
			List<ChatItem> list = new List<ChatItem>();
			string err3 = null;
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				err3 = Json.Str(d, "error");
				// 非好友的单聊不进消息队列：服务器历史遗留会话（以前没加好友也能聊）
				// 会一直挂在列表上。过滤：kind=single 且 peer 不在好友列表 → 丢弃。
				HashSet<int> okIds = new HashSet<int>();
				try
				{
					string fj = Cache.Get("friends");
					if (!string.IsNullOrEmpty(fj))
					{
						Dictionary<string, object> fd = Json.ParseObject(fj);
						foreach (object it in Json.Arr(fd, "friends"))
						{
							if (it is Dictionary<string, object> f2)
							{
								int fid = ChatItem.PickInt(f2, "user_id", "id", "friend_id");
								if (fid > 0) { okIds.Add(fid); }
							}
						}
					}
				}
				catch { }
				// 先全部收下，过滤留到拿到好友列表之后再做。
				// 【曾经的坑】原来在这里就用 okIds 过滤，但 okIds 来自 Cache.Get("friends")，
				// 刚启动时那份缓存是空的 → 所有单聊会话被误删，用户看到的就是
				// 「好友一个都不在列表里」。
				HashSet<int> havePeer = new HashSet<int>();
				List<ChatItem> rawChats = new List<ChatItem>();
				foreach (object item in Json.Arr(d, "chats"))
				{
					if (item is Dictionary<string, object> d2)
					{
						ChatItem ci = ChatItem.FromJson(d2);
						rawChats.Add(ci);
						if (ci.kind != "group" && ci.peer_id > 0) { havePeer.Add(ci.peer_id); }
					}
				}
				list = rawChats;
				// 【好友必须在列表里】之前只显示「已有会话」，好友没聊过就永远不出现。
				// 注意：不能依赖 Cache.Get("friends") —— 那份缓存只有访问过「联系人」页
				// 才会被写入，刚启动时是空的，合并逻辑等于空转（上一版就栽在这）。
				// 所以这里主动拉一次 friends 再合并。
				List<ChatItem> baseList = list;
				HashSet<int> baseHave = havePeer;
				Action<string> mergeFriends = delegate(string fj2)
				{
					List<ChatItem> final = new List<ChatItem>();
					HashSet<int> friendIds = new HashSet<int>();
					try
					{
						if (!string.IsNullOrEmpty(fj2))
						{
							Dictionary<string, object> fd2 = Json.ParseObject(fj2);
							foreach (object it in Json.Arr(fd2, "friends"))
							{
								if (it is Dictionary<string, object> f3)
								{
									int fid = ChatItem.PickInt(f3, "user_id", "id", "friend_id");
									if (fid > 0) { friendIds.Add(fid); }
								}
							}
						}
					}
					catch (Exception exF)
					{
						Api.Err("解析好友失败: " + exF.Message);
					}

					// ① 过滤：群聊一律保留；单聊只在「peer 是好友」或「peer 未知(0)」时保留。
					//    好友列表拿不到（friendIds 为空）时**不过滤**，宁可多显示也不能全空。
					bool canFilter = friendIds.Count > 0;
					HashSet<int> keptPeer = new HashSet<int>();
					foreach (ChatItem ci in baseList)
					{
						bool isGroup = (ci.kind == "group");
						if (!isGroup && canFilter && ci.peer_id > 0 && !friendIds.Contains(ci.peer_id))
						{
							continue;
						}
						if (!isGroup && ci.peer_id > 0) { keptPeer.Add(ci.peer_id); }
						final.Add(ci);
					}

					// ② 补齐：好友里还没有会话的，合成一条（conv_id=0，点开时调 start 建会话）
					try
					{
						if (!string.IsNullOrEmpty(fj2))
						{
							Dictionary<string, object> fd3 = Json.ParseObject(fj2);
							foreach (object it in Json.Arr(fd3, "friends"))
							{
								if (!(it is Dictionary<string, object> f4)) { continue; }
								Friend fr = Friend.FromJson(f4);
								if (fr.user_id <= 0 || keptPeer.Contains(fr.user_id)) { continue; }
								ChatItem ghost = new ChatItem();
								ghost.conv_id = 0;
								ghost.kind = "single";
								ghost.peer_id = fr.user_id;
								ghost.title = fr.DisplayName();
								ghost.avatar = fr.avatar;
								ghost.last_text = "";
								ghost.last_kind = "text";
								ghost.last_at = "";
								final.Add(ghost);
							}
						}
					}
					catch (Exception exG)
					{
						Api.Err("补齐好友失败: " + exG.Message);
					}

					UwpCompat.UiPost(delegate
					{
						Api.Diag("ReloadChats: err=" + (err3 ?? "(null)") + " chats=" + baseList.Count +
							" friends=" + friendIds.Count + " final=" + final.Count);
						if (string.IsNullOrEmpty(err3) && final.Count > 0) { _chatsCache = final; }

						// 内容签名：一样就不重绘（避免同一秒 4 次清空重建导致的闪烁）
						System.Text.StringBuilder sb = new System.Text.StringBuilder();
						foreach (ChatItem ci2 in final)
						{
							sb.Append(ci2.conv_id).Append(':').Append(ci2.peer_id).Append(':')
								.Append(ci2.last_at).Append(':').Append(ci2.unread).Append(':')
								.Append(ci2.title).Append('|');
						}
						string sig = sb.ToString();
						if (sig == _chatsRenderedSig && string.IsNullOrEmpty(err3))
						{
							Api.Diag("ReloadChats: 内容未变，跳过重绘");
							return;
						}
						_chatsRenderedSig = sig;
						RenderChats(final, err3);

						// 更新系统磁贴（大/中磁贴显示未读数与最新消息，小磁贴显示角标）
						try
						{
							int totalUnread = 0;
							string latest = "";
							string latestWho = "";
							string latestAt = "";
							foreach (ChatItem ci3 in final)
							{
								totalUnread += ci3.unread;
								if (ci3.unread > 0 && string.CompareOrdinal(ci3.last_at, latestAt) > 0)
								{
									latestAt = ci3.last_at;
									latest = ci3.last_text;
									latestWho = ci3.title;
								}
							}
							Tiles.Update(totalUnread, latest, latestWho);
						}
						catch { }
					});
				};
				// 缓存里有就先用（快），同时后台刷新一次
				if (Cache.Has("friends")) { mergeFriends(Cache.Get("friends")); }
				else
				{
					string fj3 = DiskCache.Load("friends");
					if (!string.IsNullOrEmpty(fj3))
					{
						Cache.Put("friends", fj3);
						mergeFriends(fj3);
					}
				}
				Api.Action("friends", delegate(string fbody)
				{
					Cache.Put("friends", fbody);
					DiskCache.Save("friends", fbody);
					if (!Cache.Has("friends") || !string.IsNullOrEmpty(err3)) { mergeFriends(fbody); }
					else if (!string.IsNullOrEmpty(fbody))
					{
						// 缓存版本可能少人：再渲染一次（幂等）
						try
						{
							Dictionary<string, object> probe = Json.ParseObject(fbody);
							int n = Json.Arr(probe, "friends").Count;
							if (n > 0) { mergeFriends(fbody); }
						}
						catch { }
					}
				}, delegate
				{
					// friends 拉不到也要渲染，否则会话列表永远空白
					mergeFriends(null);
				});
				return;
			}
			catch (Exception ex)
			{
				err3 = ex.Message;
			}
			// 只在成功且非空时更新缓存，避免把一次失败写进缓存
			if (string.IsNullOrEmpty(err3) && list.Count > 0)
			{
				_chatsCache = list;
			}
			UwpCompat.UiPost(delegate
			{
				Api.Diag("ReloadChats: err=" + (err3 ?? "(null)") + " count=" + list.Count);
				RenderChats(list, err3);
			});
		}, delegate(string err2)
		{
			UwpCompat.UiPost(delegate
			{
			// 网络失败但有旧缓存 -> 先渲染旧数据（标注"缓存"），别让页面空着
			if (_chatsCache != null && _chatsCache.Count > 0)
			{
				RenderChats(_chatsCache, null);
				_chatsStatus.Text = "网络异常，显示缓存列表";
				return;
			}
				Ui.Swap(_chatsBody, delegate(StackPanel host)
				{
					//IL_0006: Unknown result type (might be due to invalid IL or missing references)
					//IL_000c: Expected O, but got Unknown
					//IL_0068: Unknown result type (might be due to invalid IL or missing references)
					UIElementCollection children = ((Panel)host).Children;
					TextBlock val = new TextBlock();
					val.Text = "载入失败：" + err2;
					val.FontSize = 13.0;
					val.Foreground = Theme.Danger;
					val.TextWrapping = (TextWrapping)2;
					((FrameworkElement)val).Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
					children.Add((UIElement)(object)val);
				}, _chatsStatus);
			});
		});
	}

	private UIElement ChatRowUi(ChatItem c)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Expected O, but got Unknown
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_0066: Unknown result type (might be due to invalid IL or missing references)
		//IL_006d: Expected O, but got Unknown
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0096: Expected O, but got Unknown
		//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c0: Expected O, but got Unknown
		//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ff: Unknown result type (might be due to invalid IL or missing references)
		//IL_0106: Expected O, but got Unknown
		//IL_012c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0149: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Expected O, but got Unknown
		//IL_01c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d0: Expected O, but got Unknown
		//IL_0242: Unknown result type (might be due to invalid IL or missing references)
		//IL_0249: Expected O, but got Unknown
		//IL_027f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0294: Unknown result type (might be due to invalid IL or missing references)
		//IL_029b: Expected O, but got Unknown
		//IL_02e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_02eb: Expected O, but got Unknown
		//IL_0352: Unknown result type (might be due to invalid IL or missing references)
		//IL_0366: Unknown result type (might be due to invalid IL or missing references)
		//IL_036d: Expected O, but got Unknown
		//IL_03ee: Unknown result type (might be due to invalid IL or missing references)
		Grid val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(0.0);
		Grid val2 = val;
		val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(12.0, 12.0, 12.0, 12.0);
		Grid val3 = val;
		ColumnDefinitionCollection columnDefinitions = val3.ColumnDefinitions;
		ColumnDefinition val4 = new ColumnDefinition();
		val4.Width = new GridLength(61.0);
		columnDefinitions.Add(val4);
		ColumnDefinitionCollection columnDefinitions2 = val3.ColumnDefinitions;
		val4 = new ColumnDefinition();
		val4.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val4);
		ColumnDefinitionCollection columnDefinitions3 = val3.ColumnDefinitions;
		val4 = new ColumnDefinition();
		val4.Width = GridLength.Auto;
		columnDefinitions3.Add(val4);
		Border val5 = Ui.Avatar(c.Initial(), 61.0, null, c.avatar);
		Grid.SetColumn((FrameworkElement)(object)val5, 0);
		((Panel)val3).Children.Add((UIElement)(object)val5);
		StackPanel val6 = new StackPanel();
		((FrameworkElement)val6).Margin = new Thickness(17.0, 0.0, 0.0, 0.0);
		((FrameworkElement)val6).VerticalAlignment = (VerticalAlignment)1;
		StackPanel val7 = val6;
		UIElementCollection children = ((Panel)val7).Children;
		TextBlock val8 = new TextBlock();
		val8.Text = ((!string.IsNullOrEmpty(c.title)) ? c.title : ("会话 " + c.conv_id));
		// 安卓 ConversationRow 标题是 17sp，按 360dp->480 的 ×4/3 换算约 22.7。
		// 之前写 30 号，11 个汉字的用户名在 342px 宽里必然被截断。
		val8.FontSize = 23.0;
		val8.Foreground = Theme.Text;
		val8.TextTrimming = (TextTrimming)2;
		((FrameworkElement)val8).MaxHeight = 32.0;
		children.Add((UIElement)(object)val8);
		UIElementCollection children2 = ((Panel)val7).Children;
		val8 = new TextBlock();
		val8.Text = c.last_text;
		val8.FontSize = 19.0;
		val8.Foreground = ((!c.muted) ? Theme.Dim : Theme.Dim);
		val8.TextTrimming = (TextTrimming)2;
		((FrameworkElement)val8).MaxHeight = 26.0;
		children2.Add((UIElement)(object)val8);
		Grid.SetColumn((FrameworkElement)(object)val7, 1);
		((Panel)val3).Children.Add((UIElement)(object)val7);
		val6 = new StackPanel();
		((FrameworkElement)val6).VerticalAlignment = (VerticalAlignment)1;
		((FrameworkElement)val6).HorizontalAlignment = (HorizontalAlignment)2;
		((FrameworkElement)val6).Margin = new Thickness(13.0, 0.0, 0.0, 0.0);
		StackPanel val9 = val6;
		UIElementCollection children3 = ((Panel)val9).Children;
		val8 = new TextBlock();
		val8.Text = ShortTime(c.last_at);
		val8.FontSize = 16.0;
		val8.Foreground = Theme.Dim;
		((FrameworkElement)val8).HorizontalAlignment = (HorizontalAlignment)2;
		children3.Add((UIElement)(object)val8);
		if (c.unread > 0)
		{
			Border val10 = new Border();
			val10.Background = ((!c.muted) ? Theme.Accent : Theme.Dim);
			((FrameworkElement)val10).MinWidth = 26.0;
			((FrameworkElement)val10).Height = 26.0;
			((FrameworkElement)val10).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			((FrameworkElement)val10).HorizontalAlignment = (HorizontalAlignment)2;
			val8 = new TextBlock();
			val8.Text = ((c.unread <= 99) ? c.unread.ToString() : "99+");
			val8.FontSize = 15.0;
			val8.Foreground = Theme.Text;
			((FrameworkElement)val8).HorizontalAlignment = (HorizontalAlignment)1;
			((FrameworkElement)val8).VerticalAlignment = (VerticalAlignment)1;
			((FrameworkElement)val8).Margin = new Thickness(4.0, 0.0, 4.0, 0.0);
			val10.Child = (UIElement)(object)val8;
			Border val11 = val10;
			((Panel)val9).Children.Add((UIElement)(object)val11);
		}
		Grid.SetColumn((FrameworkElement)(object)val9, 2);
		((Panel)val3).Children.Add((UIElement)(object)val9);
		((Panel)val2).Children.Add((UIElement)(object)val3);
		int convId = c.conv_id;
		int peerId = c.peer_id;
		string title = c.title;
		bool pinned = c.pinned;
		bool muted = c.muted;
		int unread = c.unread;
		Action onTap = delegate
		{
			Api.Diag("CHATTAP conv=" + convId + " peer=" + peerId + " title=" + title);
			// conv_id=0 是「好友还没有会话」的合成条目：先 start 建会话再进页面。
			if (convId <= 0 && peerId > 0)
			{
				ChatPage.CurrentConv = 0;
				ChatPage.CurrentPeer = peerId;
				ChatPage.CurrentTitle = title;
				Api.ActionPost("start", new Dictionary<string, object> { { "user_id", peerId } },
					delegate(string body2)
					{
						int nc = 0;
						try
						{
							Dictionary<string, object> d3 = Json.ParseObject(body2);
							nc = ChatItem.PickInt(d3, "conv_id");
						}
						catch { }
						UwpCompat.UiPost(delegate
						{
							ChatPage.CurrentConv = (nc > 0) ? nc : 0;
							ChatPage.CurrentPeer = peerId;
							ChatPage.CurrentTitle = title;
							Nav.To((Page)(object)new ChatPage());
						});
					}, delegate(string err5)
					{
						UwpCompat.UiPost(delegate
						{
							_chatsStatus.Text = "打开会话失败：" + err5;
						});
					});
				return;
			}
			ChatPage.CurrentConv = convId;
			ChatPage.CurrentPeer = peerId;
			ChatPage.CurrentKind = c.kind;
			ChatPage.CurrentTitle = ((!string.IsNullOrEmpty(title)) ? title : ("会话 " + convId));
			Nav.To((Page)(object)new ChatPage());
		};
		Action onHold = delegate
		{
			// 合成条目（好友还没会话，conv_id=0）没有可操作对象，直接忽略长按
			if (convId <= 0)
			{
				return;
			}
			// 【QQ 长按菜单】复制 / 引用 / 撤回 / 置顶 / 静音 / 删除
			bool canRecall = false;
			// 【撤回在聊天页做】列表页长按的是会话不是消息，这里不放撤回项
			// （ChatItem 没有 from_id/created_at，撤回逻辑属于 ChatPage.Msg）
			var items2 = new List<string>();
			var acts = new List<Action>();
			items2.Add("复制");
			acts.Add(delegate { CopyMessage(c); });
			items2.Add((!pinned) ? "置顶" : "取消置顶");
			acts.Add(delegate { DoPin(convId, !pinned); });
			items2.Add((!muted) ? "静音" : "取消静音");
			acts.Add(delegate { DoMute(convId, !muted); });
			items2.Add("删除");
			acts.Add(delegate { DoDelete(convId); });
			// 显示项与回调必须一一对应：直接按下标取 acts，不要再手写 switch
			// （9.9.1 就是显示 5 项、switch 还留着旧 4 项 → 点"复制"变成置顶）
			int delIdx = items2.IndexOf("删除");
			Ui.ShowMenu(items2.ToArray(), delegate(int idx)
			{
				if (idx >= 0 && idx < acts.Count && acts[idx] != null) { acts[idx](); }
			}, -1, new int[] { delIdx });
		};
		return (UIElement)(object)Ui.HoldRow((UIElement)(object)val2, onTap, onHold);
	}

	private void ReloadHot()
	{
		Action<string> handleHot = delegate(string body)
		{
			List<HotItem> list = new List<HotItem>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				List<object> list2 = Json.Arr(d, "hot");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "posts");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(HotItem.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_004a: Unknown result type (might be due to invalid IL or missing references)
				//IL_0050: Expected O, but got Unknown
				//IL_009a: Unknown result type (might be due to invalid IL or missing references)
				//IL_00c4: Unknown result type (might be due to invalid IL or missing references)
				//IL_00cb: Expected O, but got Unknown
				//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
				//IL_0104: Unknown result type (might be due to invalid IL or missing references)
				//IL_010a: Expected O, but got Unknown
				//IL_01ae: Unknown result type (might be due to invalid IL or missing references)
				//IL_01b4: Expected O, but got Unknown
				//IL_01fb: Unknown result type (might be due to invalid IL or missing references)
				Ui.ClearKeep(_hotBody, _hotStatus);
				_hotStatus.Text = "";
				if (list.Count == 0)
				{
					UIElementCollection children = ((Panel)_hotBody).Children;
					TextBlock val = new TextBlock();
					val.Text = "还没有热门帖子";
					val.FontSize = 20.0;
					val.Foreground = Theme.Dim;
					((FrameworkElement)val).Margin = new Thickness(12.0, 16.0, 12.0, 0.0);
					children.Add((UIElement)(object)val);
					return;
				}
				foreach (HotItem item2 in list)
				{
					StackPanel val2 = new StackPanel();
					((FrameworkElement)val2).Margin = new Thickness(12.0, 12.0, 12.0, 12.0);
					StackPanel val3 = val2;
					UIElementCollection children2 = ((Panel)val3).Children;
					TextBlock val = new TextBlock();
					val.Text = ((!(item2.title == "")) ? item2.title : ("话题 " + item2.id));
					val.FontSize = 25.0;
					val.Foreground = Theme.Text;
					val.TextWrapping = (TextWrapping)2;
					children2.Add((UIElement)(object)val);
					string text = ((!(item2.subtitle == "")) ? item2.subtitle : "匿名") + "   ·   ★ " + item2.heat;
					UIElementCollection children3 = ((Panel)val3).Children;
					val = new TextBlock();
					val.Text = text;
					val.FontSize = 16.0;
					val.Foreground = Theme.Dim;
					((FrameworkElement)val).Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
					children3.Add((UIElement)(object)val);
					HotItem hotItem = item2;
					((Panel)_hotBody).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val3, delegate
					{
						Nav.To((Page)(object)new ForumPage());
					}));
				}
			});
		};
		Api.Action("hot", delegate(string body)
		{
			Cache.Put("hot", body);
			handleHot(body);
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_hotStatus.Text = "载入失败：" + err;
			});
		});
		// 缓存优先：命中就先渲染一帧，再让上面的网络结果覆盖
		if (Cache.Has("hot"))
		{
			handleHot(Cache.Get("hot"));
		}
	}

	private void ReloadPeople()
	{
		Action<string> handlePeople = delegate(string body)
		{
			List<Friend> list = new List<Friend>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				List<object> list2 = Json.Arr(d, "friends");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "users");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Friend.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_002a: Unknown result type (might be due to invalid IL or missing references)
				//IL_0030: Expected O, but got Unknown
				//IL_0055: Unknown result type (might be due to invalid IL or missing references)
				//IL_0067: Unknown result type (might be due to invalid IL or missing references)
				//IL_006d: Expected O, but got Unknown
				//IL_006e: Unknown result type (might be due to invalid IL or missing references)
				//IL_0084: Unknown result type (might be due to invalid IL or missing references)
				//IL_008a: Expected O, but got Unknown
				//IL_0095: Unknown result type (might be due to invalid IL or missing references)
				//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
				//IL_00b1: Expected O, but got Unknown
				//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
				//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
				//IL_00c9: Expected O, but got Unknown
				//IL_00f7: Unknown result type (might be due to invalid IL or missing references)
				//IL_00fe: Expected O, but got Unknown
				//IL_0153: Unknown result type (might be due to invalid IL or missing references)
				//IL_015a: Expected O, but got Unknown
				//IL_0180: Unknown result type (might be due to invalid IL or missing references)
				//IL_019d: Unknown result type (might be due to invalid IL or missing references)
				//IL_01a4: Expected O, but got Unknown
				//IL_01da: Unknown result type (might be due to invalid IL or missing references)
				//IL_01e1: Expected O, but got Unknown
				//IL_0225: Unknown result type (might be due to invalid IL or missing references)
				//IL_022c: Expected O, but got Unknown
				//IL_02bd: Unknown result type (might be due to invalid IL or missing references)
				//IL_02c4: Expected O, but got Unknown
				//IL_0327: Unknown result type (might be due to invalid IL or missing references)
				//IL_0358: Unknown result type (might be due to invalid IL or missing references)
				//IL_035f: Expected O, but got Unknown
				//IL_03ad: Unknown result type (might be due to invalid IL or missing references)
				//IL_0483: Unknown result type (might be due to invalid IL or missing references)
				//IL_048a: Expected O, but got Unknown
				//IL_04b0: Unknown result type (might be due to invalid IL or missing references)
				//IL_04f8: Unknown result type (might be due to invalid IL or missing references)
				//IL_04ff: Expected O, but got Unknown
				//IL_0574: Unknown result type (might be due to invalid IL or missing references)
				//IL_03e2: Unknown result type (might be due to invalid IL or missing references)
				//IL_03e8: Expected O, but got Unknown
				//IL_040d: Unknown result type (might be due to invalid IL or missing references)
				//IL_0429: Unknown result type (might be due to invalid IL or missing references)
				//IL_042f: Expected O, but got Unknown
				//IL_043a: Unknown result type (might be due to invalid IL or missing references)
				Ui.ClearKeep(_peopleBody, _peopleStatus);
				_peopleStatus.Text = "";
				Grid val = new Grid();
				((FrameworkElement)val).Margin = new Thickness(12.0, 12.0, 12.0, 12.0);
				Grid val2 = val;
				ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
				ColumnDefinition val3 = new ColumnDefinition();
				val3.Width = GridLength.Auto;
				columnDefinitions.Add(val3);
				ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
				val3 = new ColumnDefinition();
				val3.Width = new GridLength(1.0, (GridUnitType)2);
				columnDefinitions2.Add(val3);
				ColumnDefinitionCollection columnDefinitions3 = val2.ColumnDefinitions;
				val3 = new ColumnDefinition();
				val3.Width = GridLength.Auto;
				columnDefinitions3.Add(val3);
				Border val4 = new Border();
				((FrameworkElement)val4).Width = 52.0;
				((FrameworkElement)val4).Height = 52.0;
				val4.Background = Theme.Accent;
				TextBlock val5 = new TextBlock();
				val5.Text = "+";
				val5.FontSize = 32.0;
				val5.Foreground = Theme.Text;
				((FrameworkElement)val5).HorizontalAlignment = (HorizontalAlignment)1;
				((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
				val4.Child = (UIElement)(object)val5;
				Border val6 = val4;
				Grid.SetColumn((FrameworkElement)(object)val6, 0);
				((Panel)val2).Children.Add((UIElement)(object)val6);
				StackPanel val7 = new StackPanel();
				((FrameworkElement)val7).Margin = new Thickness(17.0, 0.0, 0.0, 0.0);
				((FrameworkElement)val7).VerticalAlignment = (VerticalAlignment)1;
				StackPanel val8 = val7;
				UIElementCollection children = ((Panel)val8).Children;
				val5 = new TextBlock();
				val5.Text = "好友申请";
				val5.FontSize = 25.0;
				val5.Foreground = Theme.Text;
				children.Add((UIElement)(object)val5);
				UIElementCollection children2 = ((Panel)val8).Children;
				val5 = new TextBlock();
				val5.Text = "加好友 / 处理申请";
				val5.FontSize = 16.0;
				val5.Foreground = Theme.Dim;
				children2.Add((UIElement)(object)val5);
				Grid.SetColumn((FrameworkElement)(object)val8, 1);
				((Panel)val2).Children.Add((UIElement)(object)val8);
				val5 = new TextBlock();
				val5.Text = "›";
				val5.FontSize = 29.0;
				val5.Foreground = Theme.Dim;
				((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
				TextBlock val9 = val5;
				Grid.SetColumn((FrameworkElement)(object)val9, 2);
				((Panel)val2).Children.Add((UIElement)(object)val9);
				((Panel)_peopleBody).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val2, delegate
				{
					Nav.To((Page)(object)new NewChatPage());
				}));
				UIElementCollection children3 = ((Panel)_peopleBody).Children;
				val5 = new TextBlock();
				val5.Text = "好友 · " + list.Count;
				val5.FontSize = 16.0;
				val5.Foreground = Theme.Dim;
				((FrameworkElement)val5).Margin = new Thickness(12.0, 18.0, 12.0, 8.0);
				children3.Add((UIElement)(object)val5);
				if (list.Count == 0)
				{
					UIElementCollection children4 = ((Panel)_peopleBody).Children;
					val5 = new TextBlock();
					val5.Text = "还没有好友";
					val5.FontSize = 20.0;
					val5.Foreground = Theme.Dim;
					((FrameworkElement)val5).Margin = new Thickness(12.0, 8.0, 12.0, 0.0);
					children4.Add((UIElement)(object)val5);
				}
				else
				{
					Grid val10 = null;
					for (int i = 0; i < list.Count; i++)
					{
						if (i % 3 == 0)
						{
							val = new Grid();
							((FrameworkElement)val).Margin = new Thickness(24.0, 0.0, 24.0, 0.0);
							val10 = val;
							for (int j = 0; j < 3; j++)
							{
								ColumnDefinitionCollection columnDefinitions4 = val10.ColumnDefinitions;
								val3 = new ColumnDefinition();
								val3.Width = new GridLength(1.0, (GridUnitType)2);
								columnDefinitions4.Add(val3);
							}
							((Panel)_peopleBody).Children.Add((UIElement)(object)val10);
						}
						Friend ff = list[i];
						val7 = new StackPanel();
						((FrameworkElement)val7).Margin = new Thickness(6.0, 8.0, 6.0, 8.0);
						StackPanel val11 = val7;
						Border val12 = Ui.Avatar(ff.Initial(), 86.0, null, ff.avatar);
						((FrameworkElement)val12).HorizontalAlignment = (HorizontalAlignment)1;
						((Panel)val11).Children.Add((UIElement)(object)val12);
						UIElementCollection children5 = ((Panel)val11).Children;
						val5 = new TextBlock();
						val5.Text = ff.DisplayName();
						val5.FontSize = 17.0;
						val5.Foreground = Theme.Text;
						((FrameworkElement)val5).HorizontalAlignment = (HorizontalAlignment)1;
						val5.TextTrimming = (TextTrimming)2;
						((FrameworkElement)val5).MaxHeight = 24.0;
						((FrameworkElement)val5).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
						children5.Add((UIElement)(object)val5);
						Button val13 = Ui.Row((UIElement)(object)val11, delegate
						{
							ChatPage.CurrentConv = 0;
							ChatPage.CurrentPeer = ff.user_id;
							ChatPage.CurrentTitle = ff.DisplayName();
							ProfilePage.UserId = ff.user_id;
							ProfilePage.UserName = ff.DisplayName();
							Nav.To((Page)(object)new ChatPage());
						});
						Grid.SetColumn((FrameworkElement)(object)val13, i % 3);
						((Panel)val10).Children.Add((UIElement)(object)val13);
					}
				}
			});
		};
		Api.Action("friends", delegate(string body)
		{
			Cache.Put("friends", body);
			handlePeople(body);
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_peopleStatus.Text = "载入失败：" + err;
			});
		});
		// 缓存优先：命中就先渲染一帧，再让上面的网络结果覆盖
		if (Cache.Has("friends"))
		{
			handlePeople(Cache.Get("friends"));
		}
	}

	private void ReloadFeed()
	{
		Action<string> handleFeed = delegate(string body)
		{
			List<Post> list = new List<Post>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "posts"))
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Post.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_002a: Unknown result type (might be due to invalid IL or missing references)
				//IL_0030: Expected O, but got Unknown
				//IL_0055: Unknown result type (might be due to invalid IL or missing references)
				//IL_0067: Unknown result type (might be due to invalid IL or missing references)
				//IL_006d: Expected O, but got Unknown
				//IL_0078: Unknown result type (might be due to invalid IL or missing references)
				//IL_008e: Unknown result type (might be due to invalid IL or missing references)
				//IL_0094: Expected O, but got Unknown
				//IL_0095: Unknown result type (might be due to invalid IL or missing references)
				//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
				//IL_00b1: Expected O, but got Unknown
				//IL_00e3: Unknown result type (might be due to invalid IL or missing references)
				//IL_00ea: Expected O, but got Unknown
				//IL_0139: Unknown result type (might be due to invalid IL or missing references)
				//IL_0169: Unknown result type (might be due to invalid IL or missing references)
				//IL_0180: Unknown result type (might be due to invalid IL or missing references)
				//IL_018a: Expected O, but got Unknown
				//IL_01d5: Unknown result type (might be due to invalid IL or missing references)
				//IL_01db: Expected O, but got Unknown
				//IL_0225: Unknown result type (might be due to invalid IL or missing references)
				//IL_0260: Unknown result type (might be due to invalid IL or missing references)
				//IL_0267: Expected O, but got Unknown
				//IL_028d: Unknown result type (might be due to invalid IL or missing references)
				//IL_02a2: Unknown result type (might be due to invalid IL or missing references)
				//IL_02a8: Expected O, but got Unknown
				//IL_02fc: Unknown result type (might be due to invalid IL or missing references)
				//IL_0302: Expected O, but got Unknown
				//IL_0355: Unknown result type (might be due to invalid IL or missing references)
				//IL_036c: Unknown result type (might be due to invalid IL or missing references)
				//IL_0372: Expected O, but got Unknown
				//IL_0407: Unknown result type (might be due to invalid IL or missing references)
				Ui.ClearKeep(_feedBody, _feedStatus);
				_feedStatus.Text = "";
				Grid val = new Grid();
				((FrameworkElement)val).Margin = new Thickness(12.0, 4.0, 12.0, 8.0);
				Grid val2 = val;
				ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
				ColumnDefinition val3 = new ColumnDefinition();
				val3.Width = new GridLength(1.0, (GridUnitType)2);
				columnDefinitions.Add(val3);
				ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
				val3 = new ColumnDefinition();
				val3.Width = GridLength.Auto;
				columnDefinitions2.Add(val3);
				UIElementCollection children = ((Panel)val2).Children;
				TextBlock val4 = new TextBlock();
				val4.Text = "朋友的动态";
				val4.FontSize = 17.0;
				val4.Foreground = Theme.Text;
				((FrameworkElement)val4).VerticalAlignment = (VerticalAlignment)1;
				children.Add((UIElement)(object)val4);
				Button val5 = new Button();
				((ContentControl)val5).Content = "发条动态";
				((FrameworkElement)val5).Height = 52.0;
				((Control)val5).FontSize = 19.0;
				((Control)val5).Background = Theme.Accent;
				((Control)val5).Foreground = Theme.Text;
				((Control)val5).BorderThickness = new Thickness(0.0);
				((Control)val5).Padding = new Thickness(20.0, 0.0, 20.0, 0.0);
				Button val6 = val5;
				Grid.SetColumn((FrameworkElement)(object)val6, 1);
				((Panel)val2).Children.Add((UIElement)(object)val6);
				((Panel)_feedBody).Children.Add((UIElement)(object)val2);

				// ---- 内嵌发动态框 ----
				// 用户要求：点「发条动态」就地展开一个和界面同款的输入框，
				// 直接输入、点发送即可。不要浮层、不要圆角卡片。
				StackPanel composer = new StackPanel();
				composer.Visibility = Visibility.Collapsed;
				composer.Margin = new Thickness(12.0, 0.0, 12.0, 14.0);

				TextBox box = new TextBox();
				box.AcceptsReturn = true;
				box.TextWrapping = TextWrapping.Wrap;
				box.FontSize = 18.0;
				box.Height = 110.0;
				box.Background = Theme.Bg;
				box.Foreground = Theme.Text;
				box.BorderThickness = new Thickness(2.0);
				box.BorderBrush = Theme.Dim;
				box.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
				composer.Children.Add(box);

				TextBlock cerr = new TextBlock();
				cerr.FontSize = 14.0;
				cerr.Foreground = Theme.Danger;
				composer.Children.Add(cerr);

				StackPanel crow = new StackPanel();
				crow.Orientation = Orientation.Horizontal;
				crow.HorizontalAlignment = HorizontalAlignment.Right;
				crow.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);

				Button csend = new Button();
				csend.Content = "发送";
				csend.Height = 48.0;
				csend.FontSize = 18.0;
				csend.Background = Theme.Accent;
				csend.Foreground = Theme.Text;
				csend.BorderThickness = new Thickness(0.0);
				csend.Padding = new Thickness(26.0, 0.0, 26.0, 0.0);
				crow.Children.Add(csend);
				composer.Children.Add(crow);

				((Panel)_feedBody).Children.Add((UIElement)(object)composer);

				((ButtonBase)val6).Click += (RoutedEventHandler)delegate
				{
					bool opening = (composer.Visibility != Visibility.Visible);
					composer.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
					if (opening)
					{
						try { box.Focus(FocusState.Programmatic); } catch { }
					}
				};

				((ButtonBase)csend).Click += (RoutedEventHandler)delegate
				{
					string body = (box.Text == null) ? "" : box.Text.Trim();
					if (body.Length == 0)
					{
						cerr.Text = "说点什么再发";
						return;
					}
					cerr.Text = "";

					// ---- 乐观插入：先把这条动态放到列表最上面，再发请求 ----
					// 之前是等服务器返回才 ReloadFeed()，所以按了「发送」之后
					// 要等一下才看到内容。
					Border tempRow = new Border();
					tempRow.Background = Theme.Card;
					tempRow.Padding = new Thickness(12.0);
					tempRow.Margin = new Thickness(12.0, 0.0, 12.0, 10.0);
					StackPanel tcol = new StackPanel();
					TextBlock tauthor = new TextBlock();
					tauthor.Text = ((Api.Me == null) || string.IsNullOrEmpty(Api.Me.username)) ? "我" : Api.Me.username;
					tauthor.FontSize = 17.0;
					tauthor.Foreground = Theme.Accent;
					tcol.Children.Add(tauthor);
					TextBlock ttext = new TextBlock();
					ttext.Text = body;
					ttext.FontSize = 23.0;
					ttext.Foreground = Theme.Text;
					ttext.TextWrapping = TextWrapping.Wrap;
					ttext.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
					tcol.Children.Add(ttext);
					TextBlock tmeta = new TextBlock();
					tmeta.Text = "刚刚   ·   ★ 0   ·   0 条评论   ·   发送中…";
					tmeta.FontSize = 16.0;
					tmeta.Foreground = Theme.Dim;
					tmeta.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
					tcol.Children.Add(tmeta);
					tempRow.Child = tcol;

					((Panel)_feedBody).Children.Insert(
						Math.Min(1, ((Panel)_feedBody).Children.Count), tempRow);
					box.Text = "";
					composer.Visibility = Visibility.Collapsed;

					// 网关里创建动态是 action=post（post_create），posts 是列表接口
					Api.ActionPost("post", new Dictionary<string, object> { { "text", body } }, delegate(string okBody)
					{
						UwpCompat.UiPost(delegate
						{
							tmeta.Text = "刚刚   ·   ★ 0   ·   0 条评论   ·   已发布";
							ReloadFeed();
						});
					}, delegate(string e2)
					{
						UwpCompat.UiPost(delegate
						{
							try { ((Panel)_feedBody).Children.Remove(tempRow); } catch { }
							cerr.Text = "发布失败：" + e2;
						});
						Api.Diag("post 失败回滚: " + e2);
					});
				};
				if (list.Count == 0)
				{
					UIElementCollection children2 = ((Panel)_feedBody).Children;
					val4 = new TextBlock();
					val4.Text = "还没有动态";
					val4.FontSize = 20.0;
					val4.Foreground = Theme.Dim;
					((FrameworkElement)val4).Margin = new Thickness(12.0, 16.0, 12.0, 0.0);
					children2.Add((UIElement)(object)val4);
					return;
				}
				foreach (Post item2 in list)
				{
					StackPanel val7 = new StackPanel();
					((FrameworkElement)val7).Margin = new Thickness(12.0, 12.0, 12.0, 12.0);
					StackPanel val8 = val7;
					UIElementCollection children3 = ((Panel)val8).Children;
					val4 = new TextBlock();
					val4.Text = ((!(item2.author == "")) ? item2.author : "匿名");
					val4.FontSize = 17.0;
					val4.Foreground = Theme.Accent;
					children3.Add((UIElement)(object)val4);
					UIElementCollection children4 = ((Panel)val8).Children;
					val4 = new TextBlock();
					val4.Text = item2.text;
					val4.FontSize = 23.0;
					val4.Foreground = Theme.Text;
					val4.TextWrapping = (TextWrapping)2;
					((FrameworkElement)val4).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
					children4.Add((UIElement)(object)val4);
					UIElementCollection children5 = ((Panel)val8).Children;
					val4 = new TextBlock();
					val4.Text = ShortTime(item2.created_at) + "   ·   ★ " + item2.likes + "   ·   " + item2.comments + " 条评论";
					val4.FontSize = 16.0;
					val4.Foreground = Theme.Dim;
					((FrameworkElement)val4).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
					children5.Add((UIElement)(object)val4);
					Post pp = item2;

					// ---- 乐观更新（前端先动，后端后动）----
					// 之前是：点「赞」-> 等服务器返回 -> ReloadFeed() 整页重拉，
					// 所以点了之后要等一下才有反应。
					// 现在：先立刻改本地状态和 UI，再发请求；失败则回滚。
					TextBlock metaTb = val4;
					Button likeBtn = null;
					Action<bool> applyLike = delegate(bool likedNow)
					{
						if (likeBtn != null)
						{
							likeBtn.Content = likedNow ? "已赞" : "赞";
							((Control)likeBtn).Foreground = likedNow ? Theme.Accent : Theme.Dim;
						}
						metaTb.Text = ShortTime(pp.created_at) + "   ·   ★ " + pp.likes +
							"   ·   " + pp.comments + " 条评论";
					};
					likeBtn = Ui.Ghost(pp.liked ? "已赞" : "赞", delegate
					{
						bool next = !pp.liked;
						int oldLikes = pp.likes;
						bool oldLiked = pp.liked;

						// 1) 先改本地数据与界面
						pp.liked = next;
						pp.likes = oldLikes + (next ? 1 : -1);
						applyLike(next);

						// 2) 再发请求；失败回滚
						Api.ActionPost("like", new Dictionary<string, object> { { "post_id", pp.post_id } }, delegate(string body)
						{
							try
							{
								Dictionary<string, object> d = Json.ParseObject(body);
								if (Json.Str(d, "error") != "")
								{
									throw new Exception(Json.Str(d, "error"));
								}
								// 服务端给了权威计数就对齐一下
								int svLikes = Json.Int(d, "likes");
								bool svLiked = Json.Str(d, "liked") == "true" || Json.Str(d, "liked") == "True";
								UwpCompat.UiPost(delegate
								{
									pp.likes = svLikes;
									pp.liked = svLiked;
									applyLike(svLiked);
								});
							}
							catch
							{
								UwpCompat.UiPost(delegate
								{
									pp.likes = oldLikes;
									pp.liked = oldLiked;
									applyLike(oldLiked);
								});
							}
						}, delegate(string e2)
						{
							UwpCompat.UiPost(delegate
							{
								pp.likes = oldLikes;
								pp.liked = oldLiked;
								applyLike(oldLiked);
							});
							Api.Diag("like 失败回滚: " + e2);
						});
					});
					((Control)likeBtn).Foreground = pp.liked ? Theme.Accent : Theme.Dim;
					((Panel)val8).Children.Add((UIElement)(object)likeBtn);
					((Panel)_feedBody).Children.Add((UIElement)(object)val8);
				}
			});
		};
		Api.Action("posts", delegate(string body)
		{
			Cache.Put("posts", body);
			handleFeed(body);
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_feedStatus.Text = "载入失败：" + err;
			});
		});
		// 缓存优先：命中就先渲染一帧，再让上面的网络结果覆盖
		if (Cache.Has("posts"))
		{
			handleFeed(Cache.Get("posts"));
		}
	}

	private void ShowCompose()
	{
		// 【重做】原来用裸 Popup 装内容，有两个硬伤：
		//   1) Popup 不在 480x853 设计画布内，坐标是"有效像素"(360x640)。
		//      按设计单位写的 440 宽直接超出 360 的屏幕，卡片下半截和按钮全在屏幕外。
		//   2) 唯一能关掉的"取消"按钮正好在屏幕外，所以怎么点都关不掉，
		//      而且 Popup 挂在整个应用之上，切页面也不会消失。
		// 现在：按真实屏幕尺寸布局 + 点遮罩关闭 + 导航时自动关闭。
		double sw = 360.0;
		double sh = 640.0;
		try
		{
			if (Window.Current != null && Window.Current.Bounds.Width > 0.0)
			{
				sw = Window.Current.Bounds.Width;
				sh = Window.Current.Bounds.Height;
			}
		}
		catch
		{
		}

		Grid shade = new Grid();
		shade.Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0));

		Border card = new Border();
		card.Background = Theme.Card;
		card.CornerRadius = new CornerRadius(10.0);
		card.Padding = new Thickness(20.0, 18.0, 20.0, 18.0);
		card.Width = sw - 32.0;
		card.HorizontalAlignment = HorizontalAlignment.Center;
		card.VerticalAlignment = VerticalAlignment.Center;

		StackPanel body = new StackPanel();

		TextBlock title = new TextBlock();
		title.Text = "发条动态";
		title.FontSize = 22.0;
		title.Foreground = Theme.Text;
		title.Margin = new Thickness(0.0, 0.0, 0.0, 14.0);
		body.Children.Add(title);

		TextBox input = new TextBox();
		input.FontSize = 16.0;
		input.AcceptsReturn = true;
		input.TextWrapping = TextWrapping.Wrap;
		input.Height = Math.Min(150.0, sh * 0.28);
		input.CornerRadius = new CornerRadius(4.0);
		input.Background = Theme.Bg;
		input.Foreground = Theme.Text;
		input.BorderThickness = new Thickness(1.0);
		input.BorderBrush = Theme.Dim;
		input.Padding = new Thickness(8.0, 6.0, 8.0, 6.0);
		body.Children.Add(input);

		TextBlock err = new TextBlock();
		err.FontSize = 13.0;
		err.Foreground = Theme.Danger;
		err.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		body.Children.Add(err);

		StackPanel row = new StackPanel();
		row.Orientation = Orientation.Horizontal;
		row.HorizontalAlignment = HorizontalAlignment.Right;
		row.Margin = new Thickness(0.0, 16.0, 0.0, 0.0);

		Popup popup = new Popup();
		popup.Child = shade;

		Button cancel = new Button();
		cancel.Content = "取消";
		cancel.Height = 42.0;
		cancel.FontSize = 15.0;
		cancel.Background = Theme.Transparent;
		cancel.Foreground = Theme.Text;
		cancel.BorderThickness = new Thickness(0.0);
		cancel.Padding = new Thickness(16.0, 0.0, 16.0, 0.0);
		cancel.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		cancel.Click += delegate
		{
			popup.IsOpen = false;
		};
		row.Children.Add(cancel);

		Button submit = new Button();
		submit.Content = "发布";
		submit.Height = 42.0;
		submit.FontSize = 15.0;
		submit.Background = Theme.Accent;
		submit.Foreground = Theme.Text;
		submit.BorderThickness = new Thickness(0.0);
		submit.Padding = new Thickness(20.0, 0.0, 20.0, 0.0);
		row.Children.Add(submit);

		body.Children.Add(row);
		card.Child = body;
		shade.Children.Add(card);

		// 点遮罩空白处也能关掉（否则只能靠"取消"）
		shade.Tapped += delegate(object ts, TappedRoutedEventArgs te)
		{
			popup.IsOpen = false;
		};

		submit.Click += delegate
		{
			string text = input.Text.Trim();
			if (text.Length == 0)
			{
				err.Text = "说点什么再发";
				return;
			}
			// 网关里创建动态是 action=post（post_create），posts 是列表接口
			Api.ActionPost("post", new Dictionary<string, object> { { "text", text } }, delegate
			{
				UwpCompat.UiPost(delegate
				{
					popup.IsOpen = false;
					ReloadFeed();
				});
			}, delegate(string e2)
			{
				UwpCompat.UiPost(delegate
				{
					err.Text = "发布失败：" + e2;
				});
			});
		};

		Ui.TrackPopup(popup);
		popup.IsOpen = true;
	}

	private void ReloadMe()
	{
		_meStatus.Text = "";
		HUser me = Api.Me;
		UwpCompat.UiPost(delegate
		{
			//IL_0025: Unknown result type (might be due to invalid IL or missing references)
			//IL_002b: Expected O, but got Unknown
			//IL_00aa: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d1: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d7: Expected O, but got Unknown
			//IL_015c: Unknown result type (might be due to invalid IL or missing references)
			//IL_016c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0172: Expected O, but got Unknown
			//IL_01bb: Unknown result type (might be due to invalid IL or missing references)
			//IL_01f1: Unknown result type (might be due to invalid IL or missing references)
			//IL_0220: Unknown result type (might be due to invalid IL or missing references)
			//IL_023b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0245: Expected O, but got Unknown
			Ui.ClearKeep(_meBody, _meStatus);
			UIElementCollection children = ((Panel)_meBody).Children;
			TextBlock val = new TextBlock();
			val.Text = ((me == null || !(me.username != "")) ? "我" : me.username);
			val.FontSize = 53.0;
			val.Foreground = Theme.Text;
			((FrameworkElement)val).Margin = new Thickness(12.0, 8.0, 12.0, 0.0);
			val.TextWrapping = (TextWrapping)2;
			children.Add((UIElement)(object)val);
			UIElementCollection children2 = ((Panel)_meBody).Children;
			val = new TextBlock();
			val.Text = ((me == null || me.id <= 0) ? "" : ("#" + me.id));
			val.FontSize = 17.0;
			val.Foreground = Theme.Dim;
			((FrameworkElement)val).Margin = new Thickness(12.0, 2.0, 12.0, 0.0);
			children2.Add((UIElement)(object)val);
			Button val2 = new Button();
			((ContentControl)val2).Content = "个人资料";
			((FrameworkElement)val2).Height = 60.0;
			((Control)val2).FontSize = 23.0;
			((Control)val2).Background = Theme.Accent;
			((Control)val2).Foreground = Theme.Text;
			((Control)val2).BorderThickness = new Thickness(0.0);
			((FrameworkElement)val2).HorizontalAlignment = (HorizontalAlignment)0;
			((Control)val2).Padding = new Thickness(28.0, 0.0, 28.0, 0.0);
			((FrameworkElement)val2).Margin = new Thickness(12.0, 20.0, 12.0, 0.0);
			Button val3 = val2;
			((ButtonBase)val3).Click += (RoutedEventHandler)delegate
			{
				Nav.To((Page)(object)new MePage());
			};
			((Panel)_meBody).Children.Add((UIElement)(object)val3);
			((Panel)_meBody).Children.Add((UIElement)(object)Ui.Ghost("设置", delegate
			{
				Nav.To((Page)(object)new SettingsPage());
			}));
			((Panel)_meBody).Children.Add((UIElement)(object)Ui.Ghost("检查更新", delegate
			{
				CheckUpdate(manual: true);
			}));
			// 第二步入口：XAP 已经下到「下载」文件夹后，这里唤起 ImMobile 安装
			((Panel)_meBody).Children.Add((UIElement)(object)Ui.Ghost("安装已下载的更新", delegate
			{
				NavigatingDone();
			}));
			((Panel)_meBody).Children.Add((UIElement)(object)Ui.Ghost("退出登录", delegate
			{
				Api.ClearCookies();
				Api.Me = null;
				Nav.To((Page)(object)new LoginPage());
			}));
		});
	}

	/// 点「安装已下载的更新」时走这里。
	/// Silverlight 无法直接调 Windows.Management.Deployment（实测 CS0234），
	/// 所以只能把 Downloads 里的 XAP 用 file:/// 交给系统，
	/// 由注册了 .xap 关联的 ImMobile 接管安装。
	private void NavigatingDone()
	{
		UwpCompat.Confirm("安装更新", "将打开「下载」文件夹里的 SChat.xap，由系统接管安装。\n\n" +
			"如果还没下载，请先点「检查更新」。\n" +
			"文件路径：" + Updater.PhoneXapPath, delegate
			{
			Updater.LaunchInstaller();
		});
	}

	private void CheckUpdate(bool manual = false)
	{
		Updater.Check(delegate(Updater.Info info)
		{
			UwpCompat.UiPost(delegate
			{
				//IL_0080: Unknown result type (might be due to invalid IL or missing references)
				//IL_0085: Unknown result type (might be due to invalid IL or missing references)
				//IL_0086: Unknown result type (might be due to invalid IL or missing references)
				//IL_0088: Invalid comparison between Unknown and I4
				//IL_0068: Unknown result type (might be due to invalid IL or missing references)
				//IL_0036: Unknown result type (might be due to invalid IL or missing references)
				if (manual && info != null && info.code == 0)
				{
					UwpCompat.Alert("检查更新", "这一版没有发布 UWP 安装包。");
				}
				else if (!Updater.ShouldPrompt(info))
				{
					if (manual)
					{
						UwpCompat.Alert("检查更新", "已经是最新版本（" + Updater.AppVersionText() + "）。");
					}
				}
				else
				{
					// WP8.1 的 MessageBoxButton 只有 OK / OKCancel 两个值
					// （System.Windows.MessageBoxButton 里没有 YesNoCancel），
					// 所以只能二选一：确定=自动更新，取消=手动下载完整包。
					UwpCompat.Choice("发现新版本", Updater.DescribeChoice(info), delegate
					{
						Updater.OpenAutoUpdate();
					},
					delegate
					{
						Updater.OpenDownload(info);
					});
				}
			});
		}, delegate(string err)
		{
			if (manual)
			{
				UwpCompat.UiPost(delegate
				{
					//IL_0016: Unknown result type (might be due to invalid IL or missing references)
					UwpCompat.Alert("检查更新", "检查失败：" + err);
				});
			}
		});
	}
}
public class ChatPage : Page
{
	public static int CurrentConv;

	public static int CurrentPeer;

	/// 当前会话类型："group" / "single"。⋯ 菜单要靠它区分「群资料」和「个人资料」。
	/// 之前只判断 CurrentPeer>0，而群聊也有 peer_id，于是群聊被当成好友打开个人资料页。
	public static string CurrentKind = "single";

	public static string CurrentTitle = "";

	/// 气泡容器：ListView + ItemsStackPanel（UI 虚拟化，借鉴 Unigram）。
	/// 之前用 StackPanel 全量创建所有气泡 —— 长会话 200 条要几百毫秒。
	/// ListView 只实例化可视区域内的项，滚动时回收复用。
	private readonly ListView _bubbles;

	private readonly ScrollViewer _scroll;

	private readonly TextBox _input;

	private readonly TextBlock _status;

	private readonly DispatcherTimer _timer;

	private int _convId;

	private int _lastRenderedMax;

	private readonly HashSet<long> _recalled;

	/// 上一次渲染的消息内容签名：没变化就不重建，避免轮询时整页闪烁
	private long _lastSig;

	/// 发送中的图片：本地预览 + 状态，失败保留可重试。
	/// 轮询重画后必须把 ui 重新挂回列表末尾，否则 Children.Clear 会连带清掉，
	/// 看起来就是"图根本没发出去"。
	private readonly List<PendingPhoto> _pendingPhotos = new List<PendingPhoto>();

	private class PendingPhoto
	{
		public byte[] data;
		public BitmapImage preview;
		public bool failed;
		public string status = "发送中…";
		public UIElement ui;
		public TextBlock statusText;   // 直接改它，避免整块重建
	}

	/// 用户**实际**停没停在底部。由 ViewChanged 维护，不是渲染那一刻现读 ——
	/// 现读会在"刚 Clear 完 / 视口高度刚变"时读到 0 或过期值，
	/// 于是把明明在底部的人判成"在浏览"，表现为发完消息弹回最上方。
	private bool _atBottom = true;

	/// 置 true 后，下一次渲染无条件贴底（发送、发图、点重试时设）。
	private bool _forceBottom = true;

	/// 已渲染到界面上的消息 id 序列（按渲染顺序）。
	/// 用途：下一次轮询时如果只是"尾部多了几条"，就只追加那几条，
	/// 而不是 Clear() 重建整页 —— 整页重建是闪烁/跳动的结构性来源。
	/// 需要抑制"弹入动画"的条数。
	/// 本地待发气泡在点发送时就已经弹入过了；等服务端确认后换成真气泡时
	/// 再弹一次 = 用户看到的"又蹦出来一下"。所以替换来的那条不再做动画。
	private int _suppressPop;

	/// 「+」底部选项面板（像微信那样从输入栏下方展开，消息区自动让位）
	private Border _plusPanel;

	/// @ 补全候选浮层（像 QQ 那样贴在输入框上方，可滚动）
	private Border _mentionPanel;

	/// 当前正在构建的气泡的引用块（Bubble 内部生成，WrapBubble 挂载）
	private Msg _replyTo;            // 引用回复：目标消息
	private Border _replyBar;        // 输入框上方的引用提示条

	/// 表情面板（输入栏上方弹出，点选插入输入框）
	private Border _emojiPanel;
	private TextBlock _replyText;
	private Grid _pendingQuoteBlock;
	private StackPanel _mentionList;
	/// 可 @ 的人：显示名 + user_id（顺序与 _mentionIds 对应）
	private readonly List<string> _mentionNames = new List<string>();
	private readonly List<int> _mentionIds = new List<int>();

	private readonly List<int> _renderedIds = new List<int>();

	/// 上一次渲染时的撤回集合大小。它变了就必须整页重建（要改旧气泡的文字）。
	private int _renderedRecallCount;

	/// 待发文字消息：先在界面画出来，后端确认后再由 Poll 换成真消息。
	private readonly List<PendingText> _pendingText = new List<PendingText>();

	private class PendingText
	{
		public string text = "";
		public string stamp = "";     // "yyyy-MM-dd HH:mm:ss"，给 ShortTime 用
		public int quote_id;          // 引用的消息 id
		public bool failed;           // 失败时气泡保留并显示"点按重试"
		public UIElement ui;          // 当前挂在列表里的那个元素（重画后要重新挂）

		// 服务端已确认：真实消息到了，但**先不要立刻拆掉本地气泡**。
		// 立刻拆 → 屏幕上会有一帧"消息消失"，随后真消息带弹入动画出现，
		// 看起来就是"发完闪一下又弹出来"。改成等渲染把真消息挂上去后，
		// 在同一个渲染帧里悄悄撤掉本地气泡（PruneDonePending）。
		public bool done;
	}

	public ChatPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_000d: Expected O, but got Unknown
		//IL_0032: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Unknown result type (might be due to invalid IL or missing references)
		//IL_004d: Expected O, but got Unknown
		//IL_007b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Expected O, but got Unknown
		//IL_0087: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Expected O, but got Unknown
		//IL_008e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00aa: Expected O, but got Unknown
		//IL_00b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d1: Expected O, but got Unknown
		//IL_00d2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e9: Expected O, but got Unknown
		//IL_010f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0124: Unknown result type (might be due to invalid IL or missing references)
		//IL_012b: Expected O, but got Unknown
		//IL_012d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0145: Unknown result type (might be due to invalid IL or missing references)
		//IL_014c: Expected O, but got Unknown
		//IL_0158: Unknown result type (might be due to invalid IL or missing references)
		//IL_0170: Unknown result type (might be due to invalid IL or missing references)
		//IL_0177: Expected O, but got Unknown
		//IL_0179: Unknown result type (might be due to invalid IL or missing references)
		//IL_0191: Unknown result type (might be due to invalid IL or missing references)
		//IL_0198: Expected O, but got Unknown
		//IL_019a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Unknown result type (might be due to invalid IL or missing references)
		//IL_0209: Expected O, but got Unknown
		//IL_0344: Unknown result type (might be due to invalid IL or missing references)
		//IL_034b: Expected O, but got Unknown
		//IL_0390: Unknown result type (might be due to invalid IL or missing references)
		//IL_0397: Expected O, but got Unknown
		//IL_03a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_03af: Expected O, but got Unknown
		//IL_03d5: Unknown result type (might be due to invalid IL or missing references)
		//IL_03ea: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f1: Expected O, but got Unknown
		//IL_03f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_040b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0412: Expected O, but got Unknown
		//IL_0414: Unknown result type (might be due to invalid IL or missing references)
		//IL_042c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0433: Expected O, but got Unknown
		//IL_043f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0457: Unknown result type (might be due to invalid IL or missing references)
		//IL_045e: Expected O, but got Unknown
		//IL_0460: Unknown result type (might be due to invalid IL or missing references)
		//IL_0471: Unknown result type (might be due to invalid IL or missing references)
		//IL_0478: Expected O, but got Unknown
		//IL_04d7: Unknown result type (might be due to invalid IL or missing references)
		//IL_04fb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0502: Expected O, but got Unknown
		//IL_0561: Unknown result type (might be due to invalid IL or missing references)
		//IL_0578: Unknown result type (might be due to invalid IL or missing references)
		//IL_0582: Expected O, but got Unknown
		//IL_0598: Unknown result type (might be due to invalid IL or missing references)
		//IL_059f: Expected O, but got Unknown
		//IL_05b6: Unknown result type (might be due to invalid IL or missing references)
		//IL_05f2: Unknown result type (might be due to invalid IL or missing references)
		//IL_0600: Unknown result type (might be due to invalid IL or missing references)
		//IL_0607: Expected O, but got Unknown
		//IL_0608: Unknown result type (might be due to invalid IL or missing references)
		//IL_060f: Expected O, but got Unknown
		//IL_0636: Unknown result type (might be due to invalid IL or missing references)
		//IL_0676: Unknown result type (might be due to invalid IL or missing references)
		//IL_067d: Expected O, but got Unknown
		//IL_06c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_06d3: Expected O, but got Unknown
		//IL_0704: Unknown result type (might be due to invalid IL or missing references)
		//IL_070b: Expected O, but got Unknown
		//IL_076a: Unknown result type (might be due to invalid IL or missing references)
		//IL_079a: Unknown result type (might be due to invalid IL or missing references)
		//IL_07b1: Unknown result type (might be due to invalid IL or missing references)
		//IL_07bb: Expected O, but got Unknown
		//IL_0833: Unknown result type (might be due to invalid IL or missing references)
		//IL_083d: Expected O, but got Unknown
		//IL_0845: Unknown result type (might be due to invalid IL or missing references)
		//IL_084f: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(0.0, 0.0, 0.0, 0.0);
		// 【Unigram 方案】ListView + ItemsStackPanel = UI 虚拟化（气泡容器）
		ListView lview = new ListView();
		lview.Margin = new Thickness(14.0, 0.0, 14.0, 10.0);
		lview.IsTabStop = false;
		((Panel)val).Children.Add((UIElement)(object)lview);
		lview.SelectionMode = ListViewSelectionMode.None;
		lview.IsSwipeEnabled = true;
		// 关闭默认的项间距（气泡自己控制边距）
		ItemsStackPanel isp = new ItemsStackPanel();
		isp.Orientation = Orientation.Vertical;
		isp.AreStickyGroupHeadersEnabled = false;
		lview.ItemsPanel = (ItemsPanelTemplate)Windows.UI.Xaml.Markup.XamlReader.Load(
			"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
			+ "<ItemsStackPanel Orientation='Vertical'/>"
			+ "</ItemsPanelTemplate>");
		// 气泡右对齐/左对齐由每项自身 Margin 控制
		lview.ItemContainerStyle = (Style)Windows.UI.Xaml.Markup.XamlReader.Load(
			"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ListViewItem'>"
			+ "<Setter Property='HorizontalContentAlignment' Value='Stretch'/>"
			+ "<Setter Property='Padding' Value='0'/>"
			+ "<Setter Property='Margin' Value='0'/>"
			+ "<Setter Property='MinHeight' Value='0'/>"
			+ "<Setter Property='MinWidth' Value='0'/>"
			+ "</Style>");
		_bubbles = lview;
		_timer = new DispatcherTimer();
		_recalled = new HashSet<long>();
		ChatPage chatPage = this;
		((Control)this).Background = Theme.Bg;
		_convId = CurrentConv;
		Grid val2 = new Grid();
		RowDefinitionCollection rowDefinitions = val2.RowDefinitions;
		RowDefinition val3 = new RowDefinition();
		val3.Height = GridLength.Auto;
		rowDefinitions.Add(val3);
		RowDefinitionCollection rowDefinitions2 = val2.RowDefinitions;
		val3 = new RowDefinition();
		val3.Height = new GridLength(1.0, (GridUnitType)2);
		rowDefinitions2.Add(val3);
		RowDefinitionCollection rowDefinitions3 = val2.RowDefinitions;
		val3 = new RowDefinition();
		val3.Height = GridLength.Auto;
		rowDefinitions3.Add(val3);
		Grid val4 = new Grid();
		// 顶部 20 被系统状态栏（约 32px）裁掉，返回键完全看不见但点得到；
		// 左右也改对称。用户反馈「聊天上面的字再往下移 10px、返回键不可见」就是这里。
		((FrameworkElement)val4).Margin = new Thickness(12.0, 32.0, 12.0, 6.0);
		Grid val5 = val4;
		ColumnDefinitionCollection columnDefinitions = val5.ColumnDefinitions;
		ColumnDefinition val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions.Add(val6);
		ColumnDefinitionCollection columnDefinitions2 = val5.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val6);
		ColumnDefinitionCollection columnDefinitions3 = val5.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions3.Add(val6);
		ColumnDefinitionCollection columnDefinitions4 = val5.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions4.Add(val6);
		// 聊天页的返回键也走 Ui.BackButton，和其它页面完全一致
		Button val7 = Ui.BackButton(delegate
		{
			Nav.Back();
		});
		Grid.SetColumn((FrameworkElement)(object)val7, 0);
		((Panel)val5).Children.Add((UIElement)(object)val7);
		val = new StackPanel();
		((FrameworkElement)val).VerticalAlignment = (VerticalAlignment)1;
		StackPanel val8 = val;
		((Panel)val8).Children.Add((UIElement)(object)Ui.Label(CurrentTitle, 20.0, Theme.Text));
		_status = Ui.Label("", 12.0, Theme.Dim);
		// 【必须固定高度】_status 在 row0（Auto）里，文字会在 "" / "12 条消息" /
		// "发送中…" / "发送失败：…" 之间变化，每变一次 row0 就长高一行，
		// row1（消息区）就相应缩短 —— 滚动偏移不变但可视底边上移，
		// 表现就是"进对话刷新后弹上去一点 / 发完消息弹上去"。
		// 固定成一行高度后，状态文字怎么变都不再推动布局。
		((FrameworkElement)_status).Height = 18.0;
		((FrameworkElement)_status).VerticalAlignment = VerticalAlignment.Center;
		_status.TextTrimming = TextTrimming.CharacterEllipsis;
		((Panel)val8).Children.Add((UIElement)(object)_status);
		Grid.SetColumn((FrameworkElement)(object)val8, 1);
		((Panel)val5).Children.Add((UIElement)(object)val8);
		Button val9 = Ui.Ghost("⋯", delegate
		{
			// 群聊一律进群资料：群聊也有 peer_id，先判 CurrentPeer 会把群当成好友
			bool isGroupConv = (CurrentKind == "group") || (CurrentPeer <= 0 && chatPage._convId > 0);
			if (isGroupConv && chatPage._convId > 0)
			{
				GroupInfoPage.ConvId = chatPage._convId;
				Nav.To((Page)(object)new GroupInfoPage());
			}
			else if (CurrentPeer > 0)
			{
				ProfilePage.UserId = CurrentPeer;
				ProfilePage.UserName = CurrentTitle;
				Nav.To((Page)(object)new ProfilePage());
			}
		}, 44.0);
		((FrameworkElement)val9).Width = 56.0;
		Grid.SetColumn((FrameworkElement)(object)val9, 3);
		((Panel)val5).Children.Add((UIElement)(object)val9);
		Button val10 = Ui.Ghost("▣", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			UwpCompat.Alert("视频通话", "这个版本（WP8.1）没有视频通话。\nWebRTC 需要运行时支持，WP8.1 的 Silverlight 没有。\n同一个账号在安卓上可以视频通话。");
		}, 44.0);
		((FrameworkElement)val10).Width = 56.0;
		Grid.SetColumn((FrameworkElement)(object)val10, 2);
		((Panel)val5).Children.Add((UIElement)(object)val10);
		Grid.SetRow((FrameworkElement)(object)val5, 0);
		((Panel)val2).Children.Add((UIElement)(object)val5);
		ScrollViewer val11 = new ScrollViewer();
		val11.HorizontalScrollMode = ScrollMode.Disabled;
		val11.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val11.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val11).Content = _bubbles;
		val11.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		((Control)val11).Background = Theme.Bg;
		_scroll = val11;
		// 用 ViewChanged 记录用户真实滚动位置（而不是渲染时现读）
		try
		{
			_scroll.ViewChanged += delegate(object vs, ScrollViewerViewChangedEventArgs ve)
			{
				try
				{
					_atBottom = _scroll.VerticalOffset >= (_scroll.ScrollableHeight - 80.0);
				}
				catch
				{
				}
			};
		}
		catch
		{
		}
		// 内容高度"迟到"时重新贴底。
		// 图片气泡的 Image 在解码完成前是 0 高、解码完才长到 320；
		// 文字换行重排、头像到达同理。只靠"渲染时滚一次"必然漏掉这些，
		// 表现为停一会儿又往上滑。
		try
		{
			((FrameworkElement)_bubbles).SizeChanged += delegate(object bs, SizeChangedEventArgs be)
			{
				try
				{
					if (_atBottom || _forceBottom)
					{
						_scroll.ScrollToVerticalOffset(double.MaxValue);
					}
				}
				catch
				{
				}
			};
		}
		catch
		{
		}
		// 首次渲染完成前先隐藏：否则会先看到「顶部那几帧」，再被滚到底，
		// 视觉上就是从最上面滑到最下面。
		_scroll.Opacity = 0.0;
		Grid.SetRow((FrameworkElement)(object)_scroll, 1);
		((Panel)val2).Children.Add((UIElement)(object)_scroll);
		StackPanel val12 = new StackPanel();
		((Panel)val12).Children.Add((UIElement)(object)Ui.Hairline());
		val4 = new Grid();
		// 底部留 26：W10M 的虚拟导航栏会盖住屏幕最下面一条，
		// 之前写 12，「@」「+」「发送」三个按钮的下半截被系统挡住了。
		((FrameworkElement)val4).Margin = new Thickness(10.0, 8.0, 10.0, 26.0);
		Grid val13 = val4;
		ColumnDefinitionCollection columnDefinitions5 = val13.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions5.Add(val6);
		ColumnDefinitionCollection columnDefinitions6 = val13.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions6.Add(val6);
		ColumnDefinitionCollection columnDefinitions7 = val13.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions7.Add(val6);
		ColumnDefinitionCollection columnDefinitions8 = val13.ColumnDefinitions;
		val6 = new ColumnDefinition();
		val6.Width = GridLength.Auto;
		columnDefinitions8.Add(val6);
		ColumnDefinition colEmoji = new ColumnDefinition();
		colEmoji.Width = GridLength.Auto;
		columnDefinitions8.Add(colEmoji);
		Button val14 = new Button();
		((ContentControl)val14).Content = "@";
		// WP8.1 的 Button 默认 MinWidth=109：只设 Width=52 会被 MinWidth 撑到 109，
		// 列宽不够就把文字裁成半个字符（截图里只剩一个「(」）。必须显式归零。
		((FrameworkElement)val14).MinWidth = 0.0;
		((FrameworkElement)val14).Width = 56.0;
		((FrameworkElement)val14).Height = 64.0;
		((Control)val14).FontSize = 22.0;
		((Control)val14).Background = Theme.Transparent;
		((Control)val14).Foreground = Theme.Accent;
		((Control)val14).BorderThickness = new Thickness(0.0);
		Button val15 = val14;
		// 【根因修复】@ 按钮从来没绑过点击事件——建完控件就完事了，
		// 所以"用不了"（点了没任何反应）。补上：弹出群成员列表供选人。
		// 与「+」同理用 PointerPressed + handled=true（软键盘开着时 Click 会被吞）。
		// @ 按钮：在光标处插入「@」并弹出候选浮层（不是弹菜单）。
		// 之后继续打字会自动过滤候选，选中才插入完整名字——与 QQ 一致。
		((UIElement)val15).AddHandler(UIElement.PointerPressedEvent,
			(PointerEventHandler)delegate
			{
				try
				{
					int caret = chatPage._input.SelectionStart;
					string t = chatPage._input.Text ?? "";
					if (caret < 0 || caret > t.Length) { caret = t.Length; }
					chatPage._input.Text = t.Substring(0, caret) + "@" + t.Substring(caret);
					try { chatPage._input.SelectionStart = caret + 1; } catch { }
					try { chatPage._input.Focus(FocusState.Programmatic); } catch { }
					chatPage.LoadMentionCandidates();
					chatPage.RefreshMentionPanel();
				}
				catch (Exception exAt)
				{
					Api.Err("@ 补全失败: " + exAt.Message);
				}
			}, true);
		Grid.SetColumn((FrameworkElement)(object)val15, 0);
		((Panel)val13).Children.Add((UIElement)(object)val15);
		val14 = new Button();
		((ContentControl)val14).Content = "+";
		((FrameworkElement)val14).MinWidth = 0.0;
		((FrameworkElement)val14).Width = 56.0;
		((FrameworkElement)val14).Height = 64.0;
		((Control)val14).FontSize = 24.0;
		((Control)val14).Background = Theme.Transparent;
		((Control)val14).Foreground = Theme.Accent;
		((Control)val14).BorderThickness = new Thickness(0.0);
		Button val16 = val14;
		// 同「发送」：软键盘开着时第一次点会被当收键盘手势吞掉，改用 PointerPressed
		// 「+」：展开/收起底部选项面板（照片/文件/视频通话/语音），不再直接选图
		((UIElement)val16).AddHandler(UIElement.PointerPressedEvent,
			(PointerEventHandler)delegate
			{
				try
				{
					if (chatPage._mentionPanel != null)
					{
						chatPage._mentionPanel.Visibility = Visibility.Collapsed;
					}
					chatPage._plusPanel.Visibility =
						(chatPage._plusPanel.Visibility == Visibility.Visible)
							? Visibility.Collapsed : Visibility.Visible;
				}
				catch (Exception exPlus)
				{
					Api.Err("+ 面板失败: " + exPlus.Message);
				}
			}, true);
		Grid.SetColumn((FrameworkElement)(object)val16, 1);
		((Panel)val13).Children.Add((UIElement)(object)val16);
		// 表情按钮（笑脸字形）：弹出表情面板
		val14 = new Button();
		((ContentControl)val14).Content = "\uE76E";
		((FrameworkElement)val14).MinWidth = 0.0;
		((FrameworkElement)val14).Width = 56.0;
		((FrameworkElement)val14).Height = 64.0;
		val14.FontFamily = new FontFamily("Segoe MDL2 Assets");
		((Control)val14).FontSize = 22.0;
		((Control)val14).Background = Theme.Transparent;
		((Control)val14).Foreground = Theme.Accent;
		((Control)val14).BorderThickness = new Thickness(0.0);
		Button valEmoji = val14;
		((UIElement)valEmoji).AddHandler(UIElement.PointerPressedEvent,
			(PointerEventHandler)delegate
			{
				try
				{
					if (chatPage._mentionPanel != null)
					{
						chatPage._mentionPanel.Visibility = Visibility.Collapsed;
					}
					if (chatPage._plusPanel != null) { chatPage._plusPanel.Visibility = Visibility.Collapsed; }
					chatPage._emojiPanel.Visibility =
						(chatPage._emojiPanel.Visibility == Visibility.Visible)
							? Visibility.Collapsed : Visibility.Visible;
				}
				catch (Exception exE)
				{
					Api.Err("表情面板失败: " + exE.Message);
				}
			}, true);
		Grid.SetColumn((FrameworkElement)(object)valEmoji, 1);
		((Panel)val13).Children.Add((UIElement)(object)valEmoji);
		Border val17 = new Border();
		val17.BorderBrush = Theme.Dim;
		val17.BorderThickness = new Thickness(2.0);
		val17.Background = Theme.Bg;
		val17.Padding = new Thickness(18.0, 14.0, 18.0, 14.0);
		Border val18 = val17;
		Grid val19 = new Grid();
		TextBox val20 = new TextBox();
		((Control)val20).FontSize = 25.0;
		((Control)val20).Background = Theme.Transparent;
		((Control)val20).BorderThickness = new Thickness(0.0);
		((Control)val20).Foreground = Theme.Text;
		// 【输入框自适应高度】原来是 Height=44 且 AcceptsReturn=false，
		// 多行文字会直接溢出框外。改成多行 + MinHeight/MaxHeight：
		// 一行时是 44，随内容长高，到 132（约 4 行）后内部滚动。
		// 回车仍然发送（KeyDown 里拦掉并 DoSend），所以不会插入换行。
		((FrameworkElement)val20).MinHeight = 44.0;
		((FrameworkElement)val20).MaxHeight = 132.0;
		((FrameworkElement)val20).VerticalAlignment = VerticalAlignment.Bottom;
		val20.TextWrapping = TextWrapping.Wrap;
		_input = val20;
		_input.AcceptsReturn = true;
		_input.KeyDown += delegate(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == Windows.System.VirtualKey.Enter)
			{
				e.Handled = true;
				// 系统软键盘的回车键（ImeAction.Done/Send）在这里落到 Enter
				chatPage.DoSend();
			}
		};
		((Panel)val19).Children.Add((UIElement)(object)_input);
		TextBlock val21 = new TextBlock();
		val21.Text = "输入消息";
		val21.FontSize = 25.0;
		val21.Foreground = Theme.Dim;
		((FrameworkElement)val21).VerticalAlignment = (VerticalAlignment)1;
		((UIElement)val21).IsHitTestVisible = false;
		TextBlock ph = val21;
		_input.TextChanged += (TextChangedEventHandler)delegate
		{
			// 同 MField.Sync 的错：(!IsNullOrEmpty) 时反而显示占位符，
			// 表现就是「打字时提示文字一直压在上面不消失」。
			((UIElement)ph).Visibility = string.IsNullOrEmpty(chatPage._input.Text) ? Visibility.Visible : Visibility.Collapsed;
			// 输入框是多行自适应的：发完消息清空后它会从 4 行缩回 1 行，
			// 消息区可视高度一下变大，滚动位置不跟着变就会看起来"往上滑了一点"。
			chatPage.ScrollToBottomSoon();
			// @ 补全：边打字边过滤候选
			try { chatPage.RefreshMentionPanel(); } catch { }
		};
		((Panel)val19).Children.Add((UIElement)(object)ph);
		val18.Child = (UIElement)(object)val19;
		Grid.SetColumn((FrameworkElement)(object)val18, 2);
		((Panel)val13).Children.Add((UIElement)(object)val18);
		val14 = new Button();
		((ContentControl)val14).Content = "发送";
		((FrameworkElement)val14).Height = 64.0;
		// 104 的固定 MinWidth 把「@」「+」和输入框全挤扁了，右侧被裁。
		// 收到 84 并归零 MinWidth，「发送」两个字（23 号）仍然放得下。
		((FrameworkElement)val14).MinWidth = 0.0;
		((FrameworkElement)val14).Width = 84.0;
		((Control)val14).FontSize = 23.0;
		((Control)val14).Background = Theme.Accent;
		((Control)val14).Foreground = Theme.Text;
		((Control)val14).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val14).Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		Button val22 = val14;
		// 输入法（软键盘）开着时，第一次点「发送」会被键盘当成"收起键盘"
		// 的手势吃掉，Click 不触发 —— 必须退出输入法才能再点。
		// 用 PointerPressed 直接抢在键盘处理之前发送，就不会被吞了。
		// Button 的类处理器会把 PointerPressed 标记为已处理，
		// 普通 += 订阅根本收不到 —— 所以直接发事件路径也点不动了。
		// 必须用 AddHandler(..., handledEventsToo: true)。
		// 发送后 _input.Text 已清空，随后的 Click 再触发 DoSend 会因空文本直接返回，不会重复发。
		((UIElement)val22).AddHandler(UIElement.PointerPressedEvent,
			(PointerEventHandler)delegate
			{
				chatPage.DoSend();
			}, true);
		Grid.SetColumn((FrameworkElement)(object)val22, 4);
		((Panel)val13).Children.Add((UIElement)(object)val22);
		((Panel)val12).Children.Add((UIElement)(object)val13);

		// ---- 「+」底部选项面板 ----
		// WP 设计规范：圆形图标按钮 + 下方文字标签，四等分居中。
		// 之前用 Border 圆角矩形、没有图标、也没均分 —— 完全不是 WP 的样子。
		Border ppanel = new Border();
		// 【不要给面板加背景/边框】用户报的"蓝框外面还包着一层圆角矩形"就是这个：
		// Theme.Card 底色 + Border 默认样式叠出第二层框。
		// WP 规范：面板背景直接用页面底色（透明），只有圆形图标本身带底色。
		ppanel.Background = Theme.Transparent;
		ppanel.Padding = new Thickness(0.0, 18.0, 0.0, 18.0);
		ppanel.Visibility = Visibility.Collapsed;
		Grid pg = new Grid();
		for (int ci = 0; ci < 4; ci++)
		{
			ColumnDefinition cd = new ColumnDefinition();
			cd.Width = new GridLength(1.0, GridUnitType.Star);
			pg.ColumnDefinitions.Add(cd);
		}
		ppanel.Child = (UIElement)(object)pg;
		_plusPanel = ppanel;
		int _optCol = 0;
		Action<string, string, Action> addOpt = delegate(string glyph, string label, Action act)
		{
			// 每个选项：竖直居中，圆图标在上、文字在下
			StackPanel cell = new StackPanel();
			((FrameworkElement)cell).HorizontalAlignment = HorizontalAlignment.Center;
			((FrameworkElement)cell).VerticalAlignment = VerticalAlignment.Center;
			Border circle = new Border();
			((FrameworkElement)circle).Width = 58.0;
			((FrameworkElement)circle).Height = 58.0;
			circle.CornerRadius = new CornerRadius(29.0);   // 正圆
			circle.Background = Theme.Bubble;
			((FrameworkElement)circle).HorizontalAlignment = HorizontalAlignment.Center;
			TextBlock ico = new TextBlock();
			ico.Text = glyph;
			ico.FontFamily = new FontFamily("Segoe MDL2 Assets");
			ico.FontSize = 26.0;
			ico.Foreground = Theme.Text;
			ico.HorizontalAlignment = HorizontalAlignment.Center;
			ico.VerticalAlignment = VerticalAlignment.Center;
			ico.TextAlignment = TextAlignment.Center;
			circle.Child = (UIElement)(object)ico;
			((Panel)cell).Children.Add((UIElement)(object)circle);
			TextBlock tx = new TextBlock();
			tx.Text = label;
			tx.FontSize = 13.0;
			tx.Foreground = Theme.Dim;
			tx.HorizontalAlignment = HorizontalAlignment.Center;
			tx.TextAlignment = TextAlignment.Center;
			((FrameworkElement)tx).Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			((Panel)cell).Children.Add((UIElement)(object)tx);
			((UIElement)cell).AddHandler(UIElement.PointerPressedEvent,
				(PointerEventHandler)delegate
				{
					_plusPanel.Visibility = Visibility.Collapsed;
					if (act != null) { act(); }
				}, true);
			Grid.SetColumn((FrameworkElement)(object)cell, _optCol % 4);
			((Panel)pg).Children.Add((UIElement)(object)cell);
			_optCol++;
		};
		addOpt("\uE722", "照片", delegate { PickPhoto(); });                    // Photo
		addOpt("\uE8A5", "文件", delegate { PickFile(); });                     // Document
		addOpt("\uE714", "视频通话", delegate
		{
			UwpCompat.Alert("视频通话", "这个版本（WP8.1）没有视频通话。\nWebRTC 需要运行时支持，WP8.1 的 Silverlight 没有。\n同一个账号在安卓上可以视频通话。");
		});                                                                      // Video
		addOpt("\uE720", "语音", delegate { UwpCompat.Alert("语音消息", "这个版本还不支持录音，请用安卓端发送。"); });  // Microphone
		addOpt("\uE8B6", "视频", delegate { PickVideo(); });  // Video file
		((Panel)val12).Children.Add((UIElement)(object)ppanel);

		Grid.SetRow((FrameworkElement)(object)val12, 2);
		((Panel)val2).Children.Add((UIElement)(object)val12);

		// ---- @ 补全浮层 ----
		// 贴在消息区底部（第 1 行），浮在输入栏上方，不占布局、不推动任何东西。
		Border mpanel = new Border();
		mpanel.Background = Theme.Card;
		mpanel.CornerRadius = new CornerRadius(8.0);
		mpanel.BorderBrush = Theme.Dim;
		mpanel.BorderThickness = new Thickness(1.0);
		mpanel.Padding = new Thickness(0.0, 6.0, 0.0, 6.0);
		mpanel.Margin = new Thickness(70.0, 0.0, 12.0, 4.0);
		mpanel.HorizontalAlignment = HorizontalAlignment.Stretch;
		mpanel.VerticalAlignment = VerticalAlignment.Bottom;
		mpanel.Visibility = Visibility.Collapsed;
		ScrollViewer mscroll = new ScrollViewer();
		mscroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		mscroll.HorizontalScrollMode = ScrollMode.Disabled;
		mscroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		// 固定高度上限：候选多时内部滚动（用户要求"这个框是有大小的，可以滑动"）
		((FrameworkElement)mscroll).MaxHeight = 232.0;
		StackPanel mlist = new StackPanel();
		((ContentControl)mscroll).Content = mlist;
		mpanel.Child = (UIElement)(object)mscroll;
		_mentionPanel = mpanel;
		_mentionList = mlist;
		Grid.SetRow((FrameworkElement)(object)mpanel, 1);
		((Panel)val2).Children.Add((UIElement)(object)mpanel);

		// ---- 表情面板（输入栏上方弹出，借鉴 QQ/Telegram 的表情选择）----
		Border epanel = new Border();
		epanel.Background = Theme.Card;
		epanel.Padding = new Thickness(8.0);
		epanel.Visibility = Visibility.Collapsed;
		ScrollViewer escroll = new ScrollViewer();
		escroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		escroll.HorizontalScrollMode = ScrollMode.Disabled;
		escroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		((FrameworkElement)escroll).MaxHeight = 200.0;
		// 【别用裸 WrapGrid】WrapGrid 只能当 ItemsPanel；直接塞进 ScrollViewer 会在
		// ContentControl.put_Content 抛 "Value does not fall within the expected range"，
		// 而且是在 ChatPage 构造函数里炸 → 点任何会话都进不去（9.9.1/9.9.2 真机堆栈）。
		// 正确宿主是 ItemsControl + XamlReader 建 ItemsWrapGrid 模板。
		ItemsControl egrid = new ItemsControl();
		egrid.ItemsPanel = (ItemsPanelTemplate)Windows.UI.Xaml.Markup.XamlReader.Load(
			"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
			+ "<ItemsWrapGrid Orientation='Horizontal' ItemWidth='48' ItemHeight='48'/>"
			+ "</ItemsPanelTemplate>");
		((ContentControl)escroll).Content = (UIElement)(object)egrid;
		epanel.Child = (UIElement)(object)escroll;
		_emojiPanel = epanel;
		Grid.SetRow((FrameworkElement)(object)epanel, 1);
		epanel.VerticalAlignment = VerticalAlignment.Bottom;
		((Panel)val2).Children.Add((UIElement)(object)epanel);

		string[] emojis = new string[]
		{
			"😀","😄","😁","🤣","😂","🙂","😊","😍",
			"😘","😜","🤪","🤔","🤨","😐","😴","😪",
			"😷","🤒","🤕","🥵","🥶","😵","🤯","🤠",
			"😎","🤓","🥳","😭","😢","😤","😠","😡",
			"🤬","😈","💀","💩","🤡","👻","👽","🤖",
			"👍","👎","👌","✌️","🙏","💪","👏","🤝",
			"❤️","💔","💯","🔥","🎉","🎂","🎁","🌹"
		};
		foreach (string e in emojis)
		{
			Button eb = new Button();
			((ContentControl)eb).Content = e;
			((FrameworkElement)eb).MinWidth = 0.0;
			eb.FontSize = 26.0;
			eb.Background = Theme.Transparent;
			eb.BorderThickness = new Thickness(0.0);
			eb.Padding = new Thickness(0.0);
			string em = e;
			eb.Click += delegate
			{
				try
				{
					int caret = _input.SelectionStart;
					string t = _input.Text ?? "";
					if (caret < 0 || caret > t.Length) { caret = t.Length; }
					_input.Text = t.Substring(0, caret) + em + t.Substring(caret);
					try { _input.SelectionStart = caret + em.Length; } catch { }
					try { _input.Focus(FocusState.Programmatic); } catch { }
				}
				catch { }
			};
			egrid.Items.Add(eb);
		}

		// ---- 引用回复提示条（输入栏上方，X 关闭）----
		Border rbar = new Border();
		rbar.Background = Theme.Card;
		rbar.BorderBrush = Theme.Dim;
		rbar.BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0);
		rbar.Padding = new Thickness(12.0, 8.0, 12.0, 8.0);
		rbar.Visibility = Visibility.Collapsed;
		Grid rgrid = new Grid();
		rgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		rgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		TextBlock rtx = new TextBlock();
		rtx.FontSize = 15.0;
		rtx.Foreground = Theme.Text;
		rtx.TextTrimming = (TextTrimming)2;
		rgrid.Children.Add((UIElement)(object)rtx);
		Grid.SetColumn((FrameworkElement)(object)rtx, 0);
		_replyText = rtx;
		Button rxb = new Button();
		rxb.Content = "\uE711";
		rxb.FontFamily = new FontFamily("Segoe MDL2 Assets");
		rxb.FontSize = 14.0;
		((FrameworkElement)rxb).Width = 36.0;
		((FrameworkElement)rxb).Height = 36.0;
		rxb.Background = Theme.Transparent;
		rxb.Foreground = Theme.Dim;
		rxb.BorderThickness = new Thickness(0.0);
		rxb.Padding = new Thickness(0.0);
		rxb.Click += delegate
		{
			_replyTo = null;
			rbar.Visibility = Visibility.Collapsed;
		};
		rgrid.Children.Add((UIElement)(object)rxb);
		Grid.SetColumn((FrameworkElement)(object)rxb, 1);
		rbar.Child = (UIElement)(object)rgrid;
		_replyBar = rbar;
		Grid.SetRow((FrameworkElement)(object)rbar, 1);
		rbar.VerticalAlignment = VerticalAlignment.Bottom;
		((Panel)val2).Children.Add((UIElement)(object)rbar);
		// 点页面空白处收起 @ 浮层与 + 面板（用户要求：点上方空余区域可以退出）
		((UIElement)val2).Tapped += delegate(object tS, TappedRoutedEventArgs tE)
		{
			try
			{
				if (chatPage._mentionPanel != null) { chatPage._mentionPanel.Visibility = Visibility.Collapsed; }
				if (chatPage._plusPanel != null) { chatPage._plusPanel.Visibility = Visibility.Collapsed; }
				if (chatPage._emojiPanel != null) { chatPage._emojiPanel.Visibility = Visibility.Collapsed; }
			}
			catch { }
		};
		((UserControl)this).Content = (UIElement)(object)val2;
		_timer.Interval = TimeSpan.FromSeconds(5.0);
		_timer.Tick += delegate(object tickS, object tickE)
		{
			chatPage.Poll();
		};
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			Notify.OpenConv = chatPage._convId;
			if (chatPage._convId <= 0 && CurrentPeer > 0)
			{
				chatPage.StartDirect(CurrentPeer);
			}
			else
			{
				chatPage.Poll();
				chatPage._timer.Start();
			}
		};
		((FrameworkElement)this).Unloaded += (RoutedEventHandler)delegate
		{
			try { chatPage._timer.Stop(); } catch { }
			try { if (chatPage._sendPollTimer != null) { chatPage._sendPollTimer.Stop(); } } catch { }
			// 释放闸门：页面销毁时若还有在飞的请求，不清零会导致新页面永远发不出 sync
			ChatPage._syncInFlight = false;
			Notify.OpenConv = 0;
		};
	}

	private void StartDirect(int userId)
	{
		_status.Text = "正在打开会话…";
		Api.ActionPost("start", new Dictionary<string, object> { { "user_id", userId } }, delegate(string body)
		{
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				int id = Json.Int(d, "conv_id");
				if (id == 0)
				{
					id = Json.Int(d, "id");
				}
				UwpCompat.UiPost(delegate
				{
					if (id > 0)
					{
						_convId = id;
						CurrentConv = id;
						Notify.OpenConv = id;
						_status.Text = "";
						Poll();
						_timer.Start();
					}
					else
					{
						_status.Text = "打不开这个会话";
					}
				});
			}
			catch
			{
			}
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_status.Text = "打开失败：" + err;
			});
		});
	}

	/// 全局在飞标记：日志实测同一秒内并发发出 10 个 sync（每个 84KB），
	/// 服务端被打满 → 响应变慢 → 用户看到"进页面要加载很久"。
	/// 加闸门：同一时刻只允许一个 sync，其余直接跳过。
	private static bool _syncInFlight;

	/// 解析缓存：sync 返回的是**所有会话**的消息（实测 312 条 / 84KB），
	/// 而打开一个会话只需要其中几十条。之前每次都把整包重新解析一遍
	/// （312 次 Msg.FromJson），实测占掉首帧 166ms 里的大头。
	/// 这里按会话分组缓存，body 没变就直接复用。
	private static Dictionary<int, List<Msg>> _parsedByConv = new Dictionary<int, List<Msg>>();
	private static string _lastSyncBody;

	private void Poll()
	{
		if (_convId <= 0)
		{
			return;
		}
		if (_syncInFlight)
		{
			return;
		}
		_syncInFlight = true;
		// 接口说明（实测，2026-12-12）：
		//   网关只有 sync / poll 两个拉消息的 action，**没有 messages**。
		//   sync 是全局同步，不接受 conv 参数；poll 的 conv 参数服务端直接忽略，
		//   返回的是「我这个账号所有会话」的消息（实测一次 43 条，覆盖 conv 9/10/11/13/17）。
		//   所以会话过滤必须在客户端自己做，否则聊天页会把别的会话的消息全画进来。
		Action<string> handleSync = delegate(string body)
		{
			List<Msg> list;
			if (ReferenceEquals(body, _lastSyncBody) && _parsedByConv.ContainsKey(_convId))
			{
				// 同一份 payload 已解析过：直接取本会话那一段，零解析开销
				list = _parsedByConv[_convId];
			}
			else
			{
				list = new List<Msg>();
				try
				{
					Dictionary<int, List<Msg>> grouped = new Dictionary<int, List<Msg>>();
					Dictionary<string, object> d = Json.ParseObject(body);
					List<object> list2 = Json.Arr(d, "messages");
					foreach (object item in list2)
					{
						if (item is Dictionary<string, object> d2)
						{
							Msg msg = Msg.FromJson(d2);
							List<Msg> bucket;
							if (!grouped.TryGetValue(msg.conv_id, out bucket))
							{
								bucket = new List<Msg>();
								grouped[msg.conv_id] = bucket;
							}
							bucket.Add(msg);
						}
					}
					_parsedByConv = grouped;
					_lastSyncBody = body;
					List<Msg> mine;
					list = grouped.TryGetValue(_convId, out mine) ? mine : new List<Msg>();
				}
				catch
				{
				}
			}
			UwpCompat.UiPost(delegate
			{
				int lastRenderedMax = _lastRenderedMax;

				// 【闪烁】每次轮询都 Clear + 重建整页气泡，视觉上就是闪一下；
				// 下面又无条件 ScrollToVerticalOffset(MaxValue)，会把人拉回最底部。
				// 先算内容签名，没变化就什么都不做。
				long sig = 17L;
				for (int i = 0; i < list.Count; i++)
				{
					// 把已撤回状态也放进签名：撤回列表变化时要重画
					sig = sig * 31 + list[i].msg_id;
					if (_recalled.Contains(list[i].msg_id))
					{
						sig += 7919L;
					}
				}
				sig = sig * 31 + list.Count;
				sig = sig * 31 + _recalled.Count;
				// 待发文字 / 挂起图片也要进签名：它们变化时同样需要重画
				sig = sig * 31 + _pendingText.Count;
				sig = sig * 31 + _pendingPhotos.Count;
				for (int i = 0; i < _pendingText.Count; i++)
				{
					sig = sig * 31 + (_pendingText[i].failed ? 97531L : 13579L);
				}
				for (int i = 0; i < _pendingPhotos.Count; i++)
				{
					sig = sig * 31 + (_pendingPhotos[i].failed ? 97531L : 13579L);
				}
				if (sig == _lastSig && _bubbles.Items.Count > 0)
				{
					return;
				}
				_lastSig = sig;

				// ===== 增量快路径 =====
				// 绝大多数轮询都是"尾部多了 0~2 条消息"，只需要追加气泡。
				// 过去一律 Children.Clear() + 全量重建：图片要重新解码、文字要重新排版，
				// 高度会先塌后涨，滚动位置跟着乱跳。这条路径把它彻底绕开。
				// 触发条件严格：非首次、只在尾部追加、前缀完全一致、撤回集合没变。
				if (lastRenderedMax > 0
					&& _renderedIds.Count > 0
					&& list.Count > _renderedIds.Count
					&& _recalled.Count == _renderedRecallCount
					&& PrefixUnchanged(list, _renderedIds))
				{
					for (int i = _renderedIds.Count; i < list.Count; i++)
					{
						Msg nm = list[i];
						// 增量路径同样插时间分隔（对比上一条已渲染消息的时间）
						string prevT = (i > 0) ? list[i - 1].created_at : "";
						if (NeedTimeSeparator(prevT, nm.created_at, 5))
						{
							_bubbles.Items.Add(TimeSeparator(nm.created_at));
						}
						UIElement nv = Bubble(nm);
						_bubbles.Items.Add(nv);
						// 这条若是"刚发出去那条"的落地版，就不要再弹一次
						if (_suppressPop > 0)
						{
							_suppressPop--;
						}
						else
						{
							Ui.PopIn(nv);
						}
						_renderedIds.Add(nm.msg_id);
						if (nm.msg_id > _lastRenderedMax)
						{
							_lastRenderedMax = nm.msg_id;
						}
					}
					_status.Text = list.Count + " 条消息";
					// 真消息已追加，现在撤掉已确认的本地气泡
					PruneDonePending();
					if (_atBottom || _forceBottom)
					{
						try { _scroll.UpdateLayout(); } catch { }
						_scroll.ScrollToVerticalOffset(double.MaxValue);
						_forceBottom = false;
					}
					return;
				}

				// 记下滚动位置：本来在底部就跟着到底，否则原地不动。
				// 注意：**不要**在这里现算"是否在底部" —— 此刻可能刚 Clear 完
				// 或视口高度刚变，VerticalOffset 会读到 0/过期值，
				// 于是把明明在底部的人判成"在浏览"，重新渲染后就停在最上方。
				// 真实状态由 ViewChanged 维护在 _atBottom 里。
				double prevOffset = _scroll.VerticalOffset;
				bool wasAtBottom = _atBottom;
				// 首次进入（还没有渲染过任何消息）必须直接落到底部。
				// 不加这条的话 prevOffset 是 0，会被当成"用户停在顶部"而恢复，
				// 于是点进聊天看到的是最上面 —— 正常聊天应该停在最新消息。
				bool firstLoad = (lastRenderedMax <= 0);

				// 首次进入必须先藏起来，等滚到底再显示 ——
				// 否则会先看到顶部那几帧然后被拉到底，看起来就是从最上面滑下来。
				if (firstLoad)
				{
					_scroll.Opacity = 0.0;
				}

				_bubbles.Items.Clear();
				if (list.Count == 0)
				{
					_status.Text = "还没有消息";
				}
				else
				{
					_status.Text = list.Count + " 条消息";
					Api.Recalls(_convId, delegate(List<long> ids)
					{
						if (ids != null && ids.Count != 0)
						{
							UwpCompat.UiPost(delegate
							{
								foreach (long id in ids)
								{
									_recalled.Add(id);
								}
							});
						}
					}, null);
					// 【渲染上限】长会话（实测 conv=38 有 200 条）全量建气泡要几秒，
					// 而且每次轮询都重建一遍。只画最近 MaxRender 条，往上翻再加载。
					const int MaxRender = 80;
					int skip = (list.Count > MaxRender) ? (list.Count - MaxRender) : 0;
					if (skip > 0)
					{
						_bubbles.Items.Add(Ui.Label(
							"上面还有 " + skip + " 条更早的消息（暂只显示最近 " + MaxRender + " 条）",
							12.0, Theme.Dim));
					}
					string prevTime = "";
					for (int _i = skip; _i < list.Count; _i++)
					{
						Msg item2 = list[_i];
						// 间隔超过 5 分钟插一条居中的时间分隔（QQ 那样）
						if (NeedTimeSeparator(prevTime, item2.created_at, 5))
						{
							_bubbles.Items.Add(TimeSeparator(item2.created_at));
						}
						prevTime = item2.created_at;
						UIElement val = Bubble(item2);
						_bubbles.Items.Add(val);
						if (lastRenderedMax > 0 && item2.msg_id > lastRenderedMax)
						{
							if (_suppressPop > 0)
							{
								_suppressPop--;
							}
							else
							{
								Ui.PopIn(val);
							}
						}
						if (item2.msg_id > _lastRenderedMax)
						{
							_lastRenderedMax = item2.msg_id;
						}
					}
					bool anyNew = (lastRenderedMax > 0) && (_lastRenderedMax > lastRenderedMax);
					// _forceBottom：发送刚发生，必须无条件贴底
					if (firstLoad || _forceBottom || wasAtBottom || anyNew)
					{
						// 先强制跑一次布局，ScrollableHeight 才是准的，
						// 这样这一次滚动就能到底，不会出现"滑过去"的过程。
						try { _scroll.UpdateLayout(); } catch { }
						_scroll.ScrollToVerticalOffset(double.MaxValue);

						if (firstLoad)
						{
							// 再兜一层：布局若还没算完，120ms 后再对齐一次，
							// 对齐完才把消息区显示出来。
							try
							{
								DispatcherTimer fix = new DispatcherTimer();
								fix.Interval = TimeSpan.FromMilliseconds(120.0);
								fix.Tick += delegate(object fs, object fe)
								{
									fix.Stop();
									try
									{
										_scroll.UpdateLayout();
										_scroll.ScrollToVerticalOffset(double.MaxValue);
									}
									catch
									{
									}
									_scroll.Opacity = 1.0;
								};
								fix.Start();
							}
							catch
							{
								_scroll.Opacity = 1.0;
							}
						}
					}
					else
					{
						_scroll.ScrollToVerticalOffset(prevOffset);
					}
					// 把"发送中"的本地图片气泡重新挂回末尾
					foreach (PendingPhoto pp in _pendingPhotos)
					{
						try
						{
							if (pp.ui == null)
							{
								pp.ui = PendingPhotoBubble(pp);
							}
							if (!_bubbles.Items.Contains(pp.ui))
							{
								_bubbles.Items.Add(pp.ui);
							}
						}
						catch
						{
						}
					}
					// 再把"待发文字"气泡挂回末尾（重画后必须重挂，否则会消失）
					foreach (PendingText pt in _pendingText)
					{
						try
						{
							if (pt.ui == null)
							{
								pt.ui = PendingBubble(pt);
							}
							if (!_bubbles.Items.Contains(pt.ui))
							{
								_bubbles.Items.Add(pt.ui);
							}
						}
						catch
						{
						}
					}
					// 真消息已经挂上去了，现在才撤掉对应的本地气泡。
					// 放在这里而不是 SendPendingText 里，是为了不出现"空一帧"。
					PruneDonePending();

					// 记录本次渲染的完整快照，供下一次增量比对
					_renderedIds.Clear();
					for (int i = 0; i < list.Count; i++)
					{
						_renderedIds.Add(list[i].msg_id);
					}
					_renderedRecallCount = _recalled.Count;
					// 这次已经贴过底了，清掉强制标记
					_forceBottom = false;
					if (_pendingText.Count > 0 || _pendingPhotos.Count > 0)
					{
						try { _scroll.UpdateLayout(); } catch { }
						_scroll.ScrollToVerticalOffset(double.MaxValue);
					}
				}
			});
		};
		// 缓存优先，而且是**同步**先渲染：进页面立刻有内容，不用等网络。
		// 顺序很重要 —— 放在网络请求之前，否则会先画空页再画内容。
		bool cacheHit = Cache.Has("sync");
		Api.Diag("ChatPage.Poll conv=" + _convId + " cache=" + cacheHit);
		if (cacheHit)
		{
			// 【点进会话的"卡一下"】81KB 的 sync 缓存解析原本在 UI 线程同步做，
			// 实测 140ms 全卡在用户眼前。解析不碰任何 UI 控件，handleSync 里
			// 已经自己 UiPost 回 UI 线程，所以整个丢到后台线程即可。
			long t0 = DateTime.Now.Ticks;
			string cachedBody = Cache.Get("sync");
			long t1 = DateTime.Now.Ticks;
			System.Threading.Tasks.Task.Run(delegate { handleSync(cachedBody); });
			Api.Diag("ChatPage 缓存首帧取缓存 " + ((t1 - t0) / 10000L) + "ms，解析已挪后台");
		}
		Api.Action("sync&since=0", delegate(string body)
		{
			_syncInFlight = false;
			Cache.Put("sync", body);
			handleSync(body);
		}, delegate(string err)
		{
			_syncInFlight = false;
			UwpCompat.UiPost(delegate
			{
				_status.Text = "同步失败：" + err;
				_scroll.Opacity = 1.0;
			});
		});
	}

	/// 气泡底部的小尖角（安卓 MessageBubble 下沿那个小三角）。
	/// Silverlight 的 Border 只能圆角，做不出尖角，所以单独用 Polygon 拼一个贴在气泡下沿。
	private static Windows.UI.Xaml.Shapes.Polygon BubbleTail(bool mine, Brush fill)
	{
		Windows.UI.Xaml.Shapes.Polygon val = new Windows.UI.Xaml.Shapes.Polygon();
		PointCollection pts = new PointCollection();
		if (mine)
		{
			pts.Add(new Point(0.0, 0.0));
			pts.Add(new Point(11.0, 0.0));
			pts.Add(new Point(11.0, 9.0));
		}
		else
		{
			pts.Add(new Point(11.0, 0.0));
			pts.Add(new Point(0.0, 0.0));
			pts.Add(new Point(0.0, 9.0));
		}
		val.Points = pts;
		val.Fill = fill;
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)(mine ? 2 : 0);
		((UIElement)val).IsHitTestVisible = false;
		return val;
	}

	private static int _bubbleDiag;

	private UIElement Bubble(Msg m)
	{
		// 诊断：为什么气泡全在左边。只记前 6 条，避免日志爆掉。
		if (_bubbleDiag < 6)
		{
			_bubbleDiag++;
			Api.Diag("Bubble# " + m.msg_id + " mine=" + m.Mine() + " from=" + m.from_id +
				" meId=" + ((Api.Me == null) ? "(Me=NULL)" : Api.Me.id.ToString()));
		}
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_001a: Expected O, but got Unknown
		//IL_003f: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cf: Expected O, but got Unknown
		//IL_0173: Unknown result type (might be due to invalid IL or missing references)
		//IL_017a: Expected O, but got Unknown
		//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f8: Expected O, but got Unknown
		//IL_0147: Unknown result type (might be due to invalid IL or missing references)
		//IL_01db: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e2: Expected O, but got Unknown
		//IL_0236: Unknown result type (might be due to invalid IL or missing references)
		bool flag = m.Mine();
		Border val = new Border();
		val.Background = ((!flag) ? Theme.Bubble : Theme.Accent);
		val.CornerRadius = new CornerRadius(11.0);
		val.Padding = new Thickness(21.0, 11.0, 21.0, 11.0);
		Border val2 = val;
		StackPanel val3 = new StackPanel();
		TextBlock val4;
		if (!flag && m.from_name != "")
		{
			UIElementCollection children = ((Panel)val3).Children;
			val4 = new TextBlock();
			val4.Text = m.from_name;
			val4.FontSize = 17.0;
			val4.Foreground = Theme.Dim;
			((FrameworkElement)val4).Margin = new Thickness(0.0, 0.0, 0.0, 3.0);
			children.Add((UIElement)(object)val4);
		}
		bool flag2 = _recalled.Contains(m.msg_id);
		// 图片消息：服务端 upload-attachment 返回的 file_path 就是
		// https://schat.app.workbuddy.host/dl/blob/N，直接给 Image 用。
		// 引用块（Unigram 的 Reply 气泡样式）：左侧竖线 + 引用者 + 内容摘要
		if (m.quote_id > 0)
		{
			Grid quote = new Grid();
			((FrameworkElement)quote).Margin = new Thickness(0.0, 0.0, 0.0, 6.0);
			quote.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.0) });
			quote.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			Border bar = new Border();
			bar.Background = Theme.Text;
			((FrameworkElement)bar).Width = 3.0;
			((Panel)quote).Children.Add((UIElement)(object)bar);
			StackPanel qtxt = new StackPanel();
			((FrameworkElement)qtxt).Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
			TextBlock who = new TextBlock();
			who.Text = string.IsNullOrEmpty(m.quote_who) ? "引用" : m.quote_who;
			who.FontSize = 14.0;
			who.Foreground = Theme.Text;
			((Panel)qtxt).Children.Add((UIElement)(object)who);
			TextBlock qt = new TextBlock();
			qt.Text = string.IsNullOrEmpty(m.quote_text) ? "（原消息）" : m.quote_text;
			qt.FontSize = 14.0;
			qt.Foreground = Theme.Text;
			qt.TextTrimming = (TextTrimming)2;
			((Panel)qtxt).Children.Add((UIElement)(object)qt);
			Grid.SetColumn((FrameworkElement)(object)qtxt, 1);
			((Panel)quote).Children.Add((UIElement)(object)qtxt);
			// 存起来：Bubble 的 content 外面还要包
			try
			{
				_pendingQuoteBlock = quote;
			}
			catch { }
		}
		else
		{
			_pendingQuoteBlock = null;
		}

		bool isFile = (!flag2 && m.kind == "file" && !string.IsNullOrEmpty(m.file_path));
		if (isFile)
		{
			// 文件气泡：文件名 + 大小 + 点按保存。之前只有一行「📎 文件名」文字，
			// 不能点开也不能下载，等于发了个摆设。
			StackPanel fwrap = new StackPanel();
			((FrameworkElement)fwrap).MinWidth = 180.0;
			((FrameworkElement)fwrap).MaxWidth = 300.0;
			TextBlock fname = new TextBlock();
			fname.Text = (string.IsNullOrEmpty(m.file_name) ? "文件" : m.file_name);
			fname.FontSize = 19.0;
			fname.Foreground = Theme.Text;
			fname.TextWrapping = (TextWrapping)2;
			((Panel)fwrap).Children.Add((UIElement)(object)fname);
			TextBlock fsize = new TextBlock();
			fsize.Text = FormatSize(m.file_size);
			fsize.FontSize = 14.0;
			fsize.Foreground = Theme.Text;
			((FrameworkElement)fsize).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
			((Panel)fwrap).Children.Add((UIElement)(object)fsize);
			TextBlock fhit = new TextBlock();
			fhit.Text = "点按保存";
			fhit.FontSize = 13.0;
			fhit.Foreground = Theme.Text;
			((FrameworkElement)fhit).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			((Panel)fwrap).Children.Add((UIElement)(object)fhit);

			StackPanel fouter = new StackPanel();
			((FrameworkElement)fouter).Margin = new Thickness(0.0, 2.0, 0.0, 2.0);
			string furl = Api.BlobUrl(m.file_path);
			((UIElement)fouter).Tapped += delegate(object fts, TappedRoutedEventArgs fte)
			{
				try { fte.Handled = true; } catch { }
				SaveRemoteFile(furl, fname.Text);
			};
			((Panel)fouter).Children.Add((UIElement)(object)fwrap);
			return WrapBubble(m, flag, (UIElement)(object)fouter);
		}

		bool isPhoto = (!flag2 && (m.kind == "photo" || m.kind == "image") && !string.IsNullOrEmpty(m.file_path));
		if (isPhoto)
		{
			Image pic = new Image();
			// 缩略图：等比缩到最长边 320 以内。
			// 之前 Stretch = None，图片按原始像素画，超出 320 的部分被裁掉，
			// 表现就是"只能看到左上角一块"。
			pic.Stretch = Stretch.Uniform;
			((FrameworkElement)pic).MaxHeight = 320.0;
			((FrameworkElement)pic).MaxWidth = 320.0;
			((FrameworkElement)pic).HorizontalAlignment = (HorizontalAlignment)0;
			Border frame = new Border();
			frame.CornerRadius = new CornerRadius(6.0);
			frame.Child = (UIElement)(object)pic;
			((Panel)val3).Children.Add((UIElement)(object)frame);
			Image src = pic;
			BitmapImage bi = new BitmapImage();
			try
			{
				// 解码阶段就缩小到 320，避免把原图整幅解进内存
				bi.DecodePixelWidth = 320;
				bi.UriSource = new Uri(Api.BlobUrl(m.file_path), UriKind.Absolute);
				src.Source = (ImageSource)(object)bi;
				Api.Diag("img load " + Api.BlobUrl(m.file_path));
			}
			catch (Exception exImg)
			{
				Api.Diag("img fail " + exImg.Message);
			}
		}
		else
		{
			UIElementCollection children2 = ((Panel)val3).Children;
			val4 = new TextBlock();
			val4.Text = ((!flag2) ? m.DisplayText() : "已撤回");
			val4.FontSize = 27.0;
			val4.Foreground = ((!flag2) ? Theme.Text : Theme.Dim);
			val4.TextWrapping = (TextWrapping)2;
			children2.Add((UIElement)(object)val4);
		}
		UIElementCollection children3 = ((Panel)val3).Children;
		val4 = new TextBlock();
		val4.Text = ShortTime(m.created_at);
		val4.FontSize = 16.0;
		val4.Foreground = Theme.Dim;
		((FrameworkElement)val4).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		((FrameworkElement)val4).HorizontalAlignment = (HorizontalAlignment)2;
		children3.Add((UIElement)(object)val4);
		val2.Child = (UIElement)(object)val3;
		Msg mm = m;
		// 外层 Grid 负责对齐（我的靠右、别人的靠左）和 70 的留白，
		// 里面叠气泡 + 底部小角，这样角始终贴在气泡下沿。
		Grid wrap = new Grid();
		((FrameworkElement)wrap).Margin = new Thickness((double)(flag ? 70 : 0), 4.0, (double)((!flag) ? 70 : 0), 4.0);
		((FrameworkElement)wrap).HorizontalAlignment = (HorizontalAlignment)(flag ? 2 : 0);
		((Panel)wrap).Children.Add((UIElement)(object)val2);
		Windows.UI.Xaml.Shapes.Polygon ta = BubbleTail(flag, val.Background);
		((FrameworkElement)ta).VerticalAlignment = (VerticalAlignment)2;
		((Panel)wrap).Children.Add((UIElement)(object)ta);

		// 行为改为与微信一致：
		//   点按   -> 图片消息看原图（可缩放）；文本消息无动作
		//   长按   -> 撤回菜单（只对自己的 2 分钟内的消息生效）
		// 之前所有消息（包括图片）点一下都弹撤回确认，图片根本没法看。
		if (isPhoto)
		{
			Msg msgRef = mm;
			((UIElement)wrap).Tapped += delegate(object ts, TappedRoutedEventArgs te)
			{
				OpenPhotoViewer(msgRef);
			};
			// 同 HoldRow：这里也绝不能走 AddHandler（会抛 E_INVALIDARG 打断气泡构建）
			((UIElement)wrap).Holding += delegate(object hs, HoldingRoutedEventArgs he)
			{
				if (he.HoldingState == Windows.UI.Input.HoldingState.Started)
				{
					he.Handled = true;
					BubbleMenu(msgRef);
				}
			};
			return (UIElement)(object)wrap;
		}
		return (UIElement)(object)Ui.HoldRow((UIElement)(object)wrap, null, delegate
		{
			BubbleMenu(mm);
		});
	}

	/// 原图查看器：全屏遮罩 + 可双击缩放的图片，点空白处关闭。
	private void OpenPhotoViewer(Msg m)
	{
		try
		{
			double sw = 360.0;
			double sh = 640.0;
			try
			{
				if (Window.Current != null && Window.Current.Bounds.Width > 0.0)
				{
					sw = Window.Current.Bounds.Width;
					sh = Window.Current.Bounds.Height;
				}
			}
			catch
			{
			}

			Grid shade = new Grid();
			shade.Background = new SolidColorBrush(Color.FromArgb(235, 0, 0, 0));

			ScrollViewer sv = new ScrollViewer();
			sv.ZoomMode = ZoomMode.Enabled;
			// 允许 0.5x~5x：图片天然比视口大（比如 4000x3000 的照片），
			// MinZoom=1 会禁止把它缩小到一屏内 —— 看到的就是左上角一块，
			// 且因为已经"大于视口"，系统认为没法再缩。
			sv.MinZoomFactor = 0.5f;
			sv.MaxZoomFactor = 5.0f;
			sv.HorizontalScrollMode = ScrollMode.Auto;
			sv.VerticalScrollMode = ScrollMode.Auto;
			sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
			sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
			sv.Width = sw;
			sv.Height = sh;

			// 关键：Image 若直接做 Content，会按**像素原尺寸**参与布局，
			// 解码后比视口大好几倍，初始就停在左上角且被 MinZoom 锁死。
			// 包一层按视口定尺寸的 Grid，Image 在里面 Uniform 适配，
			// 默认就是"完整看到整张图、居中"，之后缩放由 ScrollViewer 接管。
			Grid fit = new Grid();
			((FrameworkElement)fit).Width = sw;
			((FrameworkElement)fit).Height = sh;

			Image big = new Image();
			big.Stretch = Stretch.Uniform;
			big.HorizontalAlignment = HorizontalAlignment.Center;
			big.VerticalAlignment = VerticalAlignment.Center;
			BitmapImage bi = new BitmapImage();
			try
			{
				// 解码阶段就缩小到 320，避免把原图整幅解进内存
				bi.DecodePixelWidth = 320;
				bi.UriSource = new Uri(Api.BlobUrl(m.file_path), UriKind.Absolute);
				big.Source = (ImageSource)(object)bi;
			}
			catch
			{
			}
			((Panel)fit).Children.Add((UIElement)(object)big);
			sv.Content = (UIElement)(object)fit;
			shade.Children.Add(sv);

			TextBlock hint = new TextBlock();
			hint.Text = "捏合/双指缩放 · 点空白处关闭";
			hint.FontSize = 14.0;
			hint.Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
			hint.HorizontalAlignment = HorizontalAlignment.Center;
			hint.VerticalAlignment = VerticalAlignment.Top;
			hint.Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
			((UIElement)hint).IsHitTestVisible = false;
			shade.Children.Add(hint);

			Popup popup = new Popup();
			popup.Child = shade;
			shade.Tapped += delegate(object ts2, TappedRoutedEventArgs te2)
			{
				popup.IsOpen = false;
			};
			Ui.TrackPopup(popup);
			popup.IsOpen = true;
		}
		catch (Exception ex)
		{
			Api.Diag("photo viewer: " + ex.Message);
		}
	}

	/// 下载远端文件到 Pictures 并打开
	private async void SaveRemoteFile(string url, string name)
	{
		try
		{
			_status.Text = "下载中…";
			byte[] bytes = await new System.Net.Http.HttpClient().GetByteArrayAsync(new Uri(url, UriKind.Absolute));
			string fname = string.IsNullOrEmpty(name) ? ("file_" + DateTime.Now.Ticks + ".bin") : name;
			Windows.Storage.StorageFile f = await Windows.Storage.KnownFolders.PicturesLibrary.CreateFileAsync(
				fname, Windows.Storage.CreationCollisionOption.GenerateUniqueName);
			await Windows.Storage.FileIO.WriteBytesAsync(f, bytes);
			_status.Text = "已保存：" + f.Name;
			try { await Windows.System.Launcher.LaunchFileAsync(f); } catch { }
		}
		catch (Exception ex)
		{
			_status.Text = "下载失败：" + ex.Message;
			Api.Err("SaveRemoteFile: " + ex.Message);
		}
	}

	/// 把内容包进标准气泡外观
	private UIElement WrapBubble(Msg m, bool mine, UIElement content)
	{
		// 【Unigram 参数】气泡 MaxWidth 480、非对称圆角（靠角大 16，远角小 4）、边距 8
		Border bub = new Border();
		bub.Background = mine ? Theme.Accent : Theme.Bubble;
		// 自己的气泡：右上角小；别人的：左上角小（靠"尾巴"方向）
		bub.CornerRadius = mine ? new CornerRadius(16.0, 4.0, 16.0, 16.0)
			: new CornerRadius(4.0, 16.0, 16.0, 16.0);
		bub.Padding = new Thickness(14.0, 9.0, 14.0, 9.0);
		((FrameworkElement)bub).MaxWidth = 480.0;
		bub.Child = content;
		Grid wrap = new Grid();
		((FrameworkElement)wrap).Margin = new Thickness(8.0, 4.0, 8.0, 4.0);
		((FrameworkElement)wrap).HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
		((Panel)wrap).Children.Add((UIElement)(object)bub);
		return (UIElement)(object)wrap;
	}

	/// 文件大小格式化
	private static string FormatSize(long b)
	{
		if (b <= 0) { return "未知大小"; }
		if (b < 1024) { return b + " B"; }
		if (b < 1024 * 1024) { return (b / 1024.0).ToString("F1") + " KB"; }
		return (b / 1024.0 / 1024.0).ToString("F1") + " MB";
	}

	/// 时间分隔符（QQ 那样居中显示）。
	/// 相邻消息间隔超过 threshold 分钟时插一条；首条也插。
	private static bool NeedTimeSeparator(string prev, string cur, int thresholdMin)
	{
		if (string.IsNullOrEmpty(cur)) { return false; }
		DateTime t2;
		if (!DateTime.TryParse(cur, out t2)) { return false; }
		if (string.IsNullOrEmpty(prev)) { return true; }
		DateTime t1;
		if (!DateTime.TryParse(prev, out t1)) { return true; }
		return Math.Abs((t2 - t1).TotalMinutes) >= thresholdMin;
	}

	/// 分隔符文案：今天只显示时间，昨天加「昨天」，更早显示日期
	private static string SeparatorText(string timeStr)
	{
		DateTime t;
		if (!DateTime.TryParse(timeStr, out t)) { return timeStr; }
		DateTime now = DateTime.Now;
		if (t.Date == now.Date) { return t.ToString("HH:mm"); }
		if (t.Date == now.Date.AddDays(-1.0)) { return "昨天 " + t.ToString("HH:mm"); }
		if (t.Year == now.Year) { return t.ToString("MM-dd HH:mm"); }
		return t.ToString("yyyy-MM-dd HH:mm");
	}

	/// 居中的时间分隔行
	private UIElement TimeSeparator(string timeStr)
	{
		// 【Unigram MessageService 样式】居中灰字、无底色胶囊、上下 8 边距
		TextBlock tx = new TextBlock();
		tx.Text = SeparatorText(timeStr);
		tx.FontSize = 13.0;
		tx.Foreground = Theme.Dim;
		tx.HorizontalAlignment = HorizontalAlignment.Center;
		((FrameworkElement)tx).Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		return (UIElement)(object)tx;
	}

	/// 发送后延迟轮询：等后端把消息落库，最多重试 6 次（约 6 秒）。
	/// 立刻 Poll 常常拿不到（写入有延迟），气泡就挂着不动，用户以为没发出去。
	/// 发送后重试轮询。用**一个**共享定时器，避免每发一条就多一个轮询器。
	private Windows.UI.Xaml.DispatcherTimer _sendPollTimer;
	private int _sendPollLeft;

	private void PollAfterSend(int attempt)
	{
		_sendPollLeft = 6 - attempt;
		if (_sendPollTimer == null)
		{
			_sendPollTimer = new Windows.UI.Xaml.DispatcherTimer();
			_sendPollTimer.Interval = TimeSpan.FromMilliseconds(800.0);
			_sendPollTimer.Tick += delegate
			{
				if (_sendPollLeft <= 0)
				{
					try { _sendPollTimer.Stop(); } catch { }
					return;
				}
				_sendPollLeft--;
				Poll();
			};
		}
		try { _sendPollTimer.Start(); } catch { }
	}

	/// 后台预热：把 sync 缓存提前解析好并按会话分组。
	/// 实测首次进聊天页 732ms（解析 84KB/312 条 + 建气泡），之后 0ms。
	/// 把这 732ms 挪到启动阶段的后台线程，用户点进会话时就直接命中缓存。
	internal static void PreparseSyncInBackground()
	{
		try
		{
			string body = Cache.Get("sync");
			if (string.IsNullOrEmpty(body)) { body = DiskCache.Load("sync"); }
			if (string.IsNullOrEmpty(body)) { return; }
			string payload = body;
			System.Threading.Tasks.Task.Run(delegate
			{
				try
				{
					long t0 = DateTime.Now.Ticks;
					Dictionary<int, List<Msg>> grouped = new Dictionary<int, List<Msg>>();
					Dictionary<string, object> d = Json.ParseObject(payload);
					foreach (object item in Json.Arr(d, "messages"))
					{
						if (item is Dictionary<string, object> d2)
						{
							Msg m = Msg.FromJson(d2);
							List<Msg> bucket;
							if (!grouped.TryGetValue(m.conv_id, out bucket))
							{
								bucket = new List<Msg>();
								grouped[m.conv_id] = bucket;
							}
							bucket.Add(m);
						}
					}
					_parsedByConv = grouped;
					_lastSyncBody = payload;
					long ms = (DateTime.Now.Ticks - t0) / 10000L;
					Api.Diag("后台预解析 sync 完成 " + ms + "ms，会话数 " + grouped.Count);
				}
				catch (Exception ex)
				{
					Api.Diag("后台预解析失败: " + ex.Message);
				}
			});
		}
		catch { }
	}

	/// 由原始 chats + friends JSON 算出最终列表：
	/// 群聊全留；单聊只留好友（好友列表为空时不过滤）；再补齐没会话的好友。
	/// 冷启动和网络回来都走这一套，保证首次渲染就是最终结果，不会"先全出来再变少"。
	internal static List<ChatItem> BuildFinalChats(List<ChatItem> raw, string friendsJson)
	{
		List<ChatItem> final = new List<ChatItem>();
		HashSet<int> friendIds = new HashSet<int>();
		try
		{
			if (!string.IsNullOrEmpty(friendsJson))
			{
				Dictionary<string, object> fd = Json.ParseObject(friendsJson);
				foreach (object it in Json.Arr(fd, "friends"))
				{
					if (it is Dictionary<string, object> f3)
					{
						int fid = ChatItem.PickInt(f3, "user_id", "id", "friend_id");
						if (fid > 0) { friendIds.Add(fid); }
					}
				}
			}
		}
		catch { }

		bool canFilter = friendIds.Count > 0;
		HashSet<int> keptPeer = new HashSet<int>();
		foreach (ChatItem ci in raw)
		{
			bool isGroup = (ci.kind == "group");
			if (!isGroup && canFilter && ci.peer_id > 0 && !friendIds.Contains(ci.peer_id)) { continue; }
			if (!isGroup && ci.peer_id > 0) { keptPeer.Add(ci.peer_id); }
			final.Add(ci);
		}

		try
		{
			if (!string.IsNullOrEmpty(friendsJson))
			{
				Dictionary<string, object> fd2 = Json.ParseObject(friendsJson);
				foreach (object it in Json.Arr(fd2, "friends"))
				{
					if (!(it is Dictionary<string, object> f4)) { continue; }
					Friend fr = Friend.FromJson(f4);
					if (fr.user_id <= 0 || keptPeer.Contains(fr.user_id)) { continue; }
					ChatItem ghost = new ChatItem();
					ghost.conv_id = 0;
					ghost.kind = "single";
					ghost.peer_id = fr.user_id;
					ghost.title = fr.DisplayName();
					ghost.avatar = fr.avatar;
					ghost.last_text = "";
					ghost.last_kind = "text";
					ghost.last_at = "";
					final.Add(ghost);
				}
			}
		}
		catch { }
		return final;
	}

	/// 撤掉"服务端已确认"的本地气泡（真消息已经画上去了）
	private void PruneDonePending()
	{
		for (int i = _pendingText.Count - 1; i >= 0; i--)
		{
			PendingText pt = _pendingText[i];
			if (!pt.done)
			{
				continue;
			}
			if (pt.ui != null)
			{
				try { _bubbles.Items.Remove(pt.ui); } catch { }
				pt.ui = null;
			}
			_pendingText.RemoveAt(i);
		}
	}

	/// 收集可 @ 的人：群聊用**群成员**，单聊用好友+最近会话。
	/// 之前一律好友列表——在群里想 @ 一个不是好友的群员根本 @ 不到。
	private void LoadMentionCandidates()
	{
		_mentionNames.Clear();
		_mentionIds.Clear();
		Action<int, string> add = delegate(int uid, string nm)
		{
			if (uid <= 0 || (Api.Me != null && uid == Api.Me.id)) { return; }
			if (string.IsNullOrEmpty(nm)) { return; }
			if (_mentionIds.Contains(uid)) { return; }
			_mentionIds.Add(uid);
			_mentionNames.Add(nm);
		};
		// 群聊：从当前会话的 members 取（ChatItem 已解析）
		if (CurrentKind == "group" && _convId > 0)
		{
			try
			{
				foreach (ChatItem c in ChatListPage._chatsCache ?? new List<ChatItem>())
				{
					if (c == null || c.conv_id != _convId) { continue; }
					for (int i = 0; i < c.memberIds.Count; i++)
					{
						add(c.memberIds[i], c.memberNames[i]);
					}
					break;
				}
			}
			catch { }
		}
		// 单聊：好友 + 最近会话的 peer
		try
		{
			foreach (ChatItem c in ChatListPage._chatsCache ?? new List<ChatItem>())
			{
				if (c != null) { add(c.peer_id, c.title); }
			}
		}
		catch { }
		try
		{
			Dictionary<string, object> fd = Json.ParseObject(Cache.Get("friends"));
			foreach (object it in Json.Arr(fd, "friends"))
			{
				if (it is Dictionary<string, object> d2)
				{
					Friend f = Friend.FromJson(d2);
					add(f.user_id, f.DisplayName());
				}
			}
		}
		catch { }
	}

	/// 取光标前那个 @ 到光标之间的查询串；返回 null 表示当前不在 @ 补全状态
	private string MentionQuery(out int atIndex)
	{
		atIndex = -1;
		string t = _input.Text ?? "";
		int caret = _input.SelectionStart;
		if (caret < 0 || caret > t.Length) { caret = t.Length; }
		int i = t.LastIndexOf('@', Math.Max(0, caret - 1));
		if (i < 0) { return null; }
		// @ 前必须是行首或空白，避免把邮箱里的 @ 当补全
		if (i > 0)
		{
			char prev = t[i - 1];
			if (prev != ' ' && prev != '\n' && prev != '\t') { return null; }
		}
		string q = t.Substring(i + 1, caret - i - 1);
		// 查询串里出现空格/换行就说明这个 @ 已经结束了
		if (q.IndexOf(' ') >= 0 || q.IndexOf('\n') >= 0) { return null; }
		atIndex = i;
		return q;
	}

	/// 按查询串过滤并重建候选列表；查询为空显示全部
	private void RefreshMentionPanel()
	{
		if (_mentionPanel == null) { return; }
		int at;
		string q = MentionQuery(out at);
		if (q == null)
		{
			_mentionPanel.Visibility = Visibility.Collapsed;
			return;
		}
		if (_mentionNames.Count == 0) { LoadMentionCandidates(); }
		((Panel)_mentionList).Children.Clear();
		int shown = 0;
		string ql = q.ToLowerInvariant();
		for (int i = 0; i < _mentionNames.Count; i++)
		{
			string nm = _mentionNames[i];
			// 大小写不敏感（IndexOf StringComparison.OrdinalIgnoreCase）
			// 之前 LowerInvariant 只处理了英文字母，且用户反馈大小写要忽略
			if (ql.Length > 0 && nm.IndexOf(ql, StringComparison.OrdinalIgnoreCase) < 0) { continue; }
			shown++;
			if (shown > 40) { break; }
			string capName = nm;
			int capId = _mentionIds[i];
			// 【不能用 PointerPressed + handledEventsToo】那会把滑动手势一起吞掉，
			// 用户在候选框里上下滑就变成了"点了第一项"。改用 Tapped：
			// 只有手势判定为点击才触发，滚动交给外层 ScrollViewer。
			Grid row = new Grid();
			((FrameworkElement)row).MinHeight = 46.0;
			((FrameworkElement)row).HorizontalAlignment = HorizontalAlignment.Stretch;
			// 透明背景必须有，否则 Grid 不参与命中测试
			row.Background = Theme.Transparent;
			TextBlock rowTx = new TextBlock();
			rowTx.Text = "@ " + capName;
			rowTx.FontSize = 19.0;
			rowTx.Foreground = Theme.Text;
			rowTx.VerticalAlignment = VerticalAlignment.Center;
			((FrameworkElement)rowTx).Margin = new Thickness(14.0, 0.0, 14.0, 0.0);
			((Panel)row).Children.Add((UIElement)(object)rowTx);
			string tapName = capName;
			((UIElement)row).Tapped += delegate(object rs, TappedRoutedEventArgs re)
			{
				try { re.Handled = true; } catch { }
				InsertMention(tapName);
			};
			((Panel)_mentionList).Children.Add((UIElement)(object)row);
		}
		if (shown == 0)
		{
			_mentionPanel.Visibility = Visibility.Collapsed;
			return;
		}
		_mentionPanel.Visibility = Visibility.Visible;
	}

	/// 把光标前的 @查询 替换成 @名字 + 空格，然后收起浮层
	private void InsertMention(string name)
	{
		int at;
		string q = MentionQuery(out at);
		string t = _input.Text ?? "";
		if (q != null && at >= 0)
		{
			int caret = _input.SelectionStart;
			if (caret < 0 || caret > t.Length) { caret = t.Length; }
			string head = t.Substring(0, at);
			string tail = t.Substring(caret);
			string ins = "@" + name + " ";
			_input.Text = head + ins + tail;
			try { _input.SelectionStart = head.Length + ins.Length; } catch { }
		}
		else
		{
			_input.Text = t + "@" + name + " ";
			try { _input.SelectionStart = _input.Text.Length; } catch { }
		}
		if (_mentionPanel != null) { _mentionPanel.Visibility = Visibility.Collapsed; }
		try { _input.Focus(FocusState.Programmatic); } catch { }
	}

	/// 增量渲染前提：已渲染的前缀和这次列表的前缀逐条相同。
	/// 只要有一条不同（消息被删/撤回导致重排），就退回整页重建。
	private static bool PrefixUnchanged(List<Msg> list, List<int> rendered)
	{
		if (list == null || rendered == null || rendered.Count > list.Count)
		{
			return false;
		}
		for (int i = 0; i < rendered.Count; i++)
		{
			if (list[i].msg_id != rendered[i])
			{
				return false;
			}
		}
		return true;
	}

	/// 待发图片气泡：外观与真实图片消息一致（同样的 Border/圆角/内边距/小尖角），
	/// 只是图片来自本地预览，右下角叠一行状态。失败时点一下重试。
	private UIElement PendingPhotoBubble(PendingPhoto pp)
	{
		Border bub = new Border();
		bub.Background = Theme.Accent;
		bub.CornerRadius = new CornerRadius(11.0);
		bub.Padding = new Thickness(21.0, 11.0, 21.0, 11.0);

		StackPanel inner = new StackPanel();
		Image pic = new Image();
		pic.Stretch = Stretch.Uniform;
		((FrameworkElement)pic).MaxHeight = 320.0;
		((FrameworkElement)pic).MaxWidth = 320.0;
		((FrameworkElement)pic).HorizontalAlignment = HorizontalAlignment.Left;
		if (pp.preview != null)
		{
			pic.Source = (ImageSource)(object)pp.preview;
		}
		((Panel)inner).Children.Add((UIElement)(object)pic);

		TextBlock st = new TextBlock();
		st.Text = pp.failed ? "发送失败 · 点按重试" : pp.status;
		st.FontSize = 15.0;
		st.Foreground = (pp.failed ? Theme.Danger : Theme.Dim);
		st.HorizontalAlignment = HorizontalAlignment.Right;
		((FrameworkElement)st).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		((Panel)inner).Children.Add((UIElement)(object)st);
		pp.statusText = st;

		bub.Child = (UIElement)(object)inner;

		Grid wrap = new Grid();
		((FrameworkElement)wrap).Margin = new Thickness(70.0, 4.0, 0.0, 4.0);
		((FrameworkElement)wrap).HorizontalAlignment = HorizontalAlignment.Right;
		((Panel)wrap).Children.Add((UIElement)(object)bub);
		Windows.UI.Xaml.Shapes.Polygon ta = BubbleTail(true, Theme.Accent);
		((FrameworkElement)ta).VerticalAlignment = VerticalAlignment.Bottom;
		((Panel)wrap).Children.Add((UIElement)(object)ta);

		PendingPhoto captured = pp;
		((UIElement)wrap).Tapped += delegate(object ts, TappedRoutedEventArgs te)
		{
			if (captured.failed)
			{
				RetryPendingPhoto(captured);
			}
		};
		return (UIElement)(object)wrap;
	}

	/// 重试一张失败的图片
	private void RetryPendingPhoto(PendingPhoto pp)
	{
		if (pp == null)
		{
			return;
		}
		pp.failed = false;
		pp.status = "发送中…";
		if (pp.statusText != null)
		{
			pp.statusText.Text = pp.status;
			pp.statusText.Foreground = Theme.Dim;
		}
		_forceBottom = true;
		_lastSig = 0L;
		SendPendingPhoto(pp);
	}

	/// 真正上传并发送一张待发图片（首次与重试共用）
	private void SendPendingPhoto(PendingPhoto pp)
	{
		if (pp == null || _convId <= 0 || pp.data == null)
		{
			return;
		}
		Action<string> failWith = delegate(string why)
		{
			UwpCompat.UiPost(delegate
			{
				pp.failed = true;
				pp.status = "发送失败 · 点按重试";
				if (pp.statusText != null)
				{
					pp.statusText.Text = pp.status;
					pp.statusText.Foreground = Theme.Danger;
				}
				_status.Text = why;
				_forceBottom = true;
				_lastSig = 0L;
			});
		};

		Api.UploadAttachment(pp.data, "photo.jpg", delegate(string path, long size)
		{
			if (string.IsNullOrEmpty(path))
			{
				failWith("上传失败");
				return;
			}
			UwpCompat.UiPost(delegate
			{
				pp.status = "发送中…";
				if (pp.statusText != null)
				{
					pp.statusText.Text = pp.status;
				}
			});
			Api.SendMedia(_convId, "photo", path, "photo.jpg",
				(size <= 0) ? pp.data.Length : size, delegate
			{
				UwpCompat.UiPost(delegate
				{
					_pendingPhotos.Remove(pp);
					if (pp.ui != null)
					{
						try { _bubbles.Items.Remove(pp.ui); } catch { }
						pp.ui = null;
					}
					_status.Text = "";
					_forceBottom = true;
					_lastSig = 0L;
					Poll();
				});
			}, delegate(string err3)
			{
				failWith("发送失败：" + err3);
			});
		}, delegate(string err4)
		{
			failWith("上传失败：" + err4);
		}, null);
	}

	/// 待发文字气泡：直接复用真实气泡的渲染（靠负数 msg_id 让它不走服务端数据），
	/// 下面再叠一行状态（发送中… / 发送失败·点按重试）。
	private UIElement PendingBubble(PendingText pt)
	{
		Msg fake = new Msg();
		fake.msg_id = -1;
		fake.conv_id = _convId;
		fake.from_id = ((Api.Me != null) ? Api.Me.id : 0);
		fake.kind = "text";
		fake.text = pt.text;
		fake.created_at = pt.stamp;

		StackPanel box = new StackPanel();
		try
		{
			((Panel)box).Children.Add(Bubble(fake));
		}
		catch (Exception ex)
		{
			Api.Err("PendingBubble 渲染失败: " + ex.Message);
			TextBlock tb = new TextBlock();
			tb.Text = pt.text;
			tb.FontSize = 27.0;
			tb.Foreground = Theme.Text;
			tb.TextWrapping = TextWrapping.Wrap;
			((Panel)box).Children.Add(tb);
		}

		TextBlock st = new TextBlock();
		st.FontSize = 15.0;
		st.Foreground = (pt.failed ? Theme.Danger : Theme.Dim);
		st.Text = (pt.failed ? "发送失败 · 点按重试" : "发送中…");
		st.HorizontalAlignment = HorizontalAlignment.Right;
		((FrameworkElement)st).Margin = new Thickness(0.0, 0.0, 8.0, 6.0);
		((Panel)box).Children.Add(st);

		if (pt.failed)
		{
			PendingText captured = pt;
			box.Tapped += delegate(object ts, TappedRoutedEventArgs te)
			{
				RetryPending(captured);
			};
		}
		return box;
	}

	/// 重试一条失败的待发文字
	private void RetryPending(PendingText pt)
	{
		if (pt == null)
		{
			return;
		}
		pt.failed = false;
		pt.ui = null;          // 强制重建（去掉失败角标）
		_forceBottom = true;
		_lastSig = 0L;         // 让下一次渲染一定重画
		SendPendingText(pt);
	}

	/// 真正发一条待发文字（首次发送与重试共用）
	private void SendPendingText(PendingText pt)
	{
		if (pt == null || _convId <= 0)
		{
			return;
		}
		_status.Text = "发送中…";
		Api.ActionPost("send", new Dictionary<string, object>
		{
			{ "conv_id", _convId },
			{ "kind", "text" },
			{ "text", pt.text },
			{ "quote_id", pt.quote_id },
			{ "client_id", System.Guid.NewGuid().ToString() }
		}, delegate(string body)
		{
			UwpCompat.UiPost(delegate
			{
				Dictionary<string, object> d = new Dictionary<string, object>();
				try
				{
					d = Json.ParseObject(body);
				}
				catch
				{
				}
				string err = Json.Str(d, "error");
				if (err != "")
				{
					pt.failed = true;
					pt.ui = null;
					_status.Text = "发送失败：" + err;
					_lastSig = 0L;
					_forceBottom = true;
					Poll();
				}
				else
				{
					// 服务端已收下：**先别拆本地气泡**，等真消息挂上去再拆。
					// 立刻拆会出现一帧空白，然后真消息带弹入动画出现 = "闪一下又弹出来"。
					pt.done = true;
					_suppressPop++;
					_replyTo = null;
					if (_replyBar != null) { _replyBar.Visibility = Visibility.Collapsed; }
					_status.Text = "";
					_forceBottom = true;
					// 立刻 Poll 常常拿不到（后端还没落库），于是气泡一直挂着、
					// 用户得手动刷新才看到 —— 改成延迟 + 重试。
					PollAfterSend(0);
				}
			});
		}, delegate(string netErr)
		{
			UwpCompat.UiPost(delegate
			{
				pt.failed = true;
				pt.ui = null;
				_status.Text = "发送失败：" + netErr;
				_lastSig = 0L;
				_forceBottom = true;
				Poll();
			});
		});
	}

	/// 把消息视图贴到底部。输入框变矮/来新消息之后都要补一次，
	/// 否则可视高度变了但滚动位置没变，看起来就是"自己往上滑了一点"。
	private void ScrollToBottomSoon()
	{
		try
		{
			_atBottom = true;
			_scroll.UpdateLayout();
			_scroll.ScrollToVerticalOffset(double.MaxValue);
			// 只在输入框变矮（消息区变高）时补一次；
			// Poll 的渲染自己会贴底，这里不再加 Timer 与它竞争 ——
			// 两个滚动动作打架就是"发完消息弹上去"的来源。
		}
		catch
		{
		}
	}

	private void BubbleMenu(Msg m)
	{
		// 【QQ 长按菜单】复制 / 引用 / 撤回（仅自己的消息）。
		// 之前只会弹"要撤回吗"，别人的消息点了完全没反应——浪费了一次长按。
		if (m == null) { return; }
		bool mine = m.Mine();
		bool isPending = m.msg_id <= 0;
		double ageSec = MsgAgeSeconds(m);
		bool canRecall = mine && !isPending && ageSec <= 120.0;

		var items = new List<string>();
		var acts = new List<Action>();
		if (!string.IsNullOrEmpty(m.text))
		{
			items.Add("复制");
			acts.Add(delegate { CopyMsgText(m); });
		}
		items.Add("引用");
		acts.Add(delegate { StartReply(m); });
		if (canRecall)
		{
			items.Add("撤回");
			acts.Add(delegate { RecallMsg(m); });
		}
		if (items.Count == 0)
		{
			items.Add("（不可操作）");
			acts.Add(delegate { });
		}
		int dis = -1;
		Ui.ShowMenu(items.ToArray(), delegate(int idx)
		{
			if (idx >= 0 && idx < acts.Count && acts[idx] != null) { acts[idx](); }
		}, dis, new int[] { items.IndexOf("撤回") });
	}

	/// 复制消息文本
	private void CopyMsgText(Msg m)
	{
		try
		{
			var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
			dp.SetText(m.text ?? "");
			Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
			_status.Text = "已复制";
		}
		catch (Exception ex) { _status.Text = "复制失败：" + ex.Message; }
	}

	/// 引用回复：把引用目标暂存，输入框前缀显示，发送时带 quote_id
	private void StartReply(Msg m)
	{
		_replyTo = m;
		try
		{
			_replyText.Text = "回复 " + (string.IsNullOrEmpty(m.from_name) ? ("#" + m.from_id) : m.from_name) +
				"：" + ((string.IsNullOrEmpty(m.text) ? "[非文本]" : m.text));
			_replyBar.Visibility = Visibility.Visible;
			_input.Focus(FocusState.Programmatic);
		}
		catch (Exception ex) { Api.Err("StartReply: " + ex.Message); }
	}

	/// 撤回自己的消息
	private void RecallMsg(Msg m)
	{
		Api.ActionPost("recall", new Dictionary<string, object> { { "msg_id", m.msg_id } }, delegate
		{
			UwpCompat.UiPost(delegate { Poll(); });
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate { _status.Text = "撤回失败：" + err; });
		});
	}

	/// 消息距今多少秒。服务端时间形如 "2026-12-13 00:14:09"。
	/// 解析失败返回 0（放行），避免格式意外把撤回功能锁死。
	private static double MsgAgeSeconds(Msg m)
	{
		try
		{
			if (m == null || string.IsNullOrEmpty(m.created_at))
			{
				return 0.0;
			}
			DateTime t = DateTime.ParseExact(m.created_at, "yyyy-MM-dd HH:mm:ss",
				System.Globalization.CultureInfo.InvariantCulture);
			double age = (DateTime.Now - t).TotalSeconds;
			return (age < 0.0) ? 0.0 : age;
		}
		catch
		{
			return 0.0;
		}
	}

	private static string ShortTime(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		if (s.Length >= 16)
		{
			return s.Substring(11, 5);
		}
		return s;
	}

	/// 发送前压缩图片：解码 → 缩放到最长边 <= 1600 → 重新编码成 JPEG(82%)。
	/// 原来直接把原文件字节发出去，手机照片动辄 3~5MB，上传慢、对方加载也慢。
	private static async Task<byte[]> CompressImage(Windows.Storage.StorageFile file, int maxSide, float quality)
	{
		try
		{
			using (Windows.Storage.Streams.IRandomAccessStream input =
				await file.OpenAsync(Windows.Storage.FileAccessMode.Read))
			{
				Windows.Graphics.Imaging.BitmapDecoder dec =
					await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input);
				uint w = dec.PixelWidth;
				uint h = dec.PixelHeight;
				double scale = Math.Min(1.0, (double)maxSide / (double)Math.Max(w, h));
				uint nw = (uint)Math.Max(1, Math.Round(w * scale));
				uint nh = (uint)Math.Max(1, Math.Round(h * scale));

				Windows.Graphics.Imaging.BitmapTransform tf =
					new Windows.Graphics.Imaging.BitmapTransform();
				tf.ScaledWidth = nw;
				tf.ScaledHeight = nh;
				tf.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;

				Windows.Graphics.Imaging.PixelDataProvider pd = await dec.GetPixelDataAsync(
					Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
					Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
					tf,
					Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
					Windows.Graphics.Imaging.ColorManagementMode.ColorManageToSRgb);
				byte[] pixels = pd.DetachPixelData();

				using (Windows.Storage.Streams.InMemoryRandomAccessStream outStream =
					new Windows.Storage.Streams.InMemoryRandomAccessStream())
				{
					Windows.Graphics.Imaging.BitmapEncoder enc =
						await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
							Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId, outStream);
					enc.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
						Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
						nw, nh, 96.0, 96.0, pixels);
					// JPEG 质量
					Windows.Graphics.Imaging.BitmapPropertySet props =
						new Windows.Graphics.Imaging.BitmapPropertySet();
					props.Add("ImageQuality", new Windows.Graphics.Imaging.BitmapTypedValue(
						quality, PropertyType.Single));
					await enc.BitmapProperties.SetPropertiesAsync(props);
					await enc.FlushAsync();

					outStream.Seek(0u);
					uint size = (uint)outStream.Size;
					byte[] buf = new byte[size];
					using (Windows.Storage.Streams.DataReader rd =
						new Windows.Storage.Streams.DataReader(outStream.GetInputStreamAt(0u)))
					{
						await rd.LoadAsync(size);
						rd.ReadBytes(buf);
					}
					Api.Diag("图片压缩 " + w + "x" + h + " -> " + nw + "x" + nh + "  " + buf.Length + " 字节");
					return buf;
				}
			}
		}
		catch (Exception ex)
		{
			Api.Err("压缩失败，改用原图: " + ex.Message);
			return null;
		}
	}

	/// 发视频（kind=video，走文件上传通道）
	private async void PickVideo()
	{
		try
		{
			Windows.Storage.Pickers.FileOpenPicker picker =
				new Windows.Storage.Pickers.FileOpenPicker();
			picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;
			picker.FileTypeFilter.Add(".mp4");
			picker.FileTypeFilter.Add(".mov");
			picker.FileTypeFilter.Add(".avi");
			picker.FileTypeFilter.Add(".mkv");
			picker.FileTypeFilter.Add(".3gp");
			Windows.Storage.StorageFile file = await picker.PickSingleFileAsync();
			if (file == null) { return; }
			_status.Text = "发送中…";
			byte[] data;
			using (Stream src = await file.OpenStreamForReadAsync())
			{
				MemoryStream ms = new MemoryStream();
				await src.CopyToAsync(ms);
				data = ms.ToArray();
			}
			if (data.Length > 60 * 1024 * 1024)
			{
				_status.Text = "视频太大（超过 60MB），请用文件方式发送";
				return;
			}
			Api.UploadAttachment(data, file.Name, delegate(string path, long size)
			{
				if (string.IsNullOrEmpty(path))
				{
					UwpCompat.UiPost(delegate { _status.Text = "上传失败"; });
					return;
				}
				Api.SendMedia(_convId, "video", path, file.Name,
					(size <= 0) ? data.Length : size, delegate
				{
					UwpCompat.UiPost(delegate
					{
						_status.Text = "";
						_forceBottom = true;
						_lastSig = 0L;
						Poll();
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate { _status.Text = "发送失败：" + err2; });
				});
			}, delegate(string err3)
			{
				UwpCompat.UiPost(delegate { _status.Text = "上传失败：" + err3; });
			}, null);
		}
		catch (Exception ex)
		{
			_status.Text = "选视频失败：" + ex.Message;
			Api.Err("PickVideo 失败: " + ex.Message);
		}
	}

	/// 发文件：与发图同一套「界面先行」——先出气泡，再上传发送，失败留原地可重试。
	private async void PickFile()
	{
		try
		{
			Windows.Storage.Pickers.FileOpenPicker picker =
				new Windows.Storage.Pickers.FileOpenPicker();
			picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
			picker.FileTypeFilter.Add("*");
			Windows.Storage.StorageFile file = await picker.PickSingleFileAsync();
			if (file == null)
			{
				return;
			}
			byte[] data;
			using (Stream src = await file.OpenStreamForReadAsync())
			{
				MemoryStream ms = new MemoryStream();
				await src.CopyToAsync(ms);
				data = ms.ToArray();
			}
			string fname = file.Name;
			_status.Text = "发送中…";
			Api.UploadAttachment(data, fname, delegate(string path, long size)
			{
				if (string.IsNullOrEmpty(path))
				{
					UwpCompat.UiPost(delegate { _status.Text = "上传失败"; });
					return;
				}
				Api.SendMedia(_convId, "file", path, fname,
					(size <= 0) ? data.Length : size, delegate
				{
					UwpCompat.UiPost(delegate
					{
						_status.Text = "";
						_forceBottom = true;
						_lastSig = 0L;
						Poll();
					});
				}, delegate(string err2)
				{
					UwpCompat.UiPost(delegate { _status.Text = "发送失败：" + err2; });
				});
			}, delegate(string err3)
			{
				UwpCompat.UiPost(delegate { _status.Text = "上传失败：" + err3; });
			}, null);
		}
		catch (Exception ex)
		{
			_status.Text = "选文件失败：" + ex.Message;
			Api.Err("PickFile 失败: " + ex.Message);
		}
	}

	private async void PickPhoto()
	{
		// 图片发送与文字同一套「界面先行」模型：
		//   选完图 → 立刻在列表末尾画出一个和真实图片消息同样外观的气泡（本地预览）
		//   → 上传 → 发送 → 成功后由 Poll 换成真消息
		// 上传/发送失败时**气泡留在原地**，显示「发送失败 · 点按重试」，不会消失。
		try
		{
			Windows.Storage.Pickers.FileOpenPicker picker =
				new Windows.Storage.Pickers.FileOpenPicker();
			picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary;
			picker.FileTypeFilter.Add(".jpg");
			picker.FileTypeFilter.Add(".jpeg");
			picker.FileTypeFilter.Add(".png");
			Windows.Storage.StorageFile file = await picker.PickSingleFileAsync();
			if (file == null)
			{
				return;
			}

			// 先压缩再上传：原图动辄 3~5MB，上传慢、对方加载更慢
			byte[] data = await CompressImage(file, 1600, 0.82f);
			if (data == null || data.Length == 0)
			{
				// 压缩失败才退回原图
				using (Stream src = await file.OpenStreamForReadAsync())
				{
					MemoryStream ms = new MemoryStream();
					await src.CopyToAsync(ms);
					data = ms.ToArray();
				}
			}
			BitmapImage preview = new BitmapImage();
			try
			{
				using (Stream src2 = await file.OpenStreamForReadAsync())
				{
					await preview.SetSourceAsync(src2.AsRandomAccessStream());
				}
			}
			catch (Exception exPrev)
			{
				Api.Err("预览解码失败: " + exPrev.Message);
			}

			PendingPhoto pp = new PendingPhoto();
			pp.data = data;
			pp.preview = preview;
			pp.failed = false;
			pp.status = "发送中…";
			_pendingPhotos.Add(pp);

			// 立刻画出来，并贴底
			try
			{
				pp.ui = PendingPhotoBubble(pp);
				_bubbles.Items.Add(pp.ui);
			}
			catch (Exception exUi)
			{
				Api.Err("图片本地气泡失败: " + exUi.Message);
			}
			_forceBottom = true;
			_atBottom = true;
			_lastSig = 0L;
			ScrollToBottomSoon();

			SendPendingPhoto(pp);
		}
		catch (Exception ex)
		{
			_status.Text = "选图失败：" + ex.Message;
			Api.Err("PickPhoto 失败: " + ex.Message);
		}
	}


	private void DoSend()
	{
		string text = _input.Text.Trim();
		if (text.Length == 0)
		{
			return;
		}
		if (_convId <= 0)
		{
			_status.Text = "会话还没打开";
			return;
		}

		// 【前端先行】先把消息画到界面上，再发网络请求。
		// 之前是清空输入框、等 POST 回来才 Poll() —— 中间几百毫秒界面毫无变化，
		// 用户以为没发出去，接着被动刷新又把位置搞乱。
		PendingText pt = new PendingText();
		pt.text = text;
		pt.quote_id = (_replyTo != null && _replyTo.msg_id > 0) ? _replyTo.msg_id : 0;
		pt.stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
		pt.failed = false;
		_pendingText.Add(pt);

		_input.Text = "";
		if (_mentionPanel != null) { _mentionPanel.Visibility = Visibility.Collapsed; }
		if (_emojiPanel != null) { _emojiPanel.Visibility = Visibility.Collapsed; }
		_forceBottom = true;
		_atBottom = true;

		// 立刻插到列表末尾（不等渲染循环）
		try
		{
			pt.ui = PendingBubble(pt);
			_bubbles.Items.Add(pt.ui);
			// 【不要在这里重置 _lastSig】
			// 置 0 会让紧接着的 Poll 全量重建（Children.Clear），
			// 把刚挂上、正在播 PopIn 动画的气泡当场清掉重画 —— 动画等于没播。
			Ui.PopIn(pt.ui);
			ScrollToBottomSoon();
		}
		catch (Exception exUi)
		{
			Api.Err("DoSend 本地气泡失败: " + exUi.Message);
		}

		SendPendingText(pt);
	}
}
public class NewChatPage : Page
{
	private readonly StackPanel _results = new StackPanel();

	public NewChatPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected O, but got Unknown
		//IL_00a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Expected O, but got Unknown
		//IL_00cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e9: Expected O, but got Unknown
		//IL_00eb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0103: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Expected O, but got Unknown
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		//IL_012e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0135: Expected O, but got Unknown
		//IL_0137: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_014f: Expected O, but got Unknown
		//IL_017d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0184: Expected O, but got Unknown
		//IL_01dd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e4: Expected O, but got Unknown
		//IL_023a: Unknown result type (might be due to invalid IL or missing references)
		//IL_025e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0265: Expected O, but got Unknown
		//IL_0301: Unknown result type (might be due to invalid IL or missing references)
		//IL_030b: Expected O, but got Unknown
		NewChatPage newChatPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", "新消息", out scroll, out body);
		TextBlock st = Ui.Status(body);
		MField q = new MField("搜索联系人和群聊", secret: false);
		((Panel)body).Children.Add((UIElement)(object)q.Root);
		Grid val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
		Grid val2 = val;
		ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
		ColumnDefinition val3 = new ColumnDefinition();
		val3.Width = GridLength.Auto;
		columnDefinitions.Add(val3);
		ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val3);
		ColumnDefinitionCollection columnDefinitions3 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = GridLength.Auto;
		columnDefinitions3.Add(val3);
		Border val4 = new Border();
		((FrameworkElement)val4).Width = 52.0;
		((FrameworkElement)val4).Height = 52.0;
		val4.Background = Theme.Accent;
		TextBlock val5 = new TextBlock();
		val5.Text = "+";
		val5.FontSize = 27.0;
		val5.Foreground = Theme.Text;
		((FrameworkElement)val5).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
		val4.Child = (UIElement)(object)val5;
		Border val6 = val4;
		Grid.SetColumn((FrameworkElement)(object)val6, 0);
		((Panel)val2).Children.Add((UIElement)(object)val6);
		val5 = new TextBlock();
		val5.Text = "新建群聊";
		val5.FontSize = 25.0;
		val5.Foreground = Theme.Text;
		((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
		((FrameworkElement)val5).Margin = new Thickness(17.0, 0.0, 0.0, 0.0);
		TextBlock val7 = val5;
		Grid.SetColumn((FrameworkElement)(object)val7, 1);
		((Panel)val2).Children.Add((UIElement)(object)val7);
		val5 = new TextBlock();
		val5.Text = "›";
		val5.FontSize = 27.0;
		val5.Foreground = Theme.Dim;
		((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
		TextBlock val8 = val5;
		Grid.SetColumn((FrameworkElement)(object)val8, 2);
		((Panel)val2).Children.Add((UIElement)(object)val8);
		((Panel)body).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val2, delegate
		{
			Nav.To((Page)(object)new CreateGroupPage());
		}));
		((Panel)body).Children.Add((UIElement)(object)_results);
		q.Text.TextChanged += (TextChangedEventHandler)delegate
		{
			string text = q.Value.Trim();
			if (text.Length == 0)
			{
				((Panel)newChatPage._results).Children.Clear();
				st.Text = "";
			}
			else
			{
				newChatPage.DoFind(text, st);
			}
		};
		((UserControl)this).Content = (UIElement)(object)content;
	}

	private void DoFind(string query, TextBlock st)
	{
		((Panel)_results).Children.Clear();
		st.Text = "搜索中…";
		Api.Action("find&q=" + Uri.EscapeDataString(query), delegate(string resp)
		{
			List<Friend> list = new List<Friend>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(resp);
				List<object> list2 = Json.Arr(d, "users");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "found");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Friend.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_009c: Unknown result type (might be due to invalid IL or missing references)
				//IL_00a3: Expected O, but got Unknown
				//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
				//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
				//IL_00e3: Expected O, but got Unknown
				//IL_00ef: Unknown result type (might be due to invalid IL or missing references)
				//IL_0106: Unknown result type (might be due to invalid IL or missing references)
				//IL_010d: Expected O, but got Unknown
				//IL_010f: Unknown result type (might be due to invalid IL or missing references)
				//IL_0120: Unknown result type (might be due to invalid IL or missing references)
				//IL_0127: Expected O, but got Unknown
				//IL_012e: Unknown result type (might be due to invalid IL or missing references)
				//IL_0135: Expected O, but got Unknown
				//IL_0179: Unknown result type (might be due to invalid IL or missing references)
				//IL_0180: Expected O, but got Unknown
				//IL_01d9: Unknown result type (might be due to invalid IL or missing references)
				//IL_01e0: Expected O, but got Unknown
				//IL_022f: Unknown result type (might be due to invalid IL or missing references)
				//IL_025f: Unknown result type (might be due to invalid IL or missing references)
				//IL_0276: Unknown result type (might be due to invalid IL or missing references)
				//IL_0280: Expected O, but got Unknown
				((Panel)_results).Children.Clear();
				if (list.Count == 0)
				{
					st.Text = "没有找到“" + query + "”。";
					return;
				}
				st.Text = "";
				foreach (Friend item2 in list)
				{
					Friend ff = item2;
					Grid val = new Grid();
					((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
					Grid val2 = val;
					ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
					ColumnDefinition val3 = new ColumnDefinition();
					val3.Width = new GridLength(1.0, (GridUnitType)2);
					columnDefinitions.Add(val3);
					ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
					val3 = new ColumnDefinition();
					val3.Width = GridLength.Auto;
					columnDefinitions2.Add(val3);
					StackPanel val4 = new StackPanel();
					UIElementCollection children = ((Panel)val4).Children;
					TextBlock val5 = new TextBlock();
					val5.Text = ff.DisplayName();
					val5.FontSize = 25.0;
					val5.Foreground = Theme.Text;
					val5.TextTrimming = (TextTrimming)2;
					children.Add((UIElement)(object)val5);
					UIElementCollection children2 = ((Panel)val4).Children;
					val5 = new TextBlock();
					val5.Text = "ID " + ff.user_id;
					val5.FontSize = 16.0;
					val5.Foreground = Theme.Dim;
					children2.Add((UIElement)(object)val5);
					Grid.SetColumn((FrameworkElement)(object)val4, 0);
					((Panel)val2).Children.Add((UIElement)(object)val4);
					Button val6 = new Button();
					((ContentControl)val6).Content = "加好友";
					((FrameworkElement)val6).Height = 46.0;
					((Control)val6).FontSize = 17.0;
					((Control)val6).Background = Theme.Accent;
					((Control)val6).Foreground = Theme.Text;
					((Control)val6).BorderThickness = new Thickness(0.0);
					((Control)val6).Padding = new Thickness(16.0, 0.0, 16.0, 0.0);
					Button val7 = val6;
					((ButtonBase)val7).Click += (RoutedEventHandler)delegate
					{
						// 点完立刻反馈：灰底白字，且禁止重复提交
						val7.IsEnabled = false;
						((ContentControl)val7).Content = "发送中…";
						((Control)val7).Background = Theme.Dim;
						Api.ActionPost("request", new Dictionary<string, object>
						{
							{ "to_id", ff.user_id },
							{
								"note",
								"你好，我是 " + ((Api.Me == null) ? "SChat 用户" : Api.Me.username)
							}
						}, delegate
						{
							UwpCompat.UiPost(delegate
							{
								st.Text = "好友申请已发出";
								((ContentControl)val7).Content = "已发送";
								((Control)val7).Background = Theme.Dim;
								((Control)val7).Foreground = Theme.Text;
								val7.IsEnabled = false;
							});
						}, delegate(string e3)
						{
							UwpCompat.UiPost(delegate
							{
								// 失败要还原，否则按钮永远灰着，用户没法重试
								st.Text = "发送失败：" + e3;
								((ContentControl)val7).Content = "加好友";
								((Control)val7).Background = Theme.Accent;
								val7.IsEnabled = true;
							});
						});
					};
					Grid.SetColumn((FrameworkElement)(object)val7, 1);
					((Panel)val2).Children.Add((UIElement)(object)val7);
					((Panel)_results).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val2, delegate
					{
						ChatPage.CurrentConv = 0;
						ChatPage.CurrentPeer = ff.user_id;
						ChatPage.CurrentTitle = ff.DisplayName();
						Nav.To((Page)(object)new ChatPage());
					}));
				}
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "搜索失败：" + err;
			});
		});
	}
}
public class CreateGroupPage : Page
{
	private readonly List<int> _selected = new List<int>();

	private readonly TextBlock _picked;

	private readonly StackPanel _list = new StackPanel();

	private readonly TextBlock _st;

	public CreateGroupPage()
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected O, but got Unknown
		//IL_00a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Expected O, but got Unknown
		//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_011d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0124: Expected O, but got Unknown
		//IL_0172: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a7: Expected O, but got Unknown
		//IL_01f6: Unknown result type (might be due to invalid IL or missing references)
		//IL_022e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0245: Unknown result type (might be due to invalid IL or missing references)
		//IL_024f: Expected O, but got Unknown
		//IL_026b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0275: Expected O, but got Unknown
		CreateGroupPage createGroupPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("群聊", "新建群聊", out scroll, out body);
		MField name = new MField("群名称", secret: false);
		((Panel)body).Children.Add((UIElement)(object)name.Root);
		TextBlock val = new TextBlock();
		val.Text = "已选 0 人";
		val.FontSize = 19.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		_picked = val;
		((Panel)body).Children.Add((UIElement)(object)_picked);
		UIElementCollection children = ((Panel)body).Children;
		val = new TextBlock();
		val.Text = "你将担任群主";
		val.FontSize = 16.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 2.0, 0.0, 10.0);
		children.Add((UIElement)(object)val);
		_st = Ui.Status(body);
		((Panel)body).Children.Add((UIElement)(object)_list);
		Button val2 = new Button();
		((ContentControl)val2).Content = "创建群聊";
		((FrameworkElement)val2).Height = 72.0;
		((Control)val2).FontSize = 25.0;
		((Control)val2).Background = Theme.Accent;
		((Control)val2).Foreground = Theme.Text;
		((Control)val2).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val2).HorizontalAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val2).Margin = new Thickness(0.0, 16.0, 0.0, 0.0);
		Button val3 = val2;
		((ButtonBase)val3).Click += (RoutedEventHandler)delegate
		{
			string text = name.Value.Trim();
			if (text.Length == 0)
			{
				createGroupPage._st.Text = "先填群名称";
			}
			else if (createGroupPage._selected.Count == 0)
			{
				createGroupPage._st.Text = "至少选一个成员";
			}
			else
			{
				createGroupPage._st.Text = "创建中…";
				List<string> list = new List<string>();
				foreach (int item in createGroupPage._selected)
				{
					list.Add(item.ToString());
				}
				Api.ActionPost("group", new Dictionary<string, object>
				{
					{ "title", text },
					{
						"members",
						string.Join(",", list.ToArray())
					}
				}, delegate(string resp)
				{
					UwpCompat.UiPost(delegate
					{
						Dictionary<string, object> d = new Dictionary<string, object>();
						try
						{
							d = Json.ParseObject(resp);
						}
						catch
						{
						}
						string text2 = Json.Str(d, "error");
						if (text2 != "")
						{
							createGroupPage._st.Text = "创建失败：" + text2;
						}
						else
						{
							Nav.To((Page)(object)new ChatListPage());
						}
					});
				}, delegate(string e2)
				{
					UwpCompat.UiPost(delegate
					{
						createGroupPage._st.Text = "创建失败：" + e2;
					});
				});
			}
		};
		((Panel)body).Children.Add((UIElement)(object)val3);
		((UserControl)this).Content = (UIElement)(object)content;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			createGroupPage.LoadFriends();
		};
	}

	private void LoadFriends()
	{
		_st.Text = "载入联系人…";
		Api.Action("friends", delegate(string body)
		{
			List<Friend> list = new List<Friend>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				List<object> list2 = Json.Arr(d, "friends");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "users");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Friend.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_007d: Unknown result type (might be due to invalid IL or missing references)
				//IL_0084: Expected O, but got Unknown
				//IL_00aa: Unknown result type (might be due to invalid IL or missing references)
				//IL_00bd: Unknown result type (might be due to invalid IL or missing references)
				//IL_00c4: Expected O, but got Unknown
				//IL_00d0: Unknown result type (might be due to invalid IL or missing references)
				//IL_00e7: Unknown result type (might be due to invalid IL or missing references)
				//IL_00ee: Expected O, but got Unknown
				//IL_00f0: Unknown result type (might be due to invalid IL or missing references)
				//IL_0101: Unknown result type (might be due to invalid IL or missing references)
				//IL_0108: Expected O, but got Unknown
				//IL_010f: Unknown result type (might be due to invalid IL or missing references)
				//IL_0116: Expected O, but got Unknown
				//IL_015a: Unknown result type (might be due to invalid IL or missing references)
				//IL_0161: Expected O, but got Unknown
				//IL_01ac: Unknown result type (might be due to invalid IL or missing references)
				//IL_01b3: Expected O, but got Unknown
				((Panel)_list).Children.Clear();
				if (list.Count == 0)
				{
					_st.Text = "还没有好友可选";
					return;
				}
				_st.Text = "";
				foreach (Friend item2 in list)
				{
					Friend ff = item2;
					Grid val = new Grid();
					((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
					Grid val2 = val;
					ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
					ColumnDefinition val3 = new ColumnDefinition();
					val3.Width = new GridLength(1.0, (GridUnitType)2);
					columnDefinitions.Add(val3);
					ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
					val3 = new ColumnDefinition();
					val3.Width = GridLength.Auto;
					columnDefinitions2.Add(val3);
					StackPanel val4 = new StackPanel();
					UIElementCollection children = ((Panel)val4).Children;
					TextBlock val5 = new TextBlock();
					val5.Text = ff.DisplayName();
					val5.FontSize = 27.0;
					val5.Foreground = Theme.Text;
					val5.TextTrimming = (TextTrimming)2;
					children.Add((UIElement)(object)val5);
					UIElementCollection children2 = ((Panel)val4).Children;
					val5 = new TextBlock();
					val5.Text = ff.username;
					val5.FontSize = 17.0;
					val5.Foreground = Theme.Dim;
					children2.Add((UIElement)(object)val5);
					Grid.SetColumn((FrameworkElement)(object)val4, 0);
					((Panel)val2).Children.Add((UIElement)(object)val4);
					val5 = new TextBlock();
					val5.Text = "";
					val5.FontSize = 19.0;
					val5.Foreground = Theme.Accent;
					((FrameworkElement)val5).VerticalAlignment = (VerticalAlignment)1;
					TextBlock mark = val5;
					Grid.SetColumn((FrameworkElement)(object)mark, 1);
					((Panel)val2).Children.Add((UIElement)(object)mark);
					((Panel)_list).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val2, delegate
					{
						if (_selected.Contains(ff.user_id))
						{
							_selected.Remove(ff.user_id);
							mark.Text = "";
						}
						else
						{
							_selected.Add(ff.user_id);
							mark.Text = "✓";
						}
						_picked.Text = "已选 " + _selected.Count + " 人";
					}));
				}
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = "载入失败：" + err;
			});
		});
	}
}
public class GroupInfoPage : Page
{
	public static int ConvId;

	private readonly StackPanel _members = new StackPanel();

	private readonly TextBlock _st;

	private ChatItem _chat;

	public GroupInfoPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected O, but got Unknown
		//IL_0086: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Expected O, but got Unknown
		//IL_00e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_024d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0254: Expected O, but got Unknown
		//IL_027a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0297: Unknown result type (might be due to invalid IL or missing references)
		//IL_029e: Expected O, but got Unknown
		//IL_02aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0373: Unknown result type (might be due to invalid IL or missing references)
		//IL_037a: Expected O, but got Unknown
		//IL_0381: Unknown result type (might be due to invalid IL or missing references)
		//IL_0388: Expected O, but got Unknown
		//IL_0394: Unknown result type (might be due to invalid IL or missing references)
		//IL_03ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_03b3: Expected O, but got Unknown
		//IL_03b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_0400: Unknown result type (might be due to invalid IL or missing references)
		//IL_040a: Expected O, but got Unknown
		GroupInfoPage groupInfoPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid val = Ui.Scaffold("群聊", "群信息", out scroll, out body);
		_st = Ui.Status(body);
		Ui.SectionTitle(body, "群公告");
		TextBlock val2 = new TextBlock();
		val2.Text = "no announcement yet.";
		val2.FontSize = 21.0;
		val2.Foreground = Theme.Text;
		val2.TextWrapping = (TextWrapping)2;
		((FrameworkElement)val2).Margin = new Thickness(0.0, 2.0, 0.0, 10.0);
		TextBlock announce = val2;
		((Panel)body).Children.Add((UIElement)(object)announce);
		((Panel)body).Children.Add((UIElement)(object)GroupToggle("消息免打扰", delegate
		{
			groupInfoPage.DoToggle("mute");
		}));
		// 「全员禁言」已移除：服务端没有 muteall 这个 action（WRITE_ROUTES 里只有
		// pin / mute / rename / announce / setadmin / leave / dissolve），
		// 之前点它必定返回「写入失败」——宁可没有，也不能给个假开关。
		((Panel)body).Children.Add((UIElement)(object)GroupToggle("置顶会话", delegate
		{
			groupInfoPage.DoToggle("pin");
		}));
		Ui.SectionTitle(body, "成员");
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("长按成员可设为/取消管理员", 12.0, Theme.Dim));
		((Panel)body).Children.Add((UIElement)(object)_members);
		Ui.SectionTitle(body, "操作");
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("群名称", delegate
		{
			groupInfoPage.Rename();
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("聊天背景", delegate
		{
			groupInfoPage.SetBg();
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("转让群主", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			UwpCompat.Alert("转让群主", "把群主交给其他人（WP8.1 端暂只做提示，需要在安卓端完成转让）。");
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("退出群聊", delegate
		{
			UwpCompat.Confirm("退出群聊", "退出后将不再收到该群消息，确定？", delegate
			{
				Api.ActionPost("leave", new Dictionary<string, object> { { "conv_id", ConvId } },
					delegate
					{
						UwpCompat.UiPost(delegate
						{
							Nav.Reset();
							Nav.To((Page)(object)new ChatListPage());
						});
					}, delegate(string e9)
					{
						UwpCompat.UiPost(delegate { _st.Text = "退出失败：" + e9; });
					});
			});
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("解散群聊", delegate
		{
			UwpCompat.Confirm("解散群聊", "解散后所有成员都会失去这个群，不可恢复。确定？", delegate
			{
				Api.ActionPost("dissolve", new Dictionary<string, object> { { "conv_id", ConvId } },
					delegate
					{
						UwpCompat.UiPost(delegate
						{
							Nav.Reset();
							Nav.To((Page)(object)new ChatListPage());
						});
					}, delegate(string e10)
					{
						UwpCompat.UiPost(delegate { _st.Text = "解散失败：" + e10; });
					});
			});
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("清空聊天记录", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0011: Invalid comparison between Unknown and I4
			UwpCompat.Confirm("清空聊天记录", "从这台设备上删除全部消息，确定？", delegate
				{
				groupInfoPage._st.Text = "已清空本地记录";
			});
		}));
		Grid val3 = new Grid();
		((FrameworkElement)val3).Margin = new Thickness(6.0, 4.0, 6.0, 8.0);
		Grid val4 = val3;
		for (int i = 0; i < 3; i++)
		{
			ColumnDefinitionCollection columnDefinitions = val4.ColumnDefinitions;
			ColumnDefinition val5 = new ColumnDefinition();
			val5.Width = new GridLength(1.0, (GridUnitType)2);
			columnDefinitions.Add(val5);
		}
		Button val6 = BarBtn("✎", "编辑", delegate
		{
			groupInfoPage.EditAnnounce(announce);
		});
		Button val7 = BarBtn("+", "添加", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			UwpCompat.Alert("添加成员", "添加成员需要在安卓端选定后同步。");
		});
		Button val8 = BarBtn("←", "退群", delegate
		{
			groupInfoPage.Leave(dissolve: false);
		});
		Grid.SetColumn((FrameworkElement)(object)val6, 0);
		((Panel)val4).Children.Add((UIElement)(object)val6);
		Grid.SetColumn((FrameworkElement)(object)val7, 1);
		((Panel)val4).Children.Add((UIElement)(object)val7);
		Grid.SetColumn((FrameworkElement)(object)val8, 2);
		((Panel)val4).Children.Add((UIElement)(object)val8);
		Grid val9 = new Grid();
		RowDefinitionCollection rowDefinitions = val9.RowDefinitions;
		RowDefinition val10 = new RowDefinition();
		val10.Height = new GridLength(1.0, (GridUnitType)2);
		rowDefinitions.Add(val10);
		RowDefinitionCollection rowDefinitions2 = val9.RowDefinitions;
		val10 = new RowDefinition();
		val10.Height = GridLength.Auto;
		rowDefinitions2.Add(val10);
		Grid.SetRow((FrameworkElement)(object)val, 0);
		((Panel)val9).Children.Add((UIElement)(object)val);
		Grid.SetRow((FrameworkElement)(object)val4, 1);
		((Panel)val9).Children.Add((UIElement)(object)val4);
		((UserControl)this).Content = (UIElement)(object)val9;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			groupInfoPage.Load();
		};
	}

	private static Button BarBtn(string glyph, string label, Action onClick)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Expected O, but got Unknown
		//IL_005c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Expected O, but got Unknown
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c6: Expected O, but got Unknown
		//IL_00e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_010c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)1;
		StackPanel val2 = val;
		UIElementCollection children = ((Panel)val2).Children;
		TextBlock val3 = new TextBlock();
		val3.Text = glyph;
		val3.FontSize = 26.0;
		val3.Foreground = Theme.Text;
		((FrameworkElement)val3).HorizontalAlignment = (HorizontalAlignment)1;
		children.Add((UIElement)(object)val3);
		UIElementCollection children2 = ((Panel)val2).Children;
		val3 = new TextBlock();
		val3.Text = label;
		val3.FontSize = 13.0;
		val3.Foreground = Theme.Dim;
		((FrameworkElement)val3).HorizontalAlignment = (HorizontalAlignment)1;
		((FrameworkElement)val3).Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		children2.Add((UIElement)(object)val3);
		Button val4 = new Button();
		((ContentControl)val4).Content = val2;
		((Control)val4).Background = Theme.Transparent;
		((Control)val4).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val4).Height = 64.0;
		Button val5 = val4;
		((ButtonBase)val5).Click += (RoutedEventHandler)delegate
		{
			onClick();
		};
		return val5;
	}

	private CheckBox GroupToggle(string label, Action onToggle)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0059: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		//IL_007e: Expected O, but got Unknown
		//IL_0086: Unknown result type (might be due to invalid IL or missing references)
		//IL_0090: Expected O, but got Unknown
		CheckBox val = new CheckBox();
		((ContentControl)val).Content = label;
		((Control)val).FontSize = 23.0;
		((Control)val).Foreground = Theme.Text;
		((FrameworkElement)val).Margin = new Thickness(0.0, 8.0, 0.0, 8.0);
		CheckBox val2 = val;
		bool suppress = false;
		((ToggleButton)val2).Checked += (RoutedEventHandler)delegate
		{
			if (!suppress)
			{
				onToggle();
			}
		};
		((ToggleButton)val2).Unchecked += (RoutedEventHandler)delegate
		{
			if (!suppress)
			{
				onToggle();
			}
		};
		return val2;
	}

	private void DoToggle(string kind)
	{
		Dictionary<string, object> dictionary = new Dictionary<string, object>();
		dictionary.Add("conv_id", ConvId);
		Dictionary<string, object> fields = dictionary;
		Api.ActionPost((kind == "pin") ? "pin" : ((!(kind == "muteall")) ? "mute" : "muteall"), fields, delegate
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = "已更新";
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = "失败：" + err;
			});
		});
	}

	private void Rename()
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0013: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Expected O, but got Unknown
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Unknown result type (might be due to invalid IL or missing references)
		//IL_0057: Expected O, but got Unknown
		//IL_00a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00be: Expected O, but got Unknown
		//IL_0118: Unknown result type (might be due to invalid IL or missing references)
		//IL_0146: Unknown result type (might be due to invalid IL or missing references)
		//IL_014d: Expected O, but got Unknown
		//IL_019c: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Expected O, but got Unknown
		//IL_0223: Unknown result type (might be due to invalid IL or missing references)
		//IL_022d: Expected O, but got Unknown
		Grid val = new Grid();
		StackPanel val2 = new StackPanel();
		((FrameworkElement)val2).Margin = new Thickness(12.0, 24.0, 12.0, 24.0);
		StackPanel val3 = val2;
		UIElementCollection children = ((Panel)val3).Children;
		TextBlock val4 = new TextBlock();
		val4.Text = "群名称";
		val4.FontSize = 34.0;
		val4.Foreground = Theme.Text;
		((FrameworkElement)val4).Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
		children.Add((UIElement)(object)val4);
		TextBox val5 = new TextBox();
		((Control)val5).FontSize = 23.0;
		val5.Text = ((_chat == null) ? "" : _chat.title);
		((Control)val5).Background = Theme.Card;
		((Control)val5).Foreground = Theme.Text;
		((Control)val5).BorderThickness = new Thickness(2.0);
		((Control)val5).BorderBrush = Theme.Dim;
		TextBox input = val5;
		((Panel)val3).Children.Add((UIElement)(object)input);
		Button val6 = new Button();
		((ContentControl)val6).Content = "保存";
		((FrameworkElement)val6).Height = 56.0;
		((Control)val6).FontSize = 21.0;
		((Control)val6).Background = Theme.Accent;
		((Control)val6).Foreground = Theme.Text;
		((Control)val6).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val6).HorizontalAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val6).Margin = new Thickness(0.0, 14.0, 0.0, 0.0);
		Button val7 = val6;
		((Panel)val3).Children.Add((UIElement)(object)val7);
		((Panel)val).Children.Add((UIElement)(object)val3);
		Popup val8 = new Popup();
		val8.Child = (UIElement)(object)val;
		val8.IsOpen = true;
		Popup popup = val8;
		((ButtonBase)val7).Click += (RoutedEventHandler)delegate
		{
			popup.IsOpen = false;
			Api.ActionPost("rename", new Dictionary<string, object>
			{
				{ "conv_id", ConvId },
				{
					"title",
					input.Text.Trim()
				}
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "已修改群名";
				});
			}, delegate(string err)
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "失败：" + err;
				});
			});
		};
	}

	private void SetBg()
	{
		string[] presets = new string[6] { "", "#1C1C1E", "#0A2A3A", "#2A1A2A", "#1A2A1A", "#2A2A1A" };
		string[] names = new string[6] { "默认", "深灰", "暗蓝", "暗紫", "暗绿", "暗黄" };
		Ui.ShowMenu(names, delegate(int idx)
		{
			Api.ActionPost("setbg", new Dictionary<string, object>
			{
				{ "conv_id", ConvId },
				{
					"bg",
					presets[idx]
				}
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "背景已设为「" + names[idx] + "」";
				});
			}, delegate(string err)
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "失败：" + err;
				});
			});
		});
	}

	private void SetAdmin(int userId, string name, bool on)
	{
		Api.ActionPost("setadmin", new Dictionary<string, object>
		{
			{ "conv_id", ConvId },
			{ "user_id", userId },
			{ "on", on }
		}, delegate
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = ((!on) ? "已取消管理员：" : "已设为管理员：") + name;
				Nav.To((Page)(object)new GroupInfoPage());
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = "失败：" + err;
			});
		});
	}

	private void EditAnnounce(TextBlock announce)
	{
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_001a: Expected O, but got Unknown
		//IL_001a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0020: Expected O, but got Unknown
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_0057: Unknown result type (might be due to invalid IL or missing references)
		//IL_005e: Expected O, but got Unknown
		//IL_00ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_00be: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c5: Expected O, but got Unknown
		//IL_0118: Unknown result type (might be due to invalid IL or missing references)
		//IL_0146: Unknown result type (might be due to invalid IL or missing references)
		//IL_014d: Expected O, but got Unknown
		//IL_019c: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Expected O, but got Unknown
		//IL_0223: Unknown result type (might be due to invalid IL or missing references)
		//IL_022d: Expected O, but got Unknown
		Grid val = new Grid();
		StackPanel val2 = new StackPanel();
		((FrameworkElement)val2).Margin = new Thickness(12.0, 24.0, 12.0, 24.0);
		StackPanel val3 = val2;
		UIElementCollection children = ((Panel)val3).Children;
		TextBlock val4 = new TextBlock();
		val4.Text = "群公告";
		val4.FontSize = 34.0;
		val4.Foreground = Theme.Text;
		((FrameworkElement)val4).Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
		children.Add((UIElement)(object)val4);
		TextBox val5 = new TextBox();
		((Control)val5).FontSize = 21.0;
		val5.AcceptsReturn = true;
		((FrameworkElement)val5).Height = 200.0;
		val5.TextWrapping = (TextWrapping)2;
		((Control)val5).Background = Theme.Card;
		((Control)val5).Foreground = Theme.Text;
		((Control)val5).BorderThickness = new Thickness(2.0);
		((Control)val5).BorderBrush = Theme.Dim;
		TextBox input = val5;
		((Panel)val3).Children.Add((UIElement)(object)input);
		Button val6 = new Button();
		((ContentControl)val6).Content = "保存";
		((FrameworkElement)val6).Height = 56.0;
		((Control)val6).FontSize = 21.0;
		((Control)val6).Background = Theme.Accent;
		((Control)val6).Foreground = Theme.Text;
		((Control)val6).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val6).HorizontalAlignment = (HorizontalAlignment)3;
		((FrameworkElement)val6).Margin = new Thickness(0.0, 14.0, 0.0, 0.0);
		Button val7 = val6;
		((Panel)val3).Children.Add((UIElement)(object)val7);
		((Panel)val).Children.Add((UIElement)(object)val3);
		Popup val8 = new Popup();
		val8.Child = (UIElement)(object)val;
		val8.IsOpen = true;
		Popup popup = val8;
		((ButtonBase)val7).Click += (RoutedEventHandler)delegate
		{
			popup.IsOpen = false;
			Api.ActionPost("announce", new Dictionary<string, object>
			{
				{ "conv_id", ConvId },
				{
					"text",
					input.Text.Trim()
				}
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					announce.Text = input.Text.Trim();
					_st.Text = "公告已更新";
				});
			}, delegate(string err)
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "失败：" + err;
				});
			});
		};
	}

	private void Leave(bool dissolve)
	{
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0031: Invalid comparison between Unknown and I4
		// 「取消 -> 直接返回」在异步对话框下要反过来：把确认后的动作放进回调。
		UwpCompat.Confirm((!dissolve) ? "退群" : "解散群聊",
			(!dissolve) ? "确定退出这个群？" : "解散后不可恢复，确定？",
			delegate
		{
			Api.ActionPost((!dissolve) ? "leave" : "dissolve", new Dictionary<string, object> { { "conv_id", ConvId } }, delegate
			{
				UwpCompat.UiPost(delegate
				{
					Nav.To((Page)(object)new ChatListPage());
				});
			}, delegate(string err)
			{
				UwpCompat.UiPost(delegate
				{
					_st.Text = "失败：" + err;
				});
			});
		});
	}

	private void Load()
	{
		Action<string> handleChats = delegate(string b2)
		{
			UwpCompat.UiPost(delegate
			{
				//IL_0107: Unknown result type (might be due to invalid IL or missing references)
				//IL_010e: Expected O, but got Unknown
				//IL_0134: Unknown result type (might be due to invalid IL or missing references)
				//IL_0149: Unknown result type (might be due to invalid IL or missing references)
				//IL_0150: Expected O, but got Unknown
				//IL_015c: Unknown result type (might be due to invalid IL or missing references)
				//IL_0174: Unknown result type (might be due to invalid IL or missing references)
				//IL_017b: Expected O, but got Unknown
				//IL_017d: Unknown result type (might be due to invalid IL or missing references)
				//IL_018e: Unknown result type (might be due to invalid IL or missing references)
				//IL_0195: Expected O, but got Unknown
				//IL_019c: Unknown result type (might be due to invalid IL or missing references)
				//IL_01a3: Expected O, but got Unknown
				//IL_01db: Unknown result type (might be due to invalid IL or missing references)
				//IL_01e2: Expected O, but got Unknown
				_st.Text = "";
				((Panel)_members).Children.Clear();
				try
				{
					Dictionary<string, object> d = Json.ParseObject(b2);
					foreach (object item in Json.Arr(d, "chats"))
					{
						if (item is Dictionary<string, object> d2 && ChatItem.PickInt(d2, "conv_id", "id") == ConvId)
						{
							_chat = ChatItem.FromJson(d2);
							{
								foreach (object item2 in Json.Arr(d2, "members"))
								{
									if (item2 is Dictionary<string, object> d3)
									{
										string un = Json.Str(d3, "username");
										bool flag = Json.Bool(d3, "admin");
										Grid val = new Grid();
										((FrameworkElement)val).Margin = new Thickness(0.0, 8.0, 0.0, 8.0);
										Grid val2 = val;
										ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
										ColumnDefinition val3 = new ColumnDefinition();
										val3.Width = new GridLength(1.0, (GridUnitType)2);
										columnDefinitions.Add(val3);
										ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
										val3 = new ColumnDefinition();
										val3.Width = GridLength.Auto;
										columnDefinitions2.Add(val3);
										StackPanel val4 = new StackPanel();
										UIElementCollection children = ((Panel)val4).Children;
										TextBlock val5 = new TextBlock();
										val5.Text = un;
										val5.FontSize = 25.0;
										val5.Foreground = Theme.Text;
										children.Add((UIElement)(object)val5);
										UIElementCollection children2 = ((Panel)val4).Children;
										val5 = new TextBlock();
										val5.Text = ((!flag) ? "成员" : "管理员");
										val5.FontSize = 16.0;
										val5.Foreground = Theme.Dim;
										children2.Add((UIElement)(object)val5);
										Grid.SetColumn((FrameworkElement)(object)val4, 0);
										((Panel)val2).Children.Add((UIElement)(object)val4);
										int muid = Json.Int(d3, "id");
										bool madmin = flag;
										((Panel)_members).Children.Add((UIElement)(object)Ui.HoldRow((UIElement)(object)val2, delegate
										{
										}, delegate
										{
											SetAdmin(muid, un, !madmin);
										}));
									}
								}
								break;
							}
						}
					}
				}
				catch
				{
				}
			});
		};
		Api.Action("chats", delegate(string b2)
		{
			handleChats(b2);
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				_st.Text = "载入失败：" + err;
			});
		});
		// 缓存优先：先把上次的会话信息/成员渲染出来
		if (Cache.Has("chats"))
		{
			handleChats(Cache.Get("chats"));
		}
	}
}
public class SearchPage : Page
{
	private readonly StackPanel _results = new StackPanel();

	private readonly List<ChatItem> _chats = new List<ChatItem>();

	public SearchPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected O, but got Unknown
		//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b2: Expected O, but got Unknown
		//IL_0101: Unknown result type (might be due to invalid IL or missing references)
		//IL_013e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Expected O, but got Unknown
		//IL_0157: Unknown result type (might be due to invalid IL or missing references)
		//IL_0161: Expected O, but got Unknown
		SearchPage searchPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("搜索", "搜索", out scroll, out body);
		TextBlock st = Ui.Status(body);
		MField q = new MField("联系人、群聊、消息", secret: false);
		((Panel)body).Children.Add((UIElement)(object)q.Root);
		Button val = new Button();
		((ContentControl)val).Content = "搜索";
		((FrameworkElement)val).Height = 60.0;
		((Control)val).FontSize = 23.0;
		((Control)val).Background = Theme.Accent;
		((Control)val).Foreground = Theme.Text;
		((Control)val).BorderThickness = new Thickness(0.0);
		((FrameworkElement)val).HorizontalAlignment = (HorizontalAlignment)3;
		Button val2 = val;
		((Panel)body).Children.Add((UIElement)(object)val2);
		((Panel)body).Children.Add((UIElement)(object)_results);
		((ButtonBase)val2).Click += (RoutedEventHandler)delegate
		{
			searchPage.DoSearch(q.Value.Trim(), st);
		};
		((UserControl)this).Content = (UIElement)(object)content;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			searchPage.Preload();
		};
	}

	private void Preload()
	{
		Api.Action("chats", delegate(string body)
		{
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "chats"))
				{
					if (item is Dictionary<string, object> d2)
					{
						_chats.Add(ChatItem.FromJson(d2));
					}
				}
			}
			catch
			{
			}
		}, null);
	}

	private void DoSearch(string query, TextBlock st)
	{
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Expected O, but got Unknown
		//IL_0079: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ea: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f1: Expected O, but got Unknown
		//IL_0117: Unknown result type (might be due to invalid IL or missing references)
		//IL_012c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0133: Expected O, but got Unknown
		//IL_013f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0157: Unknown result type (might be due to invalid IL or missing references)
		//IL_015e: Expected O, but got Unknown
		//IL_0160: Unknown result type (might be due to invalid IL or missing references)
		//IL_0171: Unknown result type (might be due to invalid IL or missing references)
		//IL_0178: Expected O, but got Unknown
		//IL_017f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0185: Expected O, but got Unknown
		//IL_0200: Unknown result type (might be due to invalid IL or missing references)
		//IL_0206: Expected O, but got Unknown
		//IL_0255: Unknown result type (might be due to invalid IL or missing references)
		//IL_025c: Expected O, but got Unknown
		//IL_02ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_02db: Unknown result type (might be due to invalid IL or missing references)
		//IL_02f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_02fd: Expected O, but got Unknown
		((Panel)_results).Children.Clear();
		if (query.Length == 0)
		{
			st.Text = "输入关键字再搜";
			return;
		}
		int num = 0;
		TextBlock val = new TextBlock();
		val.Text = "联系人";
		val.FontSize = 17.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 12.0, 0.0, 8.0);
		TextBlock val2 = val;
		((Panel)_results).Children.Add((UIElement)(object)val2);
		foreach (ChatItem chat in _chats)
		{
			if (chat.title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || chat.last_text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				ChatItem cc = chat;
				Grid val3 = new Grid();
				((FrameworkElement)val3).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
				Grid val4 = val3;
				ColumnDefinitionCollection columnDefinitions = val4.ColumnDefinitions;
				ColumnDefinition val5 = new ColumnDefinition();
				val5.Width = new GridLength(1.0, (GridUnitType)2);
				columnDefinitions.Add(val5);
				ColumnDefinitionCollection columnDefinitions2 = val4.ColumnDefinitions;
				val5 = new ColumnDefinition();
				val5.Width = GridLength.Auto;
				columnDefinitions2.Add(val5);
				StackPanel val6 = new StackPanel();
				UIElementCollection children = ((Panel)val6).Children;
				val = new TextBlock();
				val.Text = ((!(cc.title == "")) ? cc.title : ("会话 " + cc.conv_id));
				val.FontSize = 25.0;
				val.Foreground = Theme.Text;
				val.TextTrimming = (TextTrimming)2;
				children.Add((UIElement)(object)val);
				UIElementCollection children2 = ((Panel)val6).Children;
				val = new TextBlock();
				val.Text = cc.last_text;
				val.FontSize = 16.0;
				val.Foreground = Theme.Dim;
				val.TextTrimming = (TextTrimming)2;
				children2.Add((UIElement)(object)val);
				Grid.SetColumn((FrameworkElement)(object)val6, 0);
				((Panel)val4).Children.Add((UIElement)(object)val6);
				Button val7 = new Button();
				((ContentControl)val7).Content = "资料";
				((FrameworkElement)val7).Height = 44.0;
				((Control)val7).FontSize = 16.0;
				((Control)val7).Background = Theme.Card;
				((Control)val7).Foreground = Theme.Text;
				((Control)val7).BorderThickness = new Thickness(0.0);
				((Control)val7).Padding = new Thickness(14.0, 0.0, 14.0, 0.0);
				Button val8 = val7;
				((ButtonBase)val8).Click += (RoutedEventHandler)delegate
				{
					ChatPage.CurrentConv = cc.conv_id;
					ChatPage.CurrentTitle = cc.title;
					Nav.To((Page)(object)new ChatPage());
				};
				Grid.SetColumn((FrameworkElement)(object)val8, 1);
				((Panel)val4).Children.Add((UIElement)(object)val8);
				((Panel)_results).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val4, delegate
				{
					ChatPage.CurrentConv = cc.conv_id;
					ChatPage.CurrentTitle = cc.title;
					Nav.To((Page)(object)new ChatPage());
				}));
				num++;
			}
		}
		st.Text = ((num != 0) ? "" : ("没有找到“" + query + "”。"));
		Api.Action("search&q=" + Uri.EscapeDataString(query), delegate(string resp)
		{
			UwpCompat.UiPost(delegate
			{
				//IL_004b: Unknown result type (might be due to invalid IL or missing references)
				//IL_0052: Expected O, but got Unknown
				//IL_0078: Unknown result type (might be due to invalid IL or missing references)
				//IL_008d: Unknown result type (might be due to invalid IL or missing references)
				//IL_0094: Expected O, but got Unknown
				//IL_00d9: Unknown result type (might be due to invalid IL or missing references)
				//IL_00e0: Expected O, but got Unknown
				try
				{
					Dictionary<string, object> d = Json.ParseObject(resp);
					foreach (object item in Json.Arr(d, "hits"))
					{
						if (item is Dictionary<string, object> d2)
						{
							StackPanel val9 = new StackPanel();
							((FrameworkElement)val9).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
							StackPanel val10 = val9;
							UIElementCollection children3 = ((Panel)val10).Children;
							TextBlock val11 = new TextBlock();
							val11.Text = Json.Str(d2, "text");
							val11.FontSize = 21.0;
							val11.Foreground = Theme.Text;
							val11.TextWrapping = (TextWrapping)2;
							children3.Add((UIElement)(object)val11);
							UIElementCollection children4 = ((Panel)val10).Children;
							val11 = new TextBlock();
							val11.Text = "会话 " + Json.Int(d2, "conv_id");
							val11.FontSize = 16.0;
							val11.Foreground = Theme.Dim;
							children4.Add((UIElement)(object)val11);
							int cid = Json.Int(d2, "conv_id");
							((Panel)_results).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val10, delegate
							{
								ChatPage.CurrentConv = cid;
								ChatPage.CurrentTitle = "会话 " + cid;
								Nav.To((Page)(object)new ChatPage());
							}));
						}
					}
				}
				catch
				{
				}
			});
		}, null);
	}
}
public class RequestsPage : Page
{
	private readonly StackPanel _list = new StackPanel();

	public RequestsPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected O, but got Unknown
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a3: Expected O, but got Unknown
		RequestsPage requestsPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", "好友申请", out scroll, out body);
		TextBlock st = Ui.Status(body);
		((Panel)body).Children.Add((UIElement)(object)_list);
		((UserControl)this).Content = (UIElement)(object)content;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			requestsPage.Load(st);
		};
	}

	private void Load(TextBlock st)
	{
		st.Text = "载入中…";
		Api.Action("requests", delegate(string resp)
		{
			List<FriendRequest> list = new List<FriendRequest>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(resp);
				List<object> list2 = Json.Arr(d, "requests");
				if (list2.Count == 0)
				{
					list2 = Json.Arr(d, "pending");
				}
				foreach (object item in list2)
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(FriendRequest.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_0087: Unknown result type (might be due to invalid IL or missing references)
				//IL_008e: Expected O, but got Unknown
				//IL_00b4: Unknown result type (might be due to invalid IL or missing references)
				//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
				//IL_00ce: Expected O, but got Unknown
				//IL_00da: Unknown result type (might be due to invalid IL or missing references)
				//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
				//IL_00f8: Expected O, but got Unknown
				//IL_00fa: Unknown result type (might be due to invalid IL or missing references)
				//IL_0111: Unknown result type (might be due to invalid IL or missing references)
				//IL_0118: Expected O, but got Unknown
				//IL_011a: Unknown result type (might be due to invalid IL or missing references)
				//IL_012b: Unknown result type (might be due to invalid IL or missing references)
				//IL_0132: Expected O, but got Unknown
				//IL_0145: Unknown result type (might be due to invalid IL or missing references)
				//IL_014c: Expected O, but got Unknown
				//IL_0234: Unknown result type (might be due to invalid IL or missing references)
				//IL_023b: Expected O, but got Unknown
				//IL_028a: Unknown result type (might be due to invalid IL or missing references)
				//IL_02ba: Unknown result type (might be due to invalid IL or missing references)
				//IL_02d1: Unknown result type (might be due to invalid IL or missing references)
				//IL_02db: Expected O, but got Unknown
				//IL_02f0: Unknown result type (might be due to invalid IL or missing references)
				//IL_02f7: Expected O, but got Unknown
				//IL_0346: Unknown result type (might be due to invalid IL or missing references)
				//IL_0376: Unknown result type (might be due to invalid IL or missing references)
				//IL_03a6: Unknown result type (might be due to invalid IL or missing references)
				//IL_03bd: Unknown result type (might be due to invalid IL or missing references)
				//IL_03c7: Expected O, but got Unknown
				//IL_01e3: Unknown result type (might be due to invalid IL or missing references)
				//IL_01ea: Expected O, but got Unknown
				((Panel)_list).Children.Clear();
				if (list.Count == 0)
				{
					st.Text = "暂无好友申请。";
					return;
				}
				st.Text = "";
				foreach (FriendRequest item2 in list)
				{
					FriendRequest rr = item2;
					Grid val = new Grid();
					((FrameworkElement)val).Margin = new Thickness(0.0, 12.0, 0.0, 12.0);
					Grid val2 = val;
					ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
					ColumnDefinition val3 = new ColumnDefinition();
					val3.Width = new GridLength(1.0, (GridUnitType)2);
					columnDefinitions.Add(val3);
					ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
					val3 = new ColumnDefinition();
					val3.Width = GridLength.Auto;
					columnDefinitions2.Add(val3);
					ColumnDefinitionCollection columnDefinitions3 = val2.ColumnDefinitions;
					val3 = new ColumnDefinition();
					val3.Width = GridLength.Auto;
					columnDefinitions3.Add(val3);
					StackPanel val4 = new StackPanel();
					((FrameworkElement)val4).VerticalAlignment = (VerticalAlignment)1;
					StackPanel val5 = val4;
					UIElementCollection children = ((Panel)val5).Children;
					TextBlock val6 = new TextBlock();
					val6.Text = ((!(rr.from_name == "")) ? rr.from_name : ("用户 #" + rr.from_id));
					val6.FontSize = 27.0;
					val6.Foreground = Theme.Text;
					val6.TextTrimming = (TextTrimming)2;
					children.Add((UIElement)(object)val6);
					if (rr.note != "")
					{
						UIElementCollection children2 = ((Panel)val5).Children;
						val6 = new TextBlock();
						val6.Text = rr.note;
						val6.FontSize = 17.0;
						val6.Foreground = Theme.Dim;
						children2.Add((UIElement)(object)val6);
					}
					Grid.SetColumn((FrameworkElement)(object)val5, 0);
					((Panel)val2).Children.Add((UIElement)(object)val5);
					Button val7 = new Button();
					((ContentControl)val7).Content = "接受";
					((FrameworkElement)val7).Height = 52.0;
					((Control)val7).FontSize = 19.0;
					((Control)val7).Background = Theme.Accent;
					((Control)val7).Foreground = Theme.Text;
					((Control)val7).BorderThickness = new Thickness(0.0);
					((Control)val7).Padding = new Thickness(18.0, 0.0, 18.0, 0.0);
					Button val8 = val7;
					((ButtonBase)val8).Click += (RoutedEventHandler)delegate
					{
						Api.ActionPost("accept", new Dictionary<string, object> { { "id", rr.id } }, delegate
						{
							UwpCompat.UiPost(delegate
							{
								Load(st);
							});
						}, null);
					};
					Grid.SetColumn((FrameworkElement)(object)val8, 1);
					((Panel)val2).Children.Add((UIElement)(object)val8);
					val7 = new Button();
					((ContentControl)val7).Content = "拒绝";
					((FrameworkElement)val7).Height = 52.0;
					((Control)val7).FontSize = 19.0;
					((Control)val7).Background = Theme.Card;
					((Control)val7).Foreground = Theme.Text;
					((Control)val7).BorderThickness = new Thickness(0.0);
					((Control)val7).Padding = new Thickness(18.0, 0.0, 18.0, 0.0);
					((FrameworkElement)val7).Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
					Button val9 = val7;
					((ButtonBase)val9).Click += (RoutedEventHandler)delegate
					{
						Api.ActionPost("decline", new Dictionary<string, object> { { "id", rr.id } }, delegate
						{
							UwpCompat.UiPost(delegate
							{
								Load(st);
							});
						}, null);
					};
					Grid.SetColumn((FrameworkElement)(object)val9, 2);
					((Panel)val2).Children.Add((UIElement)(object)val9);
					((Panel)_list).Children.Add((UIElement)(object)val2);
				}
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "载入失败：" + err;
			});
		});
	}
}
public class SettingsPage : Page
{
	private static readonly string[] Accents = new string[20]
	{
		"青柠", "绿色", "翠绿", "青碧", "青色", "钴蓝", "靛蓝", "紫罗兰", "粉色", "品红",
		"绯红", "红色", "橙色", "琥珀", "黄色", "棕色", "橄榄", "钢灰", "藕紫", "赭石"
	};

	private static readonly string[] AccentHex = new string[20]
	{
		"#A4C400", "#60A917", "#008A00", "#00ABA9", "#1BA1E2", "#0050EF", "#6A00FF", "#AA00FF", "#F472D0", "#D80073",
		"#A20025", "#E51400", "#FA6800", "#F0A30A", "#E3C800", "#825A2C", "#6D8764", "#647687", "#76608A", "#87794E"
	};

	private readonly Pivot _pivot = new Pivot();

	private int _accentIndex;

	public SettingsPage()
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_000b: Expected O, but got Unknown
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Expected O, but got Unknown
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_002e: Expected O, but got Unknown
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004b: Expected O, but got Unknown
		//IL_0056: Unknown result type (might be due to invalid IL or missing references)
		//IL_006c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Expected O, but got Unknown
		//IL_0073: Unknown result type (might be due to invalid IL or missing references)
		//IL_0083: Unknown result type (might be due to invalid IL or missing references)
		//IL_0089: Expected O, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c7: Expected O, but got Unknown
		//IL_00fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0103: Expected O, but got Unknown
		//IL_0151: Unknown result type (might be due to invalid IL or missing references)
		((Control)this).Background = Theme.Bg;
		Grid val = new Grid();
		RowDefinitionCollection rowDefinitions = val.RowDefinitions;
		RowDefinition val2 = new RowDefinition();
		val2.Height = GridLength.Auto;
		rowDefinitions.Add(val2);
		RowDefinitionCollection rowDefinitions2 = val.RowDefinitions;
		val2 = new RowDefinition();
		val2.Height = new GridLength(1.0, (GridUnitType)2);
		rowDefinitions2.Add(val2);
		RowDefinitionCollection rowDefinitions3 = val.RowDefinitions;
		val2 = new RowDefinition();
		val2.Height = GridLength.Auto;
		rowDefinitions3.Add(val2);
		StackPanel val3 = new StackPanel();
		((FrameworkElement)val3).Margin = new Thickness(12.0, 26.0, 12.0, 4.0);
		StackPanel val4 = val3;
		UIElementCollection children = ((Panel)val4).Children;
		TextBlock val5 = new TextBlock();
		val5.Text = "设置";
		val5.FontSize = 69.0;
		val5.Foreground = Theme.Text;
		children.Add((UIElement)(object)val5);
		UIElementCollection children2 = ((Panel)val4).Children;
		val5 = new TextBlock();
		val5.Text = "设置";
		val5.FontSize = 20.0;
		val5.Foreground = Theme.Dim;
		((FrameworkElement)val5).Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
		children2.Add((UIElement)(object)val5);
		Grid.SetRow((FrameworkElement)(object)val4, 0);
		((Panel)val).Children.Add((UIElement)(object)val4);
		((ItemsControl)_pivot).Items.Add((object)Tab("个性化", BuildPersonalise()));
		((ItemsControl)_pivot).Items.Add((object)Tab("通知", BuildNotifications()));
		((ItemsControl)_pivot).Items.Add((object)Tab("黑名单", BuildBlocked()));
		((ItemsControl)_pivot).Items.Add((object)Tab("关于", BuildAbout()));
		Grid.SetRow((FrameworkElement)(object)_pivot, 1);
		((Panel)val).Children.Add((UIElement)(object)_pivot);
		// 底部返回键已移除：头部已有统一的 Ui.BackButton
		((UserControl)this).Content = (UIElement)(object)val;
	}

	private static PivotItem Tab(string header, UIElement content)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_000e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Expected O, but got Unknown
		PivotItem val = new PivotItem();
		val.Header = header;
		ScrollViewer val2 = new ScrollViewer();
		val2.HorizontalScrollMode = ScrollMode.Disabled;
		val2.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		val2.VerticalScrollMode = ScrollMode.Auto;
		((ContentControl)val2).Content = content;
		val2.VerticalScrollBarVisibility = (ScrollBarVisibility)1;
		((ContentControl)val).Content = val2;
		return val;
	}

	private static TextBlock Section(string text)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		TextBlock val = new TextBlock();
		val.Text = text;
		val.FontSize = 17.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 18.0, 0.0, 8.0);
		return val;
	}

	private static Brush BrushOf(string hex)
	{
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_004f: Expected O, but got Unknown
		string text = hex.TrimStart(new char[1] { '#' });
		return (Brush)new SolidColorBrush(Color.FromArgb(byte.MaxValue, Convert.ToByte(text.Substring(0, 2), 16), Convert.ToByte(text.Substring(2, 2), 16), Convert.ToByte(text.Substring(4, 2), 16)));
	}

	private UIElement BuildPersonalise()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0052: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Expected O, but got Unknown
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ca: Expected O, but got Unknown
		//IL_0120: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Expected O, but got Unknown
		//IL_0206: Unknown result type (might be due to invalid IL or missing references)
		//IL_021a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0221: Expected O, but got Unknown
		//IL_0167: Unknown result type (might be due to invalid IL or missing references)
		//IL_016e: Expected O, but got Unknown
		//IL_0194: Unknown result type (might be due to invalid IL or missing references)
		//IL_0282: Unknown result type (might be due to invalid IL or missing references)
		//IL_029a: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a1: Expected O, but got Unknown
		//IL_02ff: Unknown result type (might be due to invalid IL or missing references)
		//IL_01af: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b6: Expected O, but got Unknown
		//IL_01c2: Unknown result type (might be due to invalid IL or missing references)
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(24.0, 0.0, 24.0, 24.0);
		StackPanel val2 = val;
		((Panel)val2).Children.Add((UIElement)(object)Section("背景"));
		// 深/浅原来是两个 CheckBox —— 既不是 WP 的控件，而且**根本没接线**（点了不变）。
		// 改成系统原生的 ToggleSwitch（WP 设置页就是这个形态），并且真的生效：
		// 切换后写回 Theme 并重建本页（旧 Brush 已被控件持有，不重建看不到变化）。
		ToggleSwitch themeSw = new ToggleSwitch();
		themeSw.Header = "深色背景";
		themeSw.IsOn = Theme.IsDark;
		themeSw.FontSize = 20.0;
		themeSw.Foreground = Theme.Text;
		((FrameworkElement)themeSw).Margin = new Thickness(0.0, 6.0, 0.0, 6.0);
		bool _guard = false;
		themeSw.Toggled += delegate(object s1, RoutedEventArgs e1)
		{
			if (_guard) { return; }
			_guard = true;
			try
			{
				// SetDark 内部会刷新当前页（Replace），这里不要再跳一次，
				// 否则栈里多一层旧设置页，返回键又回到旧状态。
				Theme.SetDark(((ToggleSwitch)s1).IsOn);
			}
			finally { _guard = false; }
		};
		((Panel)val2).Children.Add((UIElement)(object)themeSw);
		((Panel)val2).Children.Add((UIElement)(object)Section("主题色"));
		Grid val4 = null;
		for (int i = 0; i < Accents.Length; i++)
		{
			if (i % 5 == 0)
			{
				Grid val5 = new Grid();
				((FrameworkElement)val5).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
				val4 = val5;
				for (int j = 0; j < 5; j++)
				{
					ColumnDefinitionCollection columnDefinitions = val4.ColumnDefinitions;
					ColumnDefinition val6 = new ColumnDefinition();
					val6.Width = new GridLength(1.0, (GridUnitType)2);
					columnDefinitions.Add(val6);
				}
				((Panel)val2).Children.Add((UIElement)(object)val4);
			}
			int idx = i;
			val = new StackPanel();
			((FrameworkElement)val).Margin = new Thickness(4.0);
			StackPanel val7 = val;
			UIElementCollection children3 = ((Panel)val7).Children;
			Border val8 = new Border();
			((FrameworkElement)val8).Width = 52.0;
			((FrameworkElement)val8).Height = 52.0;
			val8.Background = BrushOf(AccentHex[idx]);
			val8.BorderBrush = Theme.Text;
			val8.BorderThickness = new Thickness((double)((idx == _accentIndex) ? 3 : 0));
			children3.Add((UIElement)(object)val8);
			UIElementCollection children4 = ((Panel)val7).Children;
			TextBlock val9 = new TextBlock();
			val9.Text = Accents[idx];
			val9.FontSize = 13.0;
			val9.Foreground = Theme.Dim;
			((FrameworkElement)val9).HorizontalAlignment = (HorizontalAlignment)1;
			((FrameworkElement)val9).Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
			children4.Add((UIElement)(object)val9);
			Button val10 = Ui.Row((UIElement)(object)val7, delegate
			{
				//IL_0032: Unknown result type (might be due to invalid IL or missing references)
				_accentIndex = idx;
				UwpCompat.Alert("主题色", "主题色已切换为「" + Accents[idx] + "」。");
			});
			Grid.SetColumn((FrameworkElement)(object)val10, i % 5);
			((Panel)val4).Children.Add((UIElement)(object)val10);
		}
		return (UIElement)(object)val2;
	}

	private UIElement BuildNotifications()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(24.0, 12.0, 24.0, 24.0);
		StackPanel val2 = val;
		((Panel)val2).Children.Add((UIElement)(object)Toggle("输入状态提示", initial: true));
		((Panel)val2).Children.Add((UIElement)(object)Toggle("已读回执", initial: true));
		((Panel)val2).Children.Add((UIElement)(object)Toggle("消息提示音", Notify.Sound, delegate(bool v)
		{
			Notify.Sound = v;
		}));
		((Panel)val2).Children.Add((UIElement)(object)Toggle("消息预览", initial: true));
		return (UIElement)(object)val2;
	}

	private static CheckBox Toggle(string label, bool initial, Action<bool> onChange = null)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		//IL_008e: Expected O, but got Unknown
		//IL_0096: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a0: Expected O, but got Unknown
		CheckBox val = new CheckBox();
		((ContentControl)val).Content = label;
		((ToggleButton)val).IsChecked = initial;
		((Control)val).FontSize = 23.0;
		((Control)val).Foreground = Theme.Text;
		((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
		CheckBox val2 = val;
		if (onChange != null)
		{
			((ToggleButton)val2).Checked += (RoutedEventHandler)delegate
			{
				onChange(obj: true);
			};
			((ToggleButton)val2).Unchecked += (RoutedEventHandler)delegate
			{
				onChange(obj: false);
			};
		}
		return val2;
	}

	private UIElement BuildBlocked()
	{
		//IL_000e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Expected O, but got Unknown
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(24.0, 12.0, 24.0, 24.0);
		StackPanel sp = val;
		TextBlock val2 = new TextBlock();
		val2.Text = "载入中…";
		val2.FontSize = 17.0;
		val2.Foreground = Theme.Dim;
		TextBlock st = val2;
		((Panel)sp).Children.Add((UIElement)(object)Section("黑名单"));
		((Panel)sp).Children.Add((UIElement)(object)st);
		Api.Action("blocks", delegate(string body)
		{
			List<int> ids = new List<int>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "blocks"))
				{
					if (int.TryParse(Convert.ToString(item), out var result))
					{
						ids.Add(result);
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_0061: Unknown result type (might be due to invalid IL or missing references)
				//IL_0068: Expected O, but got Unknown
				//IL_008e: Unknown result type (might be due to invalid IL or missing references)
				//IL_00a1: Unknown result type (might be due to invalid IL or missing references)
				//IL_00a8: Expected O, but got Unknown
				//IL_00b4: Unknown result type (might be due to invalid IL or missing references)
				//IL_00cb: Unknown result type (might be due to invalid IL or missing references)
				//IL_00d2: Expected O, but got Unknown
				//IL_00d4: Unknown result type (might be due to invalid IL or missing references)
				//IL_00eb: Unknown result type (might be due to invalid IL or missing references)
				//IL_00f2: Expected O, but got Unknown
				//IL_0139: Unknown result type (might be due to invalid IL or missing references)
				//IL_0140: Expected O, but got Unknown
				//IL_018f: Unknown result type (might be due to invalid IL or missing references)
				//IL_01bf: Unknown result type (might be due to invalid IL or missing references)
				//IL_01d6: Unknown result type (might be due to invalid IL or missing references)
				//IL_01e0: Expected O, but got Unknown
				st.Text = ((ids.Count != 0) ? "" : "没有拉黑任何人");
				foreach (int item2 in ids)
				{
					int u = item2;
					Grid val3 = new Grid();
					((FrameworkElement)val3).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
					Grid val4 = val3;
					ColumnDefinitionCollection columnDefinitions = val4.ColumnDefinitions;
					ColumnDefinition val5 = new ColumnDefinition();
					val5.Width = new GridLength(1.0, (GridUnitType)2);
					columnDefinitions.Add(val5);
					ColumnDefinitionCollection columnDefinitions2 = val4.ColumnDefinitions;
					val5 = new ColumnDefinition();
					val5.Width = GridLength.Auto;
					columnDefinitions2.Add(val5);
					UIElementCollection children = ((Panel)val4).Children;
					TextBlock val6 = new TextBlock();
					val6.Text = "用户 #" + u;
					val6.FontSize = 23.0;
					val6.Foreground = Theme.Text;
					((FrameworkElement)val6).VerticalAlignment = (VerticalAlignment)1;
					children.Add((UIElement)(object)val6);
					Button val7 = new Button();
					((ContentControl)val7).Content = "解除";
					((FrameworkElement)val7).Height = 52.0;
					((Control)val7).FontSize = 19.0;
					((Control)val7).Background = Theme.Card;
					((Control)val7).Foreground = Theme.Text;
					((Control)val7).BorderThickness = new Thickness(0.0);
					((Control)val7).Padding = new Thickness(20.0, 0.0, 20.0, 0.0);
					Button val8 = val7;
					((ButtonBase)val8).Click += (RoutedEventHandler)delegate
					{
						Api.ActionPost("block", new Dictionary<string, object>
						{
							{ "user_id", u },
							{ "on", false }
						}, delegate
						{
							UwpCompat.UiPost(delegate
							{
								Nav.To((Page)(object)new SettingsPage());
							});
						}, null);
					};
					Grid.SetColumn((FrameworkElement)(object)val8, 1);
					((Panel)val4).Children.Add((UIElement)(object)val8);
					((Panel)sp).Children.Add((UIElement)(object)val4);
				}
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "载入失败：" + err;
			});
		});
		return (UIElement)(object)sp;
	}

	private UIElement BuildAbout()
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected O, but got Unknown
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004b: Expected O, but got Unknown
		//IL_0076: Unknown result type (might be due to invalid IL or missing references)
		//IL_007c: Expected O, but got Unknown
		//IL_00a1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bb: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(24.0, 12.0, 24.0, 24.0);
		StackPanel val2 = val;
		// 作者与仓库：以前关于页没有这两项，证书里的名字又被误当成作者。
		TextBlock author = new TextBlock();
		author.Text = "作者：swim111";
		author.FontSize = 20.0;
		author.Foreground = Theme.Text;
		((FrameworkElement)author).Margin = new Thickness(0.0, 0.0, 0.0, 4.0);
		((Panel)val2).Children.Add((UIElement)(object)author);

		TextBlock repo = new TextBlock();
		repo.Text = "github.com/asdfasdfasdfasdfasdf111/SChat";
		repo.FontSize = 17.0;
		repo.Foreground = Theme.Accent;
		repo.IsTextSelectionEnabled = true;
		((FrameworkElement)repo).Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
		((Panel)val2).Children.Add((UIElement)(object)repo);

		TextBlock val3 = new TextBlock();
		val3.Text = "点这里上传，帮我们定位问题";
		val3.FontSize = 16.0;
		val3.Foreground = Theme.Dim;
		TextBlock diag = val3;
		val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(0.0, 12.0, 0.0, 12.0);
		StackPanel val4 = val;
		UIElementCollection children = ((Panel)val4).Children;
		val3 = new TextBlock();
		val3.Text = "诊断日志";
		val3.FontSize = 23.0;
		val3.Foreground = Theme.Text;
		children.Add((UIElement)(object)val3);
		((Panel)val4).Children.Add((UIElement)(object)diag);
		((Panel)val2).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val4, delegate
		{
			diag.Text = "上传中…";
			// 之前只发了 note，payload 压根没带 —— 线上 diag_logs 里 payload 长度 0。
			Api.ActionPost("uploadlog", new Dictionary<string, object>
			{
				{ "note", "WP8.1 诊断" },
				{ "payload", Api.Snapshot() }
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					diag.Text = "已上传，感谢反馈";
				});
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					diag.Text = "上传失败，检查网络后重试";
				});
			});
		}));
		((Panel)val2).Children.Add(Kv("账号", (Api.Me == null || !(Api.Me.username != "")) ? "演示账号" : Api.Me.username));
		// 版本号必须是真实的：写死成 "1.0 · 2026" 会让用户没法自查装的是哪一版
		((Panel)val2).Children.Add(Kv("版本", Updater.AppVersionText()));
		((Panel)val2).Children.Add(Kv("设计语言", "metro — windows phone 8"));
		((Panel)val2).Children.Add(Kv("技术栈", "MangoTile for Jetpack Compose"));
		((Panel)val2).Children.Add(Kv("字体", "selawik"));
		((Panel)val2).Children.Add((UIElement)(object)Ui.Ghost("检查更新", delegate
		{
			Updater.Check(delegate(Updater.Info info)
			{
				UwpCompat.UiPost(delegate
				{
					//IL_0026: Unknown result type (might be due to invalid IL or missing references)
					//IL_0060: Unknown result type (might be due to invalid IL or missing references)
					//IL_0065: Unknown result type (might be due to invalid IL or missing references)
					//IL_0066: Unknown result type (might be due to invalid IL or missing references)
					//IL_0068: Invalid comparison between Unknown and I4
					//IL_0048: Unknown result type (might be due to invalid IL or missing references)
					if (info == null || info.code == 0)
					{
						UwpCompat.Alert("检查更新", "这一版没有发布 WP8.1 包。");
					}
					else if (!Updater.ShouldPrompt(info))
					{
						UwpCompat.Alert("检查更新", "已经是最新版本（Beta 5.9）。");
					}
					else
					{
						UwpCompat.Choice("发现新版本", Updater.DescribeChoice(info), delegate
					{
							Updater.OpenAutoUpdate();
						},
					delegate
					{
							Updater.OpenDownload(info);
						});
					}
				});
			}, delegate(string err)
			{
				UwpCompat.UiPost(delegate
				{
					//IL_0016: Unknown result type (might be due to invalid IL or missing references)
					UwpCompat.Alert("检查更新", "检查失败：" + err);
				});
			});
		}));
		((Panel)val2).Children.Add((UIElement)(object)Ui.Ghost("退出登录", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0011: Invalid comparison between Unknown and I4
			UwpCompat.Confirm("退出登录", "退出后要重新登录，确定？", delegate
				{
				Api.ClearCookies();
				Api.Me = null;
				Nav.To((Page)(object)new LoginPage());
			});
		}));
		return (UIElement)(object)val2;
	}

	private static UIElement Kv(string k, string v)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Expected O, but got Unknown
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_003d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Expected O, but got Unknown
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		//IL_0076: Expected O, but got Unknown
		StackPanel val = new StackPanel();
		((FrameworkElement)val).Margin = new Thickness(0.0, 10.0, 0.0, 10.0);
		StackPanel val2 = val;
		UIElementCollection children = ((Panel)val2).Children;
		TextBlock val3 = new TextBlock();
		val3.Text = k;
		val3.FontSize = 23.0;
		val3.Foreground = Theme.Text;
		children.Add((UIElement)(object)val3);
		UIElementCollection children2 = ((Panel)val2).Children;
		val3 = new TextBlock();
		val3.Text = v;
		val3.FontSize = 16.0;
		val3.Foreground = Theme.Dim;
		children2.Add((UIElement)(object)val3);
		return (UIElement)(object)val2;
	}
}
public class MePage : Page
{
	public MePage()
	{
		//IL_006f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0076: Expected O, but got Unknown
		//IL_00ed: Unknown result type (might be due to invalid IL or missing references)
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Expected O, but got Unknown
		//IL_0188: Unknown result type (might be due to invalid IL or missing references)
		MePage mePage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		// 不要再往 bottom 塞「← 返回」：Scaffold 头部已经有统一的 Ui.BackButton，
		// 之前这里多塞了一个，页面上出现两个返回键（一个在上、一个居中）。
		Grid content = Ui.Scaffold("个人资料", "我", out scroll, out body);
		HUser me = Api.Me;
		// 头像：方形色块 + 首字母（与安卓 Atoms.kt 的 Avatar 一致），96px。
		// 之前「我」页根本没有头像 —— 只显示了名字和 #id。
		string meName = ((me == null || !(me.username != "")) ? "我" : me.username);
		string meInitial = ((meName.Length > 0) ? meName.Substring(0, 1).ToUpperInvariant() : "?");
		Border meAvatar = Metro.Avatar(meInitial, 96.0, meName, (me == null) ? null : me.avatar);
		((FrameworkElement)meAvatar).HorizontalAlignment = HorizontalAlignment.Left;
		((FrameworkElement)meAvatar).Margin = new Thickness(0.0, 8.0, 0.0, 12.0);
		((Panel)body).Children.Add((UIElement)(object)meAvatar);
		UIElementCollection children = ((Panel)body).Children;
		TextBlock val = new TextBlock();
		val.Text = ((me == null || !(me.username != "")) ? "我" : me.username);
		val.FontSize = 53.0;
		val.Foreground = Theme.Text;
		((FrameworkElement)val).Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		children.Add((UIElement)(object)val);
		UIElementCollection children2 = ((Panel)body).Children;
		val = new TextBlock();
		val.Text = ((me == null || me.id <= 0) ? "" : ("#" + me.id));
		val.FontSize = 17.0;
		val.Foreground = Theme.Dim;
		((FrameworkElement)val).Margin = new Thickness(0.0, 2.0, 0.0, 16.0);
		children2.Add((UIElement)(object)val);
		TextBlock st = Ui.Status(body);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("昵称", 12.0, Theme.Dim, 10.0));
		TextBox name = Ui.Input("显示名");
		if (me != null)
		{
			name.Text = me.username;
		}
		((Panel)body).Children.Add((UIElement)(object)name);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("签名", 12.0, Theme.Dim, 10.0));
		TextBox bio = Ui.Input("一句话介绍自己");
		bio.AcceptsReturn = true;
		((FrameworkElement)bio).Height = 120.0;
		((Panel)body).Children.Add((UIElement)(object)bio);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("保存资料", delegate
		{
			st.Text = "保存中…";
			Api.AuthPost("profile", new Dictionary<string, object>
			{
				{
					"username",
					name.Text.Trim()
				},
				{
					"bio",
					bio.Text.Trim()
				}
			}, delegate(string r)
			{
				UwpCompat.UiPost(delegate
				{
					Dictionary<string, object> d = new Dictionary<string, object>();
					try
					{
						d = Json.ParseObject(r);
					}
					catch
					{
					}
					string text = Json.Str(d, "error");
					if (text != "")
					{
						st.Text = "保存失败：" + text;
					}
					else
					{
						if (Api.Me != null)
						{
							Api.Me.username = name.Text.Trim();
							Api.Me.bio = bio.Text.Trim();
						}
						st.Text = "已保存";
					}
				});
			}, delegate(string e2)
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "保存失败：" + e2;
				});
			});
		}, 56.0));

		// ---- 更换头像 ----
		// 取图 -> 上传到 /backend/api.php?r=upload-attachment 拿 /dl/blob/N
		// -> 连同昵称/签名一起存进 profile。
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("更换头像", delegate
		{
			PickAndUploadAvatar(st, name, bio);
		}, 56.0));

		// ---- 诊断日志开关（默认关闭）----
		// 排障时打开，开启后所有日志会写 Pictures\schat-diag.txt 并推送到电脑；
		// 关闭则完全静默。选择会持久化，下次启动沿用。
		CheckBox diagChk = new CheckBox();
		diagChk.Content = "记录诊断日志（排障用，默认关闭）";
		diagChk.FontSize = 18.0;
		diagChk.Foreground = Theme.Text;
		diagChk.Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
		diagChk.IsChecked = Api.Verbose;
		diagChk.Checked += delegate
		{
			Api.Verbose = true;
			Api.Diag("诊断日志已开启");
		};
		diagChk.Unchecked += delegate
		{
			Api.Verbose = false;
		};
		((Panel)body).Children.Add((UIElement)(object)diagChk);

		((UserControl)this).Content = (UIElement)(object)content;
	}

	private async void PickAndUploadAvatar(TextBlock st, TextBox name, TextBox bio)
	{
		try
		{
			Windows.Storage.Pickers.FileOpenPicker picker = new Windows.Storage.Pickers.FileOpenPicker();
			picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary;
			picker.FileTypeFilter.Add(".jpg");
			picker.FileTypeFilter.Add(".jpeg");
			picker.FileTypeFilter.Add(".png");
			Windows.Storage.StorageFile file = await picker.PickSingleFileAsync();
			if (file == null)
			{
				return;
			}
			st.Text = "读取图片…";
			Windows.Storage.Streams.IBuffer buf = await Windows.Storage.FileIO.ReadBufferAsync(file);
			byte[] bytes = buf.ToArray();
			if (bytes == null || bytes.Length == 0)
			{
				st.Text = "读取失败";
				return;
			}
			st.Text = "上传头像中…";
			Api.UploadAttachment(bytes, file.Name, delegate(string path, long size)
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "保存资料中…";
					Api.AuthPost("profile", new Dictionary<string, object>
					{
						{ "username", name.Text.Trim() },
						{ "bio", bio.Text.Trim() },
						{ "avatar", path }
					}, delegate(string r)
					{
						UwpCompat.UiPost(delegate
						{
							Dictionary<string, object> d = new Dictionary<string, object>();
							try { d = Json.ParseObject(r); } catch { }
							string err = Json.Str(d, "error");
							if (err != "")
							{
								st.Text = "保存失败：" + err;
								return;
							}
							if (Api.Me != null)
							{
								Api.Me.avatar = path;
								Api.Me.username = name.Text.Trim();
								Api.Me.bio = bio.Text.Trim();
							}
							st.Text = "头像已更新";
						});
					}, delegate(string e2)
					{
						UwpCompat.UiPost(delegate
						{
							st.Text = "保存失败：" + e2;
						});
					});
				});
			}, delegate(string e3)
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "上传失败：" + e3;
				});
			});
		}
		catch (Exception ex)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "取图失败：" + ex.Message;
			});
		}
	}

}
public class PostPage : Page
{
	public static int PostId;

	private readonly StackPanel _comments = new StackPanel();

	public PostPage()
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected O, but got Unknown
		//IL_007a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Expected O, but got Unknown
		//IL_0139: Unknown result type (might be due to invalid IL or missing references)
		//IL_0143: Expected O, but got Unknown
		PostPage postPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("动态", "详情", out scroll, out body);
		TextBlock st = Ui.Status(body);
		StackPanel detail = new StackPanel();
		((Panel)body).Children.Add((UIElement)(object)detail);
		Ui.SectionTitle(body, "评论");
		((Panel)body).Children.Add((UIElement)(object)_comments);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("写评论", 12.0, Theme.Dim, 12.0));
		TextBox input = Ui.Input("说点什么…");
		((Panel)body).Children.Add((UIElement)(object)input);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("发表评论", delegate
		{
			string text = input.Text.Trim();
			if (text.Length != 0)
			{
				Api.ActionPost("comment", new Dictionary<string, object>
				{
					{ "post_id", PostId },
					{ "text", text }
				}, delegate
				{
					UwpCompat.UiPost(delegate
					{
						input.Text = "";
						postPage.Reload(st, detail);
					});
				}, delegate(string e2)
				{
					UwpCompat.UiPost(delegate
					{
						st.Text = "评论失败：" + e2;
					});
				});
			}
		}, 56.0));
		((UserControl)this).Content = (UIElement)(object)content;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			postPage.Reload(st, detail);
		};
	}

	private void Reload(TextBlock st, StackPanel detail)
	{
		st.Text = "载入中…";
		Api.Action("posts", delegate(string body)
		{
			Post p = null;
			List<Dictionary<string, object>> cs = new List<Dictionary<string, object>>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item2 in Json.Arr(d, "posts"))
				{
					if (item2 is Dictionary<string, object> d2 && Post.FromJson(d2).post_id == PostId)
					{
						p = Post.FromJson(d2);
						break;
					}
				}
			}
			catch
			{
			}
			Api.Action("comments&post_id=" + PostId, delegate(string cb)
			{
				try
				{
					Dictionary<string, object> d3 = Json.ParseObject(cb);
					foreach (object item3 in Json.Arr(d3, "comments"))
					{
						if (item3 is Dictionary<string, object> item)
						{
							cs.Add(item);
						}
					}
				}
				catch
				{
				}
				UwpCompat.UiPost(delegate
				{
					//IL_01f9: Unknown result type (might be due to invalid IL or missing references)
					//IL_01ff: Expected O, but got Unknown
					//IL_0045: Unknown result type (might be due to invalid IL or missing references)
					//IL_004b: Expected O, but got Unknown
					//IL_0269: Unknown result type (might be due to invalid IL or missing references)
					//IL_026f: Expected O, but got Unknown
					//IL_02b9: Unknown result type (might be due to invalid IL or missing references)
					//IL_00b0: Unknown result type (might be due to invalid IL or missing references)
					//IL_00b6: Expected O, but got Unknown
					//IL_010d: Unknown result type (might be due to invalid IL or missing references)
					//IL_012d: Unknown result type (might be due to invalid IL or missing references)
					//IL_0133: Expected O, but got Unknown
					//IL_01d4: Unknown result type (might be due to invalid IL or missing references)
					//IL_02e2: Unknown result type (might be due to invalid IL or missing references)
					//IL_02e9: Expected O, but got Unknown
					//IL_030f: Unknown result type (might be due to invalid IL or missing references)
					//IL_0322: Unknown result type (might be due to invalid IL or missing references)
					//IL_0328: Expected O, but got Unknown
					//IL_035f: Unknown result type (might be due to invalid IL or missing references)
					//IL_0365: Expected O, but got Unknown
					st.Text = "";
					((Panel)detail).Children.Clear();
					if (p != null)
					{
						UIElementCollection children = ((Panel)detail).Children;
						TextBlock val = new TextBlock();
						val.Text = ((!(p.author == "")) ? p.author : "匿名");
						val.FontSize = 17.0;
						val.Foreground = Theme.Accent;
						children.Add((UIElement)(object)val);
						UIElementCollection children2 = ((Panel)detail).Children;
						val = new TextBlock();
						val.Text = p.text;
						val.FontSize = 25.0;
						val.Foreground = Theme.Text;
						val.TextWrapping = (TextWrapping)2;
						((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
						children2.Add((UIElement)(object)val);
						UIElementCollection children3 = ((Panel)detail).Children;
						val = new TextBlock();
						val.Text = ShortTime(p.created_at) + "   ·   ★ " + p.likes + "   ·   " + p.comments + " 条评论";
						val.FontSize = 16.0;
						val.Foreground = Theme.Dim;
						((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
						children3.Add((UIElement)(object)val);
					}
					else
					{
						UIElementCollection children4 = ((Panel)detail).Children;
						TextBlock val = new TextBlock();
						val.Text = "动态不存在或已删除";
						val.FontSize = 20.0;
						val.Foreground = Theme.Dim;
						children4.Add((UIElement)(object)val);
					}
					((Panel)_comments).Children.Clear();
					if (cs.Count == 0)
					{
						UIElementCollection children5 = ((Panel)_comments).Children;
						TextBlock val = new TextBlock();
						val.Text = "还没有评论";
						val.FontSize = 19.0;
						val.Foreground = Theme.Dim;
						((FrameworkElement)val).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
						children5.Add((UIElement)(object)val);
					}
					foreach (Dictionary<string, object> item4 in cs)
					{
						StackPanel val2 = new StackPanel();
						((FrameworkElement)val2).Margin = new Thickness(0.0, 8.0, 0.0, 8.0);
						StackPanel val3 = val2;
						UIElementCollection children6 = ((Panel)val3).Children;
						TextBlock val = new TextBlock();
						val.Text = Json.Str(item4, "username");
						val.FontSize = 16.0;
						val.Foreground = Theme.Accent;
						children6.Add((UIElement)(object)val);
						UIElementCollection children7 = ((Panel)val3).Children;
						val = new TextBlock();
						val.Text = Json.Str(item4, "text");
						val.FontSize = 21.0;
						val.Foreground = Theme.Text;
						val.TextWrapping = (TextWrapping)2;
						children7.Add((UIElement)(object)val);
						((Panel)_comments).Children.Add((UIElement)(object)val3);
					}
				});
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "";
					((Panel)_comments).Children.Clear();
				});
			});
		}, delegate(string e)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "载入失败：" + e;
			});
		});
	}

	private static string ShortTime(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		return (s.Length < 16) ? s : s.Substring(5, 11);
	}
}
public class ProfilePage : Page
{
	public static int UserId;

	public static string UserName = "";

	public ProfilePage()
	{
		ProfilePage profilePage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("联系人", (!string.IsNullOrEmpty(UserName)) ? UserName : "资料", out scroll, out body);
		TextBlock st = Ui.Status(body);
		((Panel)body).Children.Add((UIElement)(object)Ui.Label("备注名", 12.0, Theme.Dim, 10.0));
		TextBox remark = Ui.Input("给 TA 起个名字");
		((Panel)body).Children.Add((UIElement)(object)remark);
		((Panel)body).Children.Add((UIElement)(object)Ui.Primary("保存备注", delegate
		{
			Api.ActionPost("remark", new Dictionary<string, object>
			{
				{ "target", UserId },
				{
					"text",
					remark.Text.Trim()
				}
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "备注已保存";
				});
			}, delegate(string e2)
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "保存失败：" + e2;
				});
			});
		}, 56.0));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("发消息", delegate
		{
			ChatPage.CurrentConv = 0;
			ChatPage.CurrentPeer = UserId;
			ChatPage.CurrentTitle = UserName;
			Nav.To((Page)(object)new ChatPage());
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("拉黑", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0011: Invalid comparison between Unknown and I4
			UwpCompat.Confirm("拉黑", "拉黑后对方无法给你发消息，确定？", delegate
				{
				Api.ActionPost("block", new Dictionary<string, object>
				{
					{ "user_id", UserId },
					{ "on", true }
				}, delegate
				{
					UwpCompat.UiPost(delegate
					{
						st.Text = "已拉黑";
					});
				}, delegate(string e2)
				{
					UwpCompat.UiPost(delegate
					{
						st.Text = "失败：" + e2;
					});
				});
			});
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("删除好友", delegate
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0011: Invalid comparison between Unknown and I4
			UwpCompat.Confirm("删除好友", "删除后需要重新加好友，确定？", delegate
				{
				Api.ActionPost("unfriend", new Dictionary<string, object> { { "user_id", UserId } }, delegate
				{
					UwpCompat.UiPost(delegate
					{
						st.Text = "已删除";
					});
				}, delegate(string e2)
				{
					UwpCompat.UiPost(delegate
					{
						st.Text = "失败：" + e2;
					});
				});
			});
		}));
		((Panel)body).Children.Add((UIElement)(object)Ui.Ghost("举报", delegate
		{
			Api.ActionPost("report", new Dictionary<string, object>
			{
				{ "kind", "user" },
				{
					"target",
					UserId.ToString()
				},
				{ "reason", "用户举报" }
			}, delegate
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "已提交举报";
				});
			}, delegate(string e2)
			{
				UwpCompat.UiPost(delegate
				{
					st.Text = "失败：" + e2;
				});
			});
		}));
		((UserControl)this).Content = (UIElement)(object)content;
	}
}
public class ForumPage : Page
{
	private string _sort = "hot";

	private readonly StackPanel _list = new StackPanel();

	public ForumPage()
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected O, but got Unknown
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		//IL_008b: Expected O, but got Unknown
		//IL_00b1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Expected O, but got Unknown
		//IL_00d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f8: Expected O, but got Unknown
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ba: Expected O, but got Unknown
		ForumPage forumPage = this;
		((Control)this).Background = Theme.Bg;
		ScrollViewer scroll;
		StackPanel body;
		Grid content = Ui.Scaffold("公共频道", "帖子", out scroll, out body);
		TextBlock st = Ui.Status(body);
		Grid val = new Grid();
		((FrameworkElement)val).Margin = new Thickness(0.0, 8.0, 0.0, 8.0);
		Grid val2 = val;
		ColumnDefinitionCollection columnDefinitions = val2.ColumnDefinitions;
		ColumnDefinition val3 = new ColumnDefinition();
		val3.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions.Add(val3);
		ColumnDefinitionCollection columnDefinitions2 = val2.ColumnDefinitions;
		val3 = new ColumnDefinition();
		val3.Width = new GridLength(1.0, (GridUnitType)2);
		columnDefinitions2.Add(val3);
		Button val4 = Ui.Ghost("热门", delegate
		{
			forumPage._sort = "hot";
			forumPage.Load(st);
		});
		Button val5 = Ui.Ghost("最新", delegate
		{
			forumPage._sort = "new";
			forumPage.Load(st);
		});
		Grid.SetColumn((FrameworkElement)(object)val4, 0);
		((Panel)val2).Children.Add((UIElement)(object)val4);
		Grid.SetColumn((FrameworkElement)(object)val5, 1);
		((Panel)val2).Children.Add((UIElement)(object)val5);
		((Panel)body).Children.Add((UIElement)(object)val2);
		((Panel)body).Children.Add((UIElement)(object)_list);
		((UserControl)this).Content = (UIElement)(object)content;
		((FrameworkElement)this).Loaded += (RoutedEventHandler)delegate
		{
			forumPage.Load(st);
		};
	}

	private void Load(TextBlock st)
	{
		st.Text = "载入中…";
		Api.Action("posts", delegate(string body)
		{
			List<Post> list = new List<Post>();
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				foreach (object item in Json.Arr(d, "posts"))
				{
					if (item is Dictionary<string, object> d2)
					{
						list.Add(Post.FromJson(d2));
					}
				}
			}
			catch
			{
			}
			UwpCompat.UiPost(delegate
			{
				//IL_0054: Unknown result type (might be due to invalid IL or missing references)
				//IL_005a: Expected O, but got Unknown
				//IL_00b8: Unknown result type (might be due to invalid IL or missing references)
				//IL_00bf: Expected O, but got Unknown
				//IL_00e5: Unknown result type (might be due to invalid IL or missing references)
				//IL_00fa: Unknown result type (might be due to invalid IL or missing references)
				//IL_0100: Expected O, but got Unknown
				//IL_013a: Unknown result type (might be due to invalid IL or missing references)
				//IL_0140: Expected O, but got Unknown
				//IL_01ec: Unknown result type (might be due to invalid IL or missing references)
				st.Text = "";
				((Panel)_list).Children.Clear();
				if (list.Count == 0)
				{
					UIElementCollection children = ((Panel)_list).Children;
					TextBlock val = new TextBlock();
					val.Text = "还没有帖子";
					val.FontSize = 20.0;
					val.Foreground = Theme.Dim;
					children.Add((UIElement)(object)val);
					return;
				}
				foreach (Post item2 in list)
				{
					Post pp = item2;
					StackPanel val2 = new StackPanel();
					((FrameworkElement)val2).Margin = new Thickness(0.0, 12.0, 0.0, 12.0);
					StackPanel val3 = val2;
					UIElementCollection children2 = ((Panel)val3).Children;
					TextBlock val = new TextBlock();
					val.Text = item2.text;
					val.FontSize = 23.0;
					val.Foreground = Theme.Text;
					val.TextWrapping = (TextWrapping)2;
					children2.Add((UIElement)(object)val);
					UIElementCollection children3 = ((Panel)val3).Children;
					val = new TextBlock();
					val.Text = ((!(item2.author == "")) ? item2.author : "匿名") + "   ·   ★ " + item2.likes + "   ·   " + item2.comments + " 条评论";
					val.FontSize = 16.0;
					val.Foreground = Theme.Dim;
					((FrameworkElement)val).Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
					children3.Add((UIElement)(object)val);
					((Panel)_list).Children.Add((UIElement)(object)Ui.Row((UIElement)(object)val3, delegate
					{
						PostPage.PostId = pp.post_id;
						Nav.To((Page)(object)new PostPage());
					}));
				}
			});
		}, delegate(string err)
		{
			UwpCompat.UiPost(delegate
			{
				st.Text = "载入失败：" + err;
			});
		});
	}
}
/// 登录凭据保险箱。
///
/// UWP 的 ApplicationData（LocalSettings / LocalFolder）在应用**升级时天然保留**，
/// 只有用户主动卸载才会清空。所以 WP8.1 版那套「把 token 编进照片库文件名」
/// 的 hack 完全不需要了 —— 直接存 LocalSettings 即可，干净且不污染相册。
public static class TokenVault
{
	private const string Key = "schat_token_vault";

	public static void Save(string token)
	{
		if (string.IsNullOrEmpty(token))
		{
			return;
		}
		try
		{
			AppSettings.ApplicationSettings[Key] = token;
			string vb;
			bool vok = AppSettings.ApplicationSettings.TryGetValue<string>(Key, out vb);
			Api.Diag("vault saved len=" + token.Length);
			App.MarkStage("vault: write=" + token.Length + " readback=" + (vok ? vb.Length : -1));
		}
		catch (Exception ex)
		{
			Api.Diag("vault save failed: " + ex.Message);
		}
	}

	public static string Load()
	{
		try
		{
			string token;
			if (AppSettings.ApplicationSettings.TryGetValue<string>(Key, out token) && !string.IsNullOrEmpty(token))
			{
				Api.Diag("vault hit len=" + token.Length);
				return token;
			}
		}
		catch (Exception ex)
		{
			Api.Diag("vault load failed: " + ex.Message);
		}
		return "";
	}

	public static void Clear()
	{
		try
		{
			AppSettings.ApplicationSettings.Remove(Key);
		}
		catch
		{
		}
	}
}

public static class Updater
{
	public class Info
	{
		public int code;

		public string name = "";

		public string url = "";

		public long size;

		public string sha256 = "";

		/// 更新内容（服务端 SChat-UWP.json 的 notes 字段，经 uwpNotes 下发）
		public string notes = "";

		/// 本机版本号，弹窗里一起显示，避免用户不知道自己在哪版
		public string localVer = "";
	}

	/// 本机安装的包版本号，编码规则和服务端 public/SChat-UWP.json 一致：
	/// major*10000 + minor*100 + build。例：9.3.1 -> 90301。
	/// 原来是写死的 8100（WP8.1 的版本号），和 appx 版本毫无关系，
	/// 导致服务端只要 code > 8100 就永远判"有新版本"，或者永远判"没有"。
	public static int LocalCode
	{
		get
		{
			try
			{
				Windows.ApplicationModel.PackageVersion v =
					Windows.ApplicationModel.Package.Current.Id.Version;
				return v.Major * 10000 + v.Minor * 100 + v.Build;
			}
			catch
			{
				return 0;
			}
		}
	}

	public const string LocalName = "Beta 8.1";

	private const string PREF_SKIP = "updater_skip_code";

	public static void Check(Action<Info> ok, Action<string> fail)
	{
		Api.Action("version", delegate(string body)
		{
			try
			{
				Dictionary<string, object> d = Json.ParseObject(body);
				// UWP 版读 uwp* 六项（原来是读 wp81*，那是 WP8.1 的 XAP）
				Info obj = new Info
				{
					code = Json.Int(d, "uwpCode"),
					name = Json.Str(d, "uwpName"),
					url = Json.Str(d, "uwpUrl"),
					size = Json.Long(d, "uwpSize"),
					sha256 = Json.Str(d, "uwpSha256"),
					notes = Json.Str(d, "uwpNotes"),
					localVer = AppVersionText()
				};
				LastInfo = obj;
				if (ok != null)
				{
					ok(obj);
				}
			}
			catch (Exception ex)
			{
				if (fail != null)
				{
					fail(ex.Message);
				}
			}
		}, fail);
	}

	/// 最后一次检查到的版本信息，OpenAutoUpdate 要用
	public static Info LastInfo = null;

	public static bool IsNewer(Info info)
	{
		// 之前这里写死 5900，而不是和 LocalCode 比较。
		// 服务端只要 code > 5900（现在 6400），每次启动都会判定「有新版本」并弹窗，
		// 用户装了 7.x 之后还在被提示，非常烦。
		return info != null && info.code > LocalCode && !string.IsNullOrEmpty(info.url);
	}

	private static int SkippedCode()
	{
		try
		{
			int num = default(int);
			return AppSettings.ApplicationSettings.TryGetValue<int>("updater_skip_code", out num) ? num : 0;
		}
		catch
		{
			return 0;
		}
	}

	public static void Skip(Info info)
	{
		try
		{
			AppSettings.ApplicationSettings["updater_skip_code"] = info.code;
			AppSettings.ApplicationSettings.Save();
		}
		catch
		{
		}
	}

	public static bool ShouldPrompt(Info info)
	{
		return IsNewer(info) && info.code != SkippedCode();
	}

	/// 服务端返回的 wp81Url 是相对路径（/dl/SChat.xap）。
	/// 直接 new Uri(url, UriKind.Absolute) 会抛 UriFormatException，
	/// 表现就是「点了更新按钮完全没反应」。这里统一补成绝对地址。
	public static string AbsoluteUrl(string url)
	{
		if (string.IsNullOrEmpty(url))
		{
			return "";
		}
		if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
		    url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			return url;
		}
		if (!url.StartsWith("/"))
		{
			url = "/" + url;
		}
		// 下载直链必须先过 sharecode 门：/dl/xxx 不带 sharecode 会返回 403
		// （实测 /dl/SChat.xap → 403，加 ?sharecode= → 200）。
		// 少了这一步，自动更新点「下载」会静默失败。
		if (url.IndexOf("sharecode=", StringComparison.OrdinalIgnoreCase) < 0)
		{
			url = url + ((url.IndexOf('?') >= 0) ? "&" : "?") + "sharecode=" + Api.SHARECODE;
		}
		return Api.BASE + url;
	}

	/// 打开系统浏览器下载 XAP。
	///
	/// 为什么只能到这一步：WP8.1 的 Silverlight 运行时不允许访问
	/// Windows.Management.Deployment（那是 appx/WinRT 的能力，且需要
	/// packageManagement 受限能力），所以 XAP 不能在程序内静默安装。
	/// 系统里唯一能触发 XAP 安装器的入口就是「浏览器下载 → 点下载项」。
	/// 所以这里把直链交给浏览器，下载完用户在「文件 → 下载」里点一下即可。
	/// 自动更新入口：打开 ImMobile 的 WUTScript 启动器（785 字节，秒下）。
	/// 用户在「下载」里点它，ImMobile 执行 imm.installPackage 自动拉 XAP 并弹安装窗。
	/// 前提是机器上装了 ImMobile ——但 Silverlight **无法查询已安装应用**
	/// （Windows.Phone.Management.Deployment 不在 API 子集里，实测 CS0234），
	/// 所以没法自动判断，只能把两条路都摆给用户。
	public const string WutFileName = "SChat-更新-点我安装.wuts";

	/// UWP 独有能力：直接调 PackageManager 装自己。
	/// 这正是 WP8.1 版永远做不到的事（Silverlight 没有 Windows.Management.Deployment）。
	/// 注意：非商店应用需要包声明 packageManagement 能力，否则会抛
	/// “no deployment interface can be used”。失败时退回「指引用户去点文件」。
	public static async void InstallAppx(string path)
	{
		try
		{
			Windows.Storage.StorageFile file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
			Windows.Management.Deployment.PackageManager pm =
				new Windows.Management.Deployment.PackageManager();
			Uri uri = new Uri(file.Path, UriKind.Absolute);
			Api.Diag("AddPackageAsync " + file.Path);
			Windows.Foundation.IAsyncOperationWithProgress<
				Windows.Management.Deployment.DeploymentResult,
				Windows.Management.Deployment.DeploymentProgress> op =
				pm.AddPackageAsync(uri, null,
					Windows.Management.Deployment.DeploymentOptions.ForceApplicationShutdown);
			Windows.Management.Deployment.DeploymentResult r = await op;
			Api.Diag("install done: " + ((r == null) ? "null" : r.ExtendedErrorCode.Message));
			UwpCompat.Alert("更新完成", "新版本已安装，应用即将重启。");
		}
		catch (Exception ex)
		{
			Api.Diag("InstallAppx failed: " + ex.Message);
			UwpCompat.Alert("需要手动安装",
				"自动安装没有权限（缺少 packageManagement 能力）。\n\n" +
				"安装包在这里：\n" + path + "\n\n" +
				"用「文件」应用打开它即可安装。");
		}
	}

	/// 把 appx 下载到应用自己的 LocalFolder，返回完整路径。
	public static async void DownloadAppx(string url, Action<string> done)
	{
		try
		{
			System.Net.Http.HttpClient c = new System.Net.Http.HttpClient();
			byte[] bytes = await c.GetByteArrayAsync(new Uri(url, UriKind.Absolute));
			Windows.Storage.StorageFile f = await Windows.Storage.ApplicationData.Current.LocalFolder
				.CreateFileAsync("SChatUpdate.appx", Windows.Storage.CreationCollisionOption.ReplaceExisting);
			await Windows.Storage.FileIO.WriteBytesAsync(f, bytes);
			Api.Diag("appx downloaded " + bytes.Length);
			if (done != null)
			{
				done(f.Path);
			}
		}
		catch (Exception ex)
		{
			Api.Diag("DownloadAppx failed: " + ex.Message);
		}
	}

	/// 自动更新（UWP）：下载 appx 到本地，然后调 PackageManager 自装。
	/// 原来这里是打开 .wuts 让 ImMobile 去装 XAP —— 那是 WP8.1 的包，
	/// 对 UWP 完全无意义。失败时退回浏览器手动下载。
	public static void OpenAutoUpdate()
	{
		Info info = LastInfo;
		if (info == null || string.IsNullOrEmpty(info.url))
		{
			UwpCompat.Alert("自动更新", "没有拿到安装包地址，请改用手动下载。");
			return;
		}
		DownloadAndInstall(info);
	}

	private static async void DownloadAndInstall(Info info)
	{
		string path = "";
		try
		{
			string url = info.url;
			if (url.IndexOf("http", StringComparison.OrdinalIgnoreCase) != 0)
			{
				url = Api.BASE + url + "?sharecode=" + Api.SHARECODE;
			}
			string mb = (info.size > 0) ? ("（约 " + (info.size / 1024 / 1024 + 1) + " MB）") : "";
			UwpCompat.Alert("开始更新", "正在下载安装包" + mb + "，请保持联网，不要退出。");

			path = System.IO.Path.Combine(
				Windows.Storage.ApplicationData.Current.LocalFolder.Path, "update.appx");

			HttpClient h = new HttpClient();
			try { h.Timeout = TimeSpan.FromMinutes(10); } catch { }
			HttpResponseMessage r = await h.GetAsync(url);
			if (!r.IsSuccessStatusCode)
			{
				throw new Exception("HTTP " + (int)r.StatusCode);
			}
			byte[] buf = await r.Content.ReadAsByteArrayAsync();
			System.IO.File.WriteAllBytes(path, buf);
			Api.Diag("update 下载完成 " + buf.Length + " / 期望 " + info.size);
			if (info.size > 0 && buf.Length != info.size)
			{
				throw new Exception("大小不符 " + buf.Length + " != " + info.size);
			}
			InstallAppx(path);
		}
		catch (Exception ex)
		{
			Api.Diag("DownloadAndInstall failed: " + ex.Message);
			// 退回手动：直接把直链丢给浏览器
			try
			{
				string url2 = info.url;
				if (url2.IndexOf("http", StringComparison.OrdinalIgnoreCase) != 0)
				{
					url2 = Api.BASE + url2 + "?sharecode=" + Api.SHARECODE;
				}
				UwpCompat.OpenUrl(url2);
			}
			catch
			{
			}
			UwpCompat.Alert("自动更新失败",
				"原因：" + ex.Message + "\n\n" +
				"已改为手动下载，下载完点一下那个 appx 即可安装。" +
				(string.IsNullOrEmpty(path) ? "" : ("\n\n本地路径：\n" + path)));
		}
	}

	/// 下载完成后 XAP 落在公共下载目录，这个路径是 W10M 固定的。
	public const string PhoneDownloads = "C:\\Data\\Users\\Public\\Downloads\\";

	/// 更新安装包的最终落点（SChat 固定用这个名字，避免每次版本不同找不到）。
	public const string PhoneXapPath = PhoneDownloads + "SChat.xap";

	/// 第一步：把 XAP 下载到公共下载目录。
	/// Silverlight 没有「静默安装」的能力（Windows.Management.Deployment 不在
	/// 它的 API 子集里，实测编译报 CS0234），所以只能让系统浏览器去下载。
	public static void OpenDownload(Info info)
	{
		string abs = AbsoluteUrl((info == null) ? "" : info.url);
		if (string.IsNullOrEmpty(abs))
		{
			return;
		}
		UwpCompat.OpenUrl(abs);
	}

	/// 第二步：文件已经在 Downloads 里了，用 file:/// 交给系统打开。
	/// ImMobile 注册了 .xap 文件关联，系统会把它路由过去，由它完成安装。
	/// 这是 Silverlight 上唯一能「从应用内唤起安装器」的通道 ——
	/// WebBrowserTask 是它唯一能启动外部程序的手段。
	public static void LaunchInstaller()
	{
		try
		{
			UwpCompat.OpenUrl("file:///" + PhoneXapPath.Replace('\\', '/'));
		}
		catch (Exception ex)
		{
			Api.Diag("LaunchInstaller failed: " + ex.Message);
		}
	}

	/// 更新弹窗文案：一次讲清两条路，不让用户猜。
	public static string DescribeChoice(Info info)
	{
		string ver = (info == null) ? "" : ((!(info.name == "")) ? info.name : info.code.ToString());
		string size = ((info == null || info.size <= 0) ? "" : ("（约 " + (info.size / 1024 / 1024 + 1) + " MB）"));
		string cur = (info == null) ? "" : ("当前 " + info.localVer + " → ");
		string body = "";
		if (info != null && !string.IsNullOrEmpty(info.notes))
		{
			// 更新内容是用户在意的第一件事，放最前面
			body = info.notes.Trim() + "\n\n";
		}
		return body + "发现新版本 " + ver + size + "（当前 " + info.localVer + "）\n\n" +
			"确定 = 应用内更新；取消 = 浏览器下载";
	}

	/// 当前安装包版本，形如 9.3.1
	public static string AppVersionText()
	{
		try
		{
			Windows.ApplicationModel.PackageVersion v =
				Windows.ApplicationModel.Package.Current.Id.Version;
			return v.Major + "." + v.Minor + "." + v.Build;
		}
		catch
		{
			return "未知版本";
		}
	}

	public static string Describe(Info info)
	{
		if (info == null)
		{
			return "";
		}
		string text = ((info.size <= 0) ? "" : ("（" + info.size / 1024 / 1024 + " MB）"));
		return "新版本 " + ((!(info.name == "")) ? info.name : info.code.ToString()) + text +
			"\n\n点「下载」会用浏览器下载安装包。\n下载完成后在「文件 → 下载」里点它，\n系统会自动弹出安装。";
	}
}
}
