// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// Reading a QR code with the camera: the preview runs on a CaptureElement, a frame is
// taken every half second, handed to ZXing, and the first code that decodes goes back to
// the page that asked - the QR page for invites, the login page for account codes.
using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.W10M.Platform;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using ZXing;

namespace DeltaChat.W10M.Views
{
    public sealed partial class QrScanPage : Page
    {
        MediaCapture _capture;
        CancellationTokenSource _scanning;
        string _purpose = "join";
        bool _done;

        public QrScanPage() { InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _purpose = e.Parameter as string ?? "join";
            await StartAsync();
        }

        protected override async void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            await StopAsync();
        }

        async Task StartAsync()
        {
            try
            {
                var cameras = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                var back = cameras.FirstOrDefault(c => c.EnclosureLocation != null && c.EnclosureLocation.Panel == Windows.Devices.Enumeration.Panel.Back) ?? cameras.FirstOrDefault();
                if (back == null) { _status.Text = Strings.Get("QrNoCamera"); return; }

                _capture = new MediaCapture();
                await _capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    VideoDeviceId = back.Id,
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    PhotoCaptureSource = PhotoCaptureSource.VideoPreview,
                });
                _preview.Source = _capture;
                await _capture.StartPreviewAsync();
                // Windows 10 Mobile mounts the back camera sensor rotated 90 degrees, so the
                // preview needs that correction to look upright. A desktop/laptop webcam (the
                // x86/x64 builds) is already upright, and forcing the rotation there tips the
                // preview on its side - so only rotate on the phone.
                if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Mobile")
                    try { _capture.SetPreviewRotation(VideoRotation.Clockwise90Degrees); } catch (Exception) { }
                try
                {
                    var focus = _capture.VideoDeviceController.FocusControl;
                    if (focus.Supported && focus.SupportedFocusModes.Contains(Windows.Media.Devices.FocusMode.Continuous))
                    {
                        focus.Configure(new Windows.Media.Devices.FocusSettings { Mode = Windows.Media.Devices.FocusMode.Continuous, AutoFocusRange = Windows.Media.Devices.AutoFocusRange.Normal });
                        await focus.FocusAsync();
                    }
                }
                catch (Exception) { }

                _scanning = new CancellationTokenSource();
                var loop = ScanLoopAsync(_scanning.Token);
            }
            catch (UnauthorizedAccessException) { _status.Text = Strings.Get("QrCameraDenied"); }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        async Task StopAsync()
        {
            if (_scanning != null) { _scanning.Cancel(); _scanning = null; }
            if (_capture == null) return;
            try { await _capture.StopPreviewAsync(); } catch (Exception) { }
            try { _capture.Dispose(); } catch (Exception) { }
            _capture = null;
            _preview.Source = null;
        }

        async Task ScanLoopAsync(CancellationToken ct)
        {
            var reader = new BarcodeReader
            {
                AutoRotate = true,
                Options = new ZXing.Common.DecodingOptions { TryHarder = true, PossibleFormats = new[] { BarcodeFormat.QR_CODE } },
            };
            var props = _capture.VideoDeviceController.GetMediaStreamProperties(MediaStreamType.VideoPreview) as VideoEncodingProperties;
            int w = props == null ? 640 : (int)props.Width, h = props == null ? 480 : (int)props.Height;

            while (!ct.IsCancellationRequested && !_done)
            {
                try
                {
                    using (var frame = new Windows.Media.VideoFrame(BitmapPixelFormat.Bgra8, w, h))
                    using (var got = await _capture.GetPreviewFrameAsync(frame))
                    {
                        SoftwareBitmap bmp = got.SoftwareBitmap;
                        if (bmp != null)
                        {
                            byte[] pixels = new byte[4 * bmp.PixelWidth * bmp.PixelHeight];
                            bmp.CopyToBuffer(pixels.AsBuffer());
                            Result result = reader.Decode(pixels, bmp.PixelWidth, bmp.PixelHeight, RGBLuminanceSource.BitmapFormat.BGRA32);
                            if (result != null && !string.IsNullOrEmpty(result.Text))
                            {
                                _done = true;
                                OnDecoded(result.Text);
                                return;
                            }
                        }
                    }
                }
                catch (Exception ex) { _status.Text = ex.Message; }
                try { await Task.Delay(500, ct); } catch (OperationCanceledException) { return; }
            }
        }

        void OnDecoded(string text)
        {
            if (_purpose == "login")
            {
                if (Frame.CanGoBack) Frame.GoBack();
                Frame.Navigate(typeof(LoginPage), text);
                return;
            }
            if (Frame.CanGoBack) Frame.GoBack();
            Frame.Navigate(typeof(QrPage), text);
        }
    }
}
