using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using PvfCode.ViewModels;

namespace PvfCode
{
    public static class LoggerBarOptimizer
    {
        public const string Banner = "═══ PVFut_2027 通知与运行日志 ═══\r\n";

        public static void AppendFormatted(LoggerViewModel logger, string rawMsg)
        {
            if (logger == null || string.IsNullOrWhiteSpace(rawMsg))
            {
                return;
            }

            string formatted = FormatMessage(rawMsg);
            if (formatted == null)
            {
                return;
            }

            try
            {
                Trace.WriteLine(formatted);
            }
            catch (Exception)
            {
            }

            try
            {
                Application app = Application.Current;
                if (app != null && app.Dispatcher != null)
                {
                    LoggerAppendWork work = new LoggerAppendWork(logger, formatted);
                    app.Dispatcher.BeginInvoke(new Action(work.Run));
                }
            }
            catch (Exception)
            {
            }
        }

        public static void ClearWithBanner(LoggerViewModel logger)
        {
            if (logger == null)
            {
                return;
            }
            try
            {
                TextDocument doc = logger.Document;
                if (doc != null)
                {
                    doc.Text = Banner;
                }
            }
            catch (Exception)
            {
            }
        }

        private static string FormatMessage(string msg)
        {
            // 1. 过滤离线环境必然出现的无效云端 URI 报错
            if (msg.IndexOf("云端数据获取失败", StringComparison.Ordinal) >= 0)
            {
                if (msg.IndexOf("invalid request URI", StringComparison.OrdinalIgnoreCase) >= 0
                    || msg.IndexOf("BaseAddress", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return null;
                }
            }

            // 2. 美化 CN100 本地化索引构建日志
            int locIdx = msg.IndexOf("CN100 loc index built entries=", StringComparison.Ordinal);
            if (locIdx >= 0)
            {
                string entries = ExtractNumberAfter(msg, "entries=");
                string slots = ExtractNumberAfter(msg, "slots=");
                if (entries.Length > 0 && slots.Length > 0)
                {
                    return "Success：[本地化索引] 构建完成（条目：" + FormatIntString(entries) + "，分片：" + slots + "）";
                }
                if (entries.Length > 0)
                {
                    return "Success：[本地化索引] 构建完成（条目：" + FormatIntString(entries) + "）";
                }
            }

            // 3. 美化 HTTP API 启动提示
            int httpIdx = msg.IndexOf("HTTP服务 :: 服务已启动在 ", StringComparison.Ordinal);
            if (httpIdx >= 0)
            {
                string port = ExtractNumberAfter(msg, "服务已启动在 ");
                if (port.Length > 0)
                {
                    return "Success：[HTTP API] 服务已就绪（端口 " + port + "，支持本地第三方访问）";
                }
            }

            // 4. 美化 PVF 载入提示
            const string pvfLoadingKey = "Pvf封包载入中：";
            int pvfIdx = msg.IndexOf(pvfLoadingKey, StringComparison.Ordinal);
            if (pvfIdx >= 0)
            {
                string path = msg.Substring(pvfIdx + pvfLoadingKey.Length).Trim();
                return "Warning：[封包] 正在载入：" + path;
            }

            // 5. 美化 ImagePack2 模型库加载提示
            if (msg.IndexOf("ImagePack2模型补丁加载中", StringComparison.Ordinal) >= 0)
            {
                return "Warning：[模型库] 正在加载 ImagePacks2 贴图补丁，请稍候...";
            }

            // 6. 美化套装数量提示
            const string setCountKey = "套装数量：";
            int setIdx = msg.IndexOf(setCountKey, StringComparison.Ordinal);
            if (setIdx >= 0)
            {
                string count = ExtractNumberAfter(msg, setCountKey);
                if (count.Length > 0)
                {
                    return "Success：[套装索引] 已载入 " + FormatIntString(count) + " 套装备索引";
                }
            }

            return msg;
        }

        private static string ExtractNumberAfter(string text, string key)
        {
            int pos = text.IndexOf(key, StringComparison.Ordinal);
            if (pos < 0)
            {
                return string.Empty;
            }
            pos += key.Length;
            while (pos < text.Length && text[pos] == ' ')
            {
                pos++;
            }
            int start = pos;
            while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9')
            {
                pos++;
            }
            if (pos > start)
            {
                return text.Substring(start, pos - start);
            }
            return string.Empty;
        }

        private static string FormatIntString(string digits)
        {
            long val;
            if (long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return val.ToString("N0", CultureInfo.InvariantCulture);
            }
            return digits;
        }
    }

    public sealed class LoggerAppendWork
    {
        private readonly LoggerViewModel _logger;
        private readonly string _line;

        public LoggerAppendWork(LoggerViewModel logger, string line)
        {
            _logger = logger;
            _line = line;
        }

        public void Run()
        {
            try
            {
                if (_logger == null)
                {
                    return;
                }
                TextDocument doc = _logger.Document;
                if (doc == null)
                {
                    return;
                }

                string entry = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + _line + "\r\n";
                doc.Insert(doc.TextLength, entry);

                // 超过 2000 行自动裁剪前 500 行并保留首行横幅
                if (doc.LineCount > 2000)
                {
                    DocumentLine cutLine = doc.GetLineByNumber(500);
                    int removeLen = cutLine.EndOffset + cutLine.DelimiterLength;
                    if (removeLen > 0 && removeLen <= doc.TextLength)
                    {
                        doc.Remove(0, removeLen);
                        doc.Insert(0, LoggerBarOptimizer.Banner);
                    }
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
