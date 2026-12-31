using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DavDisk
{
    internal sealed class MainWindow : Window
    {
        private readonly SettingsStore store = new SettingsStore(Path.Combine(SettingsStore.AppDirectory, "settings.json"));
        private readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        private System.Drawing.Icon trayMountedArtwork, trayUnmountedArtwork;
        private bool? trayMounted;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private readonly bool preview, silent;
        internal readonly Border Surface;
        private readonly TextBox url, remote, user, rclone, cache, logs, volumeLabel;
        private readonly PasswordBox password;
        private readonly ComboBox drive, vendor;
        private readonly CheckBox remember, readOnly, autoMount, login, quiet;
        private readonly Button save, test, mount, unmount, open, pin, applyMountChanges;
        private readonly StackPanel fields, advanced, options;
        private readonly TextBlock status, detail, driveLabel, serverHint, quotaLabel, diskTitle;
        private readonly ProgressBar quotaBar;
        private readonly System.Windows.Shapes.Ellipse statusDot;
        private readonly Expander connection;
        private Backend backend;
        private Settings loaded, activeSettings, redaction = new Settings();
        private bool busy, polling, quitting, wantMounted, constraining, regionUpdateQueued;
        private TaskCompletionSource<bool> pollFinished;
        private int retries;
        private DateTime nextRestart, nextQuota;
        private string loadError;
        internal bool HasNativeGlass { get; private set; }

        public MainWindow(bool isPreview, bool startSilent)
        {
            preview = isPreview; silent = startSilent;
            Title = "DavDisk · 云盘就在手边"; Width = 392; SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Transparent; FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); FontSize = 12;
            HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
            UseLayoutRounding = true; SnapsToDevicePixels = true;
            Icon = AppIcon.Image();
            MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 28);
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DavDisk.MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("缺少界面资源。");
                Surface = (Border)XamlReader.Load(stream);
            }
            Content = Surface;
            Find<Image>("BrandIcon").Source = Icon;
            ((ScrollViewer)Surface.FindName("Viewport")).MaxHeight = MaxHeight - 2;
            url = Find<TextBox>("UrlInput"); remote = Find<TextBox>("RemoteInput"); user = Find<TextBox>("UserInput"); rclone = Find<TextBox>("RcloneInput"); cache = Find<TextBox>("CacheInput"); logs = Find<TextBox>("LogText");
            volumeLabel = Find<TextBox>("VolumeLabelInput");
            password = Find<PasswordBox>("PasswordInput"); drive = Find<ComboBox>("DriveInput"); vendor = Find<ComboBox>("VendorInput");
            remember = Find<CheckBox>("RememberInput"); readOnly = Find<CheckBox>("ReadOnlyInput"); autoMount = Find<CheckBox>("AutoMountInput"); login = Find<CheckBox>("LoginInput"); quiet = Find<CheckBox>("SilentInput");
            save = Find<Button>("SaveButton"); test = Find<Button>("TestButton"); mount = Find<Button>("MountButton"); unmount = Find<Button>("UnmountButton"); open = Find<Button>("OpenButton"); pin = Find<Button>("PinButton");
            applyMountChanges = Find<Button>("ApplyMountChangesButton");
            fields = Find<StackPanel>("ConnectionFields"); advanced = Find<StackPanel>("AdvancedFields"); options = Find<StackPanel>("OptionFields");
            status = Find<TextBlock>("StatusText"); detail = Find<TextBlock>("DetailText"); driveLabel = Find<TextBlock>("DriveLabel"); serverHint = Find<TextBlock>("ServerHint"); quotaLabel = Find<TextBlock>("QuotaLabel"); quotaBar = Find<ProgressBar>("QuotaBar");
            diskTitle = Find<TextBlock>("DiskTitle");
            statusDot = Find<System.Windows.Shapes.Ellipse>("StatusDot"); connection = Find<Expander>("ConnectionExpander");
            for (char c = 'D'; c <= 'Z'; c++) drive.Items.Add(c + ":");
            foreach (string name in new[] { "通用 WebDAV", "Nextcloud", "ownCloud", "rclone WebDAV" }) vendor.Items.Add(name);
            try { loaded = preview ? new Settings() : store.Load(); }
            catch (Exception ex) { loaded = new Settings(); loadError = "配置无法读取（" + ex.GetType().Name + "），请重新填写或从备份恢复。"; }
            Populate(loaded);
            if (preview)
            {
                url.Text = "https://cloud.example.com/dav/"; remote.Text = "音乐"; user.Text = "my-cloud"; password.Password = "preview";
                volumeLabel.Text = "我的云盘";
                SetQuota(QuotaInfo.Parse(Json.Read("{\"used\":137438953472,\"free\":412316860416}")));
                connection.IsExpanded = false;
            }
            else connection.IsExpanded = string.IsNullOrWhiteSpace(loaded.ServerUrl) || loadError != null;
            UpdateSummary();
            save.Click += delegate { SaveClicked(); };
            applyMountChanges.Click += async delegate { await ApplyMountChangesAsync(); };
            test.Click += async delegate { await TestClickedAsync(); };
            mount.Click += async delegate { await MountClickedAsync(false); };
            unmount.Click += async delegate { await UnmountClickedAsync(); };
            open.Click += delegate { if (backend != null) TryOpen(backend.Configuration.Drive + "\\"); };
            Find<Button>("SettingsButton").Click += delegate { connection.IsExpanded = !connection.IsExpanded; };
            Find<Button>("CloseButton").Click += delegate { HideToTray(); };
            Find<Button>("MinimizeButton").Click += delegate { if (preview) WindowState = WindowState.Minimized; else Hide(); };
            pin.Click += delegate { Topmost = !Topmost; UpdatePin(); };
            Find<Grid>("DragArea").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) { DragMove(); SnapToEdge(); } };
            Find<Button>("BrowseButton").Click += delegate {
                Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Filter = "rclone 程序|rclone.exe", CheckFileExists = true };
                if (f.ShowDialog(this) == true) rclone.Text = f.FileName;
            };
            Find<Button>("RcloneLink").Click += delegate { TryOpen("https://rclone.org/downloads/"); };
            Find<Button>("WinFspLink").Click += delegate { TryOpen("https://winfsp.dev/rel/"); };
            Find<Button>("InstallDriverButton").Click += delegate { TryOpen("https://winfsp.dev/rel/"); };
            Find<Button>("DataLink").Click += delegate { Directory.CreateDirectory(SettingsStore.AppDirectory); TryOpen(SettingsStore.AppDirectory); };
            drive.SelectionChanged += delegate { UpdateSummary(); UpdateActions(); };
            volumeLabel.TextChanged += delegate { UpdateSummary(); UpdateActions(); };
            url.TextChanged += delegate { UpdateSummary(); if (!wantMounted) ResetQuota(); };
            remote.TextChanged += delegate { if (!wantMounted) ResetQuota(); };
            user.TextChanged += delegate { if (!wantMounted) ResetQuota(); };
            password.PasswordChanged += delegate { if (!wantMounted) ResetQuota(); };
            vendor.SelectionChanged += delegate { if (!wantMounted) ResetQuota(); };
            login.Checked += delegate { autoMount.IsChecked = true; remember.IsChecked = true; };
            quiet.IsEnabled = login.IsChecked == true;
            login.Checked += delegate { quiet.IsEnabled = true; };
            login.Unchecked += delegate { quiet.IsEnabled = false; };
            GlassBackdrop.ConfigureFrame(this);
            SourceInitialized += delegate {
                HasNativeGlass = GlassBackdrop.Apply(this);
                if (!HasNativeGlass) { Background = new SolidColorBrush(Color.FromRgb(238, 241, 249)); Surface.Background = new SolidColorBrush(Color.FromRgb(241, 243, 250)); }
                GlassBackdrop.UpdateRegion(this);
            };
            SizeChanged += delegate { ConstrainToWorkArea(); QueueRegionUpdate(); };
            ContentRendered += delegate { QueueRegionUpdate(); };
            StateChanged += delegate { if (!preview && WindowState == WindowState.Minimized) { Hide(); WindowState = WindowState.Normal; } };
            if (!preview) SetupTray();
            Closing += OnClosing;
            Closed += delegate { timer.Stop(); tray.Visible = false; tray.Dispose(); if (trayMountedArtwork != null) trayMountedArtwork.Dispose(); if (trayUnmountedArtwork != null) trayUnmountedArtwork.Dispose(); if (backend != null) backend.Dispose(); if (!preview && Application.Current != null) Application.Current.Shutdown(); };
            SetStatus(preview ? "界面预览" : "准备就绪", preview ? "此窗口不连接服务器；容量为演示数据。" : "设置好连接，就可以挂载。", false);
            if (loadError != null) SetStatus("需要重新配置", loadError, true);
            UpdateActions();
        }
        private T Find<T>(string name) where T : class { return (T)Surface.FindName(name); }
        private void QueueRegionUpdate()
        {
            if (regionUpdateQueued || Dispatcher.HasShutdownStarted) return;
            regionUpdateQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate {
                regionUpdateQueued = false;
                if (IsVisible) GlassBackdrop.UpdateRegion(this);
            }));
        }
        internal void SetExpandedForPreview(bool expanded) { connection.IsExpanded = expanded; UpdateLayout(); }
        private void Populate(Settings s)
        {
            redaction = s.Copy(); url.Text = s.ServerUrl; remote.Text = s.RemotePath; user.Text = s.Username; password.Password = s.Password;
            drive.SelectedItem = s.Drive; if (drive.SelectedIndex < 0) drive.SelectedItem = "W:";
            volumeLabel.Text = s.VolumeLabel;
            remember.IsChecked = s.RememberPassword; readOnly.IsChecked = s.ReadOnly; autoMount.IsChecked = s.AutoMount;
            login.IsChecked = s.StartAtLogin; quiet.IsChecked = s.SilentStart; Topmost = s.AlwaysOnTop; UpdatePin();
            rclone.Text = s.RclonePath; cache.Text = s.CacheGiB.ToString();
            vendor.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "other", "nextcloud", "owncloud", "rclone" }, s.Vendor));
        }
        private void UpdatePin()
        {
            pin.Opacity = Topmost ? 1 : 0.58; pin.ToolTip = Topmost ? "已置顶 · 点击取消" : "点击置顶，像冰箱贴一样留在桌面";
        }
        private void UpdateSummary()
        {
            bool mounted = backend != null && backend.MountConfirmed;
            driveLabel.Text = mounted ? backend.Configuration.Drive : Convert.ToString(drive.SelectedItem);
            diskTitle.Text = mounted ? backend.Configuration.VolumeLabel : (string.IsNullOrWhiteSpace(volumeLabel.Text) ? "WebDAV" : volumeLabel.Text.Trim());
            Uri address;
            serverHint.Text = Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out address) ? address.Host : "等待连接你的服务器";
        }
        private void SnapToEdge()
        {
            HwndSource source = (HwndSource)PresentationSource.FromVisual(this); if (source == null) return;
            System.Drawing.Rectangle pixels = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            Point begin = source.CompositionTarget.TransformFromDevice.Transform(new Point(pixels.Left, pixels.Top));
            Point end = source.CompositionTarget.TransformFromDevice.Transform(new Point(pixels.Right, pixels.Bottom));
            if (Math.Abs(Left - begin.X) < 18) Left = begin.X + 10;
            if (Math.Abs(Top - begin.Y) < 18) Top = begin.Y + 10;
            if (Math.Abs(Left + ActualWidth - end.X) < 18) Left = end.X - ActualWidth - 10;
            if (Math.Abs(Top + ActualHeight - end.Y) < 18) Top = end.Y - ActualHeight - 10;
            ConstrainToWorkArea();
        }
        private void ConstrainToWorkArea()
        {
            if (constraining || !IsVisible) return;
            HwndSource source = PresentationSource.FromVisual(this) as HwndSource;
            if (source == null || source.CompositionTarget == null) return;
            constraining = true;
            try {
                System.Drawing.Rectangle pixels = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
                Point begin = source.CompositionTarget.TransformFromDevice.Transform(new Point(pixels.Left, pixels.Top));
                Point end = source.CompositionTarget.TransformFromDevice.Transform(new Point(pixels.Right, pixels.Bottom));
                MaxHeight = Math.Max(260, end.Y - begin.Y - 24);
                Find<ScrollViewer>("Viewport").MaxHeight = MaxHeight - 2;
                if (!double.IsNaN(Top)) Top = Math.Max(begin.Y + 10, Math.Min(Top, end.Y - ActualHeight - 10));
                if (!double.IsNaN(Left)) Left = Math.Max(begin.X + 10, Math.Min(Left, end.X - ActualWidth - 10));
            }
            finally { constraining = false; }
        }
        private void SetupTray()
        {
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开悬浮窗", null, delegate { RestoreWindow(); });
            menu.Items.Add("挂载", null, async delegate { await MountClickedAsync(false); });
            menu.Items.Add("安全卸载", null, async delegate { await UnmountClickedAsync(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, async delegate { await QuitAsync(); });
            trayMountedArtwork = AppIcon.Tray(true); trayUnmountedArtwork = AppIcon.Tray(false);
            tray.Icon = trayUnmountedArtwork; trayMounted = false; tray.Text = "DavDisk · 未挂载"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += delegate { RestoreWindow(); };
            timer.Tick += async delegate { await PollAsync(); }; timer.Start();
        }
        internal async Task InitializeAsync()
        {
            if (preview || !await BeginOperationAsync()) return;
            try { await CleanOfflineCacheAsync(); }
            finally { busy = false; UpdateActions(); }
            if (loadError != null || quitting) return;
            if (loaded.AutoMount) await MountClickedAsync(true);
        }
        private Settings ReadSettings()
        {
            int limit; if (!int.TryParse(cache.Text, out limit)) throw new ArgumentException("缓存目标需要填写 1 到 1024 的整数。");
            Settings s = new Settings {
                ServerUrl = url.Text, RemotePath = remote.Text, Username = user.Text, Password = password.Password,
                Drive = Convert.ToString(drive.SelectedItem), VolumeLabel = volumeLabel.Text, RclonePath = rclone.Text.Trim(), RememberPassword = remember.IsChecked == true,
                CacheGiB = limit, ReadOnly = readOnly.IsChecked == true, AutoMount = autoMount.IsChecked == true,
                StartAtLogin = login.IsChecked == true, SilentStart = quiet.IsChecked == true, AlwaysOnTop = Topmost,
                Vendor = new[] { "other", "nextcloud", "owncloud", "rclone" }[Math.Max(0, vendor.SelectedIndex)]
            };
            redaction = s; return s.Validate();
        }
        private void Persist(Settings settings)
        {
            store.Save(settings);
            StartupRegistration.Apply(settings, Assembly.GetExecutingAssembly().Location);
            loaded = settings; loadError = null;
        }
        private void SaveClicked()
        {
            if (busy || polling || preview) return;
            try {
                Settings settings = ReadSettings(); Persist(settings);
                SetStatus("设置已保存", settings.StartAtLogin ? "下次登录 Windows 时自动挂载" + (settings.SilentStart ? "，静默留在托盘。" : "。") : "连接信息已在本机保存。", false);
            }
            catch (Exception ex) { ShowError(ex); }
        }
        private async Task TestClickedAsync()
        {
            if (wantMounted || preview || !await BeginOperationAsync()) return;
            try {
                Settings s = ReadSettings(); SetStatus("正在测试连接…", "验证账号和目录，同时识别存储配额。", false);
                using (Backend probe = new Backend(s, AddLog, Path.Combine(SettingsStore.AppDirectory, "cache"))) {
                    await probe.StartAsync(); await probe.TestConnectionAsync(); await RefreshQuotaAsync(probe); await probe.StopAsync();
                }
                SetStatus("连接成功", "服务器与远程目录可以访问。", false);
            }
            catch (Exception ex) { ShowError(ex); }
            finally { busy = false; UpdateActions(); }
        }
        private static bool PermanentFailure(Exception exception)
        {
            if (exception is ArgumentException || exception is FileNotFoundException || exception is Win32Exception) return true;
            string text = exception.Message.ToLowerInvariant();
            return text.Contains("401") || text.Contains("403") || text.Contains("404") || text.Contains("winfsp");
        }
        private async Task MountClickedAsync(bool automatic)
        {
            if (preview || (backend != null && backend.IsRunning && backend.MountRequested) || !await BeginOperationAsync()) return;
            try {
                if (backend != null && backend.IsRunning && backend.MountRequested) return;
                Settings s = ReadSettings(); if (!automatic) Persist(s);
                activeSettings = s; retries = 0;
                if (backend != null) { backend.Dispose(); backend = null; }
                backend = new Backend(s, AddLog, Path.Combine(SettingsStore.AppDirectory, "cache"));
                SetStatus("正在连接…", "正在建立你的本地云盘。", false);
                await backend.StartAsync(); await backend.TestConnectionAsync();
                SetStatus("正在挂载…", "为磁盘准备缓存与文件系统。", false);
                await backend.MountAsync(); wantMounted = true;
                UpdateTray();
                await RefreshQuotaAsync(backend);
                connection.IsExpanded = false;
                SetStatus("已挂载到 " + s.Drive, s.ReadOnly ? "只读模式 · 文件由服务器提供。" : "可以从“此电脑”读写文件。", false);
                tray.Text = "DavDisk · " + s.Drive + " 已挂载"; AddLog("挂载成功：" + s.Drive);
            }
            catch (Exception ex) {
                wantMounted = (backend != null && backend.MountRequested) || (automatic && activeSettings != null && !PermanentFailure(ex));
                if (backend != null && !backend.MountRequested) { backend.Dispose(); backend = null; }
                if (wantMounted) nextRestart = DateTime.UtcNow.AddSeconds(15);
                ShowError(ex);
                if (wantMounted) SetStatus("等待自动恢复", "后台稍后重试，缓存会继续保留。", true);
            }
            finally { busy = false; UpdateActions(); }
        }
        private async Task<bool> UnmountClickedAsync()
        {
            if (!await BeginOperationAsync()) return false;
            try {
                if (backend != null) {
                    SetStatus("正在安全卸载…", "请先关闭使用磁盘的程序，等待文件上传。", false);
                    await backend.UnmountAsync(AddLog); await backend.StopAsync(); backend = null;
                }
                wantMounted = false; activeSettings = null; retries = 0;
                SetStatus("已卸载", "文件上传完成后，磁盘已安全移除。", false); tray.Text = "DavDisk · 未挂载"; AddLog("磁盘已卸载。");
                return true;
            }
            catch (Exception ex) { ShowError(ex); return false; }
            finally { busy = false; UpdateActions(); }
        }
        private async Task ApplyMountChangesAsync()
        {
            if (preview || backend == null || !backend.MountConfirmed || !await BeginOperationAsync()) return;
            bool detached = false;
            try {
                if (backend == null || !backend.IsRunning || !backend.MountConfirmed) throw new InvalidOperationException("当前磁盘已不在挂载状态，请重新连接。");
                Settings next = backend.Configuration.Copy();
                next.Drive = Convert.ToString(drive.SelectedItem); next.VolumeLabel = volumeLabel.Text; next.AlwaysOnTop = Topmost;
                next = next.Validate();
                string previousDrive = backend.Configuration.Drive;
                if (next.Drive == previousDrive && next.VolumeLabel == backend.Configuration.VolumeLabel) return;
                if (next.Drive != previousDrive && Array.Exists(Environment.GetLogicalDrives(), value => value.StartsWith(next.Drive, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("盘符 " + next.Drive + " 已被占用，当前挂载保持不变。请选择其他盘符。");
                SetStatus("正在应用盘符和名称…", "等待上传完成，安全卸载旧盘后重新挂载。", false);
                await backend.UnmountAsync(AddLog); detached = true; UpdateTray();
                await backend.StopAsync(); backend = null; wantMounted = false;
                Persist(next); activeSettings = next; retries = 0;
                backend = new Backend(next, AddLog, Path.Combine(SettingsStore.AppDirectory, "cache"));
                await backend.StartAsync(); await backend.TestConnectionAsync(); await backend.MountAsync();
                wantMounted = true; UpdateTray();
                volumeLabel.Text = next.VolumeLabel;
                UpdateSummary(); await RefreshQuotaAsync(backend);
                SetStatus("已挂载到 " + next.Drive, "磁盘名称：“" + next.VolumeLabel + "”。", false);
                AddLog("盘符/名称已更新：" + previousDrive + " → " + next.Drive);
            }
            catch (Exception ex) {
                wantMounted = backend != null && backend.MountRequested;
                if (!wantMounted && backend != null) { backend.Dispose(); backend = null; }
                ShowError(ex);
                if (detached && !wantMounted) SetStatus("更改尚未完成", "旧盘已卸载，缓存保留。请检查错误后点击挂载重试。", true);
            }
            finally { busy = false; UpdateSummary(); UpdateActions(); }
        }
        private async Task PollAsync()
        {
            if (polling || busy || !wantMounted) return;
            polling = true;
            pollFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try {
                if (backend == null || !backend.IsRunning) {
                    if (DateTime.UtcNow < nextRestart || activeSettings == null) return;
                    retries++;
                    if (backend != null) backend.Dispose();
                    backend = new Backend(activeSettings, AddLog, Path.Combine(SettingsStore.AppDirectory, "cache"));
                    UpdateTray();
                    SetStatus("正在恢复连接…", "第 " + retries + " 次后台尝试，保留原有缓存。", false);
                    Exception failure = null;
                    try { await backend.StartAsync(); await backend.TestConnectionAsync(); await backend.MountAsync(); }
                    catch (Exception ex) { failure = ex; }
                    if (failure != null) {
                        if (!backend.MountRequested) { backend.Dispose(); backend = null; }
                        if (PermanentFailure(failure)) wantMounted = false;
                        nextRestart = DateTime.UtcNow.AddSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Min(4, retries))));
                        AddLog("自动恢复未成功：" + Clean(failure.Message));
                        SetStatus(wantMounted ? "等待网络恢复" : "需要检查连接设置", "缓存已保留。" + (wantMounted ? "稍后自动重试。" : "请打开设置处理账号、地址或驱动问题。"), true);
                        return;
                    }
                    nextQuota = DateTime.MinValue; tray.Text = "DavDisk · " + activeSettings.Drive + " 已挂载";
                }
                if (!backend.MountConfirmed && backend.MountRequested) await backend.CheckMountAsync();
                if (!backend.MountRequested) {
                    wantMounted = false; await backend.StopAsync(); backend = null;
                    SetStatus("挂载未完成", "请检查设置后重新连接。", true); return;
                }
                if (backend.MountConfirmed) {
                    UploadState state = await backend.GetUploadStateAsync();
                    SetStatus("已挂载到 " + backend.Configuration.Drive, state.Describe(), state.Errors > 0 || state.OutOfSpace);
                    if (DateTime.UtcNow >= nextQuota) await RefreshQuotaAsync(backend);
                }
            }
            catch (Exception ex) {
                if (backend != null && !backend.MountRequested) { wantMounted = false; backend.Dispose(); backend = null; }
                SetStatus("挂载状态暂不可读", "未确认上传完成，进程与缓存会保留。", true); AddLog("状态检查失败：" + Clean(ex.Message));
            }
            finally {
                polling = false;
                TaskCompletionSource<bool> completed = pollFinished; pollFinished = null;
                UpdateActions(); if (completed != null) completed.TrySetResult(true);
            }
        }
        private async Task<bool> BeginOperationAsync()
        {
            if (busy) return false;
            busy = true; UpdateActions();
            TaskCompletionSource<bool> pending = pollFinished;
            if (pending != null) await pending.Task;
            return true;
        }
        private void ResetQuota() { quotaLabel.Text = "连接后识别容量"; quotaBar.Value = 0; quotaBar.Opacity = 0.4; }
        private void SetQuota(QuotaInfo quota)
        {
            quotaLabel.Text = quota.Describe(); quotaBar.Value = quota.Percent; quotaBar.Opacity = quota.HasRatio ? 1 : 0.4;
            quotaLabel.ToolTip = quota.HasAny ? "服务器返回的账号或存储池配额；不一定是子目录大小。" : "服务器未提供标准配额；资源管理器可能显示 rclone 的占位容量，不代表实际空间。";
        }
        private async Task RefreshQuotaAsync(Backend target)
        {
            nextQuota = DateTime.UtcNow.AddMinutes(1);
            try { SetQuota(await target.GetQuotaAsync()); }
            catch (Exception ex) { quotaLabel.Text = "容量暂不可读"; quotaBar.Value = 0; quotaBar.Opacity = 0.4; quotaLabel.ToolTip = "容量读取失败；不影响已经建立的挂载。"; AddLog("容量读取失败：" + target.Clean(ex.Message)); }
        }
        private void UpdateActions()
        {
            bool locked = wantMounted || (backend != null && backend.MountRequested);
            bool idle = !busy;
            bool mounted = backend != null && backend.IsRunning && backend.MountConfirmed;
            fields.IsEnabled = idle;
            url.IsEnabled = remote.IsEnabled = user.IsEnabled = password.IsEnabled = idle && !locked;
            drive.IsEnabled = volumeLabel.IsEnabled = idle && (!locked || mounted);
            advanced.IsEnabled = options.IsEnabled = idle && !locked;
            save.IsEnabled = test.IsEnabled = idle && !locked;
            mount.IsEnabled = idle && !locked; mount.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
            unmount.IsEnabled = idle; unmount.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
            unmount.Content = backend != null && backend.MountConfirmed ? "安全卸载" : "停止连接";
            open.IsEnabled = idle && backend != null && backend.IsRunning && backend.MountConfirmed;
            string label = string.IsNullOrWhiteSpace(volumeLabel.Text) ? "WebDAV" : volumeLabel.Text.Trim();
            bool pending = mounted && (Convert.ToString(drive.SelectedItem) != backend.Configuration.Drive || label != backend.Configuration.VolumeLabel);
            applyMountChanges.Visibility = pending ? Visibility.Visible : Visibility.Collapsed; applyMountChanges.IsEnabled = idle && pending;
            UpdateSummary();
            UpdateTray();
        }
        private void UpdateTray()
        {
            if (preview) return;
            bool mounted = backend != null && backend.IsRunning && backend.MountConfirmed;
            if (trayMounted != mounted) { tray.Icon = mounted ? trayMountedArtwork : trayUnmountedArtwork; trayMounted = mounted; }
            tray.Text = mounted ? "DavDisk · " + backend.Configuration.Drive + " 已挂载" : (wantMounted ? "DavDisk · 等待挂载" : "DavDisk · 未挂载");
        }
        private string Clean(string message)
        {
            string text = backend == null ? redaction.Redact(message) : backend.Clean(message);
            return text.Length > 1800 ? text.Substring(0, 1800) + "…" : text;
        }
        private void SetStatus(string title, string description, bool error)
        {
            if (!error) Find<Button>("InstallDriverButton").Visibility = Visibility.Collapsed;
            status.Text = title; detail.Text = description; detail.ToolTip = description;
            status.Foreground = new SolidColorBrush(error ? Color.FromRgb(148, 83, 51) : Color.FromRgb(58, 66, 78));
            statusDot.Fill = new SolidColorBrush(error ? Color.FromRgb(217, 169, 109) : (wantMounted ? Color.FromRgb(125, 182, 155) : Color.FromRgb(161, 171, 190)));
        }
        private void ShowError(Exception ex)
        {
            string message = Clean(UiErrors.Message(ex));
            bool missingDriver = UiErrors.MissingWinFsp(ex);
            SetStatus(missingDriver ? "需要安装挂载组件" : "操作未完成", message.Split(new[] { '\r', '\n' })[0], true); AddLog(Clean(ex.Message));
            Find<Button>("InstallDriverButton").Visibility = missingDriver ? Visibility.Visible : Visibility.Collapsed;
            if (missingDriver) return;
            if (!silent || IsVisible) MessageBox.Show(this, message, "DavDisk", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        private void AddLog(string message)
        {
            if (Dispatcher.HasShutdownStarted) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action<string>(AddLog), message); return; }
            if (logs.Text.Length > 45000) logs.Text = logs.Text.Substring(logs.Text.Length - 30000);
            logs.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine); logs.ScrollToEnd();
        }
        private void TryOpen(string location) { try { Program.Open(location); } catch (Exception ex) { ShowError(ex); } }
        internal void RestoreWindow() { Show(); WindowState = WindowState.Normal; Activate(); }
        private void HideToTray() { if (preview) Close(); else Hide(); }
        private async Task CleanOfflineCacheAsync()
        {
            int count = await Task.Run(() => CacheGuard.CleanOffline(Path.Combine(SettingsStore.AppDirectory, "cache")));
            AddLog("已清理 " + count + " 个已同步缓存文件。");
        }
        private async Task QuitAsync()
        {
            if (busy) { if (!silent) RestoreWindow(); return; }
            if (backend != null || wantMounted) { if (!await UnmountClickedAsync()) return; }
            if (!await BeginOperationAsync()) return;
            try { await CleanOfflineCacheAsync(); }
            finally { busy = false; }
            quitting = true; Close();
        }
        private void OnClosing(object sender, CancelEventArgs args)
        {
            if (preview || quitting) return;
            args.Cancel = true; Hide();
        }
        internal void EndSession()
        {
            quitting = true; timer.Stop(); tray.Visible = false; if (backend != null) backend.Dispose();
        }
    }
}
