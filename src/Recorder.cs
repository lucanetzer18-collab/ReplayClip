using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace ReplayClip
{
    public static class Ffmpeg
    {
        public static string Find(Settings s)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(s.FfmpegPath)) candidates.Add(s.FfmpegPath);
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            candidates.Add(Path.Combine(exeDir, "ffmpeg.exe"));
            candidates.Add(Path.Combine(exeDir, "ffmpeg", "ffmpeg.exe"));
            candidates.Add(Path.Combine(exeDir, "ffmpeg", "bin", "ffmpeg.exe"));
            candidates.Add(Path.Combine(Settings.AppDataDir, "ffmpeg", "ffmpeg.exe"));
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in path.Split(';'))
            {
                if (dir.Trim().Length == 0) continue;
                try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), "ffmpeg.exe")); } catch { }
            }
            foreach (var c in candidates)
            {
                try { if (File.Exists(c)) return c; } catch { }
            }
            return null;
        }

        public static string Q(string path) { return "\"" + path + "\""; }

        static readonly List<KeyValuePair<Process, string>> running = new List<KeyValuePair<Process, string>>();

        /// <summary>Alle laufenden FFmpeg-Prozesse beenden, die diese Datei geöffnet haben (Vorschau, Wellenform, Standbild …).
        /// 'except' (z.B. der laufende Export) bleibt.</summary>
        public static void KillUsing(string file, Process except = null)
        {
            string q = Q(file);
            lock (running)
            {
                running.RemoveAll(kv => { try { return kv.Key.HasExited; } catch { return true; } });
                foreach (var kv in running)
                    if (kv.Key != except && kv.Value.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        try { kv.Key.Kill(); } catch { }
            }
        }

        /// <summary>Kurzer Prozesslauf mit gesammelter Fehlerausgabe.</summary>
        public static Process Launch(string exe, string args, bool stdin, StringBuilder errOut, bool highPriority = false, bool stdout = false)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = stdin;
            psi.RedirectStandardOutput = stdout;
            psi.StandardErrorEncoding = Encoding.UTF8;
            var p = new Process();
            p.StartInfo = psi;
            p.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null || errOut == null) return;
                lock (errOut)
                {
                    if (errOut.Length > 8000) errOut.Remove(0, 4000);
                    errOut.AppendLine(e.Data);
                }
            };
            p.Start();
            ChildJob.Add(p); // FFmpeg endet automatisch mit ReplayClip (auch bei "Task beenden")
            lock (running)
            {
                running.RemoveAll(kv => { try { return kv.Key.HasExited; } catch { return true; } });
                running.Add(new KeyValuePair<Process, string>(p, args));
            }
            p.BeginErrorReadLine();
            try { p.PriorityClass = highPriority ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.BelowNormal; } catch { }
            return p;
        }
    }

    /// <summary>Replay-Buffer: FFmpeg (ddagrab + Grafikkarten-Encoder) schreibt in den RAM-Puffer oder 2-s-Segmente auf die Platte; Ältestes fällt weg.</summary>
    public sealed class Recorder
    {
        const int SegmentSeconds = 2;
        readonly object sync = new object();
        Settings cfg;
        Func<Settings> liveSettings;
        AudioEngine engine;
        Process ff;
        StringBuilder ffErr;
        string sessionDir;
        string ffPath;
        volatile bool active;
        volatile bool stopping;
        int saving;
        Thread monitor, cleaner;
        int failCount;
        DateTime lastStart;
        public DateTime ActiveSince;          // Beginn des aktuell gepufferten Bereichs
        volatile int minSegment;              // ältere Segmente gehören zu einem schon gespeicherten Clip
        public double LastClipSeconds;

        public event Action<bool, string> StateChanged;   // aktiv?, Meldung
        public event Action<string> ClipSaved;
        public event Action<string> SaveFailed;
        public event Action SaveStarted;

        public Recorder(Func<Settings> live) { liveSettings = live; }

        public bool IsActive { get { return active; } }
        public bool IsSaving { get { return saving != 0; } }
        public string AudioStatus { get { var e = engine; return e == null ? "" : e.SourceStatus; } }
        public string AudioError { get { var e = engine; return e == null ? null : e.LastError; } }
        public List<TrackStatus> GetAudioStatus() { var e = engine; return e == null ? null : e.GetStatus(); }

        void Raise(bool on, string msg)
        {
            // gewolltes Stoppen ist kein Problem -> INFO; nur echte Unterbrechungen als WARN
            if (on || msg == "Replay-Buffer gestoppt" || msg == "Aufnahme gespeichert") Log.Info("Recorder: " + msg); else Log.Warn("Recorder: " + msg);
            var h = StateChanged;
            if (h != null) h(on, msg);
        }

        public void Start(Settings s)
        {
            lock (sync)
            {
                if (active) return;
                failCount = 0;
                recordFile = recordFinal = null;
                retryPending = false;
                try
                {
                    StartInternal(s.Clone());
                    Raise(true, "Replay-Buffer läuft");
                }
                catch (Exception ex)
                {
                    TearDown();
                    Raise(false, ex.Message);
                }
            }
        }

        void StartInternal(Settings s)
        {
            cfg = s;
            ffPath = Ffmpeg.Find(cfg);
            if (ffPath == null) throw new Exception("FFmpeg nicht gefunden – bitte unter Einstellungen herunterladen oder Pfad angeben.");

            useRam = recordFile == null && cfg.UseRamBuffer();
            if (useRam) { ring = new RamRing(); sessionDir = null; }
            else
            {
                ring = null;
                Directory.CreateDirectory(cfg.BufferDir);
                CleanOldSessions();
                sessionDir = Path.Combine(cfg.BufferDir, "session_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
                Directory.CreateDirectory(sessionDir);
            }

            // Encoder passend zur Hardware (NVIDIA / AMD / Intel / Prozessor)
            bool hevc = cfg.Codec == "hevc";
            encKind = Encoders.Resolve(ffPath, cfg.Encoder, ref hevc);
            cfg.Codec = hevc ? "hevc" : "h264";
            EncoderLabel = Encoders.Label(encKind) + (hevc ? " · HEVC" : " · H.264");

            engine = new AudioEngine(cfg.Tracks, "ReplayClip_" + Native.SelfPid + "_" + Environment.TickCount);
            engine.Start();
            long startUs = engine.StartClock();

            ffErr = new StringBuilder();
            string args = BuildArgs(startUs);
            Log.Info("FFmpeg-Start (" + EncoderLabel + ", " + (recordFile != null ? "Aufnahme" : useRam ? "Puffer im RAM" : "Puffer auf Platte") + ", " + cfg.Fps + " fps, " + cfg.BitrateMbps + " Mbit/s): " + args);
            ff = Ffmpeg.Launch(ffPath, args, true, ffErr, true, useRam);
            if (useRam)
            {
                var r = ring; var src = ff.StandardOutput.BaseStream;
                var rd = new Thread(() => r.ReadFrom(src, () => liveSettings().BufferMinutes * 60.0)) { IsBackground = true, Name = "RAM-Puffer", Priority = ThreadPriority.AboveNormal };
                rd.Start();
            }
            stopping = false;
            active = true;
            lastStart = DateTime.UtcNow;
            ActiveSince = DateTime.Now;
            minSegment = 0;

            var proc = ff;
            monitor = new Thread(() => MonitorLoop(proc));
            monitor.IsBackground = true;
            monitor.Start();
            if (cleaner == null || !cleaner.IsAlive)
            {
                cleaner = new Thread(CleanLoop);
                cleaner.IsBackground = true;
                cleaner.Start();
            }
        }

        EncKind encKind = EncKind.Nvidia;
        bool useRam;
        volatile RamRing ring;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool kicked;
        /// <summary>Bildschirm gesperrt: Neustart-Versuche ruhen, bis entsperrt wird.</summary>
        public volatile bool ScreenLocked;
        /// <summary>Puffer liegt im Arbeitsspeicher (schont die SSD).</summary>
        public bool InRam { get { return active && ring != null; } }
        public long RamBytes { get { var r = ring; return r == null ? 0 : r.Bytes; } }

        /// <summary>
        /// Windows meldet Entsperren/Aufwachen/Bildschirm an/Auflösung geändert: Wartezeit verwerfen und sofort neu
        /// versuchen bzw. die laufende Erfassung kurz streng prüfen (hängt sie, wird FFmpeg neu gestartet).
        /// </summary>
        public void Kick(string reason, bool restart)
        {
            bool force = restart && active && recordFile == null;
            Log.Info("Recorder: Ereignis „" + reason + "“ – " + (retryPending ? "Neustart sofort" : force ? "Erfassung wird neu gestartet" : active ? "prüfe Erfassung" : "nichts aktiv"));
            if (force) forceRestart = reason;
            failCount = 0;
            kicked = true;
            kickUntil = DateTime.UtcNow.AddSeconds(20);
            wake.Set();
        }
        DateTime kickUntil;
        volatile string forceRestart;
        /// <summary>Welcher Encoder gerade benutzt wird (für Anzeige/Diagnose).</summary>
        public string EncoderLabel = "";

        string BuildArgs(long startUs)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -loglevel warning -y ");
            for (int i = 0; i < engine.TrackCount; i++)
                sb.Append("-f f32le -ar 48000 -ac 2 -i ").Append(engine.PipePath(i)).Append(' ');

            // Bildzeitstempel an die Audio-Uhr koppeln: erster Frame bekommt seinen echten Aufnahmezeitpunkt
            // relativ zum Audio-Start (startUs). Zusätzlich Ausgleich der Audio-Latenz + Benutzer-Versatz.
            long offUs = AudioSource.LatencyMs * 1000L - cfg.AudioOffsetMs * 1000L;
            string off = offUs >= 0 ? "+" + offUs.ToString(ci) : "-" + (-offUs).ToString(ci);
            string setpts = "setpts='PTS+(if(eq(N,0),st(0,RTCTIME-T*1000000),ld(0))-" + startUs.ToString(ci) + off + ")/(TB*1000000)'";
            sb.Append("-filter_complex \"ddagrab=output_idx=").Append(cfg.MonitorIndex)
              .Append(":framerate=").Append(cfg.Fps)
              .Append(":draw_mouse=").Append(cfg.DrawMouse ? 1 : 0)
              .Append(Encoders.CaptureFilter(encKind))
              .Append(',').Append(setpts).Append("[v]");
            // Rauschunterdrückung je Spur (FFT-Entrauscher von FFmpeg, sehr wenig CPU)
            for (int i = 0; i < engine.TrackCount && i < cfg.Tracks.Count; i++)
                if (cfg.Tracks[i].Denoise) sb.Append(";[").Append(i).Append(":a]afftdn=nr=18:nf=-35:tn=1[d").Append(i).Append(']');
            sb.Append("\" ");
            sb.Append("-map \"[v]\" ");
            for (int i = 0; i < engine.TrackCount; i++)
            {
                if (i < cfg.Tracks.Count && cfg.Tracks[i].Denoise) sb.Append("-map \"[d").Append(i).Append("]\" ");
                else sb.Append("-map ").Append(i).Append(":a ");
            }

            int b = Math.Max(2, cfg.BitrateMbps);
            sb.Append(Encoders.BufferArgs(encKind, cfg.Codec == "hevc", b, cfg.Fps * SegmentSeconds));
            if (engine.TrackCount > 0) sb.Append("-c:a aac -b:a ").Append(cfg.AudioBitrateK).Append("k ");
            if (recordFile != null)
            {
                // Dauer-Aufnahme: direkt in eine MKV-Datei (übersteht Abstürze), beim Stoppen wird daraus eine MP4
                for (int i = 0; i < engine.TrackCount && i < cfg.Tracks.Count; i++)
                    sb.AppendFormat("-metadata:s:a:{0} title=\"{1}\" ", i, (cfg.Tracks[i].Name ?? "").Replace("\"", "'"));
                sb.Append("-f matroska ").Append(Ffmpeg.Q(recordFile));
                return sb.ToString();
            }
            if (useRam)
            {
                // Replay-Puffer im Arbeitsspeicher: MPEG-TS-Strom über stdout, ReplayClip schneidet ihn an Keyframes in ~2-s-Stücke
                sb.Append("-f mpegts -mpegts_start_pid 256 -muxdelay 0 -flush_packets 1 pipe:1");
                return sb.ToString();
            }
            sb.Append("-f segment -segment_time ").Append(SegmentSeconds)
              .Append(" -segment_format mpegts -segment_start_number 0 -reset_timestamps 0 ")
              .Append(Ffmpeg.Q(Path.Combine(sessionDir, "seg_%08d.ts")));
            return sb.ToString();
        }

        // ---------------- Dauer-Aufnahme ----------------
        volatile string recordFile, recordFinal;
        int recordPart;
        public bool IsRecordingFile { get { return active && recordFile != null; } }
        public DateTime RecordStarted;
        public string RecordFinalPath { get { return recordFinal; } }
        /// <summary>Fertige Aufnahme (MP4) liegt bereit.</summary>
        public event Action<string> RecordingSaved;

        /// <summary>Dauer-Aufnahme starten (statt Replay-Puffer). finalMp4 = Zieldatei.</summary>
        public void StartRecording(Settings s, string finalMp4)
        {
            lock (sync)
            {
                if (active) return;
                failCount = 0;
                recordPart = 1;
                retryPending = false;
                recordFinal = finalMp4;
                recordFile = Path.Combine(Path.GetDirectoryName(finalMp4), "~replayclip_rec_" + Path.GetFileNameWithoutExtension(finalMp4) + ".mkv");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(finalMp4));
                    StartInternal(s.Clone());
                    RecordStarted = DateTime.Now;
                    Raise(true, "Aufnahme läuft");
                }
                catch (Exception ex)
                {
                    TearDown();
                    recordFile = recordFinal = null;
                    Raise(false, ex.Message);
                }
            }
        }

        /// <summary>MKV in MP4 umpacken (ohne neu zu kodieren, dauert Sekunden) und melden.</summary>
        void FinalizeRecording(string mkv, string mp4)
        {
            string ff = ffPath;
            var meta = new StringBuilder();
            if (cfg != null)
                for (int i = 0; i < cfg.Tracks.Count; i++)
                {
                    string n = (cfg.Tracks[i].Name ?? "").Replace("\"", "'");
                    meta.AppendFormat("-metadata:s:a:{0} title=\"{1}\" -metadata:s:a:{0} handler_name=\"{1}\" ", i, n);
                }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!File.Exists(mkv) || new FileInfo(mkv).Length < 1024) { try { File.Delete(mkv); } catch { } return; }
                    var err = new StringBuilder();
                    var p = Ffmpeg.Launch(ff, "-hide_banner -loglevel error -nostdin -y -i " + Ffmpeg.Q(mkv) + " -map 0 -c copy " + meta + "-movflags +faststart " + Ffmpeg.Q(mp4), false, err);
                    p.WaitForExit();
                    if (p.ExitCode == 0 && File.Exists(mp4)) { try { File.Delete(mkv); } catch { } }
                    else mp4 = mkv;   // Umpacken ging schief -> MKV behalten (spielt VLC trotzdem ab)
                    var h = RecordingSaved;
                    if (h != null) h(mp4);
                }
                catch { }
            });
        }

        public void Stop()
        {
            lock (sync)
            {
                if (!active && retryPending)
                {
                    // Neustart stand noch aus – abbrechen; eine angefangene Aufnahme ist schon gesichert
                    retryPending = false;
                    bool wasRec = recordFile != null;
                    recordFile = recordFinal = null;
                    Raise(false, wasRec ? "Aufnahme gespeichert" : "Replay-Buffer gestoppt");
                    return;
                }
                if (!active) return;
                stopping = true;
                string mkv = recordFile, mp4 = recordFinal;
                TearDown();
                recordFile = recordFinal = null;
                if (mkv != null) { FinalizeRecording(mkv, mp4); Raise(false, "Aufnahme gespeichert"); return; }
                Raise(false, "Replay-Buffer gestoppt");
            }
        }

        void TearDown()
        {
            active = false;
            var p = ff;
            try { if (p != null && !p.HasExited) { p.StandardInput.Write("q"); p.StandardInput.Flush(); } } catch { }
            if (engine != null) { engine.Stop(); engine = null; }
            try { if (p != null && !p.WaitForExit(5000)) p.Kill(); } catch { }
            ff = null;
            ring = null;
            string dir = sessionDir;
            sessionDir = null;
            if (dir != null && saving == 0)
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        volatile bool retryPending;

        /// <summary>
        /// FFmpeg hat sich beendet. Häufig verliert Windows kurz die Bildschirm-Erfassung (Sperrbildschirm, UAC-Abfrage,
        /// Wechsel ins exklusive Vollbild, Auflösung/HDR geändert, Monitor aus) – dann ruhig und dauerhaft neu versuchen:
        /// erst sofort, dann mit wachsender Pause (max. 30 s). Abbruch nur durch Stopp/Moduswechsel.
        /// </summary>
        void MonitorLoop(Process p)
        {
            string why = null;
            try { why = Watch(p); } catch { return; }
            int delayMs;
            lock (sync)
            {
                if (stopping || ff != p) return;
                string err;
                lock (ffErr) err = LastLines(ffErr.ToString(), 4);
                string mkv = recordFile, mp4 = recordFinal;
                TearDown();
                int code = -1;
                try { code = p.ExitCode; } catch { }
                Log.Warn("FFmpeg beendet (Code " + code + (why != null ? ", Wächter: " + why : "") + ", lief " + (int)(DateTime.UtcNow - lastStart).TotalSeconds + " s)" + (err.Length > 0 ? ":\n" + err : ""));
                bool quickFail = (DateTime.UtcNow - lastStart).TotalSeconds < 20;
                failCount = quickFail ? failCount + 1 : 1;
                if (why != null || kicked) failCount = Math.Min(failCount, 1);
                delayMs = failCount <= 3 ? 1500 : Math.Min(30000, 5000 * (failCount - 3));
                if (mkv != null)
                {
                    // Aufnahme abgebrochen: Bisheriges sichern und als neuer Teil weiterlaufen
                    FinalizeRecording(mkv, mp4);
                    recordPart++;
                    string baseName = Path.GetFileNameWithoutExtension(mp4);
                    int k = baseName.IndexOf(" (Teil ");
                    if (k > 0) baseName = baseName.Substring(0, k);
                    recordFinal = Path.Combine(Path.GetDirectoryName(mp4), baseName + " (Teil " + recordPart + ").mp4");
                    recordFile = Path.Combine(Path.GetDirectoryName(mp4), "~replayclip_rec_" + baseName + "_" + recordPart + ".mkv");
                }
                retryPending = true;
                if (why != null && err.Length == 0) err = why;
                bool capture = err.IndexOf("ddagrab", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("external library", StringComparison.OrdinalIgnoreCase) >= 0
                               || err.IndexOf("filtergraph", StringComparison.OrdinalIgnoreCase) >= 0 || err.Length == 0;
                Raise(false, ScreenLocked ? "Bildschirm gesperrt – Rewind läuft nach dem Entsperren weiter (starte neu …)"
                             : (why != null ? "Erfassung wird neu gestartet (" + why + ")" : capture ? "Bildschirm-Erfassung unterbrochen" : "FFmpeg beendet") + " – starte neu in " + Math.Max(1, delayMs / 1000) + " s …"
                             + (!capture && why == null && failCount > 3 ? "\n" + err : ""));
            }
            WaitRetry(delayMs);
            lock (sync)
            {
                if (!retryPending || stopping || active) return;
                retryPending = false;
                try
                {
                    StartInternal(cfg);
                    Raise(true, recordFile != null ? "Aufnahme läuft (Teil " + recordPart + ")" : "Replay-Buffer läuft (neu gestartet)");
                }
                catch (Exception ex)
                {
                    TearDown();
                    // nächster Versuch über einen neuen Durchlauf
                    retryPending = true;
                    Raise(false, ex.Message + " – starte neu …");
                    ThreadPool.QueueUserWorkItem(_ => RetryLater());
                }
            }
        }

        /// <summary>Warten vor dem Neustart – endet sofort bei Entsperren/Aufwachen (Kick); solange gesperrt, wird gewartet.</summary>
        void WaitRetry(int ms)
        {
            kicked = false;
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (!stopping && retryPending)
            {
                if (kicked && !ScreenLocked) { kicked = false; Thread.Sleep(1500); return; }   // kurz warten, bis Windows die Anzeige wieder hergibt
                if (!ScreenLocked && DateTime.UtcNow >= until) return;
                wake.WaitOne(ScreenLocked ? 5000 : Math.Max(50, (int)Math.Min(5000, (until - DateTime.UtcNow).TotalMilliseconds)));
            }
        }

        /// <summary>
        /// Wächter: wartet auf das Ende von FFmpeg und prüft jede Sekunde, ob wirklich Daten ankommen.
        /// Hängt die Erfassung (z.B. nach Sperrbildschirm/Standby) oder bricht eine Audio-Leitung ab, wird FFmpeg beendet
        /// – der normale Neustart übernimmt. Liefert den Grund oder null.
        /// </summary>
        string Watch(Process p)
        {
            long mark = -1;
            var lastProgress = DateTime.UtcNow;
            int segIdx = 0;
            while (!p.WaitForExit(1000))
            {
                if (stopping || ff != p || !active) continue;
                string why = forceRestart;
                forceRestart = null;
                var e = engine;
                if (e != null && e.AnyBroken) why = "Audio-Leitung zu FFmpeg unterbrochen";
                long m = ProgressMark(ref segIdx);
                if (m != mark) { mark = m; lastProgress = DateTime.UtcNow; }
                double since = (DateTime.UtcNow - lastProgress).TotalSeconds;
                double age = (DateTime.UtcNow - lastStart).TotalSeconds;
                double limit = age < 25 ? 25 : DateTime.UtcNow < kickUntil ? 6 : 12;
                if (why == null && since > limit) why = "seit " + (int)since + " s keine neuen Bilddaten";
                if (why != null)
                {
                    Log.Warn("Wächter: " + why + " – FFmpeg wird neu gestartet.");
                    try { p.Kill(); } catch { }
                    try { p.WaitForExit(5000); } catch { }
                    return why;
                }
            }
            return null;
        }

        /// <summary>Wert, der wächst, solange FFmpeg schreibt.</summary>
        long ProgressMark(ref int segIdx)
        {
            try
            {
                var r = ring;
                if (r != null) return r.TotalIn;
                string rf = recordFile;
                if (rf != null) { var fi = new FileInfo(rf); return fi.Exists ? fi.Length : 0; }
                string dir = sessionDir;
                if (dir == null) return 0;
                while (File.Exists(SegPath(dir, segIdx + 1))) segIdx++;
                var f = new FileInfo(SegPath(dir, segIdx));
                return ((long)segIdx << 40) + (f.Exists ? f.Length : 0);
            }
            catch { return 0; }
        }

        void RetryLater()
        {
            WaitRetry(15000);
            lock (sync)
            {
                if (!retryPending || stopping || active) return;
                retryPending = false;
                try { StartInternal(cfg); Raise(true, recordFile != null ? "Aufnahme läuft (Teil " + recordPart + ")" : "Replay-Buffer läuft (neu gestartet)"); }
                catch (Exception ex) { TearDown(); retryPending = true; Raise(false, ex.Message + " – starte neu …"); ThreadPool.QueueUserWorkItem(_ => RetryLater()); }
            }
        }

        static string LastLines(string s, int n)
        {
            var lines = s.Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int from = Math.Max(0, lines.Length - n);
            var r = new List<string>();
            for (int i = from; i < lines.Length; i++) r.Add(lines[i]);
            return string.Join("\n", r.ToArray());
        }

        void CleanOldSessions()
        {
            try
            {
                foreach (var d in Directory.GetDirectories(cfg.BufferDir, "session_*"))
                {
                    try { Directory.Delete(d, true); } catch { }
                }
            }
            catch { }
        }

        static List<int> SegmentIndices(string dir)
        {
            var list = new List<int>();
            if (dir == null || !Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "seg_*.ts"))
            {
                string n = Path.GetFileNameWithoutExtension(f).Substring(4);
                int i;
                if (int.TryParse(n, out i)) list.Add(i);
            }
            list.Sort();
            return list;
        }

        static string SegPath(string dir, int i) { return Path.Combine(dir, "seg_" + i.ToString("D8") + ".ts"); }

        int NeededSegments
        {
            get
            {
                var s = liveSettings();
                return (int)Math.Ceiling(s.BufferMinutes * 60.0 / SegmentSeconds);
            }
        }

        void CleanLoop()
        {
            while (true)
            {
                Thread.Sleep(3000);
                if (!active || recordFile != null || ring != null) continue;
                if (saving != 0) continue;
                string dir = sessionDir;
                try
                {
                    var idx = SegmentIndices(dir);
                    if (idx.Count == 0) continue;
                    int keepFrom = Math.Max(idx[idx.Count - 1] - NeededSegments - 3, minSegment);
                    foreach (int i in idx)
                    {
                        if (i >= keepFrom) break;
                        try { File.Delete(SegPath(dir, i)); } catch { }
                    }
                }
                catch { }
            }
        }

        // ---------------- Clip speichern ----------------

        public void SaveClip()
        {
            if (!active)
            {
                var h = SaveFailed;
                if (h != null) h("Replay-Buffer ist nicht aktiv.");
                return;
            }
            if (recordFile != null) return; // Dauer-Aufnahme läuft – kein Replay-Puffer
            if (Interlocked.CompareExchange(ref saving, 1, 0) != 0) return;
            string app = Native.ForegroundAppName();
            DateTime when = DateTime.Now;
            string dir = sessionDir;
            var rr = ring;
            var s = liveSettings();
            var codec = cfg.Codec;
            var trackNames = new List<string>();
            foreach (var t in cfg.Tracks) trackNames.Add(t.Name);
            var started = SaveStarted;
            try { if (started != null) started(); } catch (Exception ex) { Log.Error("SaveStarted", ex); }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string file = DoSave(dir, rr, app, when, s, codec, trackNames);
                    Log.Info("Clip gespeichert: " + file + " (" + LastClipSeconds.ToString("0", CultureInfo.InvariantCulture) + " s" + (rr != null ? ", aus RAM" : "") + ")");
                    var h = ClipSaved;
                    if (h != null) h(file);
                }
                catch (Exception ex)
                {
                    Log.Error("Clip speichern fehlgeschlagen: " + ex.Message);
                    var h = SaveFailed;
                    if (h != null) h(ex.Message);
                }
                finally { Interlocked.Exchange(ref saving, 0); }
            });
        }

        string DoSave(string dir, RamRing rr, string app, DateTime when, Settings s, string codec, List<string> trackNames)
        {
            if (rr != null) return DoSaveRam(rr, app, when, s, codec, trackNames);
            var idx = SegmentIndices(dir);
            if (idx.Count == 0) throw new Exception("Noch keine Aufnahme im Puffer.");
            int current = idx[idx.Count - 1];
            // Warten, bis das gerade geschriebene Segment fertig ist (max. ~5 s), damit die letzten Sekunden drin sind
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000 && !File.Exists(SegPath(dir, current + 1)) && active)
                Thread.Sleep(100);
            int last = File.Exists(SegPath(dir, current + 1)) ? current : current - 1;
            int need = (int)Math.Ceiling(s.BufferMinutes * 60.0 / SegmentSeconds);
            var files = new List<string>();
            int from = Math.Max(Math.Max(0, last - need + 1), minSegment);
            // nach Uhrzeit begrenzen: Stücke, die vor der Puffergrenze schon fertig waren, fallen weg
            // (liefert der Encoder weniger Bilder, sind die Stücke länger als 2 s – die Cliplänge stimmt trotzdem)
            var earliest = DateTime.UtcNow.AddSeconds(-(s.BufferMinutes * 60.0 + 1));
            for (int i = from; i <= last; i++)
            {
                string p = SegPath(dir, i);
                if (!File.Exists(p)) continue;
                try { if (i < last && File.GetLastWriteTimeUtc(p) < earliest) continue; } catch { }
                files.Add(p);
            }
            if (files.Count == 0)
                throw new Exception(minSegment > 0 ? "Seit dem letzten Clip wurde noch nichts Neues aufgenommen." : "Noch keine fertigen Segmente im Puffer.");

            string file = WriteClip(app, when, s, codec, trackNames, stdin =>
            {
                var buffer = new byte[1 << 20];
                foreach (var f in files)
                {
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        int r;
                        while ((r = fs.Read(buffer, 0, buffer.Length)) > 0) stdin.Write(buffer, 0, r);
                    }
                }
            });
            LastClipSeconds = files.Count * SegmentSeconds;
            if (s.ResetBufferAfterSave && dir == sessionDir && active)
            {
                // Puffer "leeren": der nächste Clip beginnt nach diesem – alte Stücke räumt CleanLoop weg
                minSegment = last + 1;
                ActiveSince = DateTime.Now;
            }
            return file;
        }

        string DoSaveRam(RamRing rr, string app, DateTime when, Settings s, string codec, List<string> trackNames)
        {
            int lastIdx;
            double secs;
            var parts = rr.Snapshot(s.BufferMinutes * 60.0, out lastIdx, out secs);
            if (parts.Count == 0)
            {
                rr.Release();
                throw new Exception(rr.MinChunk > 0 ? "Seit dem letzten Clip wurde noch nichts Neues aufgenommen." : "Noch keine Aufnahme im Puffer.");
            }
            string file;
            try
            {
                file = WriteClip(app, when, s, codec, trackNames, stdin =>
                {
                    foreach (var kv in parts) stdin.Write(kv.Key, 0, kv.Value);
                });
            }
            finally { rr.Release(); }
            LastClipSeconds = secs;
            if (s.ResetBufferAfterSave && rr == ring && active)
            {
                rr.MinChunk = lastIdx + 1;
                ActiveSince = DateTime.Now;
            }
            return file;
        }

        string WriteClip(string app, DateTime when, Settings s, string codec, List<string> trackNames, Action<Stream> feed)
        {
            string safeApp = Native.SafeFileName(app);
            string folder = Library.FolderFor(s, safeApp, when);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, safeApp + " " + when.ToString("yyyy.MM.dd - HH.mm.ss", CultureInfo.InvariantCulture) + ".mp4");
            int dup = 2;
            while (File.Exists(file))
                file = Path.Combine(folder, safeApp + " " + when.ToString("yyyy.MM.dd - HH.mm.ss", CultureInfo.InvariantCulture) + " (" + dup++ + ").mp4");

            var args = new StringBuilder("-hide_banner -loglevel error -y -f mpegts -i pipe:0 -map 0:v:0 -map 0:a? -c copy ");
            if (codec == "hevc") args.Append("-tag:v hvc1 ");
            for (int i = 0; i < trackNames.Count; i++)
            {
                string n = (trackNames[i] ?? "").Replace("\"", "'");
                args.AppendFormat("-metadata:s:a:{0} title=\"{1}\" -metadata:s:a:{0} handler_name=\"{1}\" ", i, n);
            }
            args.Append("-movflags +faststart ").Append(Ffmpeg.Q(file));

            var err = new StringBuilder();
            var p2 = Ffmpeg.Launch(ffPath, args.ToString(), true, err);
            var stdin = p2.StandardInput.BaseStream;
            try { feed(stdin); }
            catch (IOException) { /* FFmpeg hat abgebrochen – Fehler unten */ }
            catch { try { p2.Kill(); } catch { } throw; }
            finally { try { stdin.Close(); } catch { } }
            if (!p2.WaitForExit(180000)) { try { p2.Kill(); } catch { } throw new Exception("Speichern dauerte zu lange."); }
            p2.WaitForExit();
            if (p2.ExitCode != 0 || !File.Exists(file) || new FileInfo(file).Length < 1024)
            {
                string e;
                lock (err) e = LastLines(err.ToString(), 3);
                try { if (File.Exists(file)) File.Delete(file); } catch { }
                throw new Exception("FFmpeg konnte den Clip nicht schreiben. " + e);
            }
            var meta = Library.Get(file);
            meta.App = safeApp;
            Library.SaveSoon();
            return file;
        }
    }

    /// <summary>Erzeugt Vorschaubilder für die Galerie (nacheinander, im Hintergrund).</summary>
    public static class Thumbnailer
    {
        static readonly Queue<KeyValuePair<string, Action<string, string>>> queue = new Queue<KeyValuePair<string, Action<string, string>>>();
        static Thread worker;
        public static Func<string> FfmpegPath;

        public static string CacheDir { get { return Path.Combine(Settings.AppDataDir, "Vorschau"); } }

        public static string ThumbPath(string video)
        {
            var fi = new FileInfo(video);
            string key = video.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var h = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
                return Path.Combine(CacheDir, BitConverter.ToString(h).Replace("-", "") + ".jpg");
            }
        }

        public static void Request(string video, Action<string, string> done)
        {
            if (Library.IsImage(video)) { done(video, video); return; } // Screenshot: Bild selbst ist die Vorschau
            string tp;
            try { tp = ThumbPath(video); } catch { return; }
            if (File.Exists(tp)) { done(video, tp); return; }
            lock (queue)
            {
                queue.Enqueue(new KeyValuePair<string, Action<string, string>>(video, done));
                if (worker == null || !worker.IsAlive)
                {
                    worker = new Thread(Work);
                    worker.IsBackground = true;
                    worker.Priority = ThreadPriority.BelowNormal;
                    worker.Start();
                }
            }
        }

        static void Work()
        {
            while (true)
            {
                KeyValuePair<string, Action<string, string>> item;
                lock (queue)
                {
                    if (queue.Count == 0) { worker = null; return; }
                    item = queue.Dequeue();
                }
                try
                {
                    string exe = FfmpegPath != null ? FfmpegPath() : null;
                    if (exe == null || !File.Exists(item.Key)) continue;
                    string tp = ThumbPath(item.Key);
                    if (!File.Exists(tp))
                    {
                        Directory.CreateDirectory(CacheDir);
                        foreach (string ss in new[] { "1", "0" })
                        {
                            string args = "-hide_banner -loglevel error -y -ss " + ss + " -i " + Ffmpeg.Q(item.Key) +
                                          " -frames:v 1 -vf scale=320:-2 -q:v 5 " + Ffmpeg.Q(tp);
                            var p = Ffmpeg.Launch(exe, args, false, null);
                            if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } }
                            if (File.Exists(tp)) break;
                        }
                    }
                    if (File.Exists(tp)) item.Value(item.Key, tp);
                }
                catch { }
            }
        }
    }
}
