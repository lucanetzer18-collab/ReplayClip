using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ReplayClip
{
    /// <summary>Zusatzinfos zu einem Clip (Tags, Favorit, Dauer, Herkunft).</summary>
    public sealed class ClipMeta
    {
        public string Path;
        public bool Favorite;
        public readonly List<string> Tags = new List<string>();
        public double Duration;            // 0 = unbekannt
        public string CutFrom = "";        // Original, aus dem dieser Schnitt stammt
        public string App = "";            // Spiel/App beim Speichern

        public bool HasTag(string t)
        {
            foreach (var x in Tags) if (string.Equals(x, t, StringComparison.CurrentCultureIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>Ein Eintrag in der Bibliotheksansicht.</summary>
    public sealed class ClipItem
    {
        public string Path;
        public string Name;
        public long Size;
        public DateTime Date;
        public string Game;
        public ClipMeta Meta;
        /// <summary>Platzhalter für einen Schnitt, der gerade im Hintergrund gerendert wird.</summary>
        public bool Placeholder;
        /// <summary>Vorschaubild von einer anderen Datei nehmen (Platzhalter zeigt das Original).</summary>
        public string ThumbFrom;
        public bool IsCut { get { return Meta.CutFrom.Length > 0; } }
    }

    /// <summary>
    /// Speichert Metadaten aller Clips (Tags, Favoriten, Schnitt-Herkunft, Spiel) doppelt:
    /// 1) %LOCALAPPDATA%\ReplayClip\bibliothek.txt (+ .bak + tägliche Sicherungen unter Sicherungen\)
    /// 2) versteckt direkt im jeweiligen Bibliotheks-Ordner (.replayclip-bibliothek.txt, relative Pfade) –
    ///    so bleiben die Infos bei den Videos, auch nach Neuinstallation, anderem PC oder geändertem Laufwerksbuchstaben.
    /// Laden ist robust: mehrere Versuche, Rückfall auf Sicherung/Seitendatei. Solange nicht sicher geladen wurde,
    /// wird NIE gespeichert – so kann eine leere Liste nichts mehr überschreiben.
    /// </summary>
    public static class Library
    {
        static readonly Dictionary<string, ClipMeta> map = new Dictionary<string, ClipMeta>(StringComparer.OrdinalIgnoreCase);
        static readonly object l = new object();
        static bool loaded;
        static DateTime nextLoadTry = DateTime.MinValue;
        static int loadedCount;
        static bool firstLoad = true;
        static Timer saveTimer;
        static readonly Dictionary<string, string> lastWritten = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> created = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        const string Header = "#ReplayClip-Bibliothek v2";
        public const string SideName = ".replayclip-bibliothek.txt";

        /// <summary>Liefert die Bibliotheks-Ordner (Clips, Aufnahmen, Screenshots, weitere Ordner).</summary>
        public static Func<List<string>> RootsProvider;

        static string FilePath { get { return System.IO.Path.Combine(Settings.AppDataDir, "bibliothek.txt"); } }
        static string BackupDir { get { return System.IO.Path.Combine(Settings.AppDataDir, "Sicherungen"); } }

        static List<string> Roots()
        {
            var r = new List<string>();
            try
            {
                var p = RootsProvider;
                if (p != null)
                    foreach (var x in p())
                    {
                        if (string.IsNullOrEmpty(x)) continue;
                        string t = x.TrimEnd('\\', '/');
                        if (t.Length > 0 && !r.Exists(y => string.Equals(y, t, StringComparison.OrdinalIgnoreCase))) r.Add(t);
                    }
            }
            catch { }
            return r;
        }

        static Mutex fileMutex;
        static bool LockFiles()
        {
            try
            {
                if (fileMutex == null) fileMutex = new Mutex(false, "Local\\ReplayClip_Bibliothek");
                return fileMutex.WaitOne(4000);
            }
            catch (AbandonedMutexException) { return true; }
            catch { return false; }
        }
        static void UnlockFiles(bool had) { if (had) try { fileMutex.ReleaseMutex(); } catch { } }

        static bool HasContent(ClipMeta m) { return m.Favorite || m.Tags.Count > 0 || m.Duration > 0 || m.CutFrom.Length > 0 || m.App.Length > 0; }

        static void EnsureLoaded()
        {
            if (loaded || DateTime.UtcNow < nextLoadTry) return;
            if (LoadAll()) loaded = true;
            else nextLoadTry = DateTime.UtcNow.AddSeconds(3);
            firstLoad = false;
        }

        /// <summary>Datei lesen. 1 = ok, 0 = fehlt, -1 = nicht lesbar (gesperrt), -2 = kaputt.</summary>
        static int ReadFile(string file, string root, out List<ClipMeta> list, out DateTime stamp)
        {
            list = new List<ClipMeta>();
            stamp = DateTime.MinValue;
            if (!File.Exists(file)) return 0;
            string text = null;
            int tries = firstLoad ? 12 : 1;   // später nicht mehr lange warten (UI-Thread)
            for (int i = 0; i < tries && text == null; i++)
            {
                try
                {
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                        text = sr.ReadToEnd();
                    stamp = File.GetLastWriteTimeUtc(file);
                }
                catch (FileNotFoundException) { return 0; }
                catch (Exception) { Thread.Sleep(150); }
            }
            if (text == null) return -1;
            int lines = 0;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                lines++;
                var p = line.Split('\t');
                if (p.Length < 6 || p[0].Length == 0) continue;
                var m = new ClipMeta { Path = Abs(root, p[0]), Favorite = p[1] == "1" };
                foreach (var t in p[2].Split('|')) if (t.Length > 0) m.Tags.Add(t);
                double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out m.Duration);
                m.CutFrom = p[4].Length > 0 ? Abs(root, p[4]) : "";
                m.App = p[5];
                list.Add(m);
            }
            return lines > 0 && list.Count == 0 ? -2 : 1;
        }

        static string Abs(string root, string p)
        {
            if (root == null || p.Length == 0) return p;
            if (p.StartsWith("\\\\") || (p.Length > 1 && p[1] == ':') || p.StartsWith("/")) return p;
            return System.IO.Path.Combine(root, p);
        }

        static string Rel(string root, string p)
        {
            if (p.Length > root.Length + 1 && p.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (p[root.Length] == '\\' || p[root.Length] == '/'))
                return p.Substring(root.Length + 1);
            return p;
        }

        static bool LoadAll()
        {
            var sources = new List<KeyValuePair<DateTime, List<ClipMeta>>>();
            bool had = LockFiles();
            try
            {
                List<ClipMeta> list; DateTime t;
                int r = ReadFile(FilePath, null, out list, out t);
                if (r == -1)
                {
                    Log.Warn("Bibliothek: bibliothek.txt ist gesperrt/nicht lesbar – neuer Versuch gleich, bis dahin wird nichts gespeichert.");
                    return false;
                }
                if (r == 1 && list.Count > 0) sources.Add(new KeyValuePair<DateTime, List<ClipMeta>>(t, list));
                else
                {
                    // Hauptdatei fehlt/leer/kaputt -> Sicherungen probieren
                    foreach (var alt in new[] { FilePath + ".bak", FilePath + ".tmp" })
                    {
                        List<ClipMeta> l2; DateTime t2;
                        if (ReadFile(alt, null, out l2, out t2) == 1 && l2.Count > 0)
                        {
                            sources.Add(new KeyValuePair<DateTime, List<ClipMeta>>(t2, l2));
                            Log.Warn("Bibliothek: Hauptdatei " + (r == 0 ? "fehlt" : "leer/beschädigt") + " – " + l2.Count + " Einträge aus " + System.IO.Path.GetFileName(alt) + " wiederhergestellt.");
                            break;
                        }
                    }
                }
                foreach (var root in Roots())
                {
                    List<ClipMeta> l3; DateTime t3;
                    string side = System.IO.Path.Combine(root, SideName);
                    int r3 = ReadFile(side, root, out l3, out t3);
                    if (r3 != 1 || l3.Count == 0)
                    {
                        if (ReadFile(side + ".bak", root, out l3, out t3) != 1) continue;
                    }
                    sources.Add(new KeyValuePair<DateTime, List<ClipMeta>>(t3, l3));
                }
            }
            finally { UnlockFiles(had); }

            // Zusammenführen: je Clip gewinnt die neueste Quelle; Einträge, die nur in einer Quelle stehen, kommen dazu
            sources.Sort((a, b) => a.Key.CompareTo(b.Key));
            var merged = new Dictionary<string, ClipMeta>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sources) foreach (var m in s.Value) merged[m.Path] = m;
            int n = 0;
            foreach (var m in merged.Values)
            {
                ClipMeta cur;
                if (map.TryGetValue(m.Path, out cur))
                {
                    if (HasContent(cur)) continue;   // in dieser Sitzung schon geändert -> behalten
                    cur.Favorite = m.Favorite; cur.Tags.Clear(); cur.Tags.AddRange(m.Tags);
                    cur.Duration = m.Duration; cur.CutFrom = m.CutFrom; cur.App = m.App;
                }
                else map[m.Path] = m;
                n++;
            }
            loadedCount = merged.Count;
            Log.Info("Bibliothek geladen: " + n + " Einträge aus " + sources.Count + " Quelle(n).");
            return true;
        }

        public static ClipMeta Get(string path)
        {
            lock (l)
            {
                EnsureLoaded();
                ClipMeta m;
                if (!map.TryGetValue(path, out m))
                {
                    m = new ClipMeta { Path = path };
                    map[path] = m;
                    created[path] = DateTime.UtcNow;
                }
                return m;
            }
        }

        public static ClipMeta Find(string path)
        {
            lock (l)
            {
                EnsureLoaded();
                ClipMeta m;
                return map.TryGetValue(path, out m) ? m : null;
            }
        }

        public static void Rename(string oldPath, string newPath)
        {
            lock (l)
            {
                EnsureLoaded();
                ClipMeta m;
                if (map.TryGetValue(oldPath, out m))
                {
                    map.Remove(oldPath);
                    m.Path = newPath;
                    map[newPath] = m;
                    created[newPath] = DateTime.UtcNow;
                }
                foreach (var x in map.Values)
                    if (string.Equals(x.CutFrom, oldPath, StringComparison.OrdinalIgnoreCase)) x.CutFrom = newPath;
            }
            SaveSoon();
        }

        /// <summary>Ganzen Ordner umbenannt/verschoben: alle Pfade darunter anpassen, Spielname (App) mitziehen.</summary>
        public static void RenameDir(string oldDir, string newDir, string oldApp, string newApp)
        {
            oldDir = oldDir.TrimEnd('\\', '/');
            newDir = newDir.TrimEnd('\\', '/');
            lock (l)
            {
                EnsureLoaded();
                var moved = new List<ClipMeta>();
                foreach (var m in map.Values)
                {
                    string np = Rel(oldDir, m.Path);
                    if (np != m.Path) moved.Add(m);
                    string nc = m.CutFrom.Length > 0 ? Rel(oldDir, m.CutFrom) : m.CutFrom;
                    if (nc != m.CutFrom) m.CutFrom = System.IO.Path.Combine(newDir, nc);
                    if (oldApp != null && string.Equals(m.App, oldApp, StringComparison.CurrentCultureIgnoreCase)) m.App = newApp;
                }
                foreach (var m in moved)
                {
                    map.Remove(m.Path);
                    m.Path = System.IO.Path.Combine(newDir, Rel(oldDir, m.Path));
                    map[m.Path] = m;
                    created[m.Path] = DateTime.UtcNow;
                }
                Log.Info("Bibliothek: Ordner umbenannt „" + oldDir + "“ → „" + newDir + "“ (" + moved.Count + " Einträge).");
            }
            SaveSoon();
        }

        /// <summary>Spielname aller Clips ändern (z.B. bei Ordnerstruktur „Ungeordnet“).</summary>
        public static void RenameApp(string oldApp, string newApp)
        {
            lock (l)
            {
                EnsureLoaded();
                foreach (var m in map.Values)
                    if (string.Equals(m.App, oldApp, StringComparison.CurrentCultureIgnoreCase)) m.App = newApp;
            }
            SaveSoon();
        }

        public static void Remove(string path)
        {
            lock (l) { EnsureLoaded(); map.Remove(path); }
            SaveSoon();
        }

        static string Clean(string s) { return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Replace("|", "/"); }

        public static void SaveSoon()
        {
            lock (l)
            {
                if (saveTimer == null) saveTimer = new Timer(_ => SaveNow(), null, 800, Timeout.Infinite);
                else saveTimer.Change(800, Timeout.Infinite);
            }
        }

        static void AppendLine(StringBuilder sb, ClipMeta m, string root)
        {
            var tags = new List<string>();
            foreach (var t in m.Tags) tags.Add(Clean(t));
            string p = root == null ? m.Path : Rel(root, m.Path);
            string c = root == null || m.CutFrom.Length == 0 ? m.CutFrom : Rel(root, m.CutFrom);
            sb.Append(Clean(p)).Append('\t').Append(m.Favorite ? "1" : "0").Append('\t')
              .Append(string.Join("|", tags.ToArray())).Append('\t')
              .Append(m.Duration.ToString("0.###", CultureInfo.InvariantCulture)).Append('\t')
              .Append(Clean(c)).Append('\t').Append(Clean(m.App)).Append('\n');
        }

        static readonly object saveLock = new object();

        public static void SaveNow()
        {
            lock (saveLock)
            {
                var keep = new List<ClipMeta>();
                lock (l)
                {
                    EnsureLoaded();
                    if (!loaded)
                    {
                        Log.Warn("Bibliothek: Speichern übersprungen – Datei konnte noch nicht sicher geladen werden.");
                        return;
                    }
                    foreach (var m in map.Values)
                    {
                        if (!HasContent(m)) continue;
                        if (!Exists(m)) continue;
                        var c = new ClipMeta { Path = m.Path, Favorite = m.Favorite, Duration = m.Duration, CutFrom = m.CutFrom, App = m.App };
                        c.Tags.AddRange(m.Tags);
                        keep.Add(c);
                    }
                }
                keep.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));

                var main = new StringBuilder(Header + "\n");
                foreach (var m in keep) AppendLine(main, m, null);

                // Seitendateien je Bibliotheks-Ordner
                var roots = Roots();
                roots.Sort((a, b) => b.Length.CompareTo(a.Length));   // tiefster Ordner zuerst
                var side = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in roots) side[r] = new StringBuilder(Header + "\n");
                foreach (var m in keep)
                    foreach (var r in roots)
                        if (m.Path.Length > r.Length + 1 && m.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase) && (m.Path[r.Length] == '\\' || m.Path[r.Length] == '/'))
                        { AppendLine(side[r], m, r); break; }

                bool had = LockFiles();
                try
                {
                    Directory.CreateDirectory(Settings.AppDataDir);
                    DailyBackup(keep.Count);
                    WriteIfChanged(FilePath, main.ToString(), false);
                    foreach (var kv in side)
                    {
                        try
                        {
                            if (!Directory.Exists(kv.Key)) continue;
                            string f = System.IO.Path.Combine(kv.Key, SideName);
                            if (kv.Value.Length <= Header.Length + 1 && !File.Exists(f)) continue;
                            WriteIfChanged(f, kv.Value.ToString(), true);
                        }
                        catch (Exception ex) { Log.Warn("Bibliothek: Seitendatei in „" + kv.Key + "“ nicht geschrieben: " + ex.Message); }
                    }
                }
                catch (Exception ex) { Log.Error("Bibliothek speichern fehlgeschlagen", ex); }
                finally { UnlockFiles(had); }
            }
        }

        /// <summary>Eintrag behalten? Fehlende Datei nur verwerfen, wenn ihr Ordner erreichbar ist (Laufwerk ab = behalten)
        /// und der Eintrag nicht gerade erst angelegt wurde (Schnitt wird noch gerendert).</summary>
        static bool Exists(ClipMeta m)
        {
            try
            {
                if (File.Exists(m.Path)) return true;
                string dir = System.IO.Path.GetDirectoryName(m.Path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return true;
                DateTime c;
                if (created.TryGetValue(m.Path, out c) && (DateTime.UtcNow - c).TotalMinutes < 30) return true;
                return false;
            }
            catch { return true; }
        }

        static void WriteIfChanged(string path, string content, bool hidden)
        {
            string last;
            if (lastWritten.TryGetValue(path, out last) && last == content && File.Exists(path)) return;
            string tmp = path + ".tmp";
            var bytes = new UTF8Encoding(false).GetBytes(content);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(path))
            {
                if (hidden) TryAttr(path, FileAttributes.Normal);
                if (hidden && File.Exists(path + ".bak")) TryAttr(path + ".bak", FileAttributes.Normal);
                try { File.Replace(tmp, path, path + ".bak", true); }
                catch
                {
                    File.Copy(path, path + ".bak", true);
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
            else File.Move(tmp, path);
            if (hidden) { TryAttr(path, FileAttributes.Hidden); if (File.Exists(path + ".bak")) TryAttr(path + ".bak", FileAttributes.Hidden); }
            lastWritten[path] = content;
        }

        static void TryAttr(string f, FileAttributes a) { try { File.SetAttributes(f, a); } catch { } }

        static string lastBackupDay;

        /// <summary>Einmal am Tag eine Kopie unter Sicherungen\ (14 Tage). Schrumpft die Liste stark, zusätzlich eine Sofort-Kopie.</summary>
        static void DailyBackup(int newCount)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string day = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool shrink = loadedCount >= 10 && newCount < loadedCount / 2;
                if (day == lastBackupDay && !shrink) return;
                Directory.CreateDirectory(BackupDir);
                string target = System.IO.Path.Combine(BackupDir, "bibliothek-" + day + ".txt");
                if (shrink)
                {
                    target = System.IO.Path.Combine(BackupDir, "bibliothek-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture) + "-vorher.txt");
                    Log.Warn("Bibliothek: Liste schrumpft von " + loadedCount + " auf " + newCount + " Einträge – Sicherung angelegt.");
                    loadedCount = newCount;
                }
                if (!File.Exists(target)) File.Copy(FilePath, target);
                lastBackupDay = day;
                var old = new List<string>(Directory.GetFiles(BackupDir, "bibliothek-*.txt"));
                old.Sort(StringComparer.Ordinal);
                for (int i = 0; i < old.Count - 20; i++) try { File.Delete(old[i]); } catch { }
            }
            catch (Exception ex) { Log.Warn("Bibliothek: Tages-Sicherung fehlgeschlagen: " + ex.Message); }
        }

        /// <summary>Ordner-Optionen für Aufnahmen und Screenshots.</summary>
        public static readonly string[] StructureNames = { "Ungeordnet (alles in einen Ordner)", "Spiel/App", "Spiel/App \\ Monat", "Monat \\ Spiel/App", "Datum (ein Ordner pro Tag)" };

        public static string FolderIn(string root, int structure, string safeApp, DateTime when)
        {
            string month = when.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            switch (structure)
            {
                case 1: return System.IO.Path.Combine(root, safeApp);
                case 2: return System.IO.Path.Combine(System.IO.Path.Combine(root, safeApp), month);
                case 3: return System.IO.Path.Combine(System.IO.Path.Combine(root, month), safeApp);
                case 4: return System.IO.Path.Combine(root, when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                default: return root;
            }
        }

        /// <summary>
        /// Speicherlimit: älteste Clips löschen, bis die Summe unter dem Limit liegt.
        /// Geschützt: Favoriten und getaggte Clips (wenn gewünscht) sowie der neueste Clip. Liefert (Anzahl, Bytes).
        /// </summary>
        public static KeyValuePair<int, long> EnforceLimit(string root, long limitBytes, bool protect)
        {
            var items = Scan(root);
            long total = 0;
            foreach (var it in items) total += it.Size;
            if (limitBytes <= 0 || total <= limitBytes) return new KeyValuePair<int, long>(0, 0);
            items.Sort((a, b) => a.Date.CompareTo(b.Date));
            int n = 0; long freed = 0;
            for (int i = 0; i < items.Count - 1 && total > limitBytes; i++)
            {
                var it = items[i];
                if (protect && (it.Meta.Favorite || it.Meta.Tags.Count > 0)) continue;
                try
                {
                    File.Delete(it.Path);
                    Remove(it.Path);
                    total -= it.Size; freed += it.Size; n++;
                }
                catch { }
            }
            return new KeyValuePair<int, long>(n, freed);
        }

        public static bool IsImage(string path)
        {
            string e = (System.IO.Path.GetExtension(path) ?? "").ToLowerInvariant();
            return e == ".png" || e == ".jpg" || e == ".jpeg";
        }

        public static List<ClipItem> Scan(string root) { return Scan(root, new[] { "*.mp4" }); }

        public static List<ClipItem> Scan(string root, string[] patterns)
        {
            var list = new List<ClipItem>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return list;
            foreach (var f in Files(root, patterns))
            {
                string name = System.IO.Path.GetFileName(f);
                if (name.StartsWith("~replayclip_edit_")) continue;
                FileInfo fi;
                try { fi = new FileInfo(f); } catch { continue; }
                var m = Get(f);
                var it = new ClipItem
                {
                    Path = f,
                    Name = System.IO.Path.GetFileNameWithoutExtension(f),
                    Size = fi.Length,
                    Date = fi.LastWriteTime,
                    Meta = m
                };
                it.Game = m.App.Length > 0 ? m.App : GameFromPath(root, f);
                list.Add(it);
            }
            return list;
        }

        /// <summary>
        /// Alle Dateien unter 'root' (rekursiv). Ein gesperrter Unterordner (z.B. „System Volume Information“ auf einem
        /// Laufwerk) wird übersprungen, statt dass die ganze Bibliothek leer bleibt. Verknüpfte Ordner werden nicht verfolgt.
        /// </summary>
        public static List<string> Files(string root, string[] patterns)
        {
            var result = new List<string>();
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try { foreach (var pat in patterns) result.AddRange(Directory.GetFiles(dir, pat)); } catch { }
                try
                {
                    foreach (var sub in Directory.GetDirectories(dir))
                    {
                        try
                        {
                            var a = File.GetAttributes(sub);
                            if ((a & FileAttributes.ReparsePoint) != 0 || ((a & FileAttributes.System) != 0 && (a & FileAttributes.Hidden) != 0)) continue;
                        }
                        catch { continue; }
                        stack.Push(sub);
                    }
                }
                catch { }
            }
            return result;
        }

        static readonly Regex Month = new Regex(@"^\d{4}-\d{2}$");

        public static string GameFromPath(string root, string file)
        {
            string rel = file.Substring(Math.Min(file.Length, root.TrimEnd('\\', '/').Length)).TrimStart('\\', '/');
            var parts = rel.Split('\\', '/');
            if (parts.Length <= 1) return "Sonstige";
            if (Month.IsMatch(parts[0])) return parts.Length > 2 ? parts[1] : "Sonstige";
            return parts[0];
        }

        /// <summary>Zielordner für einen neuen Clip je nach gewählter Ordnerstruktur.</summary>
        public static string FolderFor(Settings s, string safeApp, DateTime when)
        {
            string month = when.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            switch (s.FolderStructure)
            {
                case 1: return System.IO.Path.Combine(System.IO.Path.Combine(s.SaveDir, safeApp), month);
                case 2: return System.IO.Path.Combine(System.IO.Path.Combine(s.SaveDir, month), safeApp);
                default: return System.IO.Path.Combine(s.SaveDir, safeApp);
            }
        }
    }
}
