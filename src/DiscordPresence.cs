using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace ReplayClip
{
    /// <summary>
    /// Discord-Status („Rich Presence“) über Discords lokale Schnittstelle (Named Pipe discord-ipc-N) – ohne fremde
    /// Bibliothek. Zeigt z.B. „Clipt Minecraft · mit ReplayClip“. Läuft komplett im Hintergrund-Thread; ist Discord
    /// zu, wird alle 20 s still neu versucht. Braucht eine Discord-Application-ID (Name der App = Titel im Status).
    /// </summary>
    public static class DiscordPresence
    {
        public const string LogoUrl = "https://raw.githubusercontent.com/lucanetzer18-collab/ReplayClip/main/docs/discord-logo.png";
        public const string RepoUrl = "https://github.com/lucanetzer18-collab/ReplayClip";

        static readonly object l = new object();
        static string wantId = "", wantJson;   // gewünschter Zustand (null = Status löschen)
        static bool wantOn;
        static Thread worker;
        static readonly AutoResetEvent wake = new AutoResetEvent(false);

        /// <summary>Gewünschten Status setzen (wird nur bei Änderung gesendet). details/state = Zeilen im Status.</summary>
        public static void Set(bool on, string clientId, string details, string state, DateTime startUtc)
        {
            string json = null;
            if (on && !string.IsNullOrEmpty(details))
            {
                long start = (long)(startUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                json = "{\"details\":" + Q(details) + ",\"state\":" + Q(state) + (start > 0 ? ",\"timestamps\":{\"start\":" + start + "}" : "") +
                       ",\"assets\":{\"large_image\":" + Q(LogoUrl) + ",\"large_text\":\"ReplayClip " + Program.Version + "\"}" +
                       ",\"buttons\":[{\"label\":\"ReplayClip holen\",\"url\":" + Q(RepoUrl) + "}]}";
            }
            string id = (clientId ?? "").Trim();
            on = on && id.Length > 0;
            lock (l)
            {
                bool changed = on != wantOn || id != wantId || json != wantJson;
                wantOn = on; wantId = id; wantJson = json;
                if (!changed) return;
                if (worker == null && wantOn)
                {
                    worker = new Thread(Loop) { IsBackground = true, Name = "Discord-Status", Priority = ThreadPriority.BelowNormal };
                    worker.Start();
                }
            }
            wake.Set();
        }

        static string Q(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static void Loop()
        {
            NamedPipeClientStream pipe = null;
            string connectedId = null, sent = "\u0001";
            DateTime nextTry = DateTime.MinValue;
            int nonce = 0;
            while (true)
            {
                wake.WaitOne(5000);
                bool on; string id, json;
                lock (l) { on = wantOn; id = wantId; json = wantJson; }
                try
                {
                    if (!on || id != connectedId)
                    {
                        if (pipe != null)
                        {
                            try { if (on == false && sent != null) Send(pipe, 1, Activity(null, ++nonce)); } catch { }
                            Close(ref pipe); connectedId = null; sent = "\u0001";
                        }
                        if (!on) continue;
                    }
                    if (pipe == null)
                    {
                        if (DateTime.UtcNow < nextTry) continue;
                        nextTry = DateTime.UtcNow.AddSeconds(20);
                        pipe = Connect(id);
                        if (pipe == null) continue;
                        connectedId = id; sent = "\u0001";
                        Log.Info("Discord-Status verbunden.");
                    }
                    if (json != sent)
                    {
                        Send(pipe, 1, Activity(json, ++nonce));
                        sent = json;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("Discord-Status: " + ex.Message);
                    Close(ref pipe); connectedId = null; sent = "\u0001";
                }
            }
        }

        static readonly int Pid = Native.SelfPid;
        

        static string Activity(string act, int nonce)
        {
            return "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + Pid +
                   (act != null ? ",\"activity\":" + act : "") + "},\"nonce\":\"" + nonce + "\"}";
        }

        static NamedPipeClientStream Connect(string clientId)
        {
            for (int i = 0; i < 10; i++)
            {
                NamedPipeClientStream p = null;
                try
                {
                    p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                    p.Connect(150);
                    Send(p, 0, "{\"v\":1,\"client_id\":" + Q(clientId) + "}");
                    string first = Read(p, 3000);   // READY oder Fehler
                    if (first == null || first.IndexOf("\"READY\"", StringComparison.Ordinal) < 0)
                    {
                        if (first != null) Log.Warn("Discord-Status: Anmeldung abgelehnt – stimmt die Application-ID? " + (first.Length > 200 ? first.Substring(0, 200) : first));
                        p.Dispose(); return null;
                    }
                    StartReader(p);
                    return p;
                }
                catch { if (p != null) try { p.Dispose(); } catch { } }
            }
            return null;
        }

        /// <summary>Antworten von Discord laufend lesen (sonst läuft der Puffer voll).</summary>
        static void StartReader(NamedPipeClientStream p)
        {
            var t = new Thread(() =>
            {
                try { while (p.IsConnected && Read(p, Timeout.Infinite) != null) { } } catch { }
            }) { IsBackground = true, Name = "Discord-Status-Lesen" };
            t.Start();
        }

        static void Send(Stream s, int op, string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var buf = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(buf, 0);
            BitConverter.GetBytes(body.Length).CopyTo(buf, 4);
            body.CopyTo(buf, 8);
            s.Write(buf, 0, buf.Length);
            s.Flush();
        }

        static string Read(Stream s, int timeoutMs)
        {
            var head = ReadExact(s, 8, timeoutMs);
            if (head == null) return null;
            int len = BitConverter.ToInt32(head, 4);
            if (len < 0 || len > 1 << 20) return null;
            var body = ReadExact(s, len, timeoutMs);
            return body == null ? null : Encoding.UTF8.GetString(body);
        }

        static byte[] ReadExact(Stream s, int n, int timeoutMs)
        {
            var b = new byte[n]; int got = 0;
            while (got < n)
            {
                var ar = s.BeginRead(b, got, n - got, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return null;
                int r = s.EndRead(ar);
                if (r <= 0) return null;
                got += r;
            }
            return b;
        }

        static void Close(ref NamedPipeClientStream p)
        {
            if (p == null) return;
            try { p.Dispose(); } catch { }
            p = null;
        }
    }
}
