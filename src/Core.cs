using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DavDisk
{
    public static class Json
    {
        public static string Write(object value) { return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Serialize(value); }
        public static Dictionary<string, object> Read(string value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(value);
        }
        public static long Number(Dictionary<string, object> obj, string key)
        {
            object v;
            if (!obj.TryGetValue(key, out v)) throw new InvalidDataException("后端状态缺少字段：" + key);
            return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public sealed class Settings
    {
        public string ServerUrl { get; set; }
        public string RemotePath { get; set; }
        public string Username { get; set; }
        public string EncryptedPassword { get; set; }
        public bool RememberPassword { get; set; }
        public string Drive { get; set; }
        public string VolumeLabel { get; set; }
        public string RclonePath { get; set; }
        public string Vendor { get; set; }
        public int CacheGiB { get; set; }
        public bool ReadOnly { get; set; }
        public bool AutoMount { get; set; }
        public bool StartAtLogin { get; set; }
        public bool SilentStart { get; set; }
        public bool AlwaysOnTop { get; set; }
        [ScriptIgnore] public string Password { get; set; }

        public Settings()
        {
            ServerUrl = ""; RemotePath = ""; Username = ""; Password = ""; EncryptedPassword = "";
            Drive = "W:"; VolumeLabel = "WebDAV"; RclonePath = ""; Vendor = "other"; CacheGiB = 5; RememberPassword = true; SilentStart = true;
        }
        public Settings Copy() { return (Settings)MemberwiseClone(); }
        public Settings Validate()
        {
            Settings s = Copy();
            s.ServerUrl = (s.ServerUrl ?? "").Trim();
            Uri uri;
            if (!Uri.TryCreate(s.ServerUrl, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http") || string.IsNullOrEmpty(uri.Host))
                throw new ArgumentException("请输入完整的 http:// 或 https:// WebDAV 地址。");
            if (uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
                throw new ArgumentException("地址不能包含内嵌账号、查询参数或 # 片段；请使用下方账号密码栏。");
            s.RemotePath = (s.RemotePath ?? "").Trim().Replace('\\', '/').Trim('/');
            foreach (string part in s.RemotePath.Split('/'))
                if (part == ".." || part == ".") throw new ArgumentException("远程目录不能包含 . 或 .. 路径段。");
            s.Username = s.Username ?? ""; s.Password = s.Password ?? "";
            foreach (string value in new[] { s.ServerUrl, s.RemotePath, s.Username, s.Password })
                if (value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException("地址、目录或账号密码中含有不支持的控制字符。");
            if (s.Drive == null || s.Drive.Length != 2 || s.Drive[0] < 'D' || s.Drive[0] > 'Z' || s.Drive[1] != ':')
                throw new ArgumentException("请选择 D: 到 Z: 的挂载盘符。");
            s.VolumeLabel = string.IsNullOrWhiteSpace(s.VolumeLabel) ? "WebDAV" : s.VolumeLabel.Trim();
            if (s.VolumeLabel.Length > 32 || s.VolumeLabel.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                throw new ArgumentException("磁盘名称最多 32 个字符，不能包含 \\ / : * ? \" < > |。");
            foreach (char c in s.VolumeLabel) if (char.IsControl(c)) throw new ArgumentException("磁盘名称不能包含控制字符。");
            if (s.CacheGiB < 1 || s.CacheGiB > 1024) throw new ArgumentException("缓存目标应为 1 到 1024 GiB。");
            if (s.Vendor != "other" && s.Vendor != "nextcloud" && s.Vendor != "owncloud" && s.Vendor != "rclone")
                throw new ArgumentException("不支持的 WebDAV 类型。");
            if (s.AutoMount && !s.RememberPassword && s.Password.Length > 0)
                throw new ArgumentException("自动挂载需要勾选“记住密码”，或关闭自动挂载。");
            if (s.StartAtLogin && !s.AutoMount)
                throw new ArgumentException("登录后自动挂载需要同时勾选“启动时自动挂载”。");
            // Canonical URI keeps recovery identity stable with an optional trailing slash.
            s.ServerUrl = uri.AbsoluteUri.TrimEnd('/') + "/";
            return s;
        }
        [ScriptIgnore] public string Identity
        {
            get
            {
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(ServerUrl + "\n" + Username + "\n" + RemotePath + "\n" + Vendor))).Replace("-", "").Substring(0, 24).ToLowerInvariant();
            }
        }
        public string Redact(string value)
        {
            string result = value ?? "";
            foreach (string secret in new[] { Password, Uri.EscapeDataString(Password ?? ""), ServerUrl, Username })
                if (!string.IsNullOrEmpty(secret)) result = result.Replace(secret, "***");
            return result;
        }
    }

    public sealed class SettingsStore
    {
        public static readonly string AppDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DavDisk");
        public readonly string Filename;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DavDisk.credentials.v1");
        public SettingsStore(string filename) { Filename = filename; }
        public Settings Load()
        {
            if (!File.Exists(Filename)) return new Settings();
            Settings s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(Filename, Encoding.UTF8));
            if (s == null) throw new InvalidDataException("配置文件内容为空。");
            if (s.RememberPassword && !string.IsNullOrEmpty(s.EncryptedPassword))
            {
                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(s.EncryptedPassword), Entropy, DataProtectionScope.CurrentUser);
                try { s.Password = Encoding.UTF8.GetString(plain); } finally { Array.Clear(plain, 0, plain.Length); }
            }
            return s;
        }
        public void Save(Settings settings)
        {
            Settings s = settings.Copy();
            s.EncryptedPassword = "";
            if (s.RememberPassword && !string.IsNullOrEmpty(s.Password))
            {
                byte[] plain = Encoding.UTF8.GetBytes(s.Password);
                try { s.EncryptedPassword = Convert.ToBase64String(ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)); }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Filename));
            string temporary = Filename + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] data = new UTF8Encoding(false).GetBytes(Json.Write(s));
                using (FileStream f = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { f.Write(data, 0, data.Length); f.Flush(true); }
                if (File.Exists(Filename)) File.Replace(temporary, Filename, Filename + ".bak");
                else File.Move(temporary, Filename);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    public sealed class UploadState
    {
        public long Queued, Uploading, Errors, Bytes;
        public bool OutOfSpace;
        public string DataPath;
        public static UploadState Parse(Dictionary<string, object> data)
        {
            object disk;
            if (!data.TryGetValue("diskCache", out disk) || !(disk is Dictionary<string, object>))
                throw new InvalidDataException("后端没有返回磁盘缓存状态，无法确认上传是否完成。");
            Dictionary<string, object> d = (Dictionary<string, object>)disk;
            return new UploadState { Queued = Json.Number(d, "uploadsQueued"), Uploading = Json.Number(d, "uploadsInProgress"), Errors = Json.Number(d, "erroredFiles"), Bytes = Json.Number(d, "bytesUsed"), OutOfSpace = !d.ContainsKey("outOfSpace") || Convert.ToBoolean(d["outOfSpace"]), DataPath = d.ContainsKey("path") ? Convert.ToString(d["path"]) : null };
        }
        public bool IsQuiet { get { return Queued == 0 && Uploading == 0 && Errors == 0 && !OutOfSpace; } }
        public string Describe()
        {
            return "待上传 " + Queued + " · 上传中 " + Uploading + " · 缓存 " + (Bytes / 1048576.0).ToString("0.0") + " MiB" + (Errors > 0 ? " · 错误 " + Errors : "") + (OutOfSpace ? " · 缓存空间不足" : "");
        }
    }

    internal static class CacheGuard
    {
        // Run only before mounting or after the backend has stopped.
        internal static int CleanOffline(string cacheBase)
        {
            int removed = 0;
            TryCacheIO(delegate {
                if (!Regular(cacheBase)) return;
                foreach (string root in Directory.GetDirectories(cacheBase))
                {
                    string id = Path.GetFileName(root);
                    if (id.Length != 24 || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9a-f]+$")) continue;
                    TryCacheIO(delegate {
                        if (!Regular(root)) return;
                        string data = Path.Combine(root, "vfs"), meta = Path.Combine(root, "vfsMeta");
                        if (Directory.Exists(data) && Directory.Exists(meta) && Regular(data) && Regular(meta))
                        {
                            foreach (string remote in Directory.GetDirectories(meta, "dav" + id + "*"))
                                removed += CleanPairs(Path.Combine(data, Path.GetFileName(remote)), remote);
                        }
                        PruneEmptyDirectories(root);
                    });
                }
            });
            return removed;
        }

        private static bool Regular(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }

        private static void TryCacheIO(Action action)
        {
            try { action(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }

        private static int CleanPairs(string data, string meta)
        {
            int removed = 0;
            TryCacheIO(delegate {
                if (!Regular(meta) || !Regular(data)) return;
                foreach (string child in Directory.GetDirectories(meta))
                    removed += CleanPairs(Path.Combine(data, Path.GetFileName(child)), child);
                foreach (string info in Directory.GetFiles(meta))
                {
                    TryCacheIO(delegate {
                        string file = Path.Combine(data, Path.GetFileName(info));
                        if (!Regular(info) || !Regular(file)) return;
                        using (FileStream metadata = File.Open(info, FileMode.Open, FileAccess.Read, FileShare.None))
                        using (FileStream content = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
                        {
                            if (metadata.Length > 1048576) return;
                            using (StreamReader reader = new StreamReader(metadata))
                            {
                                if (!IsClean(reader.ReadToEnd(), content.Length)) return;
                                File.Delete(file);
                                removed++;
                            }
                        }
                        File.Delete(info);
                    });
                }
            });
            return removed;
        }

        private static bool IsClean(string json, long length)
        {
            try
            {
                Dictionary<string, object> state = Json.Read(json);
                object dirty, fingerprint, size;
                return state != null && state.TryGetValue("Dirty", out dirty) && false.Equals(dirty)
                    && state.TryGetValue("Fingerprint", out fingerprint) && !string.IsNullOrWhiteSpace(fingerprint as string)
                    && state.TryGetValue("Size", out size) && (size is int || size is long) && Convert.ToInt64(size) == length;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }

        // Never follow junctions or remove non-empty directories.
        internal static void PruneEmptyDirectories(string cacheRoot)
        {
            try
            {
                if ((File.GetAttributes(cacheRoot) & FileAttributes.ReparsePoint) != 0) return;
                Prune(Path.Combine(cacheRoot, "vfs"));
                Prune(Path.Combine(cacheRoot, "vfsMeta"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Prune(string folder)
        {
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string child in Directory.GetDirectories(folder)) Prune(child);
                // Non-recursive deletion also protects files created during traversal.
                if (Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static bool HasOpenFiles(string cacheRoot, string dataPath)
        {
            if (string.IsNullOrEmpty(dataPath)) throw new InvalidDataException("后端未返回缓存路径，无法检查文件占用。");
            if (dataPath.StartsWith("\\\\?\\", StringComparison.Ordinal)) dataPath = dataPath.Substring(4);
            string root = Path.GetFullPath(cacheRoot).TrimEnd('\\') + "\\";
            string folder = Path.GetFullPath(dataPath);
            if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("后端缓存路径不在当前连接目录内。");
            if (!Directory.Exists(folder)) return false;
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    try { using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                    catch (FileNotFoundException) { } // Cache cleaner may have removed it.
                    catch (DirectoryNotFoundException) { }
                    catch (IOException) { return true; }
                }
            }
            catch (DirectoryNotFoundException) { }
            return false;
        }
    }
}
