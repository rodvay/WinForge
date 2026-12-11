using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace WinForge
{
    // ==================== APP INFO & FILE LOG ====================
    internal static class AppInfo
    {
        public const string Version = "3.1.0";

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinForge");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string BackupDir
        {
            get
            {
                string d = Path.Combine(DataDir, "backups");
                try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
    }

    internal static class Log
    {
        private static readonly object Sync = new object();
        private static string _overridePath;
        public static event Action<string> LineWritten;

        public static void SetFile(string path) { _overridePath = path; }

        public static string CurrentFile
        {
            get
            {
                if (!string.IsNullOrEmpty(_overridePath)) return _overridePath;
                return Path.Combine(Path.Combine(AppInfo.DataDir, "logs"), "winforge-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
            }
        }

        public static void Write(string msg)
        {
            try
            {
                lock (Sync)
                {
                    string f = CurrentFile;
                    string dir = Path.GetDirectoryName(f);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(f, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] " + msg + "\r\n", new UTF8Encoding(false));
                }
            }
            catch { }
            Action<string> h = LineWritten;
            if (h != null) { try { h(msg); } catch { } }
        }

        public static void Error(string context, Exception ex)
        {
            Write("[ERROR] " + context + ": " + (ex == null ? "(null)" : ex.ToString()));
        }

        public static void PruneOldLogs(int keepDays)
        {
            try
            {
                string dir = Path.Combine(AppInfo.DataDir, "logs");
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir, "winforge-*.log"))
                {
                    try { if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-keepDays)) File.Delete(f); } catch { }
                }
            }
            catch { }
        }
    }

    // ==================== PROCESS TREE CONTROL (JOB OBJECT) ====================
    internal sealed class ProcessJob : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        private IntPtr _h;
        private bool _assigned;

        public ProcessJob()
        {
            try { _h = CreateJobObject(IntPtr.Zero, null); } catch { _h = IntPtr.Zero; }
        }

        public void Assign(Process p)
        {
            if (_h == IntPtr.Zero || p == null) return;
            try { _assigned = AssignProcessToJobObject(_h, p.Handle); } catch { _assigned = false; }
        }

        /// <summary>Kills the whole process tree. Falls back to taskkill /T when the job could not be used.</summary>
        public void KillTree(Process p)
        {
            bool done = false;
            if (_assigned && _h != IntPtr.Zero)
            {
                try { done = TerminateJobObject(_h, 1); } catch { done = false; }
            }
            if (!done && p != null)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", "/PID " + p.Id + " /T /F");
                    psi.CreateNoWindow = true; psi.UseShellExecute = false;
                    using (Process k = Process.Start(psi)) { k.WaitForExit(5000); }
                }
                catch { }
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
        }

        public void Dispose()
        {
            if (_h != IntPtr.Zero) { try { CloseHandle(_h); } catch { } _h = IntPtr.Zero; }
        }
    }

    // ==================== REGISTRY PRIMITIVES ====================
    internal static class RegRoot
    {
        public static RegistryKey Open(RegistryHive hive)
        {
            RegistryView view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            return RegistryKey.OpenBaseKey(hive, view);
        }

        public static string HiveTag(RegistryHive h)
        {
            if (h == RegistryHive.CurrentUser) return "HKCU";
            if (h == RegistryHive.LocalMachine) return "HKLM";
            if (h == RegistryHive.Users) return "HKU";
            return h.ToString();
        }

        /// <summary>Reads a raw value. Returns false when key or value is absent.</summary>
        public static bool TryRead(RegistryHive hive, string path, string name, out RegistryValueKind kind, out object value)
        {
            kind = RegistryValueKind.Unknown; value = null;
            try
            {
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.OpenSubKey(path, false))
                {
                    if (k == null) return false;
                    object v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (v == null) return false;
                    try { kind = k.GetValueKind(name); } catch { kind = RegistryValueKind.Unknown; }
                    value = v;
                    return true;
                }
            }
            catch { return false; }
        }

        public static bool Write(RegistryHive hive, string path, string name, RegistryValueKind kind, object value)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.CreateSubKey(path))
                {
                    if (k == null) return false;
                    k.SetValue(name ?? "", Coerce(kind, value), kind);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Write("[REG] write failed " + HiveTag(hive) + "\\" + path + " [" + name + "]: " + ex.Message);
                return false;
            }
        }

        public static bool Delete(RegistryHive hive, string path, string name)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.OpenSubKey(path, true))
                {
                    if (k == null) return true;
                    if (k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) != null) k.DeleteValue(name ?? "", false);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Write("[REG] delete failed " + HiveTag(hive) + "\\" + path + " [" + name + "]: " + ex.Message);
                return false;
            }
        }

        public static bool KeyExists(RegistryHive hive, string path)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.OpenSubKey(path, false))
                    return k != null;
            }
            catch { return false; }
        }

        public static bool DeleteTree(RegistryHive hive, string path)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                {
                    using (RegistryKey k = root.OpenSubKey(path, false)) { if (k == null) return true; }
                    root.DeleteSubKeyTree(path, false);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Write("[REG] delete tree failed " + HiveTag(hive) + "\\" + path + ": " + ex.Message);
                return false;
            }
        }

        public static object Coerce(RegistryValueKind kind, object value)
        {
            if (value == null) return value;
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    if (value is uint) return unchecked((int)(uint)value);
                    if (value is long) return unchecked((int)(long)value);
                    return Convert.ToInt32(value, CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    return Convert.ToInt64(value, CultureInfo.InvariantCulture);
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    return Convert.ToString(value, CultureInfo.InvariantCulture);
                default:
                    return value;
            }
        }

        public static bool ValuesEqual(object current, object target)
        {
            if (current == null || target == null) return current == null && target == null;
            if (IsNumeric(target))
            {
                long t = unchecked(Convert.ToInt64(target is uint ? (object)(long)(uint)target : target, CultureInfo.InvariantCulture));
                long c;
                if (current is int) c = (int)current;
                else if (current is long) c = (long)current;
                else if (!long.TryParse(Convert.ToString(current, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out c)) return false;
                if (c == t) return true;
                // DWORD sign handling (e.g. 0xFFFFFFFF read back as -1)
                return unchecked((uint)c) == unchecked((uint)t) && (c >= int.MinValue && c <= uint.MaxValue);
            }
            if (target is byte[])
            {
                byte[] a = current as byte[], b = (byte[])target;
                if (a == null || a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
                return true;
            }
            return string.Equals(Convert.ToString(current, CultureInfo.InvariantCulture), Convert.ToString(target, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsNumeric(object o)
        {
            return o is int || o is long || o is uint || o is short;
        }

        public static string ParentPath(string path)
        {
            string p = (path ?? "").TrimEnd('\\');
            int i = p.LastIndexOf('\\');
            return i > 0 ? p.Substring(0, i) : "";
        }

        /// <summary>"NOKEY" when only the value's own key was missing, "NOKEY:n" when n nested keys were missing.</summary>
        public static string MissingKeyPayload(RegistryHive hive, string path)
        {
            int missing = 1;
            string parent = ParentPath(path);
            while (parent.Length > 0 && !KeyExists(hive, parent)) { missing++; parent = ParentPath(parent); }
            return missing == 1 ? NoKey : NoKey + ":" + missing.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Removes keys WinForge created (deepest first), stopping at the first key that still holds data.</summary>
        public static void DeleteCreatedKeys(RegistryHive hive, string path, string payload)
        {
            if (payload == null || !payload.StartsWith(NoKey, StringComparison.Ordinal)) return;
            int levels = 1;
            if (payload.Length > NoKey.Length + 1)
            {
                int n;
                if (int.TryParse(payload.Substring(NoKey.Length + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > 0 && n < 32) levels = n;
            }
            string p = path;
            for (int i = 0; i < levels && p.Length > 0; i++)
            {
                DeleteKeyIfEmpty(hive, p);
                if (KeyExists(hive, p)) break;
                p = ParentPath(p);
            }
        }

        /// <summary>Deletes a key only when it holds no values and no subkeys (used to remove keys WinForge created).</summary>
        public static void DeleteKeyIfEmpty(RegistryHive hive, string path)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                {
                    bool empty;
                    using (RegistryKey k = root.OpenSubKey(path, false))
                    {
                        if (k == null) return;
                        empty = k.ValueCount == 0 && k.SubKeyCount == 0;
                    }
                    if (empty) root.DeleteSubKey(path, false);
                }
            }
            catch { }
        }

        /// <summary>Exact snapshot of one key's values ("ABSENT" when the key does not exist; null when it could not be read).
        /// Subkeys are not part of it.</summary>
        public static string SnapshotKey(RegistryHive hive, string path)
        {
            try
            {
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.OpenSubKey(path, false))
                {
                    if (k == null) return Absent;
                    StringBuilder sb = new StringBuilder("KEY");
                    foreach (string n in k.GetValueNames())
                    {
                        object v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        RegistryValueKind kind;
                        try { kind = k.GetValueKind(n); } catch { kind = RegistryValueKind.Unknown; }
                        sb.Append('|').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(n)))
                          .Append(':').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(Encode(true, kind, v))));
                    }
                    return sb.ToString();
                }
            }
            catch (Exception ex) { Log.Write("[REG] snapshot " + path + ": " + ex.Message); return null; }
        }

        /// <summary>Puts a key's values back exactly as SnapshotKey saw them (deletes the key when it did not exist).</summary>
        public static bool RestoreKeySnapshot(RegistryHive hive, string path, string snapshot)
        {
            if (snapshot == null) return false;
            if (snapshot == Absent) return DeleteTree(hive, path);
            Dictionary<string, string> want = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string part in snapshot.Split('|'))
                {
                    if (part == "KEY" || part.Length == 0) continue;
                    int c = part.IndexOf(':');
                    if (c <= 0) continue;
                    want[Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(0, c)))] = Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(c + 1)));
                }
                using (RegistryKey root = Open(hive))
                using (RegistryKey k = root.CreateSubKey(path))
                {
                    if (k == null) return false;
                    foreach (string n in k.GetValueNames())
                        if (!want.ContainsKey(n)) k.DeleteValue(n, false);
                    foreach (KeyValuePair<string, string> kv in want)
                    {
                        RegistryValueKind kind; object v;
                        if (Decode(kv.Value, out kind, out v)) k.SetValue(kv.Key, v, kind);
                    }
                    return true;
                }
            }
            catch (Exception ex) { Log.Write("[REG] restore " + path + ": " + ex.Message); return false; }
        }

        /// <summary>True when two SnapshotKey results describe the same key state (value order does not matter).</summary>
        public static bool SameKeySnapshot(string a, string b)
        {
            if (a == null || b == null) return false;
            if (a == Absent || b == Absent) return a == b;
            Dictionary<string, string> da = ParseKeySnapshot(a), db = ParseKeySnapshot(b);
            if (da.Count != db.Count) return false;
            foreach (KeyValuePair<string, string> kv in da)
            {
                string o;
                if (!db.TryGetValue(kv.Key, out o) || o != kv.Value) return false;
            }
            return true;
        }

        private static Dictionary<string, string> ParseKeySnapshot(string snapshot)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in snapshot.Split('|'))
            {
                if (part == "KEY" || part.Length == 0) continue;
                int c = part.IndexOf(':');
                if (c > 0) d[part.Substring(0, c)] = part.Substring(c + 1);
            }
            return d;
        }

        // ---- original value payload encoding ----
        public const string Absent = "ABSENT";
        public const string NoKey = "NOKEY";

        public static string Encode(bool exists, RegistryValueKind kind, object v)
        {
            if (!exists || v == null) return Absent;
            switch (kind)
            {
                case RegistryValueKind.DWord: return "DW:" + Convert.ToInt32(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord: return "QW:" + Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.String: return "SZ:" + Convert.ToString(v, CultureInfo.InvariantCulture);
                case RegistryValueKind.ExpandString: return "EX:" + Convert.ToString(v, CultureInfo.InvariantCulture);
                case RegistryValueKind.MultiString:
                {
                    string[] arr = v as string[] ?? new string[0];
                    return arr.Length == 0 ? "MS:-" : "MS:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\0", arr)));
                }
                case RegistryValueKind.None:
                {
                    byte[] nb = v as byte[];
                    return "NO:" + Convert.ToBase64String(nb ?? new byte[0]);
                }
                default:
                    byte[] b = v as byte[];
                    if (b == null) return "SZ:" + Convert.ToString(v, CultureInfo.InvariantCulture);
                    return "BN:" + Convert.ToBase64String(b);
            }
        }

        public static bool Decode(string payload, out RegistryValueKind kind, out object value)
        {
            kind = RegistryValueKind.Unknown; value = null;
            if (string.IsNullOrEmpty(payload) || payload == Absent) return false;
            string tag = payload.Length >= 3 ? payload.Substring(0, 3) : "";
            string data = payload.Length > 3 ? payload.Substring(3) : "";
            switch (tag)
            {
                case "DW:": kind = RegistryValueKind.DWord; value = int.Parse(data, CultureInfo.InvariantCulture); return true;
                case "QW:": kind = RegistryValueKind.QWord; value = long.Parse(data, CultureInfo.InvariantCulture); return true;
                case "SZ:": kind = RegistryValueKind.String; value = data; return true;
                case "EX:": kind = RegistryValueKind.ExpandString; value = data; return true;
                case "MS:":
                    kind = RegistryValueKind.MultiString;
                    value = data == "-" ? new string[0] : Encoding.UTF8.GetString(Convert.FromBase64String(data)).Split('\0');
                    return true;
                case "NO:": kind = RegistryValueKind.None; value = Convert.FromBase64String(data); return true;
                case "BN:": kind = RegistryValueKind.Binary; value = Convert.FromBase64String(data); return true;
            }
            return false;
        }
    }

    // ==================== ORIGINAL VALUE STORE (TRUE 1:1 REVERT) ====================
    /// <summary>
    /// Before WinForge changes anything it records the exact previous state once, under
    /// HKCU\Software\WinForge\Originals\&lt;tweak&gt; (per-user changes) or HKLM\SOFTWARE\WinForge\Originals\&lt;tweak&gt;
    /// (machine-wide changes). Reverting restores those exact values (or deletes values that did not exist).
    /// </summary>
    internal static class Originals
    {
        private const string BasePath = @"Software\WinForge\Originals";

        public static RegistryHive StoreFor(bool perUser) { return perUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine; }

        public static bool Has(string tweakId, RegistryHive store, string name)
        {
            RegistryValueKind k; object v;
            return RegRoot.TryRead(store, BasePath + "\\" + tweakId, name, out k, out v);
        }

        public static string Get(string tweakId, RegistryHive store, string name)
        {
            RegistryValueKind k; object v;
            if (!RegRoot.TryRead(store, BasePath + "\\" + tweakId, name, out k, out v)) return null;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Saves the payload only when no original was recorded yet (never overwrite the pre-WinForge state).</summary>
        public static bool SaveOnce(string tweakId, RegistryHive store, string name, string payload)
        {
            if (Has(tweakId, store, name)) return true;
            return RegRoot.Write(store, BasePath + "\\" + tweakId, name, RegistryValueKind.String, payload ?? RegRoot.Absent);
        }

        public static void Remove(string tweakId, RegistryHive store, string name)
        {
            RegRoot.Delete(store, BasePath + "\\" + tweakId, name);
            try
            {
                using (RegistryKey root = RegRoot.Open(store))
                using (RegistryKey k = root.OpenSubKey(BasePath + "\\" + tweakId, false))
                {
                    if (k != null && k.ValueCount == 0 && k.SubKeyCount == 0)
                    {
                        k.Close();
                        root.DeleteSubKey(BasePath + "\\" + tweakId, false);
                    }
                }
            }
            catch { }
        }

        /// <summary>Every record (name → payload) kept for one id.</summary>
        public static List<KeyValuePair<string, string>> All(string tweakId, RegistryHive store)
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            try
            {
                using (RegistryKey root = RegRoot.Open(store))
                using (RegistryKey k = root.OpenSubKey(BasePath + "\\" + tweakId, false))
                {
                    if (k == null) return r;
                    foreach (string n in k.GetValueNames())
                        r.Add(new KeyValuePair<string, string>(n, Convert.ToString(k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames), CultureInfo.InvariantCulture)));
                }
            }
            catch { }
            return r;
        }

        /// <summary>Records that other tweaks hold for the same value (values shared through bitmasks, e.g. DisabledComponents).</summary>
        public static List<KeyValuePair<string, string>> OthersFor(RegistryHive store, string name, string excludeId)
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            try
            {
                using (RegistryKey root = RegRoot.Open(store))
                using (RegistryKey b = root.OpenSubKey(BasePath, false))
                {
                    if (b == null) return r;
                    foreach (string id in b.GetSubKeyNames())
                    {
                        if (string.Equals(id, excludeId, StringComparison.OrdinalIgnoreCase)) continue;
                        using (RegistryKey k = b.OpenSubKey(id, false))
                        {
                            object v = k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                            if (v != null) r.Add(new KeyValuePair<string, string>(id, Convert.ToString(v, CultureInfo.InvariantCulture)));
                        }
                    }
                }
            }
            catch { }
            return r;
        }

        public static bool AnyFor(string tweakId)
        {
            return CountIn(RegistryHive.CurrentUser, tweakId) > 0 || CountIn(RegistryHive.LocalMachine, tweakId) > 0;
        }

        private static int CountIn(RegistryHive store, string tweakId)
        {
            try
            {
                using (RegistryKey root = RegRoot.Open(store))
                using (RegistryKey k = root.OpenSubKey(BasePath + "\\" + tweakId, false))
                    return k == null ? 0 : k.ValueCount;
            }
            catch { return 0; }
        }
    }

    // ==================== DECLARATIVE TWEAK OPERATIONS ====================
    internal abstract class TweakOp
    {
        public abstract bool NeedsAdmin { get; }
        public abstract bool IsApplied();
        public abstract bool Apply(string tweakId);
        public abstract bool Revert(string tweakId);
        public abstract string Describe();
    }

    internal enum RegOpMode { SetValue, DeleteValue, BitsOn, SettingsPageToken }

    // ==================== CPSS (WINDOWS 11 SETTINGS STORE) ====================
    /// <summary>Windows 11 24H2 and later keep some privacy settings (diagnostic data level, advertising ID, tailored experiences,
    /// inking and typing) in their own store and project them into their old registry values: when the old value is removed,
    /// Windows writes the stored value back, and when the store is empty, Windows copies the old value into it. A RegOp on
    /// such a value therefore records the store, keeps it in step while applied, and puts both back together on revert.</summary>
    internal static class Cpss
    {
        // definitions live in HKLM (DevicePolicy for HKLM values, UserPolicy for HKCU values); the store is in the value's own hive
        internal static RegistryHive DefsHive = RegistryHive.LocalMachine;
        internal static string DefsRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CPSS";
        internal static string StoreRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CPSS\Store";
        /// <summary>How long both values must stay as restored before a revert counts as settled.</summary>
        internal static int SettleMs = 1200;
        internal const int Attempts = 5;

        /// <summary>The CPSS setting whose legacy projection is this registry value, or null.</summary>
        internal static string SettingFor(RegistryHive hive, string path, string name)
        {
            string scope = hive == RegistryHive.LocalMachine ? "DevicePolicy" : hive == RegistryHive.CurrentUser ? "UserPolicy" : null;
            if (scope == null || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) return null;
            try
            {
                using (RegistryKey root = RegRoot.Open(DefsHive))
                using (RegistryKey defs = root.OpenSubKey(DefsRoot + "\\" + scope, false))
                {
                    if (defs == null) return null;
                    string want = Bare(path);
                    foreach (string s in defs.GetSubKeyNames())
                    {
                        using (RegistryKey d = defs.OpenSubKey(s, false))
                        {
                            if (d == null) continue;
                            object proj = d.GetValue("LegacyProjection");
                            string legacyName = d.GetValue("LegacyKeyName") as string;
                            string legacyPath = d.GetValue("StaticMigrationPath") as string;
                            if (!(proj is int) || (int)proj != 1 || legacyName == null || legacyPath == null) continue;
                            if (string.Equals(legacyName, name, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(Bare(legacyPath), want, StringComparison.OrdinalIgnoreCase)) return s;
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("[CPSS] lookup " + path + ": " + ex.Message); }
            return null;
        }

        /// <summary>A registry path without its hive prefix or surrounding backslashes.</summary>
        internal static string Bare(string p)
        {
            string s = (p ?? "").Trim().Trim('\\');
            foreach (string pre in new string[] { "HKEY_LOCAL_MACHINE\\", "HKEY_CURRENT_USER\\", "HKLM\\", "HKCU\\" })
                if (s.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return s.Substring(pre.Length).Trim('\\');
            return s;
        }

        internal static string StorePath(string setting) { return StoreRoot + "\\" + setting; }
        internal static string RecordName(string setting) { return "cpss:" + setting; }

        /// <summary>Before the old value changes: records the store exactly (once).</summary>
        internal static void Capture(string tweakId, RegistryHive store, RegistryHive hive, string setting)
        {
            if (setting == null) return;
            string snap = RegRoot.SnapshotKey(hive, StorePath(setting));
            if (snap != null) Originals.SaveOnce(tweakId, store, RecordName(setting), snap);
        }

        /// <summary>After the old value changed: gives the store the same value, so Windows does not project the previous one
        /// back. An empty store is left alone: Windows copies the new value into it the first time it reads the setting.</summary>
        internal static void Mirror(RegistryHive hive, string setting, bool delete, RegistryValueKind kind, object value)
        {
            if (setting == null) return;
            string sp = StorePath(setting);
            if (!RegRoot.KeyExists(hive, sp)) return;
            bool ok = delete ? RegRoot.Delete(hive, sp, "Value") : RegRoot.Write(hive, sp, "Value", kind, value);
            if (!ok) Log.Write("[CPSS] could not update the Windows settings store for " + setting);
        }

        /// <summary>After the old value was put back: puts the store back exactly and checks that Windows leaves both alone.
        /// putBack re-applies the old value right after the store, so Windows sees both change together; if Windows still
        /// projects or copies a value in between, both are put back again (up to Attempts times).</summary>
        internal static bool Restore(string tweakId, RegistryHive store, RegistryHive hive, string setting, string path, string name, string legacyPayload, Func<bool> putBack)
        {
            if (setting == null) return true;
            string rec = Originals.Get(tweakId, store, RecordName(setting));
            if (rec == null) return true; // applied by an older WinForge: only the old value was recorded
            string sp = StorePath(setting);
            bool ok = false;
            for (int attempt = 0; attempt < Attempts && !ok; attempt++)
            {
                RegRoot.RestoreKeySnapshot(hive, sp, rec);
                putBack();
                ok = Holds(hive, sp, rec, path, name, legacyPayload);
            }
            if (ok) Originals.Remove(tweakId, store, RecordName(setting));
            else Log.Write("[CPSS] " + setting + ": Windows kept writing its stored value back; the record is kept so the revert can be retried.");
            return ok;
        }

        /// <summary>Revert without a record (back to the Windows default): the store gets the same default, so Windows does not
        /// project the tweak's value back.</summary>
        internal static bool ResetToDefault(RegistryHive hive, string setting, string path, string name, bool delete, RegistryValueKind kind, object value, Func<bool> putBack)
        {
            if (setting == null) return true;
            string want = delete ? RegRoot.Absent : RegRoot.Encode(true, kind, value);
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                Mirror(hive, setting, delete, kind, value);
                putBack();
                if (Holds(hive, null, null, path, name, want)) return true;
            }
            Log.Write("[CPSS] " + setting + ": Windows kept writing its stored value back after the reset.");
            return false;
        }

        /// <summary>True when the old value (and the store, when storePath is given) keep the wanted state for SettleMs.</summary>
        internal static bool Holds(RegistryHive hive, string storePath, string storeSnap, string path, string name, string legacyPayload)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                if (!LegacyIs(hive, path, name, legacyPayload)) return false;
                if (storePath != null && !RegRoot.SameKeySnapshot(RegRoot.SnapshotKey(hive, storePath), storeSnap)) return false;
                if (sw.ElapsedMilliseconds >= SettleMs) return true;
                Thread.Sleep(100);
            }
        }

        internal static bool LegacyIs(RegistryHive hive, string path, string name, string payload)
        {
            RegistryValueKind k; object v;
            bool exists = RegRoot.TryRead(hive, path, name, out k, out v);
            RegistryValueKind wk; object wv;
            if (!RegRoot.Decode(payload, out wk, out wv)) return !exists;
            return exists && k == wk && RegRoot.ValuesEqual(v, wv);
        }
    }

    internal sealed class RegOp : TweakOp
    {
        public RegistryHive Hive;
        public string Path;
        public string Name;
        public RegistryValueKind Kind;
        public object Value;
        public object Default;      // used when no original was recorded; null = delete value
        public bool AbsentMatches;  // absent value counts as "applied" (Windows default already equals target)
        public RegOpMode Mode;
        public int Mask;
        public string Token;

        public override bool NeedsAdmin
        {
            get
            {
                if (Hive != RegistryHive.CurrentUser) return true;
                string p = (Path ?? "").TrimStart('\\');
                return p.StartsWith(@"Software\Policies", StringComparison.OrdinalIgnoreCase) ||
                       p.StartsWith(@"Software\Microsoft\Windows\CurrentVersion\Policies", StringComparison.OrdinalIgnoreCase);
            }
        }

        private string StoreName { get { return RegRoot.HiveTag(Hive) + "\\" + Path + "\\" + (string.IsNullOrEmpty(Name) ? "(default)" : Name); } }
        private RegistryHive Store { get { return Originals.StoreFor(Hive == RegistryHive.CurrentUser); } }

        public override string Describe()
        {
            string loc = RegRoot.HiveTag(Hive) + "\\" + Path + " [" + (string.IsNullOrEmpty(Name) ? "(default)" : Name) + "]";
            if (Mode == RegOpMode.DeleteValue) return loc + " = (deleted)";
            if (Mode == RegOpMode.BitsOn) return loc + " |= 0x" + Mask.ToString("X");
            if (Mode == RegOpMode.SettingsPageToken) return loc + " += hide:" + Token;
            return loc + " = " + Convert.ToString(Value, CultureInfo.InvariantCulture);
        }

        public override bool IsApplied()
        {
            RegistryValueKind k; object cur;
            bool exists = RegRoot.TryRead(Hive, Path, Name, out k, out cur);
            switch (Mode)
            {
                case RegOpMode.DeleteValue: return !exists;
                case RegOpMode.BitsOn:
                    if (!exists) return false;
                    long c;
                    if (!TryLong(cur, out c)) return false;
                    return (unchecked((int)c) & Mask) == Mask;
                case RegOpMode.SettingsPageToken:
                    return SettingsPages.Contains(exists ? Convert.ToString(cur, CultureInfo.InvariantCulture) : "", Token);
                default:
                    if (!exists) return AbsentMatches;
                    return RegRoot.ValuesEqual(cur, Value);
            }
        }

        private void Capture(string tweakId)
        {
            RegistryValueKind k; object cur;
            bool exists = RegRoot.TryRead(Hive, Path, Name, out k, out cur);
            string payload = exists ? RegRoot.Encode(true, k, cur) : (RegRoot.KeyExists(Hive, Path) ? RegRoot.Absent : RegRoot.MissingKeyPayload(Hive, Path));
            Originals.SaveOnce(tweakId, Store, StoreName, payload);
        }

        private void CleanupCreatedKey(string payload)
        {
            RegRoot.DeleteCreatedKeys(Hive, Path, payload);
        }

        public override bool Apply(string tweakId)
        {
            switch (Mode)
            {
                case RegOpMode.SettingsPageToken:
                {
                    RegistryValueKind k; object cur;
                    string s = RegRoot.TryRead(Hive, Path, Name, out k, out cur) ? Convert.ToString(cur, CultureInfo.InvariantCulture) : "";
                    string next;
                    if (!SettingsPages.TryAdd(s, Token, out next)) { Log.Write("[REG] SettingsPageVisibility uses 'showonly:' — not modified."); return false; }
                    return RegRoot.Write(Hive, Path, Name, RegistryValueKind.String, next);
                }
                case RegOpMode.DeleteValue:
                {
                    Capture(tweakId);
                    string cpss = Cpss.SettingFor(Hive, Path, Name);
                    Cpss.Capture(tweakId, Store, Hive, cpss);
                    bool ok = RegRoot.Delete(Hive, Path, Name);
                    if (ok) Cpss.Mirror(Hive, cpss, true, Kind, null);
                    return ok;
                }
                case RegOpMode.BitsOn:
                {
                    CaptureBits(tweakId);
                    RegistryValueKind k; object cur; long c = 0;
                    if (RegRoot.TryRead(Hive, Path, Name, out k, out cur)) TryLong(cur, out c);
                    return RegRoot.Write(Hive, Path, Name, RegistryValueKind.DWord, unchecked((int)c) | Mask);
                }
                default:
                {
                    Capture(tweakId);
                    string cpss = Cpss.SettingFor(Hive, Path, Name);
                    Cpss.Capture(tweakId, Store, Hive, cpss);
                    bool ok = RegRoot.Write(Hive, Path, Name, Kind, Value);
                    if (ok) Cpss.Mirror(Hive, cpss, false, Kind, Value);
                    return ok;
                }
            }
        }

        public override bool Revert(string tweakId)
        {
            if (Mode == RegOpMode.SettingsPageToken)
            {
                RegistryValueKind k; object cur;
                if (!RegRoot.TryRead(Hive, Path, Name, out k, out cur)) return true;
                string next = SettingsPages.Remove(Convert.ToString(cur, CultureInfo.InvariantCulture), Token);
                return string.IsNullOrEmpty(next) ? RegRoot.Delete(Hive, Path, Name) : RegRoot.Write(Hive, Path, Name, RegistryValueKind.String, next);
            }

            string payload = Originals.Get(tweakId, Store, StoreName);
            bool ok;
            if (Mode == RegOpMode.BitsOn)
            {
                int ownMask;
                string orig = UnwrapBits(payload, Mask, out ownMask);
                int origBits; bool origAbsent;
                OriginalBits(orig, Mask, out origBits, out origAbsent);
                // bits that other applied tweaks still need stay set (e.g. reverting "Prefer IPv4" while "Disable IPv6" is on)
                int held = 0;
                foreach (KeyValuePair<string, string> o in Originals.OthersFor(Store, StoreName, tweakId))
                {
                    int om; UnwrapBits(o.Value, 0, out om); held |= om;
                }
                RegistryValueKind k; object cur; long c = 0;
                bool exists = RegRoot.TryRead(Hive, Path, Name, out k, out cur);
                if (exists) TryLong(cur, out c);
                int next = unchecked((int)c) & ~(Mask & ~origBits & ~held);
                if (!exists) ok = true;
                else if (next == 0 && origAbsent && held == 0) ok = RegRoot.Delete(Hive, Path, Name);
                else ok = RegRoot.Write(Hive, Path, Name, RegistryValueKind.DWord, next);
                if (ok && orig != null) CleanupCreatedKey(orig);
            }
            else if (payload != null)
            {
                string orig = payload;
                Func<bool> putBack = delegate
                {
                    RegistryValueKind k; object v;
                    bool r = RegRoot.Decode(orig, out k, out v) ? RegRoot.Write(Hive, Path, Name, k, v) : RegRoot.Delete(Hive, Path, Name);
                    if (r) CleanupCreatedKey(orig);
                    return r;
                };
                ok = putBack();
                if (ok) ok = Cpss.Restore(tweakId, Store, Hive, Cpss.SettingFor(Hive, Path, Name), Path, Name, orig, putBack);
            }
            else if (!IsApplied())
            {
                ok = true; // no record and the value is not in this tweak's state: nothing to undo, never clobber foreign values
            }
            else if (Mode == RegOpMode.DeleteValue)
            {
                ok = Default == null || RegRoot.Write(Hive, Path, Name, Kind, Default);
                if (ok && Default != null)
                    ok = Cpss.ResetToDefault(Hive, Cpss.SettingFor(Hive, Path, Name), Path, Name, false, Kind, Default,
                                             delegate { return RegRoot.Write(Hive, Path, Name, Kind, Default); });
            }
            else
            {
                Func<bool> toDefault = delegate { return Default == null ? RegRoot.Delete(Hive, Path, Name) : RegRoot.Write(Hive, Path, Name, Kind, Default); };
                ok = toDefault();
                if (ok) ok = Cpss.ResetToDefault(Hive, Cpss.SettingFor(Hive, Path, Name), Path, Name, Default == null, Kind, Default, toDefault);
            }
            if (ok && payload != null) Originals.Remove(tweakId, Store, StoreName);
            return ok;
        }

        // Bitmask records carry their mask ("BITS:<mask>|<original>") so tweaks sharing one value can see each other's claims.
        private const string BitsTag = "BITS:";

        private void CaptureBits(string tweakId)
        {
            if (Originals.Has(tweakId, Store, StoreName)) return;
            RegistryValueKind k; object cur; long c;
            bool exists = RegRoot.TryRead(Hive, Path, Name, out k, out cur);
            string payload = exists ? RegRoot.Encode(true, k, cur) : (RegRoot.KeyExists(Hive, Path) ? RegRoot.Absent : RegRoot.MissingKeyPayload(Hive, Path));
            List<KeyValuePair<string, string>> others = Originals.OthersFor(Store, StoreName, tweakId);
            if (exists && others.Count > 0 && k == RegistryValueKind.DWord && TryLong(cur, out c))
            {
                // Strip the bits other applied WinForge tweaks added, so this record also holds the pre-WinForge value.
                int added = 0; string absentPayload = null;
                foreach (KeyValuePair<string, string> o in others)
                {
                    int om; string op = UnwrapBits(o.Value, 0, out om);
                    int ob; bool oa; OriginalBits(op, om, out ob, out oa);
                    added |= om & ~ob;
                    if (oa && absentPayload == null) absentPayload = op;
                }
                int baseVal = unchecked((int)c) & ~added;
                payload = baseVal == 0 && absentPayload != null ? absentPayload : RegRoot.Encode(true, RegistryValueKind.DWord, baseVal);
            }
            Originals.SaveOnce(tweakId, Store, StoreName, BitsTag + Mask.ToString(CultureInfo.InvariantCulture) + "|" + payload);
        }

        /// <summary>Splits a bitmask record into its mask and the original payload; records without a mask keep fallbackMask.</summary>
        private static string UnwrapBits(string record, int fallbackMask, out int mask)
        {
            mask = fallbackMask;
            if (record == null || !record.StartsWith(BitsTag, StringComparison.Ordinal)) return record;
            int bar = record.IndexOf('|');
            if (bar < 0) return null;
            int m;
            if (int.TryParse(record.Substring(BitsTag.Length, bar - BitsTag.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) mask = m;
            return record.Substring(bar + 1);
        }

        private static void OriginalBits(string payload, int mask, out int bits, out bool absent)
        {
            bits = 0; absent = true;
            RegistryValueKind k; object v; long l;
            if (payload != null && RegRoot.Decode(payload, out k, out v) && TryLong(v, out l)) { bits = unchecked((int)l) & mask; absent = false; }
        }

        private static bool TryLong(object o, out long v)
        {
            v = 0;
            if (o is int) { v = (int)o; return true; }
            if (o is long) { v = (long)o; return true; }
            return long.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }
    }

    internal static class SettingsPages
    {
        private static List<string> Tokens(string value)
        {
            List<string> r = new List<string>();
            string v = (value ?? "").Trim();
            if (!v.StartsWith("hide:", StringComparison.OrdinalIgnoreCase)) return r;
            foreach (string t in v.Substring(5).Split(';'))
            {
                string x = t.Trim();
                if (x.Length > 0 && !r.Exists(delegate(string e) { return string.Equals(e, x, StringComparison.OrdinalIgnoreCase); })) r.Add(x);
            }
            return r;
        }

        public static bool Contains(string value, string token)
        {
            return Tokens(value).Exists(delegate(string e) { return string.Equals(e, token, StringComparison.OrdinalIgnoreCase); });
        }

        public static bool TryAdd(string value, string token, out string next)
        {
            string v = (value ?? "").Trim();
            next = v;
            if (v.StartsWith("showonly:", StringComparison.OrdinalIgnoreCase)) return false;
            List<string> t = Tokens(v);
            if (!t.Exists(delegate(string e) { return string.Equals(e, token, StringComparison.OrdinalIgnoreCase); })) t.Add(token);
            next = "hide:" + string.Join(";", t.ToArray());
            return true;
        }

        public static string Remove(string value, string token)
        {
            string v = (value ?? "").Trim();
            if (!v.StartsWith("hide:", StringComparison.OrdinalIgnoreCase)) return v;
            List<string> t = Tokens(v);
            t.RemoveAll(delegate(string e) { return string.Equals(e, token, StringComparison.OrdinalIgnoreCase); });
            return t.Count == 0 ? "" : "hide:" + string.Join(";", t.ToArray());
        }
    }

    // ==================== SERVICES (SCM API, INCL. DELAYED-AUTO) ====================
    internal static class ServiceCtl
    {
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenSCManager(string machine, string db, uint access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenService(IntPtr scm, string name, uint access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ChangeServiceConfig(IntPtr svc, uint type, uint start, uint error, string bin, string group, IntPtr tag, string deps, string user, string pwd, string display);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool ChangeServiceConfig2(IntPtr svc, uint level, ref int info);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr h);

        private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;

        public static string KeyPath(string name) { return @"SYSTEM\CurrentControlSet\Services\" + name; }

        public static bool Exists(string name) { return RegRoot.KeyExists(RegistryHive.LocalMachine, KeyPath(name)); }

        /// <summary>0 boot,1 system,2 auto,3 manual,4 disabled; -1 when the service does not exist.</summary>
        public static int GetStart(string name, out bool delayed)
        {
            delayed = false;
            RegistryValueKind k; object v;
            if (!RegRoot.TryRead(RegistryHive.LocalMachine, KeyPath(name), "Start", out k, out v)) return -1;
            object d;
            if (RegRoot.TryRead(RegistryHive.LocalMachine, KeyPath(name), "DelayedAutostart", out k, out d))
                delayed = Convert.ToInt32(d, CultureInfo.InvariantCulture) == 1;
            return Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }

        public static bool SetStart(string name, int start, bool delayed)
        {
            if (!Exists(name)) return true;
            // the delayed flag is only written when it really changes, so an "Automatic" service that never had a
            // DelayedAutostart value does not get one (exact revert)
            bool curDelayed;
            GetStart(name, out curDelayed);
            bool ok = false;
            IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
            try
            {
                scm = OpenSCManager(null, null, 0x0001);
                if (scm != IntPtr.Zero) svc = OpenService(scm, name, 0x0002 | 0x0001);
                if (svc != IntPtr.Zero)
                {
                    ok = ChangeServiceConfig(svc, SERVICE_NO_CHANGE, (uint)start, SERVICE_NO_CHANGE, null, null, IntPtr.Zero, null, null, null, null);
                    if (ok && start == 2 && curDelayed != delayed)
                    {
                        int flag = delayed ? 1 : 0;
                        ChangeServiceConfig2(svc, 3, ref flag);
                    }
                }
            }
            catch { ok = false; }
            finally
            {
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
            if (!ok)
            {
                // Fallback: direct registry (applies after reboot)
                ok = RegRoot.Write(RegistryHive.LocalMachine, KeyPath(name), "Start", RegistryValueKind.DWord, start);
                if (ok && start == 2 && curDelayed != delayed) RegRoot.Write(RegistryHive.LocalMachine, KeyPath(name), "DelayedAutostart", RegistryValueKind.DWord, delayed ? 1 : 0);
                if (!ok) Log.Write("[SVC] could not change start type of " + name);
            }
            return ok;
        }

        public static bool Stop(string name, int timeoutMs)
        {
            if (!Exists(name)) return true;
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Stopped) return true;
                    if (sc.CanStop) sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromMilliseconds(timeoutMs));
                    return true;
                }
            }
            catch (Exception ex) { Log.Write("[SVC] stop " + name + ": " + ex.Message); return false; }
        }

        public static bool StartSvc(string name, int timeoutMs)
        {
            if (!Exists(name)) return false;
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Running) return true;
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromMilliseconds(timeoutMs));
                    return true;
                }
            }
            catch (Exception ex) { Log.Write("[SVC] start " + name + ": " + ex.Message); return false; }
        }

        public static bool IsRunning(string name)
        {
            try { using (ServiceController sc = new ServiceController(name)) return sc.Status == ServiceControllerStatus.Running; }
            catch { return false; }
        }
    }

    internal sealed class SvcOp : TweakOp
    {
        public string Service;
        public int Target;          // 2 auto, 3 manual, 4 disabled
        public int OnlyFrom = -1;   // only change when current start equals this (e.g. 2 = only Automatic -> Manual)
        public int DefaultStart = 3;
        public bool DefaultDelayed;
        public bool StopOnApply;
        public bool StartOnRevert;
        /// <summary>Best effort: some services are protected by Windows (e.g. WaaSMedicSvc); a refused change is logged, not fatal.</summary>
        public bool Optional;

        public override bool NeedsAdmin { get { return true; } }
        public override string Describe() { return "Service " + Service + " -> " + StartName(Target) + (Optional ? " (best effort)" : ""); }

        public static string StartName(int s)
        {
            if (s == 2) return "Automatic"; if (s == 3) return "Manual"; if (s == 4) return "Disabled"; return s.ToString(CultureInfo.InvariantCulture);
        }

        public override bool IsApplied()
        {
            if (Optional) return true;
            bool d;
            int cur = ServiceCtl.GetStart(Service, out d);
            if (cur < 0) return true;
            if (OnlyFrom >= 0) return cur != OnlyFrom;
            return cur == Target;
        }

        public override bool Apply(string tweakId)
        {
            bool d;
            int cur = ServiceCtl.GetStart(Service, out d);
            if (cur < 0) return true;
            if (OnlyFrom >= 0 && cur != OnlyFrom) return true;
            Originals.SaveOnce(tweakId, RegistryHive.LocalMachine, "svc:" + Service, "S:" + cur + ":" + (d ? 1 : 0));
            bool ok = ServiceCtl.SetStart(Service, Target, false);
            if (!ok && Optional)
            {
                Originals.Remove(tweakId, RegistryHive.LocalMachine, "svc:" + Service);
                Log.Write("[SVC] " + Service + " is protected by Windows and was left unchanged (best effort).");
                return true;
            }
            if (ok && StopOnApply && Target == 4) ServiceCtl.Stop(Service, 8000);
            return ok;
        }

        public override bool Revert(string tweakId)
        {
            if (!ServiceCtl.Exists(Service)) { Originals.Remove(tweakId, RegistryHive.LocalMachine, "svc:" + Service); return true; }
            string p = Originals.Get(tweakId, RegistryHive.LocalMachine, "svc:" + Service);
            int start = DefaultStart; bool delayed = DefaultDelayed;
            if (p != null && p.StartsWith("S:", StringComparison.Ordinal))
            {
                string[] parts = p.Split(':');
                int s; if (parts.Length >= 2 && int.TryParse(parts[1], out s)) start = s;
                delayed = parts.Length >= 3 && parts[2] == "1";
            }
            else if (p == null && (OnlyFrom >= 0 || Optional))
            {
                return true; // this service was never changed by WinForge
            }
            else if (p == null)
            {
                bool cd;
                if (ServiceCtl.GetStart(Service, out cd) != Target) return true; // not in this tweak's state: nothing to undo
            }
            bool ok = ServiceCtl.SetStart(Service, start, delayed);
            if (ok && StartOnRevert && start == 2) ServiceCtl.StartSvc(Service, 30000);
            if (ok) Originals.Remove(tweakId, RegistryHive.LocalMachine, "svc:" + Service);
            return ok;
        }
    }

    // ==================== SCHEDULED TASKS (TASK SCHEDULER COM) ====================
    internal static class TaskCtl
    {
        private static object Invoke(object o, string name, BindingFlags kind, params object[] args)
        {
            return o.GetType().InvokeMember(name, kind, null, o, args);
        }

        private static object GetTask(out object service, string fullPath)
        {
            service = null;
            Type t = Type.GetTypeFromProgID("Schedule.Service");
            if (t == null) return null;
            service = Activator.CreateInstance(t);
            Invoke(service, "Connect", BindingFlags.InvokeMethod);
            int idx = fullPath.LastIndexOf('\\');
            string folderPath = idx <= 0 ? "\\" : fullPath.Substring(0, idx);
            string taskName = fullPath.Substring(idx + 1);
            object folder = Invoke(service, "GetFolder", BindingFlags.InvokeMethod, folderPath);
            return Invoke(folder, "GetTask", BindingFlags.InvokeMethod, taskName);
        }

        /// <summary>1 enabled, 0 disabled, -1 missing / unreadable.</summary>
        public static int GetState(string fullPath)
        {
            object svc = null, task = null;
            try
            {
                task = GetTask(out svc, fullPath);
                if (task == null) return -1;
                return (bool)Invoke(task, "Enabled", BindingFlags.GetProperty) ? 1 : 0;
            }
            catch { return -1; }
            finally { Release(task); Release(svc); }
        }

        public static bool SetEnabled(string fullPath, bool enabled)
        {
            object svc = null, task = null;
            try
            {
                task = GetTask(out svc, fullPath);
                if (task == null) return false;
                Invoke(task, "Enabled", BindingFlags.SetProperty, enabled);
                return true;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Log.Write("[TASK] " + fullPath + ": " + inner.Message);
                return false;
            }
            finally { Release(task); Release(svc); }
        }

        /// <summary>Full paths of the tasks directly inside a Task Scheduler folder (hidden tasks included). Empty if the folder is missing.</summary>
        public static List<string> ListTasks(string folderPath)
        {
            List<string> r = new List<string>();
            object svc = null, folder = null, tasks = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return r;
                svc = Activator.CreateInstance(t);
                Invoke(svc, "Connect", BindingFlags.InvokeMethod);
                folder = Invoke(svc, "GetFolder", BindingFlags.InvokeMethod, folderPath);
                tasks = Invoke(folder, "GetTasks", BindingFlags.InvokeMethod, 1); // TASK_ENUM_HIDDEN
                int count = (int)Invoke(tasks, "Count", BindingFlags.GetProperty);
                for (int i = 1; i <= count; i++)
                {
                    object task = Invoke(tasks, "Item", BindingFlags.GetProperty, i);
                    try { r.Add((string)Invoke(task, "Path", BindingFlags.GetProperty)); }
                    finally { Release(task); }
                }
            }
            catch { }
            finally { Release(tasks); Release(folder); Release(svc); }
            return r;
        }

        private static void Release(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
        }
    }

    internal sealed class TaskOp : TweakOp
    {
        public string TaskPath;
        public bool TargetEnabled;
        /// <summary>Best effort: some system tasks are protected (owned by SYSTEM/TrustedInstaller); failure is logged, not fatal.</summary>
        public bool Optional;

        public override bool NeedsAdmin { get { return true; } }
        public override string Describe() { return "Task " + TaskPath + " -> " + (TargetEnabled ? "Enabled" : "Disabled") + (Optional ? " (best effort)" : ""); }

        public override bool IsApplied()
        {
            if (Optional) return true;
            int s = TaskCtl.GetState(TaskPath);
            return s < 0 || (s == 1) == TargetEnabled;
        }

        public override bool Apply(string tweakId)
        {
            int s = TaskCtl.GetState(TaskPath);
            if (s < 0) return true;
            if ((s == 1) == TargetEnabled) return true;
            Originals.SaveOnce(tweakId, RegistryHive.LocalMachine, "task:" + TaskPath, "T:" + s);
            bool ok = TaskCtl.SetEnabled(TaskPath, TargetEnabled);
            if (!ok && Optional)
            {
                Originals.Remove(tweakId, RegistryHive.LocalMachine, "task:" + TaskPath);
                return true;
            }
            return ok;
        }

        public override bool Revert(string tweakId)
        {
            string p = Originals.Get(tweakId, RegistryHive.LocalMachine, "task:" + TaskPath);
            int s = TaskCtl.GetState(TaskPath);
            if (s < 0) { Originals.Remove(tweakId, RegistryHive.LocalMachine, "task:" + TaskPath); return true; }
            if (p == null && Optional) return true; // never changed by WinForge
            bool target = p != null ? p == "T:1" : !TargetEnabled;
            bool ok = (s == 1) == target || TaskCtl.SetEnabled(TaskPath, target);
            if (ok) Originals.Remove(tweakId, RegistryHive.LocalMachine, "task:" + TaskPath);
            return ok || Optional;
        }
    }

    // ==================== SYSTEM PARAMETERS (LIVE VISUAL / INPUT SETTINGS) ====================
    internal static class Spi
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, ref int pvParam, uint winIni);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, IntPtr pvParam, uint winIni);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, int[] pvParam, uint winIni);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, ref AnimationInfo pvParam, uint winIni);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, ref StickyKeysInfo pvParam, uint winIni);

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimationInfo { public uint cbSize; public int iMinAnimate; }

        [StructLayout(LayoutKind.Sequential)]
        private struct StickyKeysInfo { public uint cbSize; public uint dwFlags; }

        public const uint UpdateIni = 0x01;

        public static bool GetBool(uint getAction, out bool value)
        {
            int v = 0;
            bool ok = false;
            try { ok = SystemParametersInfo(getAction, 0, ref v, 0); } catch { }
            value = v != 0;
            return ok;
        }

        public static bool SetBool(uint setAction, bool value, bool viaUiParam)
        {
            try
            {
                if (viaUiParam) return SystemParametersInfo(setAction, value ? 1u : 0u, IntPtr.Zero, UpdateIni);
                return SystemParametersInfo(setAction, 0, new IntPtr(value ? 1 : 0), UpdateIni);
            }
            catch { return false; }
        }

        public static bool GetMinAnimate(out bool on)
        {
            AnimationInfo ai = new AnimationInfo(); ai.cbSize = (uint)Marshal.SizeOf(typeof(AnimationInfo));
            bool ok = false;
            try { ok = SystemParametersInfo(0x0048, ai.cbSize, ref ai, 0); } catch { }
            on = ai.iMinAnimate != 0;
            return ok;
        }

        public static bool SetMinAnimate(bool on)
        {
            AnimationInfo ai = new AnimationInfo(); ai.cbSize = (uint)Marshal.SizeOf(typeof(AnimationInfo)); ai.iMinAnimate = on ? 1 : 0;
            try { return SystemParametersInfo(0x0049, ai.cbSize, ref ai, UpdateIni); } catch { return false; }
        }

        /// <summary>int[3] = { threshold1, threshold2, acceleration(speed) }</summary>
        public static bool GetMouse(out int[] values)
        {
            values = new int[3];
            try { return SystemParametersInfo(0x0003, 0, values, 0); } catch { return false; }
        }

        public static bool SetMouse(int[] values)
        {
            try { return SystemParametersInfo(0x0004, 0, values, UpdateIni); } catch { return false; }
        }

        public static bool GetStickyFlags(out uint flags)
        {
            StickyKeysInfo sk = new StickyKeysInfo(); sk.cbSize = (uint)Marshal.SizeOf(typeof(StickyKeysInfo));
            bool ok = false;
            try { ok = SystemParametersInfo(0x003A, sk.cbSize, ref sk, 0); } catch { }
            flags = sk.dwFlags;
            return ok;
        }

        public static bool SetStickyFlags(uint flags)
        {
            StickyKeysInfo sk = new StickyKeysInfo(); sk.cbSize = (uint)Marshal.SizeOf(typeof(StickyKeysInfo)); sk.dwFlags = flags;
            try { return SystemParametersInfo(0x003B, sk.cbSize, ref sk, UpdateIni); } catch { return false; }
        }
    }

    internal sealed class SpiBoolOp : TweakOp
    {
        public uint GetAction, SetAction;
        public bool Target;
        public bool ViaUiParam;
        public string Label;

        public override bool NeedsAdmin { get { return false; } }
        public override string Describe() { return "SPI " + Label + " = " + (Target ? "on" : "off"); }
        private string Key { get { return "spi:0x" + SetAction.ToString("X4"); } }

        public override bool IsApplied() { bool v; return Spi.GetBool(GetAction, out v) && v == Target; }

        public override bool Apply(string tweakId)
        {
            bool v;
            if (Spi.GetBool(GetAction, out v)) Originals.SaveOnce(tweakId, RegistryHive.CurrentUser, Key, v ? "B:1" : "B:0");
            return Spi.SetBool(SetAction, Target, ViaUiParam);
        }

        public override bool Revert(string tweakId)
        {
            string p = Originals.Get(tweakId, RegistryHive.CurrentUser, Key);
            bool orig = p != null ? p == "B:1" : !Target;
            bool ok = Spi.SetBool(SetAction, orig, ViaUiParam);
            if (ok) Originals.Remove(tweakId, RegistryHive.CurrentUser, Key);
            return ok;
        }
    }

    internal sealed class SpiMinAnimateOp : TweakOp
    {
        public bool Target = false;
        public override bool NeedsAdmin { get { return false; } }
        public override string Describe() { return "SPI MinAnimate = " + (Target ? "on" : "off"); }
        public override bool IsApplied() { bool v; return Spi.GetMinAnimate(out v) && v == Target; }
        public override bool Apply(string tweakId)
        {
            bool v;
            if (Spi.GetMinAnimate(out v)) Originals.SaveOnce(tweakId, RegistryHive.CurrentUser, "spi:minanimate", v ? "B:1" : "B:0");
            return Spi.SetMinAnimate(Target);
        }
        public override bool Revert(string tweakId)
        {
            string p = Originals.Get(tweakId, RegistryHive.CurrentUser, "spi:minanimate");
            bool ok = Spi.SetMinAnimate(p != null ? p == "B:1" : !Target);
            if (ok) Originals.Remove(tweakId, RegistryHive.CurrentUser, "spi:minanimate");
            return ok;
        }
    }

    internal sealed class SpiMouseAccelOp : TweakOp
    {
        public override bool NeedsAdmin { get { return false; } }
        public override string Describe() { return "SPI_SETMOUSE {0,0,0} (Enhance pointer precision off)"; }
        public override bool IsApplied() { int[] v; return Spi.GetMouse(out v) && v[2] == 0; }
        public override bool Apply(string tweakId)
        {
            int[] v;
            if (Spi.GetMouse(out v)) Originals.SaveOnce(tweakId, RegistryHive.CurrentUser, "spi:mouse", "M:" + v[0] + "," + v[1] + "," + v[2]);
            return Spi.SetMouse(new int[] { 0, 0, 0 });
        }
        public override bool Revert(string tweakId)
        {
            int[] orig = new int[] { 6, 10, 1 };
            string p = Originals.Get(tweakId, RegistryHive.CurrentUser, "spi:mouse");
            if (p == null && !IsApplied()) return true; // never changed by WinForge and acceleration is on: keep the user's thresholds
            if (p != null && p.StartsWith("M:", StringComparison.Ordinal))
            {
                string[] s = p.Substring(2).Split(',');
                int a, b, c;
                if (s.Length == 3 && int.TryParse(s[0], out a) && int.TryParse(s[1], out b) && int.TryParse(s[2], out c)) orig = new int[] { a, b, c };
            }
            bool ok = Spi.SetMouse(orig);
            if (ok) Originals.Remove(tweakId, RegistryHive.CurrentUser, "spi:mouse");
            return ok;
        }
    }

    internal sealed class SpiStickyHotkeyOp : TweakOp
    {
        private const uint SKF_HOTKEYACTIVE = 0x00000004;
        public override bool NeedsAdmin { get { return false; } }
        public override string Describe() { return "StickyKeys: Shift x5 shortcut off"; }
        public override bool IsApplied() { uint f; return Spi.GetStickyFlags(out f) && (f & SKF_HOTKEYACTIVE) == 0; }
        public override bool Apply(string tweakId)
        {
            uint f;
            if (!Spi.GetStickyFlags(out f)) return false;
            Originals.SaveOnce(tweakId, RegistryHive.CurrentUser, "spi:sticky", "F:" + f.ToString(CultureInfo.InvariantCulture));
            return Spi.SetStickyFlags(f & ~SKF_HOTKEYACTIVE);
        }
        public override bool Revert(string tweakId)
        {
            uint f;
            if (!Spi.GetStickyFlags(out f)) return false;
            string p = Originals.Get(tweakId, RegistryHive.CurrentUser, "spi:sticky");
            uint orig;
            uint target = (p != null && p.StartsWith("F:", StringComparison.Ordinal) && uint.TryParse(p.Substring(2), out orig))
                ? ((f & ~SKF_HOTKEYACTIVE) | (orig & SKF_HOTKEYACTIVE))
                : (f | SKF_HOTKEYACTIVE);
            bool ok = Spi.SetStickyFlags(target);
            if (ok) Originals.Remove(tweakId, RegistryHive.CurrentUser, "spi:sticky");
            return ok;
        }
    }

    /// <summary>Arbitrary operation backed by delegates (power plans, powercfg, DISM, ACL changes, hosts file...).</summary>
    internal sealed class CustomOp : TweakOp
    {
        public bool Admin;
        public string Text;
        public Func<bool> Check;
        public Func<string, bool> DoApply;
        public Func<string, bool> DoRevert;

        public override bool NeedsAdmin { get { return Admin; } }
        public override string Describe() { return Text ?? "custom"; }
        public override bool IsApplied() { try { return Check == null || Check(); } catch { return false; } }
        public override bool Apply(string tweakId) { return DoApply == null || DoApply(tweakId); }
        public override bool Revert(string tweakId) { return DoRevert == null || DoRevert(tweakId); }
    }

    // ==================== POWER SCHEMES (POWRPROF API, LOCALE-INDEPENDENT) ====================
    internal static class PowerApi
    {
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid guid);
        [DllImport("powrprof.dll")] private static extern uint PowerDuplicateScheme(IntPtr root, ref Guid src, ref IntPtr dest);
        [DllImport("powrprof.dll")] private static extern uint PowerDeleteScheme(IntPtr root, ref Guid guid);
        [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, byte[] buffer, ref uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);

        public static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        public static readonly Guid HighPerformance = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid UltimateTemplate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        public static Guid GetActive()
        {
            IntPtr p;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return Guid.Empty;
                Guid g = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                LocalFree(p);
                return g;
            }
            catch { return Guid.Empty; }
        }

        public static bool SetActive(Guid g)
        {
            try { return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; } catch { return false; }
        }

        public static Guid Duplicate(Guid src)
        {
            IntPtr dest = IntPtr.Zero;
            try
            {
                if (PowerDuplicateScheme(IntPtr.Zero, ref src, ref dest) != 0 || dest == IntPtr.Zero) return Guid.Empty;
                Guid g = (Guid)Marshal.PtrToStructure(dest, typeof(Guid));
                LocalFree(dest);
                return g;
            }
            catch { return Guid.Empty; }
        }

        public static bool Delete(Guid g)
        {
            try { return PowerDeleteScheme(IntPtr.Zero, ref g) == 0; } catch { return false; }
        }

        public static List<Guid> ListSchemes()
        {
            List<Guid> r = new List<Guid>();
            try
            {
                for (uint i = 0; i < 128; i++)
                {
                    byte[] buf = new byte[16]; uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, buf, ref size) != 0) break;
                    r.Add(new Guid(buf));
                }
            }
            catch { }
            return r;
        }

        public static bool Exists(Guid g) { return g != Guid.Empty && ListSchemes().Contains(g); }

        public static string FriendlyName(Guid g)
        {
            try
            {
                uint size = 0;
                PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size == 0) return "";
                byte[] buf = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return "";
                return Encoding.Unicode.GetString(buf).TrimEnd('\0');
            }
            catch { return ""; }
        }
    }

    // ==================== FILE-SYSTEM ACL HELPERS ====================
    internal static class AclHelper
    {
        public static readonly SecurityIdentifier Everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

        public static bool HasEveryoneDeny(string path, FileSystemRights rights)
        {
            try
            {
                AuthorizationRuleCollection rules = Directory.Exists(path)
                    ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier))
                    : new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier));
                foreach (FileSystemAccessRule r in rules)
                    if (r.AccessControlType == AccessControlType.Deny && Everyone.Equals(r.IdentityReference) && (r.FileSystemRights & rights) == rights)
                        return true;
            }
            catch { }
            return false;
        }

        public static bool SetEveryoneDeny(string path, FileSystemRights rights, bool deny)
        {
            try
            {
                FileSystemAccessRule rule = new FileSystemAccessRule(Everyone, rights, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
                if (Directory.Exists(path))
                {
                    DirectoryInfo di = new DirectoryInfo(path);
                    DirectorySecurity ds = di.GetAccessControl(AccessControlSections.Access);
                    if (deny) ds.AddAccessRule(rule); else ds.RemoveAccessRuleAll(new FileSystemAccessRule(Everyone, rights, AccessControlType.Deny));
                    di.SetAccessControl(ds);
                }
                else if (File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    FileSecurity fs = fi.GetAccessControl(AccessControlSections.Access);
                    if (deny) fs.AddAccessRule(rule); else fs.RemoveAccessRuleAll(new FileSystemAccessRule(Everyone, rights, AccessControlType.Deny));
                    fi.SetAccessControl(fs);
                }
                else return !deny;
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("[ACL] " + path + ": " + ex.Message);
                return false;
            }
        }
    }

    // ==================== SESSION / IDENTITY HELPERS ====================
    internal static class SessionInfo
    {
        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);
        private const int WTSUserName = 5;
        private const int WTSDomainName = 7;

        private static string QuerySession(int sessionId, int infoClass)
        {
            IntPtr buf; int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, infoClass, out buf, out bytes) || buf == IntPtr.Zero) return "";
            try { return Marshal.PtrToStringUni(buf) ?? ""; }
            finally { WTSFreeMemory(buf); }
        }

        /// <summary>Signed-in user of this process' session ("DOMAIN\user"), or "" when unknown.</summary>
        public static string SessionUser()
        {
            try
            {
                int sid = Process.GetCurrentProcess().SessionId;
                string user = QuerySession(sid, WTSUserName);
                if (string.IsNullOrEmpty(user)) return "";
                string dom = QuerySession(sid, WTSDomainName);
                return string.IsNullOrEmpty(dom) ? user : dom + "\\" + user;
            }
            catch { return ""; }
        }

        /// <summary>True when WinForge runs under a different account than the signed-in desktop user
        /// (standard user + admin credentials). HKCU tweaks would then apply to the admin account, not the desktop user.</summary>
        public static bool IsElevatedAsOtherUser(out string shellUser)
        {
            shellUser = SessionUser();
            if (string.IsNullOrEmpty(shellUser)) return false;
            try
            {
                string me;
                using (WindowsIdentity cur = WindowsIdentity.GetCurrent()) me = cur.Name ?? "";
                if (me.Length == 0) return false;
                // Compare the account part only: AzureAD / MSA domains are reported differently by WTS and the token.
                return !string.Equals(UserPart(me), UserPart(shellUser), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static string UserPart(string n)
        {
            int i = n.LastIndexOf('\\');
            return i >= 0 ? n.Substring(i + 1) : n;
        }

        public static bool IsHomeEdition()
        {
            RegistryValueKind k; object v;
            if (!RegRoot.TryRead(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", out k, out v)) return false;
            string e = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
            return e.StartsWith("Core", StringComparison.OrdinalIgnoreCase) || e.IndexOf("Home", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string EditionId()
        {
            RegistryValueKind k; object v;
            return RegRoot.TryRead(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", out k, out v)
                ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }
    }
}
