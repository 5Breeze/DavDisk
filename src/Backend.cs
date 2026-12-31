using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DavDisk
{
    public sealed class RcException : Exception
    {
        public RcException(string message) : base(message) { }
    }

    // The operating system terminates only our own backend if this GUI crashes.
    // The VFS cache is deliberately persistent so pending writes can recover.
    internal sealed class ChildJob : IDisposable
    {
        private IntPtr handle;
        [StructLayout(LayoutKind.Sequential)] private struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong A, B, C, D, E, F; }
        [StructLayout(LayoutKind.Sequential)] private struct ExtendedLimits
        {
            public BasicLimits BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        public ChildJob()
        {
            handle = CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) throw new Win32Exception();
            ExtendedLimits limits = new ExtendedLimits();
            limits.BasicLimitInformation.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf(limits)))
            { int code = Marshal.GetLastWin32Error(); Dispose(); throw new Win32Exception(code); }
        }
        public void Add(Process process)
        {
            if (!AssignProcessToJobObject(handle, process.Handle)) throw new Win32Exception();
        }
        public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }
    }

    public sealed class Backend : IDisposable
    {
        public readonly Settings Configuration;
        private Process process;
        private ChildJob job;
        private HttpClient client;
        private readonly Action<string> log;
        private string rcPassword = "";
        private bool disposed;
        private long mountJob;
        public bool MountRequested { get; private set; }
        public bool MountConfirmed { get; private set; }
        public bool IsRunning { get { try { return process != null && !process.HasExited; } catch (InvalidOperationException) { return false; } } }
        internal int ProcessId { get { return process.Id; } }
        internal Uri ControlAddress { get { return client.BaseAddress; } }
        public string RemoteName { get { return "dav" + Configuration.Identity; } }
        public string Remote { get { return RemoteName + ":" + Configuration.RemotePath; } }
        public string CacheRoot { get; private set; }

        public Backend(Settings settings, Action<string> logger, string cacheBase)
        {
            Configuration = settings.Validate(); log = logger ?? delegate { };
            CacheRoot = Path.Combine(cacheBase, Configuration.Identity);
        }
        public string Clean(string message)
        {
            string result = Configuration.Redact(message);
            if (rcPassword.Length > 0) result = result.Replace(rcPassword, "***");
            return result.Length > 2500 ? result.Substring(0, 2500) + "…" : result;
        }
        public static string FindExecutable(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string full = Path.GetFullPath(configured);
                if (!File.Exists(full)) throw new FileNotFoundException("找不到所选 rclone.exe，请重新选择。", full);
                return full;
            }
            foreach (string path in new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.exe"), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "rclone.exe") })
                if (File.Exists(path)) return path;
            foreach (string path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string candidate = Path.Combine(path.Trim('"'), "rclone.exe"); if (Path.IsPathRooted(candidate) && File.Exists(candidate)) return candidate; }
                catch (ArgumentException) { }
            }
            throw new FileNotFoundException("缺少 rclone.exe。请点击“下载 rclone”，将解压后的 rclone.exe 放到程序旁边，或在高级设置中选择它。");
        }
        private static ProcessStartInfo ProcessInfo(string executable, string arguments)
        {
            ProcessStartInfo info = new ProcessStartInfo(executable, arguments) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            // Do not inherit options, credentials, proxies, or an RC bind from another rclone session.
            List<string> remove = new List<string>();
            foreach (DictionaryEntry entry in info.EnvironmentVariables)
                if (((string)entry.Key).StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)) remove.Add((string)entry.Key);
            foreach (string key in remove) info.EnvironmentVariables.Remove(key);
            return info;
        }
        private async Task<string> ObscureAsync(string executable)
        {
            // Empty passwords must stay empty: obscure '-' treats empty input as a literal '-'.
            if (Configuration.Password.Length == 0) return "";
            ProcessStartInfo info = ProcessInfo(executable, "obscure -");
            info.RedirectStandardInput = true;
            using (Process p = new Process { StartInfo = info })
            using (ChildJob child = new ChildJob())
            {
                p.Start();
                try { child.Add(p); }
                catch { if (!p.HasExited) p.Kill(); throw; }
                Task<string> output = p.StandardOutput.ReadToEndAsync();
                Task<string> errors = p.StandardError.ReadToEndAsync();
                byte[] password = Encoding.UTF8.GetBytes(Configuration.Password);
                try { await p.StandardInput.BaseStream.WriteAsync(password, 0, password.Length).ConfigureAwait(false); }
                finally { Array.Clear(password, 0, password.Length); p.StandardInput.Close(); }
                Task completion = Task.WhenAll(output, errors);
                if (await Task.WhenAny(completion, Task.Delay(10000)).ConfigureAwait(false) != completion)
                    throw new TimeoutException("rclone 密码编码超时，请检查 rclone 版本。");
                await completion.ConfigureAwait(false);
                await Task.Run(() => p.WaitForExit()).ConfigureAwait(false);
                if (p.ExitCode != 0) throw new InvalidOperationException("rclone 密码编码失败：" + Clean(await errors.ConfigureAwait(false)));
                return (await output.ConfigureAwait(false)).Trim();
            }
        }
        public async Task StartAsync()
        {
            if (disposed || process != null) throw new InvalidOperationException("后端状态不可重复启动。");
            string executable = FindExecutable(Configuration.RclonePath);
            string obscured = await ObscureAsync(executable).ConfigureAwait(false);
            Directory.CreateDirectory(CacheRoot);
            TcpListener reserve = new TcpListener(IPAddress.Loopback, 0);
            reserve.Start(); int port = ((IPEndPoint)reserve.LocalEndpoint).Port; reserve.Stop();
            // A random authenticated loopback endpoint, with no passwords in command lines.
            rcPassword = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            ProcessStartInfo info = ProcessInfo(executable, "rcd --config NUL --rc-addr 127.0.0.1:" + port + " --log-level NOTICE --contimeout 10s --timeout 20s --retries 2 --low-level-retries 2 --cache-dir " + Quote(CacheRoot));
            string prefix = "RCLONE_CONFIG_" + RemoteName.ToUpperInvariant() + "_";
            info.EnvironmentVariables[prefix + "TYPE"] = "webdav";
            info.EnvironmentVariables[prefix + "URL"] = Configuration.ServerUrl;
            info.EnvironmentVariables[prefix + "USER"] = Configuration.Username;
            info.EnvironmentVariables[prefix + "PASS"] = obscured;
            info.EnvironmentVariables[prefix + "VENDOR"] = Configuration.Vendor;
            info.EnvironmentVariables["RCLONE_RC_USER"] = "davdisk";
            info.EnvironmentVariables["RCLONE_RC_PASS"] = rcPassword;
            job = new ChildJob();
            process = new Process { StartInfo = info };
            process.OutputDataReceived += OnOutput; process.ErrorDataReceived += OnOutput;
            process.Start();
            try { job.Add(process); }
            catch { if (!process.HasExited) process.Kill(); throw; }
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
            client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            client.BaseAddress = new Uri("http://127.0.0.1:" + port + "/");
            client.Timeout = TimeSpan.FromSeconds(90);
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("davdisk:" + rcPassword)));
            Exception last = null;
            for (int i = 0; i < 40; i++)
            {
                if (!IsRunning) throw new InvalidOperationException("rclone 未能启动。请查看下方日志，并确认所选程序为 Windows 版 rclone。");
                try
                {
                    await CallAsync("core/version", new { }, 1000).ConfigureAwait(false);
                    // Remove credentials retained by ProcessStartInfo after CreateProcess.
                    info.EnvironmentVariables.Clear();
                    return;
                }
                catch (Exception ex) { last = ex; }
                await Task.Delay(150).ConfigureAwait(false);
            }
            throw new InvalidOperationException("rclone 控制接口启动失败：" + Clean(last == null ? "" : last.Message));
        }
        private void OnOutput(object sender, DataReceivedEventArgs args)
        {
            if (!string.IsNullOrWhiteSpace(args.Data)) log(Clean(args.Data));
        }
        public static string Quote(string value)
        {
            StringBuilder b = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { b.Append('\\', slashes * 2 + 1); b.Append(c); }
                else { b.Append('\\', slashes); b.Append(c); }
                slashes = 0;
            }
            b.Append('\\', slashes * 2); b.Append('"'); return b.ToString();
        }
        public async Task<Dictionary<string, object>> CallAsync(string endpoint, object data, int milliseconds)
        {
            using (CancellationTokenSource timeout = new CancellationTokenSource(milliseconds))
            using (StringContent content = new StringContent(Json.Write(data), Encoding.UTF8, "application/json"))
            using (HttpResponseMessage response = await client.PostAsync(endpoint, content, timeout.Token).ConfigureAwait(false))
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    string message = "控制请求失败（" + (int)response.StatusCode + "）";
                    try { Dictionary<string, object> error = Json.Read(body); if (error.ContainsKey("error")) message = Convert.ToString(error["error"]); } catch (ArgumentException) { }
                    throw new RcException(Clean(message));
                }
                return Json.Read(body);
            }
        }
        public async Task TestConnectionAsync()
        {
            await CallAsync("operations/list", new { fs = Remote, remote = "", opt = new { recurse = false, noModTime = true, noMimeType = true } }, 60000).ConfigureAwait(false);
        }
        public async Task<QuotaInfo> GetQuotaAsync()
        {
            return QuotaInfo.Parse(await CallAsync("operations/about", new { fs = Remote }, 15000).ConfigureAwait(false));
        }
        public Task MountAsync()
        {
            return MountAsync(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30));
        }

        internal async Task MountAsync(TimeSpan cacheMaxAge, TimeSpan cachePollInterval)
        {
            if (Array.Exists(Environment.GetLogicalDrives(), d => d.StartsWith(Configuration.Drive, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("盘符 " + Configuration.Drive + " 已被占用，请选择其他盘符。");
            MountRequested = true;
            try
            {
                Dictionary<string, object> submitted = await CallAsync("mount/mount", new {
                    fs = Remote, mountPoint = Configuration.Drive, mountType = "cmount",
                    _async = true,
                    mountOpt = new { VolumeName = Configuration.VolumeLabel, NetworkMode = false },
                    vfsOpt = new {
                        CacheMode = "full",
                        CacheMaxSize = (long)Configuration.CacheGiB * 1024 * 1024 * 1024,
                        // rclone RC durations are nanoseconds. Let VFS protect dirty and open files.
                        CacheMaxAge = checked(cacheMaxAge.Ticks * 100L),
                        CachePollInterval = checked(cachePollInterval.Ticks * 100L),
                        CacheMinFreeSpace = 512L * 1024 * 1024,
                        WriteBack = 1000000000L, DirCacheTime = 30L * 1000000000,
                        ReadOnly = Configuration.ReadOnly
                    }
                }, 6000).ConfigureAwait(false);
                mountJob = Json.Number(submitted, "jobid");
                Stopwatch wait = Stopwatch.StartNew();
                while (wait.Elapsed < TimeSpan.FromSeconds(85))
                {
                    if (await CheckMountAsync().ConfigureAwait(false)) return;
                    await Task.Delay(300).ConfigureAwait(false);
                }
                throw new TimeoutException("挂载仍在处理中，后端已保留。请稍候，程序会继续确认结果。");
            }
            catch (RcException) { MountRequested = false; throw; }
            // Timeouts do not prove failure: retain ownership until reconciled/unmounted.
        }
        public async Task<bool> CheckMountAsync()
        {
            if (MountConfirmed) return true;
            if (!MountRequested) return false;
            if (mountJob != 0)
            {
                Dictionary<string, object> state = null;
                try { state = await CallAsync("job/status", new { jobid = mountJob }, 6000).ConfigureAwait(false); }
                catch (RcException) { mountJob = 0; }
                if (state == null) return await FindMountAsync().ConfigureAwait(false);
                if (!state.ContainsKey("finished") || !Convert.ToBoolean(state["finished"])) return false;
                if (!state.ContainsKey("success") || !Convert.ToBoolean(state["success"]))
                {
                    MountRequested = false; mountJob = 0;
                    throw new RcException("挂载失败：" + Clean(state.ContainsKey("error") ? Convert.ToString(state["error"]) : "后端未返回成功状态。"));
                }
                MountConfirmed = true; return true;
            }
            return await FindMountAsync().ConfigureAwait(false);
        }
        private async Task<bool> FindMountAsync()
        {
            // If submission timed out before returning a job id, only a positive
            // mount listing can establish success; absence does not establish failure.
            Dictionary<string, object> listing = await CallAsync("mount/listmounts", new { }, 6000).ConfigureAwait(false);
            object points;
            if (listing.TryGetValue("mountPoints", out points) && points is IEnumerable)
                foreach (object value in (IEnumerable)points)
                {
                    Dictionary<string, object> item = value as Dictionary<string, object>;
                    if (item != null && item.ContainsKey("MountPoint") && string.Equals(Convert.ToString(item["MountPoint"]), Configuration.Drive, StringComparison.OrdinalIgnoreCase))
                    { MountConfirmed = true; return true; }
                }
            return false;
        }
        public async Task<bool> ReconcileAsync()
        {
            bool found = await FindMountAsync().ConfigureAwait(false);
            if (!found && MountConfirmed) { MountConfirmed = false; MountRequested = false; }
            return found;
        }
        public async Task<UploadState> GetUploadStateAsync()
        {
            Dictionary<string, object> result = null;
            Exception failure = null;
            try { result = await CallAsync("vfs/stats", new { fs = Remote }, 6000).ConfigureAwait(false); }
            catch (Exception ex) { failure = ex; }
            if (failure != null)
            {
                if (IsRunning && MountConfirmed)
                {
                    try { await ReconcileAsync().ConfigureAwait(false); } catch (Exception) { }
                }
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
            return UploadState.Parse(result);
        }
        public async Task UnmountAsync(Action<string> progress)
        {
            if (!IsRunning) { MountRequested = false; MountConfirmed = false; return; }
            if (!MountRequested) return;
            if (!MountConfirmed)
            {
                if (!await CheckMountAsync().ConfigureAwait(false))
                {
                    if (!MountRequested) return;
                    throw new InvalidOperationException("挂载结果尚未确认，已保留后端。请稍候再试；本地缓存将保留。");
                }
            }
            // Observe two quiet samples. Open files must be closed by the user first;
            // VFS 'inUse' counts VFS references and is NOT an open-file count.
            int quiet = 0;
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(30))
            {
                UploadState state = await GetUploadStateAsync().ConfigureAwait(false);
                progress(state.Describe());
                bool occupied = state.IsQuiet && await Task.Run(() => CacheGuard.HasOpenFiles(CacheRoot, state.DataPath)).ConfigureAwait(false);
                if (occupied) progress("仍有缓存文件被打开，请关闭使用磁盘的程序。");
                quiet = state.IsQuiet && !occupied ? quiet + 1 : 0;
                if (quiet >= 2) break;
                await Task.Delay(1200).ConfigureAwait(false);
            }
            if (quiet < 2) throw new InvalidOperationException("仍有文件等待上传、上传错误或缓存空间不足，已保留挂载。请恢复网络、关闭正在使用磁盘的程序，然后重试。");
            await CallAsync("mount/unmount", new { mountPoint = Configuration.Drive }, 30000).ConfigureAwait(false);
            MountRequested = false; MountConfirmed = false;
            await Task.Run(() => CacheGuard.PruneEmptyDirectories(CacheRoot)).ConfigureAwait(false);
        }
        public async Task StopAsync()
        {
            if (MountRequested && IsRunning) throw new InvalidOperationException("请先安全卸载磁盘。");
            if (IsRunning)
            {
                try { await CallAsync("core/quit", new { }, 3000).ConfigureAwait(false); }
                catch (HttpRequestException) { }
                catch (OperationCanceledException) { }
                await Task.Run(() => process.WaitForExit(3000)).ConfigureAwait(false);
            }
            Dispose();
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            if (job != null) { job.Dispose(); job = null; }
            if (process != null) { process.Dispose(); process = null; }
            if (client != null) { client.Dispose(); client = null; }
        }
    }
}
