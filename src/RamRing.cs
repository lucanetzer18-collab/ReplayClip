using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ReplayClip
{
    /// <summary>
    /// Replay-Puffer im Arbeitsspeicher (schont die SSD): liest den MPEG-TS-Strom von FFmpeg (stdout) und legt ihn in
    /// Stücken ab, die jeweils an einem Video-Keyframe beginnen (PAT/PMT direkt davor, so ist jedes Stück für sich
    /// abspielbar). Speicher kommt aus 1-MB-Blöcken, die wiederverwendet werden – kein Speicher-Wachstum über die Zeit.
    /// </summary>
    public sealed class RamRing
    {
        const int Block = 1 << 20;
        const int Ts = 188;
        const int VideoPid = 256;   // -mpegts_start_pid 256, Video ist der erste Strom

        sealed class Chunk
        {
            public readonly List<byte[]> Blocks = new List<byte[]>();
            public int Fill;              // belegte Bytes im letzten Block
            public long Length;
            public int Index;
            public DateTime Start;
        }

        readonly object sync = new object();
        readonly List<Chunk> chunks = new List<Chunk>();
        readonly Stack<byte[]> pool = new Stack<byte[]>();
        int nextIndex;
        int holds;
        long total;
        public volatile int MinChunk;

        /// <summary>Insgesamt empfangene Bytes (für den Wächter).</summary>
        public long TotalIn { get { return Interlocked.Read(ref total); } }
        /// <summary>Belegter Speicher.</summary>
        public long Bytes { get { lock (sync) { long b = 0; foreach (var c in chunks) b += c.Blocks.Count; return b * Block; } } }

        /// <summary>Strom lesen, bis FFmpeg endet. keepSeconds() = wie viele Sekunden behalten werden (nach Uhrzeit,
        /// nicht nach Stückzahl – liefert der Encoder weniger Bilder, werden die Stücke länger, die Zeit stimmt trotzdem).</summary>
        public void ReadFrom(Stream src, Func<double> keepSeconds)
        {
            var buf = new byte[Ts * 512];
            int have = 0;
            var pending = new List<byte[]>();   // PAT/PMT/SDT seit dem letzten PAT – kommen vor einen Keyframe
            try
            {
                while (true)
                {
                    int r = src.Read(buf, have, buf.Length - have);
                    if (r <= 0) break;
                    have += r;
                    Interlocked.Add(ref total, r);
                    int pos = 0;
                    while (have - pos >= Ts)
                    {
                        if (buf[pos] != 0x47) { pos++; continue; }   // Synchronisation suchen
                        int pid = ((buf[pos + 1] & 0x1F) << 8) | buf[pos + 2];
                        bool start = (buf[pos + 1] & 0x40) != 0;
                        int afc = (buf[pos + 3] >> 4) & 3;
                        bool rai = (afc & 2) != 0 && buf[pos + 4] > 0 && (buf[pos + 5] & 0x40) != 0;
                        if (pid < VideoPid || pid >= 0x1000)
                        {
                            // Tabellen (PAT, SDT, PMT): sammeln, bis klar ist, ob ein Keyframe folgt
                            if (pid == 0) FlushPending(pending);
                            var p = new byte[Ts];
                            Buffer.BlockCopy(buf, pos, p, 0, Ts);
                            pending.Add(p);
                        }
                        else
                        {
                            if (pid == VideoPid && start && rai) NewChunk(keepSeconds());
                            FlushPending(pending);
                            Append(buf, pos, Ts);
                        }
                        pos += Ts;
                    }
                    if (pos < have) Buffer.BlockCopy(buf, pos, buf, 0, have - pos);
                    have -= pos;
                }
            }
            catch (Exception ex) { Log.Warn("RAM-Puffer: Lesen beendet: " + ex.Message); }
        }

        void FlushPending(List<byte[]> pending)
        {
            foreach (var p in pending) Append(p, 0, Ts);
            pending.Clear();
        }

        void NewChunk(double keepSeconds)
        {
            lock (sync)
            {
                var now = DateTime.UtcNow;
                chunks.Add(new Chunk { Index = nextIndex++, Start = now });
                if (holds > 0) return;   // Clip wird gerade gespeichert – nichts wegwerfen
                // ältestes Stück weg, sobald das nächste schon vor der Puffergrenze beginnt (dann reicht der Rest)
                var limit = now.AddSeconds(-(keepSeconds + 3));
                while (chunks.Count > 1 && (chunks[1].Start <= limit || chunks[0].Index < MinChunk))
                {
                    foreach (var b in chunks[0].Blocks) if (pool.Count < 16) pool.Push(b);
                    chunks.RemoveAt(0);
                }
            }
        }

        void Append(byte[] src, int off, int len)
        {
            lock (sync)
            {
                if (chunks.Count == 0) return;   // vor dem ersten Keyframe: nicht abspielbar, verwerfen
                var c = chunks[chunks.Count - 1];
                while (len > 0)
                {
                    if (c.Blocks.Count == 0 || c.Fill == Block)
                    {
                        c.Blocks.Add(pool.Count > 0 ? pool.Pop() : new byte[Block]);
                        c.Fill = 0;
                    }
                    var b = c.Blocks[c.Blocks.Count - 1];
                    int n = Math.Min(len, Block - c.Fill);
                    Buffer.BlockCopy(src, off, b, c.Fill, n);
                    c.Fill += n; c.Length += n; off += n; len -= n;
                }
            }
        }

        /// <summary>
        /// Die letzten 'maxSeconds' (inkl. des laufenden Stücks) als (Block, Länge)-Liste. Ein Clip wird nie länger als
        /// die eingestellte Pufferlänge (+ höchstens ~1 s, weil Stücke an Keyframes beginnen müssen).
        /// Hält den Puffer fest, bis Release() – auch wenn nichts zurückkommt.
        /// </summary>
        public List<KeyValuePair<byte[], int>> Snapshot(double maxSeconds, out int lastIndex, out double seconds)
        {
            var list = new List<KeyValuePair<byte[], int>>();
            lastIndex = -1; seconds = 0;
            lock (sync)
            {
                holds++;
                var earliest = DateTime.UtcNow.AddSeconds(-(maxSeconds + 1));
                int from = chunks.Count - 1;
                while (from > 0 && chunks[from - 1].Start >= earliest) from--;
                DateTime first = DateTime.MinValue;
                for (int i = from; i < chunks.Count; i++)
                {
                    var c = chunks[i];
                    if (c.Index < MinChunk || c.Length == 0) continue;
                    if (first == DateTime.MinValue) first = c.Start;
                    for (int k = 0; k < c.Blocks.Count; k++)
                        list.Add(new KeyValuePair<byte[], int>(c.Blocks[k], k == c.Blocks.Count - 1 ? c.Fill : Block));
                    lastIndex = c.Index;
                }
                if (first != DateTime.MinValue) seconds = (DateTime.UtcNow - first).TotalSeconds;
            }
            return list;
        }

        public void Release() { lock (sync) holds = Math.Max(0, holds - 1); }
    }
}
