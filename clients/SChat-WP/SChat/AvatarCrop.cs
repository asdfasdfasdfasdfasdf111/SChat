using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace SChat;

/// <summary>
/// 换头像：选图 → 方形裁剪（拖动 + 缩放）→ 压成 256×256 JPEG → 上传。
/// 对齐 Android 的 AvatarCropDialog —— 只有头像要裁，发图片不裁。
/// </summary>
static class AvatarCrop
{
    const double Viewport = 260;

    public static async Task<(string? path, string? error)> RunAsync(Window window)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".webp");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is null) return (null, null);

        try
        {
            var bmp = new BitmapImage();
            using (var s = await file.OpenAsync(FileAccessMode.Read)) await bmp.SetSourceAsync(s);

            double pvW = bmp.PixelWidth, pvH = bmp.PixelHeight;
            if (pvW < 1 || pvH < 1) return (null, "读不出图片尺寸");

            var fit = Math.Max(Viewport / pvW, Viewport / pvH);
            var img = new Image { Source = bmp, Width = pvW * fit, Height = pvH * fit, Stretch = Stretch.Fill };
            var offset = new TranslateTransform();
            img.RenderTransform = offset;

            void Clamp()
            {
                offset.X = Math.Min(0, Math.Max(Viewport - img.Width, offset.X));
                offset.Y = Math.Min(0, Math.Max(Viewport - img.Height, offset.Y));
            }
            Clamp();

            var frame = new Border
            {
                Width = Viewport,
                Height = Viewport,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)),
                Child = new Grid { Children = { img } },
                Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Viewport, Viewport) }
            };

            var zoom = new Slider { Minimum = 1, Maximum = 4, Value = 1, Width = Viewport, StepFrequency = 0.05 };
            zoom.ValueChanged += (_, e) =>
            {
                // 以视口中心为锚点缩放
                var cx = (Viewport / 2 - offset.X) / Math.Max(1, img.Width);
                var cy = (Viewport / 2 - offset.Y) / Math.Max(1, img.Height);
                img.Width = pvW * fit * e.NewValue;
                img.Height = pvH * fit * e.NewValue;
                offset.X = Viewport / 2 - img.Width * cx;
                offset.Y = Viewport / 2 - img.Height * cy;
                Clamp();
            };

            double dragX = 0, dragY = 0;
            var dragging = false;
            frame.PointerPressed += (s, e) =>
            {
                dragging = true;
                var p = e.GetCurrentPoint(frame).Position;
                dragX = p.X - offset.X;
                dragY = p.Y - offset.Y;
                frame.CapturePointer(e.Pointer);
            };
            frame.PointerMoved += (s, e) =>
            {
                if (!dragging) return;
                var p = e.GetCurrentPoint(frame).Position;
                offset.X = p.X - dragX;
                offset.Y = p.Y - dragY;
                Clamp();
            };
            frame.PointerReleased += (s, e) => { dragging = false; frame.ReleasePointerCapture(e.Pointer); };
            frame.PointerCaptureLost += (_, _) => dragging = false;

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(frame);
            panel.Children.Add(new TextBlock
            {
                Text = "拖动调整位置，滑杆缩放。方框里就是头像。",
                FontSize = 12,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A))
            });
            panel.Children.Add(zoom);

            var dlg = new ContentDialog
            {
                Title = "裁剪头像",
                Content = panel,
                PrimaryButtonText = "确定",
                CloseButtonText = "取消",
                XamlRoot = (window.Content as FrameworkElement)?.XamlRoot,
                CornerRadius = new CornerRadius(0),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0))
            };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) return (null, null);

            // 视口那块方块换算回原图像素
            var pxPerPoint = pvW / img.Width;             // 显示 1 点 = 多少原图像素
            var side = (uint)Math.Max(1, Math.Round(Viewport * pxPerPoint));
            var sx = (uint)Math.Max(0, Math.Round(-offset.X * pxPerPoint));
            var sy = (uint)Math.Max(0, Math.Round(-offset.Y * (pvH / img.Height)));
            if (sx + side > pvW) sx = (uint)Math.Max(0, (long)pvW - side);
            if (sy + side > pvH) sy = (uint)Math.Max(0, (long)pvH - side);

            using var srcStream = await file.OpenAsync(FileAccessMode.Read);
            var dec = await BitmapDecoder.CreateAsync(srcStream);
            var cropTransform = new BitmapTransform
            {
                Bounds = new BitmapBounds { X = sx, Y = sy, Width = side, Height = side },
                ScaledWidth = 256,
                ScaledHeight = 256
            };
            var cropped = await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                cropTransform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);

            using var outStream = new InMemoryRandomAccessStream();
            var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outStream);
            enc.SetSoftwareBitmap(cropped);
            await enc.FlushAsync();
            outStream.Seek(0);
            var bytes = new byte[(int)outStream.Size];
            await outStream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            cropped.Dispose();

            return await Api.UploadAvatar(bytes);
        }
        catch (Exception ex)
        {
            return (null, "裁剪失败：" + ex.Message);
        }
    }
}
