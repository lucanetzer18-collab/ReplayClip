using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace ReplayClip
{
    /// <summary>Kurze Sounds für "Clip gespeichert" / Fehler – eingebaute Aufnahmen (src/sounds, CC0) oder eigene Datei.</summary>
    public static class SoundFx
    {
        public static readonly KeyValuePair<string, string>[] Choices =
        {
            new KeyValuePair<string, string>("off", "Aus"),
            new KeyValuePair<string, string>("marimba", "Marimba – drei Töne"),
            new KeyValuePair<string, string>("akkord", "Marimba – Akkord"),
            new KeyValuePair<string, string>("lauf", "Marimba – schneller Lauf"),
            new KeyValuePair<string, string>("kalimba", "Kalimba – funkelnd"),
            new KeyValuePair<string, string>("zweiklang", "Kalimba – zwei Töne"),
            new KeyValuePair<string, string>("klar", "Klar – drei Töne"),
            new KeyValuePair<string, string>("glocken", "Glocken – zwei Töne"),
            new KeyValuePair<string, string>("glocke", "Kleine Glocke"),
            new KeyValuePair<string, string>("saite", "Gezupfte Saite"),
            new KeyValuePair<string, string>("nachricht", "Nachricht"),
            new KeyValuePair<string, string>("schimmer", "Schimmer"),
            new KeyValuePair<string, string>("spiegelreflex", "Kamera – Spiegelreflex"),
            new KeyValuePair<string, string>("kamera", "Kamera – kompakt"),
            new KeyValuePair<string, string>("einrasten", "Einrasten"),
            new KeyValuePair<string, string>("schalter", "Schwerer Schalter"),
            new KeyValuePair<string, string>("schnipsen", "Fingerschnipsen"),
            new KeyValuePair<string, string>("pop", "Pop"),
            new KeyValuePair<string, string>("luftzug", "Luftzug"),
            new KeyValuePair<string, string>("blip", "Digital – Blip"),
            new KeyValuePair<string, string>("hochfahren", "Digital – Hochfahren"),
            new KeyValuePair<string, string>("herunterfahren", "Digital – Herunterfahren"),
            new KeyValuePair<string, string>("file", "Eigene Datei …"),
        };

        /// <summary>Sound-Ids bis 27.1.2 (künstlich erzeugte Töne) auf die neuen Aufnahmen umsetzen.</summary>
        public static string Migrate(string id)
        {
            switch (id)
            {
                case "pling": case "success": case "windows": return "marimba";
                case "double": return "zweiklang";
                case "chime": return "klar";
                case "camera": return "spiegelreflex";
                case "shutter": return "kamera";
                case "coin": return "glocken";
                case "bell": return "glocke";
                case "sparkle": return "kalimba";
                case "levelup": return "lauf";
                case "drop": return "nachricht";
                case "whoosh": return "luftzug";
                case "laser": return "blip";
                case "press": return "einrasten";
                default: return id;   // off, file, pop, blip und alle neuen
            }
        }

        static readonly Dictionary<string, byte[]> cache = new Dictionary<string, byte[]>();
        static SoundPlayer player;
        static SoundPlayer uiPlayer;
        static DateTime lastMain = DateTime.MinValue;
        /// <summary>Liefert die aktuellen Einstellungen (für Oberflächen-Sounds aus beliebigen Controls).</summary>
        public static Func<Settings> UiSettings;

        /// <summary>
        /// Dezente Oberflächen-Sounds (Navigation, Umschalter, Knöpfe …). Unterbricht nie einen „echten“ Sound
        /// (Clip gespeichert usw.), der gerade erst gespielt wurde.
        /// </summary>
        public static void Ui(string kind)
        {
            try
            {
                var f = UiSettings;
                var s = f == null ? null : f();
                if (s == null || !s.UiSounds || s.UiSoundVolume <= 0) return;
                if ((DateTime.UtcNow - lastMain).TotalSeconds < 1.6) return;
                string key = "ui_" + kind + "|" + s.UiSoundVolume;
                byte[] wav;
                if (!cache.TryGetValue(key, out wav))
                {
                    wav = Builtin("ui_" + kind, s.UiSoundVolume / 100f);
                    if (wav == null) return;
                    cache[key] = wav;
                }
                if (uiPlayer != null) { try { uiPlayer.Dispose(); } catch { } }
                uiPlayer = new SoundPlayer(new MemoryStream(wav));
                uiPlayer.Play();
            }
            catch { }
        }

        public static void PlaySaved(Settings s) { Play(s.SaveSound, s.SaveSoundFile, s.SoundVolume, s); }

        public static void PlayError(Settings s)
        {
            if (!s.ErrorSound) return;
            Play("fehler", null, s.SoundVolume, s);
        }

        public static void Play(string id, string file, int volume, Settings s)
        {
            try
            {
                if (id == null || id == "off" || volume <= 0) return;
                byte[] wav;
                if (id == "file")
                {
                    wav = LoadFile(file, volume, s);
                    if (wav == null) { SystemSounds.Asterisk.Play(); return; }
                }
                else
                {
                    string key = id + "|" + volume;
                    if (!cache.TryGetValue(key, out wav))
                    {
                        wav = Builtin(id, volume / 100f);
                        if (wav == null) return;
                        cache[key] = wav;
                    }
                }
                lastMain = DateTime.UtcNow;
                if (player != null) { try { player.Stop(); player.Dispose(); } catch { } }
                player = new SoundPlayer(new MemoryStream(wav));
                player.Play();
            }
            catch { }
        }

        // ---------------- eigene Datei (beliebiges Format über FFmpeg) ----------------

        static byte[] LoadFile(string file, int volume, Settings s)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            var fi = new FileInfo(file);
            string key = "f|" + file + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|" + volume;
            byte[] cached;
            if (cache.TryGetValue(key, out cached)) return cached;
            string ff = Ffmpeg.Find(s);
            byte[] result = null;
            if (ff != null)
            {
                string tmp = Path.Combine(Path.GetTempPath(), "replayclip_sound_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
                try
                {
                    string args = "-hide_banner -loglevel error -nostdin -y -i " + Ffmpeg.Q(file) + " -t 6 -vn -af \"volume=" +
                                  (volume / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "\" -ac 2 -ar 44100 -c:a pcm_s16le " + Ffmpeg.Q(tmp);
                    var p = Ffmpeg.Launch(ff, args, false, null);
                    p.WaitForExit(15000);
                    if (File.Exists(tmp) && new FileInfo(tmp).Length > 100) result = File.ReadAllBytes(tmp);
                }
                catch { }
                finally { try { File.Delete(tmp); } catch { } }
            }
            else if (file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) result = File.ReadAllBytes(file);
            if (result != null) cache[key] = result;
            return result;
        }

        // ---------------- eingebaute Sounds ----------------

        /// <summary>WAV (16 Bit) aus den Ressourcen laden und auf die Lautstärke bringen. null = gibt es nicht.</summary>
        static byte[] Builtin(string id, float vol)
        {
            byte[] w;
            using (var st = typeof(SoundFx).Assembly.GetManifestResourceStream("snd_" + id + ".wav"))
            {
                if (st == null) return null;
                using (var ms = new MemoryStream()) { st.CopyTo(ms); w = ms.ToArray(); }
            }
            // "data"-Abschnitt suchen und jeden Abtastwert skalieren
            int p = 12;
            while (p + 8 <= w.Length)
            {
                int len = BitConverter.ToInt32(w, p + 4);
                if (w[p] == 'd' && w[p + 1] == 'a' && w[p + 2] == 't' && w[p + 3] == 'a')
                {
                    int end = Math.Min(w.Length, p + 8 + len) - 1;
                    for (int i = p + 8; i < end; i += 2)
                    {
                        int v = (int)Math.Round((short)(w[i] | w[i + 1] << 8) * vol);
                        w[i] = (byte)v; w[i + 1] = (byte)(v >> 8);
                    }
                    break;
                }
                p += 8 + len + (len & 1);
            }
            return w;
        }
    }
}
