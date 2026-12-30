using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ReplayClip")]
[assembly: AssemblyDescription("Replay-Buffer mit Grafikkarten-Encoder und getrennten Tonspuren")]
[assembly: AssemblyProduct("ReplayClip")]
[assembly: AssemblyVersion("27.1.1.0")]
[assembly: AssemblyFileVersion("27.1.1.0")]
[assembly: ComVisible(false)]

namespace ReplayClip
{
    static class Program
    {
        /// <summary>Anzeige-Version im Schema Jahr.Monat.Nummer, z.B. "27.1.1".</summary>
        public static string Version
        {
            get
            {
                return FormatVersion(typeof(Program).Assembly.GetName().Version) + (Channel.Length > 0 ? " " + Channel : "");
            }
        }

        /// <summary>Kanal-Zusatz in der Anzeige (z.B. "Beta"), leer = stabile Version.</summary>
        public const string Channel = "";

        public static string FormatVersion(Version v)
        {
            return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
        }

        /// <summary>Gerade per Update neu gestartet?</summary>
        public static bool JustUpdated;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            bool restart = Array.IndexOf(args, "--restart") >= 0;
            bool replace = Array.IndexOf(args, "--replace") >= 0;
            JustUpdated = Array.IndexOf(args, "--updated") >= 0;
            if (JustUpdated) restart = true;
            using (var mutex = new Mutex(true, "ReplayClip_SingleInstance_v1", out created))
            {
                if (!created && !restart)
                {
                    // Start per Skript (--replace) oder eine andere Version läuft schon:
                    // alte Instanz(en) samt FFmpeg beenden und selbst übernehmen.
                    try
                    {
                        var others = Instances.Others();
                        if (others.Count > 0 && (replace || Instances.AnyFromOtherPath(others)))
                        {
                            Instances.KillAll(others);
                            try { created = mutex.WaitOne(5000); }
                            catch (AbandonedMutexException) { created = true; }
                        }
                    }
                    catch { }
                }
                if (!created && restart)
                {
                    // Neustart (Update, Schriftwechsel): warten, bis die alte Instanz beendet ist.
                    // Braucht sie zu lange (z.B. hängender Grafik-/Audiotreiber beim Beenden), wird sie beendet –
                    // vorher gab die neue Version nach 10 s einfach auf und es lief gar nichts mehr.
                    try { created = mutex.WaitOne(12000); }
                    catch (AbandonedMutexException) { created = true; }
                    if (!created)
                    {
                        try
                        {
                            var others = Instances.Others();
                            Log.Warn("Neustart: alte Instanz beendet sich nicht (" + others.Count + " Prozess(e)) – wird beendet.");
                            Instances.KillAll(others);
                            try { created = mutex.WaitOne(8000); }
                            catch (AbandonedMutexException) { created = true; }
                        }
                        catch (Exception ex) { Log.Error("Neustart: alte Instanz ließ sich nicht beenden", ex); }
                    }
                }
                if (!created)
                {
                    Log.Info("Zweiter Start (" + string.Join(" ", args) + ") – vorhandenes Fenster wird geöffnet.");
                    Log.Flush();
                    // Läuft schon -> vorhandenes Fenster nach vorne holen
                    Native.PostMessage(Native.HWND_BROADCAST, MainForm.WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                try { Native.SetProcessDPIAware(); } catch { }
                try { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Theme.Dpi = g.DpiX / 96f; } catch { }
                var cfg = Settings.Load();
                Theme.Configure(cfg);
                Theme.InitFonts(cfg.FontChoice);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Log.Info("===== ReplayClip " + Version + " gestartet (" + string.Join(" ", args) + ") – " + WindowsName() + ", RAM " + (Settings.TotalRam() >> 30) + " GB =====");
                Application.ThreadException += (s, e) => ShowError(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);

                bool minimized = false;
                foreach (var a in args) if (a == "--minimized" || a == "/minimized") minimized = true;
                if (replace) minimized = false; // per Skript gestartet -> Fenster direkt öffnen
                Application.Run(new MainForm(minimized));
                GC.KeepAlive(mutex);
            }
        }

        /// <summary>Echte Windows-Version (Environment.OSVersion meldet ohne Manifest immer 6.2 = Windows 8).</summary>
        static string WindowsName()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string build = k.GetValue("CurrentBuildNumber") as string ?? "";
                    string disp = k.GetValue("DisplayVersion") as string ?? "";
                    int b; int.TryParse(build, out b);
                    return (b >= 22000 ? "Windows 11" : "Windows 10") + (disp.Length > 0 ? " " + disp : "") + " (Build " + build + ")";
                }
            }
            catch { return "Windows " + Environment.OSVersion.Version; }
        }

        static void ShowError(Exception ex)
        {
            Log.Error("Unerwarteter Fehler", ex);
            Log.Flush();
            try
            {
                MessageBox.Show("Unerwarteter Fehler:\n\n" + (ex == null ? "unbekannt" : ex.ToString()), "ReplayClip", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }
}
