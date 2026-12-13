using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace AutoEquip.Core
{
    /// <summary>AutoEquip 独立日志。写失败静默降级，绝不影响 Mod 运行。</summary>
    public static class ModLogger
    {
        public const string Version = "v1.2.0";
        private const long RotateSizeBytes = 8 * 1024 * 1024;
        private static readonly object _lock = new object();
        private static string _logPath;
        private static StreamWriter _writer;
        private static int _writesSinceFlush;

        public static bool VerboseEnabled
        {
            get
            {
                try
                {
                    var s = Settings.AutoEquipSettings.Instance;
                    if (s != null) { return s.EnableVerboseLog; }
                }
                catch (Exception) { }
                return false;
            }
        }

        public static void Log(string m) { Write("I", m, false); }
        public static void Verbose(string m) { Write("V", m, true); }
        public static void Warn(string m) { Write("W", m, false); }
        public static void Warn(string m, Exception e) { Write("W", m + " | " + Ex(e), false); }
        public static void Error(string m) { Write("E", m, false); }
        public static void Error(string m, Exception e) { Write("E", m + " | " + Ex(e), false); }

        private static string Ex(Exception e)
        {
            if (e == null) { return ""; }
            return e.GetType().Name + ": " + e.Message + Environment.NewLine + e.StackTrace;
        }

        public static void SessionStart(string version)
        {
            Write("I", "========== 会话开始 " + version + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ==========", false);
            Write("I", "日志: " + (LogFilePath ?? "(不可用)"), false);
        }

        public static string LogFilePath
        {
            get { try { return GetPath(); } catch (Exception) { return null; } }
        }

        private static string GetPath()
        {
            if (_logPath != null) { return _logPath; }
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string dir = Path.Combine(docs, "Mount and Blade II Bannerlord", "Configs", "ModLogs");
            Directory.CreateDirectory(dir);
            _logPath = Path.Combine(dir, "AutoEquip.log");
            return _logPath;
        }

        private static void Write(string level, string message, bool verboseOnly)
        {
            if (verboseOnly && !VerboseEnabled) { return; }
            string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] [" + level + "] [T"
                + Thread.CurrentThread.ManagedThreadId.ToString("00") + "] [AutoEquip] " + (message ?? "");
            try { Debug.Print(line); } catch (Exception) { }
            try
            {
                lock (_lock)
                {
                    string path = GetPath();
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > RotateSizeBytes)
                    {
                        string old = path + ".old";
                        if (File.Exists(old)) { File.Delete(old); }
                        File.Move(path, old);
                        _writer = null;
                    }
                    if (_writer == null)
                    {
                        _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = false };
                    }
                    _writer?.WriteLine(line);
                    _writesSinceFlush++;
                    if (level == "W" || level == "E" || _writesSinceFlush >= 32)
                    {
                        _writer?.Flush();
                        _writesSinceFlush = 0;
                    }
                }
            }
            catch (Exception) { }
        }
    }
}
