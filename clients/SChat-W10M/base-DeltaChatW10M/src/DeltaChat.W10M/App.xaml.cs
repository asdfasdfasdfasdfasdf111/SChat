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

// The one place the context lives. The protocol library is host-agnostic; this host is
// responsible for storage location, for getting events onto the UI thread, and for what
// an incoming message means - a toast, a badge on the tile.
using System;
using DeltaChat.Core;
using DeltaChat.W10M.Platform;
using DeltaChat.W10M.Views;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Background;
using Windows.ApplicationModel.Core;
using Windows.ApplicationModel.Resources.Core;
using Windows.Foundation.Metadata;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M
{
    sealed partial class App : Application
    {
        /// <summary>The single context, shared by every page.</summary>
        public static DcContext Context { get { return Session.Context; } }

        /// <summary>
        /// The chat currently on screen, or 0. Checked before a toast is raised so a message
        /// you are already looking at does not also arrive as a notification.
        /// </summary>
        public static uint ForegroundChatId;

        static CoreDispatcher _dispatcher;

        public App()
        {
            try { InitializeComponent(); }
            catch (Exception ex) { LogCrash("InitializeComponent", ex); throw; }
            Suspending += OnSuspending;
            Resuming += OnResuming;
            UnhandledException += OnUnhandledException;
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => LogCrash("UnobservedTask", e.Exception);
        }

        /// <summary>
        /// The last crash, written to LocalState\crash.txt: a phone has no debugger attached,
        /// and the settings page shows this file so a failure can be reported.
        /// </summary>
        public static void LogCrash(string where, Exception ex)
        {
            try
            {
                string path = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "crash.txt");
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("s") + " " + where + ": " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch (Exception) { }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Strings.EnsureChosen();
            Frame root = EnsureRoot();

            if (!e.PrelaunchActivated)
            {
                if (root.Content == null)
                    root.Navigate(Context.IsConfigured ? typeof(MainPage) : typeof(LoginPage), e.Arguments);
                Window.Current.Activate();
            }
        }

        /// <summary>
        /// An openpgp4fpr: invite link or a dcaccount: code opened from elsewhere.
        /// </summary>
        protected override void OnActivated(IActivatedEventArgs args)
        {
            Frame root = EnsureRoot();
            var protocol = args as ProtocolActivatedEventArgs;
            string uri = protocol != null && protocol.Uri != null ? protocol.Uri.OriginalString : null;

            if (root.Content == null)
                root.Navigate(Context.IsConfigured ? typeof(MainPage) : typeof(LoginPage));
            if (!string.IsNullOrEmpty(uri))
            {
                if (Context.IsConfigured) root.Navigate(typeof(QrPage), uri);
                else root.Navigate(typeof(LoginPage), uri);
            }
            Window.Current.Activate();
        }

        Frame EnsureRoot()
        {
            var root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = CreateRootFrame();
                Window.Current.Content = root;
                Session.Ensure();
                _dispatcher = CoreApplication.MainView.CoreWindow.Dispatcher;
                Session.Post = OnUi;
                Session.MessageArrived += OnMessageArrived;
                if (Context.IsConfigured)
                {
                    Context.StartIo();
                    var arranging = BackgroundWork.ApplyAsync();
                }
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            return root;
        }

        /// <summary>
        /// The frame everything is shown in. FlowDirection is set on it rather than on each
        /// page, so a right-to-left language mirrors the whole layout.
        /// </summary>
        static Frame CreateRootFrame()
        {
            var frame = new Frame { FlowDirection = Strings.DirectionFor(Strings.Current) };
            frame.NavigationFailed += OnNavigationFailed;
            frame.Navigated += (s, a) => UpdateBackButton(frame);
            ConfigureStatusBar();
            return frame;
        }

        /// <summary>
        /// Hands the strip along the top of a phone screen back to the shell, coloured to
        /// match the app's own bar. StatusBar exists on phones only, hence the check.
        /// </summary>
        static void ConfigureStatusBar()
        {
            // The check must sit in a method that does not itself mention StatusBar: the
            // type is loaded when the method is compiled, which is before any line runs.
            if (!ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar")) return;
            ConfigureStatusBarCore();
        }

        static async void ConfigureStatusBarCore()
        {
            try
            {
                var bar = StatusBar.GetForCurrentView();
                bar.BackgroundColor = Color.FromArgb(0xFF, 0x21, 0x8F, 0x8F);
                bar.BackgroundOpacity = 1;
                bar.ForegroundColor = Colors.White;
                await bar.ShowAsync();
            }
            catch (Exception) { }
        }

        /// <summary>Rebuilds the interface in the language now in force.</summary>
        public static void ReloadInterface()
        {
            try
            {
                ResourceContext.ResetGlobalQualifierValues();
                ResourceContext.GetForCurrentView().Reset();
            }
            catch (Exception) { }
            var frame = CreateRootFrame();
            Window.Current.Content = frame;
            frame.Navigate(Context.IsConfigured ? typeof(MainPage) : typeof(LoginPage));
        }

        /// <summary>Run something on the UI thread from a background continuation.</summary>
        public static void OnUi(Action a)
        {
            if (a == null || _dispatcher == null) return;
            if (_dispatcher.HasThreadAccess) a();
            else { var ignore = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a()); }
        }

        static void OnMessageArrived(uint chatId, uint msgId)
        {
            Tiles.UpdateBadge();
            if (ForegroundChatId == chatId) return;
            var chat = Context.GetChat(chatId);
            if (chat == null || chat.IsMuted) return;
            var m = Context.GetMsg(msgId);
            if (m == null || m.IsOutgoing) return;
            if (!Session.Settings.Notifications) return;
            Toasts.Show(chatId, Context.GetChatName(chatId), Toasts.Preview(m), Session.Settings.NotificationSound);
        }

        static void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null || !frame.CanGoBack) return;
            e.Handled = true;
            frame.GoBack();
        }

        public static void UpdateBackButton(Frame frame)
        {
            SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                frame.CanGoBack ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
        }

        void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                // Only saving here. The extended session that keeps the app alive was taken
                // while it was still on screen; asking for one now would be too late.
                Session.Settings.Save();
                if (Session.HasContext) Context.Flush();
            }
            catch (Exception) { }
            deferral.Complete();
        }

        /// <summary>
        /// A suspended app's sockets are gone by the time it comes back; the loops notice
        /// and reconnect, and a nudge makes that immediate.
        /// </summary>
        void OnResuming(object sender, object e)
        {
            if (!Session.HasContext || !Context.IsConfigured) return;
            if (Session.Settings.BackgroundKind == BackgroundWork.Always)
            {
                var holding = BackgroundWork.BeginAlwaysAsync();
            }
            Context.StartIo();
            Context.Interrupt();
        }

        /// <summary>
        /// The timer waking the app up with no window on screen: one fetch, one send, the
        /// ordinary event path raising notifications and setting the tile, then out.
        /// </summary>
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            var deferral = args.TaskInstance.GetDeferral();
            try
            {
                Session.Ensure();
                Session.MessageArrived -= OnMessageArrived;
                Session.MessageArrived += OnMessageArrived;
                if (!Context.IsConfigured) return;
                BackgroundWork.NoteWakeup();
                if (Context.IsIoRunning)
                {
                    Context.Interrupt();
                    await System.Threading.Tasks.Task.Delay(8000);
                }
                else
                {
                    using (var cts = new System.Threading.CancellationTokenSource(25000))
                        await Context.FetchOnceAsync(cts.Token);
                }
                Context.Flush();
            }
            catch (Exception ex) { BackgroundWork.NoteError(ex.Message); }
            finally { deferral.Complete(); }
        }

        static void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                Session.LastError = e.Message;
                LogCrash("Unhandled", e.Exception);
                if (Session.HasContext) Context.Flush();
            }
            catch (Exception) { }
        }
    }
}
