using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ReplayClip
{
    /// <summary>
    /// Protokoll: alles Wichtige (Start/Stopp, Fehler, FFmpeg-Meldungen, Neustarts, Speichern, Updates) landet in
    /// %LOCALAPPDATA%\ReplayClip\Logs\replayclip.log. Schreiben läuft im Hintergrund, max. 2 MB je Datei, 5 alte Dateien.
    /// </summary>
    public static class Log
    {
        static readonly Queue<string> queue = new Queue<string>();
        static readonly AutoResetEvent signal = new AutoResetEvent(false);
        static Thread writer;
        const long MaxBytes = 2L * 1024 * 1024;
        const int Keep = 5;

        public static string Dir { get { return Path.Combine(Settings.AppDataDir, "Logs"); } }
        public static string FilePath { get { return Path.Combine(Dir, "replayclip.log"); } }

        public static void Info(string msg) { Write("INFO ", msg); }
        public static void Warn(string msg) { Write("WARN ", msg); }
        public static void Error(string msg) { Write("ERROR", msg); }
        public static void Error(string msg, Exception ex) { Write("ERROR", msg + (ex == null ? "" : ": " + ex)); }

        static void Write(string level, string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + level + "  [" + Thread.CurrentThread.ManagedThreadId + "]  " + (msg ?? "").Replace("\r", "").Replace("\n", "\n                                    ");
            lock (queue)
            {
                if (queue.Count > 5000) return;   // nie den Speicher fluten
                queue.Enqueue(line);
                if (writer == null)
                {
                    writer = new Thread(Loop) { IsBackground = true, Name = "Log", Priority = ThreadPriority.BelowNormal };
                    writer.Start();
                }
            }
            signal.Set();
        }

        /// <summary>Alles Ausstehende sofort schreiben (beim Beenden).</summary>
        public static void Flush()
        {
            try { WriteOut(); } catch { }
        }

        static void Loop()
        {
            while (true)
            {
                signal.WaitOne(1000);
                try { WriteOut(); } catch { }
            }
        }

        static readonly object fileLock = new object();

        static void WriteOut()
        {
            var sb = new StringBuilder();
            lock (queue)
            {
                if (queue.Count == 0) return;
                while (queue.Count > 0) sb.Append(queue.Dequeue()).Append("\r\n");
            }
            lock (fileLock)
            {
                Directory.CreateDirectory(Dir);
                try
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > MaxBytes) Rotate();
                }
                catch { }
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        using (var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                        {
                            var b = Encoding.UTF8.GetBytes(sb.ToString());
                            fs.Write(b, 0, b.Length);
                        }
                        return;
                    }
                    catch (IOException) { Thread.Sleep(50); }
                }
            }
        }

        static void Rotate()
        {
            for (int i = Keep - 1; i >= 1; i--)
            {
                string a = Path.Combine(Dir, "replayclip." + i + ".log"), b = Path.Combine(Dir, "replayclip." + (i + 1) + ".log");
                try { if (File.Exists(b)) File.Delete(b); if (File.Exists(a)) File.Move(a, b); } catch { }
            }
            try { File.Move(FilePath, Path.Combine(Dir, "replayclip.1.log")); } catch { }
        }
    }
}
