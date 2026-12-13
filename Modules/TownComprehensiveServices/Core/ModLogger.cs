using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace TownComprehensiveServices.Core
{
    /// <summary>
    /// TownComprehensiveServices 独立日志（v0.4.2 调试版）。
    ///
    /// 设计目标：出问题时**能从日志还原完整决策链**。
    /// - 每一行都带毫秒时间戳、级别、线程号 —— Bannerlord 里 UI 线程和战役 Tick 线程混跑，
    ///   没有线程号无法判断是不是重入/时序问题。
    /// - 级别：I(info) / V(verbose 明细) / W(warn) / E(error)。
    /// - 「详细日志」开关走 MCM（设置项"详细日志（调试）"），默认开启，**改完立即生效，不用重启**：
    ///   因为每次写 Verbose 都实时读配置，不缓存。
    /// - 错误一律带完整堆栈（Error(msg, ex)），不接受"只打 e.Message"。
    /// - 超过 8MB 自动轮转为 TownComprehensiveServices.log.old。
    ///
    /// 写盘策略：持有一个 StreamWriter（AutoFlush=true），避免旧版每行 open/write/close。
    /// 写失败静默降级，绝不影响 Mod 运行。
    /// </summary>
    public static class ModLogger
    {
        /// <summary>Mod 版本号（会话横幅与日志里统一用这个，别再各处硬编码）。</summary>
        public const string Version = "v0.7.7";

        private const long RotateSizeBytes = 8 * 1024 * 1024;

        private static readonly object _lock = new object();
        private static string _logPath;
        private static StreamWriter _writer;
        private static bool _writeFailed;
        private static bool _verboseFallback = false;
        private static int _writesSinceFlush;

        /// <summary>
        /// 详细日志开关。优先读 MCM 设置（实时生效）；设置为空（框架未初始化）时用默认值。
        /// 发布期默认 false，避免批量交易时逐条写盘；排障时在 MCM 打开即可。
        /// </summary>
        public static bool VerboseEnabled
        {
            get
            {
                try
                {
                    var s = Settings.TownComprehensiveServicesSettings.Instance;
                    if (s != null) { return s.EnableVerboseLog; }
                }
                catch (Exception) { }
                return _verboseFallback;
            }
            set { _verboseFallback = value; }
        }

        /// <summary>当前日志文件路径（可能为 null：拿不到文档目录）。</summary>
        public static string LogFilePath
        {
            get { try { return GetLogPath(); } catch (Exception) { return null; } }
        }

        // ---------------------------------------------------------------- 对外写入口

        /// <summary>关键流程节点。不多但必须留痕的用这个。</summary>
        public static void Log(string message) { Write("I", message, false); }

        /// <summary>关键节点 + 异常（带堆栈）。</summary>
        public static void Log(string message, Exception e) { Write("I", Compose(message, e), false); }

        /// <summary>明细诊断：每个物品/每个判定/每次跳过原因。默认开，可在 MCM 关。</summary>
        public static void Verbose(string message) { Write("V", message, true); }

        public static void Verbose(string message, Exception e) { Write("V", Compose(message, e), true); }

        /// <summary>可疑但未中断流程。</summary>
        public static void Warn(string message) { Write("W", message, false); }

        public static void Warn(string message, Exception e) { Write("W", Compose(message, e), false); }

        /// <summary>错误（只有消息，尽量改用带异常的重载）。</summary>
        public static void Error(string message) { Write("E", message, false); }

        /// <summary>错误 + 完整堆栈。所有 catch 都该走这个，否则线上根本查不出来。</summary>
        public static void Error(string message, Exception e) { Write("E", Compose(message, e), false); }

        private static string Compose(string message, Exception e)
        {
            if (e == null) { return message; }
            return message + " | " + e.GetType().Name + ": " + e.Message + Environment.NewLine + e.StackTrace;
        }

        /// <summary>分隔小节，方便在长日志里定位一次操作。</summary>
        public static void Section(string title)
        {
            Write("I", "---------- " + title + " ----------", false);
        }

        /// <summary>会话开始：横幅 + 环境信息，事后能确认"跑的是哪一版、什么环境"。</summary>
        public static void SessionStart(string version)
        {
            Write("I", "===================== 会话开始 " + version + "  "
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====================", false);
            Write("I", "日志文件: " + (LogFilePath ?? "(不可用)"), false);
            Write("I", "运行时: " + Environment.OSVersion + " / .NET " + Environment.Version
                + " / x64=" + Environment.Is64BitProcess, false);
            Write("I", "Harmony: " + AssemblyVersionOf("0Harmony"), false);
            Write("I", "本程序集: " + AssemblyVersionOf("TownComprehensiveServices"), false);
        }

        private static string AssemblyVersionOf(string simpleName)
        {
            try
            {
                Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < all.Length; i++)
                {
                    string n = all[i].GetName().Name;
                    if (string.Equals(n, simpleName, StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i].GetName().Version == null ? "(no ver)" : all[i].GetName().Version.ToString();
                    }
                }
            }
            catch (Exception) { }
            return "(未加载)";
        }

        // ---------------------------------------------------------------- 内部实现

        private static string GetLogPath()
        {
            if (_logPath != null) { return _logPath; }
            try
            {
                // 与游戏其他 Mod 日志同目录：Documents/Mount and Blade II Bannerlord/Configs/ModLogs/
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string dir = Path.Combine(docs, "Mount and Blade II Bannerlord", "Configs", "ModLogs");
                Directory.CreateDirectory(dir);
                _logPath = Path.Combine(dir, "TownComprehensiveServices.log");
            }
            catch (Exception)
            {
                _logPath = null;
            }
            return _logPath;
        }

        private static StreamWriter GetWriter()
        {
            if (_writer != null) { return _writer; }
            if (_writeFailed) { return null; }

            lock (_lock)
            {
                if (_writer != null) { return _writer; }
                if (_writeFailed) { return null; }
                try
                {
                    string path = GetLogPath();
                    if (string.IsNullOrEmpty(path)) { _writeFailed = true; return null; }

                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > RotateSizeBytes)
                        {
                            string old = path + ".old";
                            if (File.Exists(old)) { File.Delete(old); }
                            File.Move(path, old);
                        }
                    }
                    catch (Exception) { }

                    FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    // 批量刷新：热路径写 Info/Verbose 时不再每行 flush；Warn/Error 仍立即落盘。
                    _writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = false };
                    return _writer;
                }
                catch (Exception)
                {
                    _writeFailed = true;
                    return null;
                }
            }
        }

        private static void RotateIfNeeded()
        {
            if (_writer == null || string.IsNullOrEmpty(_logPath)) { return; }
            try
            {
                var info = new FileInfo(_logPath);
                if (!info.Exists || info.Length <= RotateSizeBytes) { return; }

                _writer.Flush();
                _writer.Dispose();
                _writer = null;

                string oldPath = _logPath + ".old";
                if (File.Exists(oldPath)) { File.Delete(oldPath); }
                File.Move(_logPath, oldPath);

                var fs = new FileStream(_logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                _writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = false };
                _writesSinceFlush = 0;
            }
            catch (Exception)
            {
                // 轮转失败时保持原 writer/降级状态，绝不影响 Mod。
                if (_writer == null) { _writeFailed = true; }
            }
        }

        private static void Write(string level, string message, bool verboseOnly)
        {
            if (verboseOnly && !VerboseEnabled) { return; }

            string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] [" + level + "] [T"
                + Thread.CurrentThread.ManagedThreadId.ToString("00") + "] [TownComprehensiveServices] " + (message ?? "");

            try { Debug.Print(line); } catch (Exception) { }

            try
            {
                StreamWriter w = GetWriter();
                if (w == null) { return; }
                lock (_lock)
                {
                    RotateIfNeeded();
                    w = GetWriter();
                    if (w == null) { return; }
                    w.WriteLine(line);
                    _writesSinceFlush++;
                    if (level == "W" || level == "E" || _writesSinceFlush >= 32)
                    {
                        w.Flush();
                        _writesSinceFlush = 0;
                    }
                }
            }
            catch (Exception)
            {
                // 日志写失败绝不影响 Mod
            }
        }
    }
}
