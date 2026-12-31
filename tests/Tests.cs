using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace DavDisk
{
    internal static class Tests
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool PtInRegion(IntPtr region, int x, int y);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern int GetRgnBox(IntPtr region, out NativeRect rectangle);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
        private static int assertions;
        private static void Check(bool condition, string description)
        { if (!condition) throw new Exception("FAIL: " + description); assertions++; Console.WriteLine("PASS: " + description); }
        private static void Reject(Action action, string description)
        { bool rejected = false; try { action(); } catch { rejected = true; } Check(rejected, description); }
        [STAThread]
        private static int Main(string[] args)
        {
            string root = args[0];
            string scratch = Path.Combine(root, "test-output", "run-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                bool uiOnly = Array.IndexOf(args, "--ui-only") >= 0;
                if (!uiOnly) {
                TestCore(scratch);
                string executable = Path.Combine(root, "tools", "rclone.exe");
                if (File.Exists(executable)) TestIntegrationAsync(executable, scratch).GetAwaiter().GetResult();
                else Console.WriteLine("SKIP: real rclone integration (tools/rclone.exe is absent)");
                }
                System.Windows.Application app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                MainWindow form = new MainWindow(true, false);
                {
                    form.ShowInTaskbar = false; form.Opacity = 0;
                    form.Show(); form.UpdateLayout();
                    Check(form.WindowStyle == System.Windows.WindowStyle.None, "floating widget has no system title bar or frame");
                    Check(form.Surface.CornerRadius.TopLeft == 3 && System.Windows.Shell.WindowChrome.GetWindowChrome(form).CornerRadius.TopLeft == 3, "surface and native chrome use the requested small 3 px corner radius");
                    IntPtr nativeRegion = CreateRectRgn(0, 0, 0, 0);
                    try { Check(GetWindowRgn(new System.Windows.Interop.WindowInteropHelper(form).Handle, nativeRegion) > 0 && !PtInRegion(nativeRegion, 0, 0) && PtInRegion(nativeRegion, 10, 1), "Windows uses the small rounded region rather than its default large corners"); }
                    finally { DeleteObject(nativeRegion); }
                    Check(form.Icon != null && ((System.Windows.Controls.Image)form.Surface.FindName("BrandIcon")).Source == form.Icon, "window and brand mark use the same embedded original artwork");
                    using (System.Drawing.Icon trayIcon = AppIcon.Tray()) Check(trayIcon.Width >= 16, "embedded ICO decodes as a native Windows tray icon");
                    using (System.Drawing.Icon green = AppIcon.Tray(true))
                    using (System.Drawing.Icon gray = AppIcon.Tray(false))
                    using (System.Drawing.Bitmap greenPixels = green.ToBitmap())
                    using (System.Drawing.Bitmap grayPixels = gray.ToBitmap()) {
                        System.Drawing.Color on = greenPixels.GetPixel(3, 3), off = grayPixels.GetPixel(3, 3);
                        Check(on.G > on.R && on.G > on.B && Math.Abs(off.R - off.G) < 25 && on.ToArgb() != off.ToArgb(), "mounted and unmounted tray icons use distinct green and gray artwork");
                    }
                    using (System.Drawing.Icon exeIcon = System.Drawing.Icon.ExtractAssociatedIcon(Path.Combine(root, "dist", "DavDisk.exe"))) Check(exeIcon != null, "built EXE contains a native Windows icon resource");
                    Check(UiErrors.MissingWinFsp(new Exception("cgofuse: cannot find winfsp")) && UiErrors.Message(new Exception("cgofuse: cannot find winfsp")).Contains("尚未安装"), "missing WinFsp is translated into a clear Chinese prerequisite message");
                    double compact = form.ActualHeight;
                    Check(compact < 520 && form.ActualWidth < 420, "compact widget stays small in device-independent units");
                    RenderWindow(form, Path.Combine(root, "test-output", "preview.png"));
                    form.SetExpandedForPreview(true);
                    Check(form.ActualHeight > compact, "connection settings expand without replacing the widget");
                    Check(form.Top + form.ActualHeight <= System.Windows.SystemParameters.WorkArea.Bottom + 1, "expanding settings keeps its bottom edge inside the screen work area");
                    RenderWindow(form, Path.Combine(root, "test-output", "preview-settings.png"));
                    System.Windows.Controls.ScrollViewer viewport = (System.Windows.Controls.ScrollViewer)form.Surface.FindName("Viewport");
                    viewport.Height = 400; form.UpdateLayout();
                    Check(viewport.ScrollableHeight > 0 && viewport.ComputedVerticalScrollBarVisibility != System.Windows.Visibility.Visible, "expanded settings overflow without displaying a right-hand scrollbar");
                    viewport.ScrollToBottom(); form.UpdateLayout();
                    Check(viewport.VerticalOffset > 0, "hidden scrollbar keeps the settings content scrollable");
                    viewport.ScrollToTop(); viewport.Height = double.NaN; form.UpdateLayout();
                    CheckPollingPresentation(form);
                    CheckMountedEdits(form, scratch);
                    System.Windows.Controls.Expander logPanel = (System.Windows.Controls.Expander)form.Surface.FindName("LogExpander");
                    System.Windows.Controls.TextBox logText = (System.Windows.Controls.TextBox)form.Surface.FindName("LogText");
                    logText.Text = string.Join(Environment.NewLine, new string('x', 180), new string('y', 180), new string('z', 180));
                    logPanel.IsExpanded = true; form.UpdateLayout(); PumpUi();
                    Check(Math.Abs(form.Surface.ActualHeight - form.ActualHeight) <= 2, "glass surface fills the full window when settings and logs are expanded");
                    NativeRect windowBounds, regionBounds;
                    IntPtr resizedRegion = CreateRectRgn(0, 0, 0, 0);
                    try {
                        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(form).Handle, out windowBounds);
                        GetWindowRgn(new System.Windows.Interop.WindowInteropHelper(form).Handle, resizedRegion); GetRgnBox(resizedRegion, out regionBounds);
                        Check(Math.Abs(regionBounds.Bottom - (windowBounds.Bottom - windowBounds.Top)) <= 1, "native rounded region tracks the resized window bottom without leaving an unpainted strip");
                    } finally { DeleteObject(resizedRegion); }
                    RenderWindow(form, Path.Combine(root, "test-output", "preview-settings-logs.png"));
                    logPanel.IsExpanded = false; form.SetExpandedForPreview(false); PumpUi();
                    Check(Math.Abs(form.ActualHeight - compact) <= 2, "collapsing settings and logs removes the previous bottom space");
                    ((System.Windows.Controls.Button)form.Surface.FindName("PinButton")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Check(form.Topmost, "green window button actually toggles always-on-top");
                    ((System.Windows.Controls.CheckBox)form.Surface.FindName("LoginInput")).IsChecked = true;
                    Check(((System.Windows.Controls.CheckBox)form.Surface.FindName("AutoMountInput")).IsChecked == true && ((System.Windows.Controls.CheckBox)form.Surface.FindName("RememberInput")).IsChecked == true, "enabling login startup enables automount and remembered credentials without registering the preview");
                    Console.WriteLine("Native desktop acrylic enabled: " + form.HasNativeGlass);
                    form.Close();
                }
                app.Shutdown();
                Console.WriteLine("PASS: " + assertions + " assertions; artifacts: " + scratch);
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
        private static void PumpUi()
        {
            System.Windows.Threading.DispatcherFrame frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        private static void CheckPollingPresentation(MainWindow window)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Type type = typeof(MainWindow);
            Action update = delegate { type.GetMethod("UpdateActions", flags).Invoke(window, null); };
            System.Windows.Controls.Button stop = (System.Windows.Controls.Button)window.Surface.FindName("UnmountButton");
            TaskCompletionSource<bool> held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            type.GetField("wantMounted", flags).SetValue(window, true);
            type.GetField("polling", flags).SetValue(window, true);
            type.GetField("pollFinished", flags).SetValue(window, held); update();
            Check(stop.IsEnabled, "background status polling does not disable and flash the action buttons");
            Task<bool> requested = (Task<bool>)type.GetMethod("BeginOperationAsync", flags).Invoke(window, null);
            Check(!requested.IsCompleted && !stop.IsEnabled, "a real user action waits for background polling rather than being ignored");
            type.GetField("polling", flags).SetValue(window, false);
            type.GetField("pollFinished", flags).SetValue(window, null); held.SetResult(true);
            for (int i = 0; i < 30 && !requested.IsCompleted; i++) { PumpUi(); System.Threading.Thread.Sleep(5); }
            Check(requested.IsCompleted && requested.Result, "queued user action resumes after the current background snapshot completes");
            type.GetField("busy", flags).SetValue(window, false);
            type.GetField("wantMounted", flags).SetValue(window, false); update();
        }
        private static void CheckMountedEdits(MainWindow window, string scratch)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Type type = typeof(MainWindow);
            System.Windows.Controls.ComboBox driveBox = (System.Windows.Controls.ComboBox)window.Surface.FindName("DriveInput");
            System.Windows.Controls.TextBox labelBox = (System.Windows.Controls.TextBox)window.Surface.FindName("VolumeLabelInput");
            object previousDrive = driveBox.SelectedItem; string previousLabel = labelBox.Text;
            using (Backend presentation = new Backend(new Settings { ServerUrl = "https://example.invalid/dav/", Drive = "X:", VolumeLabel = "原网盘" }, delegate { }, scratch))
            {
                typeof(Backend).GetField("process", flags).SetValue(presentation, Process.GetCurrentProcess());
                typeof(Backend).GetField("<MountConfirmed>k__BackingField", flags).SetValue(presentation, true);
                typeof(Backend).GetField("<MountRequested>k__BackingField", flags).SetValue(presentation, true);
                type.GetField("backend", flags).SetValue(window, presentation); type.GetField("wantMounted", flags).SetValue(window, true);
                driveBox.SelectedItem = "Y:"; labelBox.Text = "我的资料盘";
                type.GetMethod("UpdateActions", flags).Invoke(window, null);
                Check(driveBox.IsEnabled && labelBox.IsEnabled && !((System.Windows.Controls.TextBox)window.Surface.FindName("UrlInput")).IsEnabled, "mounted drive letter and name stay editable while connection credentials remain protected");
                Check(((System.Windows.Controls.Button)window.Surface.FindName("ApplyMountChangesButton")).Visibility == System.Windows.Visibility.Visible, "changing a mounted drive letter or name exposes the explicit apply action");
                Check(((System.Windows.Controls.TextBlock)window.Surface.FindName("DriveLabel")).Text == "X:" && ((System.Windows.Controls.TextBlock)window.Surface.FindName("DiskTitle")).Text == "原网盘", "pending edits do not falsely relabel the currently mounted drive before applying");
                type.GetField("backend", flags).SetValue(window, null); type.GetField("wantMounted", flags).SetValue(window, false);
            }
            driveBox.SelectedItem = previousDrive; labelBox.Text = previousLabel;
            type.GetMethod("UpdateActions", flags).Invoke(window, null);
        }
        private static void RenderWindow(MainWindow window, string path)
        {
            System.Windows.Media.DrawingVisual visual = new System.Windows.Media.DrawingVisual();
            using (System.Windows.Media.DrawingContext context = visual.RenderOpen())
            {
                context.DrawRoundedRectangle(new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(227, 233, 249), System.Windows.Media.Color.FromRgb(232, 225, 240), 35), null, new System.Windows.Rect(0, 0, window.ActualWidth, window.ActualHeight), 3, 3);
                context.DrawRectangle(new System.Windows.Media.VisualBrush(window.Surface), null, new System.Windows.Rect(0, 0, window.ActualWidth, window.ActualHeight));
            }
            System.Windows.Media.Imaging.RenderTargetBitmap image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 1.5), (int)Math.Ceiling(window.ActualHeight * 1.5), 144, 144, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(visual);
            System.Windows.Media.Imaging.PngBitmapEncoder encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using (FileStream stream = File.Create(path)) encoder.Save(stream);
        }
        private static Settings Valid()
        {
            return new Settings { ServerUrl = "https://example.com/dav/", Username = "测试 user", Password = "密 $\\\"&' % + = ", RemotePath = "音乐/无损" }.Validate();
        }
        private static void TestCore(string scratch)
        {
            Settings s = Valid();
            Settings normalized = s.Copy(); normalized.ServerUrl = "https://example.com/dav"; normalized.RemotePath = "/音乐\\无损/";
            Check(normalized.Validate().Identity == s.Identity, "canonical URL and subdirectory reuse recovery cache");
            Settings changed = s.Copy(); changed.Password = "new"; changed.Drive = "Z:";
            changed.VolumeLabel = "我的资料盘";
            Check(changed.Identity == s.Identity, "password and drive changes retain recovery cache");
            changed = s.Copy(); changed.VolumeLabel = "我的云盘"; Check(changed.Validate().VolumeLabel == "我的云盘", "custom Chinese volume labels are accepted");
            changed = s.Copy(); changed.VolumeLabel = "bad/name"; Reject(() => changed.Validate(), "invalid Windows volume label characters are rejected");
            changed.Username = "different"; Check(changed.Identity != s.Identity, "different accounts isolate caches");
            changed = s.Copy(); changed.RemotePath = "other"; Check(changed.Identity != s.Identity, "different remote folders isolate caches");
            changed = s.Copy(); changed.Vendor = "nextcloud"; Check(changed.Identity != s.Identity, "different backend types isolate caches");
            foreach (string bad in new[] { "ftp://example.com", "https://user:pass@example.com", "https://example.com/?token=secret", "https://example.com/#x", "" })
            { Settings test = s.Copy(); test.ServerUrl = bad; Reject(() => test.Validate(), "reject invalid/credential-bearing URL"); }
            changed = s.Copy(); changed.RemotePath = "a/../b"; Reject(() => changed.Validate(), "reject parent-directory traversal");
            changed = s.Copy(); changed.Password = "a\nb"; Reject(() => changed.Validate(), "reject multiline credentials");
            changed = s.Copy(); changed.Drive = "C:"; Reject(() => changed.Validate(), "reject unsafe/nonselectable drive");
            string clean = s.Redact("failure: " + s.Password + " at " + s.ServerUrl + " for " + s.Username);
            Check(!clean.Contains(s.Password) && !clean.Contains(s.ServerUrl) && !clean.Contains(s.Username), "redact credentials and address");
            SettingsStore store = new SettingsStore(Path.Combine(scratch, "settings.json")); store.Save(s);
            string disk = File.ReadAllText(store.Filename, Encoding.UTF8);
            Check(!disk.Contains(s.Password) && !disk.Contains("\"Password\":"), "plaintext password is excluded from JSON");
            Check(store.Load().Password == s.Password, "DPAPI roundtrip preserves Unicode, spaces, and shell metacharacters");
            s.Username = "changed"; store.Save(s);
            Check(store.Load().Username == "changed" && File.Exists(store.Filename + ".bak"), "atomic replacement preserves previous configuration");
            s.RememberPassword = false; store.Save(s);
            Check(store.Load().Password == "" && store.Load().EncryptedPassword == "", "forget password removes persisted credential");
            File.WriteAllText(store.Filename, "{broken"); Reject(() => store.Load(), "corrupt settings are not silently replaced");
            Check(File.ReadAllText(store.Filename) == "{broken", "loading corrupt settings leaves original bytes intact");
            Dictionary<string, object> state = Json.Read("{\"diskCache\":{\"uploadsQueued\":0,\"uploadsInProgress\":0,\"erroredFiles\":0,\"bytesUsed\":0,\"outOfSpace\":false}}");
            Check(UploadState.Parse(state).IsQuiet, "empty queue can become eligible for unmount");
            Dictionary<string, object> cache = (Dictionary<string, object>)state["diskCache"];
            foreach (string key in new[] { "uploadsQueued", "uploadsInProgress", "erroredFiles" })
            { cache[key] = 1; Check(!UploadState.Parse(state).IsQuiet, "refuse unmount eligibility with " + key); cache[key] = 0; }
            cache["outOfSpace"] = true; Check(!UploadState.Parse(state).IsQuiet, "out-of-space is not treated as upload completion");
            Reject(() => UploadState.Parse(Json.Read("{}")), "unknown cache state is not treated as upload completion");
            Check(Backend.Quote("C:\\path with spaces\\") == "\"C:\\path with spaces\\\\\"", "Windows argument quoting preserves trailing backslash");
            string localCache = Path.Combine(scratch, "guard-cache"); string data = Path.Combine(localCache, "vfs"); Directory.CreateDirectory(data);
            string file = Path.Combine(data, "open.txt"); File.WriteAllText(file, "pending data");
            using (FileStream writer = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Check(CacheGuard.HasOpenFiles(localCache, data), "open cache handles prevent unmount eligibility even when upload queue is empty");
            Check(!CacheGuard.HasOpenFiles(localCache, data), "closed cache files release the unmount guard");
            Reject(() => CacheGuard.HasOpenFiles(localCache, scratch), "cache guard rejects paths outside this connection");
            Directory.CreateDirectory(Path.Combine(data, "empty", "leaf"));
            string meta = Path.Combine(localCache, "vfsMeta");
            Directory.CreateDirectory(Path.Combine(meta, "empty"));
            string unrelated = Path.Combine(localCache, "other");
            Directory.CreateDirectory(unrelated);
            CacheGuard.PruneEmptyDirectories(localCache);
            Check(!Directory.Exists(Path.Combine(data, "empty")) && !Directory.Exists(meta), "empty cache directories are pruned bottom-up");
            Check(File.ReadAllText(file) == "pending data" && Directory.Exists(unrelated), "cleanup preserves recovery files and unrelated directories");
            string id = new string('a', 24);
            string offline = Path.Combine(scratch, "offline", id);
            string cached = Path.Combine(offline, "vfs", "dav" + id);
            string metadata = Path.Combine(offline, "vfsMeta", "dav" + id);
            Directory.CreateDirectory(cached); Directory.CreateDirectory(metadata);
            string cleanMeta = Json.Write(new { Dirty = false, Fingerprint = "3", Size = 3 });
            foreach (string name in new[] { "clean", "dirty", "bad", "unknown", "locked", "missing", "changed" })
            {
                File.WriteAllText(Path.Combine(cached, name), name == "changed" ? "more" : "abc");
                if (name != "missing") File.WriteAllText(Path.Combine(metadata, name),
                    name == "dirty" ? cleanMeta.Replace("false", "true") : name == "bad" ? "{" : name == "unknown" ? "{}" : cleanMeta);
            }
            using (FileStream locked = File.OpenRead(Path.Combine(cached, "locked")))
                Check(CacheGuard.CleanOffline(Path.Combine(scratch, "offline")) == 1 && Directory.GetFiles(cached).Length == 6
                    && !File.Exists(Path.Combine(cached, "clean")) && !File.Exists(Path.Combine(metadata, "clean")), "offline cleanup only removes verified clean pairs");
            Check(CacheGuard.CleanOffline(Path.Combine(scratch, "offline")) == 1 && Directory.GetFiles(cached).Length == 5,
                "next pass retries unlocked files and keeps uncertain recovery data");
            QuotaInfo quota = QuotaInfo.Parse(Json.Read("{\"used\":128,\"free\":384}"));
            Check(quota.Total == 512 && quota.HasRatio && quota.Percent == 25, "capacity is derived from actual server quota fields");
            Check(!QuotaInfo.Parse(Json.Read("{}")).HasAny, "missing quota remains unknown instead of a fictional 1 PiB");
            quota = QuotaInfo.Parse(Json.Read("{\"used\":0,\"free\":0}"));
            Check(quota.HasAny && quota.Free == 0 && !quota.HasRatio, "zero free capacity is kept distinct from unknown capacity");
            Check(!QuotaInfo.Parse(Json.Read("{\"used\":-1,\"free\":-3}")).HasAny, "negative and unlimited quota markers are not treated as byte counts");
            quota = QuotaInfo.Parse(Json.Read("{\"free\":1024}"));
            Check(quota.Free == 1024 && !quota.Total.HasValue && !quota.HasRatio, "partial quotas do not invent a total capacity");
            quota = QuotaInfo.Parse(Json.Read("{\"used\":9223372036854775807,\"free\":1}"));
            Check(!quota.Total.HasValue, "quota arithmetic never wraps on integer overflow");
            Check(StartupRegistration.CommandLine(@"C:\Program Files\DavDisk\DavDisk.exe", true) == "\"C:\\Program Files\\DavDisk\\DavDisk.exe\" --startup --silent", "login startup quotes executable paths and requests silent mode");
            Check(!StartupRegistration.CommandLine(@"C:\DavDisk.exe", false).Contains("--silent"), "visible startup does not silently force a hidden window");
            changed = s.Copy(); changed.StartAtLogin = true; changed.AutoMount = false;
            Reject(() => changed.Validate(), "login mounting cannot be saved with automount disabled");
        }
        private static int FreePort()
        { TcpListener listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int p = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return p; }
        private static async Task TestIntegrationAsync(string executable, string scratch)
        {
            using (QuotaFixture quotaServer = new QuotaFixture())
            using (Backend quotaBackend = new Backend(new Settings { ServerUrl = quotaServer.Address, RclonePath = executable }, delegate { }, Path.Combine(scratch, "quota-cache")))
            {
                await quotaBackend.StartAsync();
                QuotaInfo q = await quotaBackend.GetQuotaAsync();
                Check(q.Total == 549755813888 && q.Used == 137438953472 && q.Free == 412316860416 && q.Percent == 25, "real rclone reads 512 GiB RFC 4331 quota from an independent WebDAV server");
                quotaServer.Properties = "<d:quota-used-bytes>549755813888</d:quota-used-bytes><d:quota-available-bytes>0</d:quota-available-bytes>";
                q = await quotaBackend.GetQuotaAsync();
                Check(q.Free == 0 && q.Percent == 100, "real backend preserves a full server's zero free quota");
                quotaServer.Properties = "";
                q = await quotaBackend.GetQuotaAsync();
                Check(!q.HasAny, "removing server quota clears known capacity rather than keeping stale values");
                await quotaBackend.StopAsync();
            }
            string files = Path.Combine(scratch, "webdav-root"); Directory.CreateDirectory(Path.Combine(files, "音乐"));
            File.WriteAllText(Path.Combine(files, "音乐", "hello.txt"), "WebDAV 数据读写 test", new UTF8Encoding(false));
            int port = FreePort();
            string secret = "密 $\\\"&' % + = ";
            ProcessStartInfo info = new ProcessStartInfo(executable, "serve webdav " + Backend.Quote(files) + " --config NUL --addr 127.0.0.1:" + port + " --log-level ERROR") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.EnvironmentVariables["RCLONE_USER"] = "test-user"; info.EnvironmentVariables["RCLONE_PASS"] = secret;
            using (Process server = new Process { StartInfo = info })
            using (ChildJob child = new ChildJob())
            {
                server.Start(); child.Add(server);
                Task<string> serverOut = server.StandardOutput.ReadToEndAsync();
                Task<string> serverError = server.StandardError.ReadToEndAsync();
                string address = "http://127.0.0.1:" + port + "/";
                using (HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false }))
                {
                    http.Timeout = TimeSpan.FromSeconds(2);
                    bool ready = false;
                    for (int i = 0; i < 50; i++)
                    {
                        if (server.HasExited) throw new Exception("fixture server exited: " + await serverError);
                        try { using (HttpResponseMessage response = await http.GetAsync(address)) { ready = true; break; } } catch (HttpRequestException) { }
                        await Task.Delay(150);
                    }
                    Check(ready, "real rclone local WebDAV fixture started");
                }
                Settings settings = new Settings { ServerUrl = address, Username = "test-user", Password = secret, RemotePath = "音乐", RclonePath = executable }.Validate();
                settings.VolumeLabel = "测试云盘";
                for (char c = 'Z'; c >= 'D'; c--)
                    if (!Array.Exists(Environment.GetLogicalDrives(), value => value.StartsWith(c + ":", StringComparison.OrdinalIgnoreCase))) { settings.Drive = c + ":"; break; }
                List<string> logs = new List<string>();
                using (Backend backend = new Backend(settings, line => { lock (logs) logs.Add(line); }, Path.Combine(scratch, "cache")))
                {
                    await backend.StartAsync(); Check(backend.IsRunning, "real backend starts hidden with authenticated loopback RC");
                    using (HttpClient unauthorized = new HttpClient(new HttpClientHandler { UseProxy = false }))
                    using (StringContent body = new StringContent(Json.Write(new { fs = backend.Remote, remote = "" }), Encoding.UTF8, "application/json"))
                    using (HttpResponseMessage denied = await unauthorized.PostAsync(new Uri(backend.ControlAddress, "operations/list"), body))
                        Check(!denied.IsSuccessStatusCode, "unauthenticated loopback callers cannot access the remote");
                    await backend.TestConnectionAsync(); Check(true, "real WebDAV PROPFIND accepts Unicode password and remote directory");
                    Dictionary<string, object> listing = await backend.CallAsync("operations/list", new { fs = backend.Remote, remote = "" }, 10000);
                    Check(Json.Write(listing).Contains("hello.txt"), "remote listing resolves the configured subdirectory");
                    QuotaInfo actualQuota = await backend.GetQuotaAsync();
                    Check(!actualQuota.HasAny, "real WebDAV server without quota reports unknown capacity");
                    Dictionary<string, object> providers = await backend.CallAsync("config/dump", new { }, 10000);
                    Check(Json.Write(providers) == "{}", "credentials are environment-only, not written to rclone config");
                    Dictionary<string, object> options = await backend.CallAsync("options/get", new { }, 10000);
                    Check(options.ContainsKey("vfs"), "backend exposes the VFS option block used for mounting");
                    bool hasWinFsp = Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432Node\\WinFsp", "InstallDir", null) != null || Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\WinFsp", "InstallDir", null) != null || Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\WinFsp.Launcher", "ImagePath", null) != null;
                    if (hasWinFsp)
                    {
                        await backend.MountAsync();
                        Check(backend.MountConfirmed, "real WinFsp drive mount confirmed through async RC job");
                        string mountRoot = settings.Drive + "\\";
                        Check(new DriveInfo(mountRoot).VolumeLabel == settings.VolumeLabel, "Windows sees the configured Chinese disk name on the mounted volume");
                        Check(File.ReadAllText(Path.Combine(mountRoot, "hello.txt"), Encoding.UTF8).Contains("WebDAV"), "read file through mounted drive");
                        string content = new string('测', 512 * 1024);
                        File.WriteAllText(Path.Combine(mountRoot, "写入测试.txt"), content, new UTF8Encoding(false));
                        await backend.UnmountAsync(Console.WriteLine);
                        Check(File.ReadAllText(Path.Combine(files, "音乐", "写入测试.txt"), Encoding.UTF8) == content, "safe unmount waits for mounted Unicode file upload");
                    }
                    else
                    {
                        bool rejected = false;
                        try { await backend.MountAsync(); }
                        catch (RcException ex) { rejected = ex.Message.IndexOf("winfsp", StringComparison.OrdinalIgnoreCase) >= 0; }
                        Check(rejected && !backend.MountRequested, "missing WinFsp returns an actionable failure and releases the pending mount state");
                        Check(backend.IsRunning, "backend survives a missing-driver mount failure");
                        Console.WriteLine("SKIP: real drive read/write (WinFsp is not installed)");
                    }
                    await backend.StopAsync(); Check(!backend.IsRunning, "backend exits through core/quit");
                    if (hasWinFsp)
                    {
                        Check(CacheGuard.CleanOffline(Path.Combine(scratch, "cache")) > 0, "offline cleanup recognizes genuine rclone metadata after safe shutdown");
                        Settings relocated = settings.Copy(); relocated.VolumeLabel = "自定义资料盘";
                        for (char c = 'Z'; c >= 'D'; c--)
                            if (c + ":" != settings.Drive && !Array.Exists(Environment.GetLogicalDrives(), value => value.StartsWith(c + ":", StringComparison.OrdinalIgnoreCase))) { relocated.Drive = c + ":"; break; }
                        using (Backend remounted = new Backend(relocated, delegate { }, Path.Combine(scratch, "cache")))
                        {
                            Check(remounted.CacheRoot == backend.CacheRoot && relocated.Drive != settings.Drive, "switching drive letters and names retains the original recovery cache");
                            await remounted.StartAsync(); await remounted.TestConnectionAsync();
                            await remounted.MountAsync(TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(250));
                            Check(remounted.MountConfirmed && new DriveInfo(relocated.Drive + "\\").VolumeLabel == "自定义资料盘", "same WebDAV is remounted at a new drive letter with the new custom label");
                            string driveRoot = relocated.Drive + "\\";
                            string readPath = Path.Combine(driveRoot, "hello.txt");
                            string writePath = Path.Combine(driveRoot, "pending.txt");
                            using (FileStream writer = File.Create(writePath))
                            {
                                writer.WriteByte(42);
                                writer.Flush();
                                File.ReadAllBytes(readPath);
                                string dataRoot = (await remounted.GetUploadStateAsync()).DataPath;
                                string cachedRead = Path.Combine(dataRoot, "hello.txt");
                                Check(File.Exists(cachedRead), "full mode caches the test read");
                                for (int i = 0; i < 40 && File.Exists(cachedRead); i++) await Task.Delay(250);
                                Check(!File.Exists(cachedRead), "VFS automatically evicts idle reads while mounted");
                                Check(File.Exists(Path.Combine(dataRoot, "pending.txt")), "cleanup preserves an open write");
                                writer.WriteByte(43);
                            }
                            await remounted.UnmountAsync(Console.WriteLine);
                            byte[] uploaded = File.ReadAllBytes(Path.Combine(files, "音乐", "pending.txt"));
                            Check(uploaded.Length == 2 && uploaded[0] == 42 && uploaded[1] == 43, "write survives cleanup and uploads intact");
                            await remounted.StopAsync();
                        }
                    }
                }
                Settings invalid = settings.Copy(); invalid.Password = "wrong-password";
                using (Backend backend = new Backend(invalid, delegate { }, Path.Combine(scratch, "cache")))
                {
                    await backend.StartAsync(); bool failed = false;
                    try { await backend.TestConnectionAsync(); } catch (RcException) { failed = true; }
                    Check(failed, "incorrect server password is rejected"); await backend.StopAsync();
                }
                invalid = settings.Copy(); invalid.RemotePath = "missing-directory";
                using (Backend backend = new Backend(invalid, delegate { }, Path.Combine(scratch, "cache")))
                {
                    await backend.StartAsync(); bool failed = false;
                    try { await backend.TestConnectionAsync(); } catch (RcException) { failed = true; }
                    Check(failed, "nonexistent remote directory is rejected"); await backend.StopAsync();
                }
                lock (logs) Check(!string.Join("\n", logs.ToArray()).Contains(secret), "real backend log output does not expose server password");
                using (Backend backend = new Backend(settings, delegate { }, Path.Combine(scratch, "cache")))
                {
                    await backend.StartAsync();
                    using (Process ownChild = Process.GetProcessById(backend.ProcessId))
                    {
                        backend.Dispose();
                        Check(ownChild.WaitForExit(5000), "disposing the GUI-owned Job Object terminates its backend process");
                    }
                }
                server.Kill(); await Task.Run(() => server.WaitForExit());
                await Task.WhenAll(serverOut, serverError);
            }
        }
    }
}
