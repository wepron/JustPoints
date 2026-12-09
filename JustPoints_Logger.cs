using System;
using System.IO;

namespace JustPoints
{
    public static class JustPointsLogger
    {
        private static readonly object _lock = new object();
        private static string _lastCleanupDate = null;
        private const int RetentionDays = 5;

        public static string LogsFolder
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Configs", "JustPoints", "Logs");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string GetCurrentLogPath()
        {
            return Path.Combine(LogsFolder, $"JustPoints_{DateTime.Now:yyyy-MM-dd}.log");
        }

        private static bool IsLoggingEnabled()
        {
            try
            {
                var settings = JustPointsSettings.Instance;
                return settings != null && settings.EnableLogging;
            }
            catch
            {
                return false;
            }
        }

        public static void Info(string message, bool force = false)
        {
            if (!force && !IsLoggingEnabled()) return;
            Write("INFO", message, null);
        }

        public static void BlankLine()
        {
            if (!IsLoggingEnabled()) return;
            lock (_lock)
            {
                try
                {
                    File.AppendAllText(GetCurrentLogPath(), Environment.NewLine);
                }
                catch { }
            }
        }


        public static void Debug(string message)
        {
            if (!IsLoggingEnabled()) return;
            Write("DEBUG", message, null);
        }

        public static void Warn(string message, bool force = false)
        {
            if (!force && !IsLoggingEnabled()) return;
            Write("WARN", message, null);
        }

        public static void Error(string context, Exception ex)
        {
            // Ошибки пишем всегда, даже если галочка EnableLogging выключена
            Write("ERROR", context, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            lock (_lock)
            {
                try
                {
                    string today = DateTime.Now.ToString("yyyy-MM-dd");
                    if (_lastCleanupDate != today)
                    {
                        CleanupOldLogs();
                        _lastCleanupDate = today;
                    }

                    string path = GetCurrentLogPath();
                    string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                    string entry = $"[{timestamp}] [{level}] {message}{Environment.NewLine}";

                    if (ex != null)
                    {
                        Exception current = ex;
                        int depth = 0;
                        while (current != null)
                        {
                            string prefix = depth == 0 ? "  Exception" : $"  InnerException[{depth}]";
                            entry += $"{prefix}: {current.GetType().FullName}: {current.Message}{Environment.NewLine}";
                            entry += $"{current.StackTrace}{Environment.NewLine}";
                            current = current.InnerException;
                            depth++;
                        }
                    }

                    File.AppendAllText(path, entry);
                }
                catch
                {
                    // Никогда не роняем игру из-за сбоя записи лога
                }
            }
        }

        public static void CleanupOldLogs()
        {
            try
            {
                string dir = LogsFolder;
                if (!Directory.Exists(dir)) return;

                DateTime threshold = DateTime.Now.Date.AddDays(-RetentionDays);
                foreach (string file in Directory.GetFiles(dir, "JustPoints_*.log"))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        if (fi.LastWriteTime.Date < threshold)
                            fi.Delete();
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
