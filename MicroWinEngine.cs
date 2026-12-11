using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using Microsoft.Win32;

namespace WinForge
{
    // ==================== WINDOWS IMAGE (WIM / ESD) METADATA ====================
    internal sealed class WimImageInfo
    {
        public int Index;
        public string Name = "";
        public string DisplayName = "";
        public string EditionId = "";
        public string InstallationType = "";
        public int Arch = -1;
        public int Major, Minor, Build, SpBuild;
        public string DefaultLanguage = "";
        public long TotalBytes;

        public string Title { get { return !string.IsNullOrEmpty(DisplayName) ? DisplayName : (!string.IsNullOrEmpty(Name) ? Name : ("#" + Index)); } }
        public bool IsX64 { get { return Arch == 9; } }
        public bool IsClient { get { return string.Equals(InstallationType, "Client", StringComparison.OrdinalIgnoreCase); } }
        public bool IsWindows11 { get { return Major == 10 && Minor == 0 && Build >= 22000; } }
        public bool Supported { get { return IsX64 && IsClient && IsWindows11; } }
        public string VersionText { get { return Major + "." + Minor + "." + Build + (SpBuild > 0 ? "." + SpBuild : ""); } }

        public string ArchName
        {
            get
            {
                switch (Arch)
                {
                    case 0: return "x86";
                    case 5: return "ARM";
                    case 9: return "x64";
                    case 12: return "ARM64";
                    default: return Arch < 0 ? "?" : ("arch " + Arch);
                }
            }
        }
    }

    /// <summary>Reads the XML metadata of a WIM or ESD file directly from its header (no DISM call, works on read-only media).</summary>
    internal static class WimInfo
    {
        public static List<WimImageInfo> Read(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] h = new byte[208];
                if (ReadFully(fs, h, h.Length) != h.Length) throw new InvalidDataException("The file is too small to be a Windows image.");
                if (h[0] != 'M' || h[1] != 'S' || h[2] != 'W' || h[3] != 'I' || h[4] != 'M' || h[5] != 0 || h[6] != 0 || h[7] != 0)
                    throw new InvalidDataException("Not a WIM/ESD Windows image.");
                if (BitConverter.ToUInt16(h, 0x2A) > 1) throw new InvalidDataException("Split images (.swm) are not supported.");
                long size = 0;
                for (int i = 6; i >= 0; i--) size = (size << 8) | h[0x48 + i];
                byte flags = h[0x4F];
                long offset = BitConverter.ToInt64(h, 0x50);
                if ((flags & 0x04) != 0) throw new InvalidDataException("Compressed image metadata is not supported.");
                if (size < 4 || size > 64L * 1024 * 1024 || offset < 208 || offset + size > fs.Length)
                    throw new InvalidDataException("The image metadata is damaged.");
                byte[] x = new byte[(int)size];
                fs.Position = offset;
                if (ReadFully(fs, x, x.Length) != x.Length) throw new InvalidDataException("The image metadata is truncated.");
                return ParseXml(Encoding.Unicode.GetString(x).TrimStart('\uFEFF').TrimEnd('\0'));
            }
        }

        internal static List<WimImageInfo> ParseXml(string xml)
        {
            XmlReaderSettings rs = new XmlReaderSettings();
            rs.DtdProcessing = DtdProcessing.Prohibit;
            rs.XmlResolver = null;
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using (StringReader sr = new StringReader(xml ?? ""))
            using (XmlReader xr = XmlReader.Create(sr, rs))
                doc.Load(xr);

            List<WimImageInfo> list = new List<WimImageInfo>();
            XmlNodeList images = doc.SelectNodes("/WIM/IMAGE");
            if (images == null) return list;
            foreach (XmlNode img in images)
            {
                XmlAttribute a = img.Attributes == null ? null : img.Attributes["INDEX"];
                int idx;
                if (a == null || !int.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx) || idx < 1) continue;
                WimImageInfo w = new WimImageInfo();
                w.Index = idx;
                w.Name = Text(img, "NAME");
                w.DisplayName = Text(img, "DISPLAYNAME");
                w.TotalBytes = Num(img, "TOTALBYTES", 0);
                XmlNode win = img.SelectSingleNode("WINDOWS");
                if (win != null)
                {
                    w.Arch = (int)Num(win, "ARCH", -1);
                    w.EditionId = Text(win, "EDITIONID");
                    w.InstallationType = Text(win, "INSTALLATIONTYPE");
                    w.DefaultLanguage = Text(win, "LANGUAGES/DEFAULT");
                    if (w.DefaultLanguage.Length == 0) w.DefaultLanguage = Text(win, "LANGUAGES/LANGUAGE");
                    w.Major = (int)Num(win, "VERSION/MAJOR", 0);
                    w.Minor = (int)Num(win, "VERSION/MINOR", 0);
                    w.Build = (int)Num(win, "VERSION/BUILD", 0);
                    w.SpBuild = (int)Num(win, "VERSION/SPBUILD", 0);
                }
                list.Add(w);
            }
            list.Sort(delegate(WimImageInfo p, WimImageInfo q) { return p.Index.CompareTo(q.Index); });
            return list;
        }

        private static string Text(XmlNode n, string path)
        {
            XmlNode c = n.SelectSingleNode(path);
            return c == null ? "" : (c.InnerText ?? "").Trim();
        }

        private static long Num(XmlNode n, string path, long fallback)
        {
            string s = Text(n, path);
            long v;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return v;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        internal static int ReadFully(Stream s, byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buf, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }
    }

    // ==================== BOOTABLE ISO WRITER (IMAPI2, BUILT INTO WINDOWS) ====================
    internal sealed class ElToritoEntry
    {
        public int Platform;     // 0x00 BIOS, 0xEF UEFI
        public bool Bootable;
        public int Media;        // 0 = no emulation
        public int Sectors;      // 512-byte sectors the firmware loads
        public long Rba;         // 2048-byte block of the boot image
    }

    internal static class IsoFile
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IStream template, out IStream stream);

        private const uint StgmReadShareDenyWrite = 0x00000020;
        public const int PlatformBios = 0x00;
        public const int PlatformEfi = 0xEF;

        private static object Get(object o, string n) { return o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null); }
        private static void Set(object o, string n, object v) { o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, new object[] { v }); }
        private static object Call(object o, string n, params object[] a) { return o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a); }

        /// <summary>A volume label both UDF and the ISO 9660 stub accept: A-Z 0-9 _ - . and at most 32 characters.</summary>
        internal static string SafeLabel(string label)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in (label ?? "").ToUpperInvariant())
            {
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-' || ch == '.') sb.Append(ch);
                else if (ch == ' ') sb.Append('_');
                if (sb.Length == 32) break;
            }
            return sb.Length > 0 ? sb.ToString() : "WINFORGE_MICROWIN";
        }

        /// <summary>
        /// Writes sourceDir as a UDF 1.02 ISO - the format of Microsoft's own Windows ISOs - with an El Torito catalog that
        /// starts on BIOS (no-emulation etfsboot.com) and UEFI (efisys.bin) PCs. Uses the IMAPI2 image engine that ships
        /// with Windows, so no download is needed. Returns the image size in bytes, or -1 when cancelled.
        /// </summary>
        public static long Write(string sourceDir, string isoPath, string label, string biosBootFile, string efiBootFile, Action<double> progress, Func<bool> cancelled)
        {
            List<object> com = new List<object>();
            string tmp = isoPath + ".partial";
            try
            {
                object fsi = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2FS.MsftFileSystemImage", true));
                com.Add(fsi);
                Set(fsi, "FileSystemsToCreate", 4);   // FsiFileSystemUDF: no 4 GB file limit
                Set(fsi, "UDFRevision", 0x102);       // UDF 1.02, readable by etfsboot.com, cdboot.efi and every Windows version
                Set(fsi, "FreeMediaBlocks", 0);       // no media size limit
                Set(fsi, "VolumeName", SafeLabel(label));

                List<object> boots = new List<object>();
                if (!string.IsNullOrEmpty(biosBootFile)) boots.Add(NewBootOptions(biosBootFile, PlatformBios, com));
                if (!string.IsNullOrEmpty(efiBootFile)) boots.Add(NewBootOptions(efiBootFile, PlatformEfi, com));
                if (boots.Count == 0) throw new InvalidOperationException("No boot image was given.");
                Set(fsi, "BootImageOptionsArray", boots.ToArray());

                object root = Get(fsi, "Root");
                com.Add(root);
                Call(root, "AddTree", sourceDir, false);
                object result = Call(fsi, "CreateResultImage");
                com.Add(result);
                long total = (long)Convert.ToInt32(Get(result, "TotalBlocks"), CultureInfo.InvariantCulture) * Convert.ToInt32(Get(result, "BlockSize"), CultureInfo.InvariantCulture);
                IStream img = (IStream)Get(result, "ImageStream");
                com.Add(img);

                if (File.Exists(tmp)) File.Delete(tmp);
                byte[] buf = new byte[1 << 20];
                IntPtr pRead = Marshal.AllocHGlobal(sizeof(int));
                long written = 0;
                try
                {
                    using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan))
                    {
                        while (true)
                        {
                            if (cancelled != null && cancelled()) return -1;
                            img.Read(buf, buf.Length, pRead);
                            int n = Marshal.ReadInt32(pRead);
                            if (n <= 0) break;
                            fs.Write(buf, 0, n);
                            written += n;
                            if (progress != null && total > 0) progress((double)written / total);
                        }
                        fs.Flush(true);
                    }
                }
                finally { Marshal.FreeHGlobal(pRead); }
                if (written != total) throw new IOException("The ISO image is incomplete (" + written + " of " + total + " bytes).");
                if (File.Exists(isoPath)) File.Delete(isoPath);
                File.Move(tmp, isoPath);
                return total;
            }
            finally
            {
                for (int i = com.Count - 1; i >= 0; i--)
                {
                    try { if (com[i] != null && Marshal.IsComObject(com[i])) Marshal.FinalReleaseComObject(com[i]); } catch { }
                }
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }
        }

        private static object NewBootOptions(string file, int platform, List<object> com)
        {
            IStream s;
            SHCreateStreamOnFileEx(file, StgmReadShareDenyWrite, 0, false, null, out s);
            com.Add(s);
            object b = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2FS.BootOptions", true));
            com.Add(b);
            Call(b, "AssignBootImage", s);
            Set(b, "PlatformId", platform);
            Set(b, "Emulation", 0);               // EmulationNone
            return b;
        }

        private static byte[] ReadBlock(FileStream fs, long lba)
        {
            if ((lba + 1) * 2048 > fs.Length) return null;
            byte[] b = new byte[2048];
            fs.Position = lba * 2048;
            return WimInfo.ReadFully(fs, b, b.Length) == b.Length ? b : null;
        }

        /// <summary>Reads the El Torito boot catalog exactly as PC firmware does.</summary>
        public static List<ElToritoEntry> ReadBootCatalog(string isoPath)
        {
            List<ElToritoEntry> list = new List<ElToritoEntry>();
            using (FileStream fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long catalog = -1;
                for (long lba = 16; lba < 32; lba++)
                {
                    byte[] s = ReadBlock(fs, lba);
                    if (s == null) break;
                    if (s[1] != 'C' || s[2] != 'D' || s[3] != '0' || s[4] != '0' || s[5] != '1') continue;
                    if (s[0] == 0 && Encoding.ASCII.GetString(s, 7, 23) == "EL TORITO SPECIFICATION") { catalog = BitConverter.ToUInt32(s, 0x47); break; }
                    if (s[0] == 255) break;
                }
                if (catalog <= 0) return list;
                byte[] c = ReadBlock(fs, catalog);
                if (c == null || c[0] != 1 || c[30] != 0x55 || c[31] != 0xAA) return list;
                int sum = 0;
                for (int i = 0; i < 32; i += 2) sum += BitConverter.ToUInt16(c, i);
                if ((sum & 0xFFFF) != 0) return list;

                int platform = c[1];
                list.Add(Entry(c, 32, platform));    // initial / default entry
                for (int off = 64; off + 32 <= 2048; off += 32)
                {
                    byte ind = c[off];
                    if (ind == 0x90 || ind == 0x91) { platform = c[off + 1]; continue; }
                    if (ind == 0x44) continue;        // section entry extension
                    if (ind == 0x88 || ind == 0x00)
                    {
                        ElToritoEntry e = Entry(c, off, platform);
                        if (!e.Bootable && e.Rba == 0 && e.Sectors == 0) break;
                        list.Add(e);
                        continue;
                    }
                    break;
                }
            }
            return list;
        }

        private static ElToritoEntry Entry(byte[] c, int off, int platform)
        {
            ElToritoEntry e = new ElToritoEntry();
            e.Platform = platform;
            e.Bootable = c[off] == 0x88;
            e.Media = c[off + 1] & 0x0F;
            e.Sectors = BitConverter.ToUInt16(c, off + 6);
            e.Rba = BitConverter.ToUInt32(c, off + 8);
            return e;
        }

        /// <summary>True when the ISO's BIOS / UEFI boot entries point at exactly these boot files (null = must be absent).</summary>
        public static bool BootImagesMatch(string isoPath, string biosFile, string efiFile, out string detail)
        {
            List<ElToritoEntry> entries = ReadBootCatalog(isoPath);
            StringBuilder d = new StringBuilder();
            bool ok = entries.Count > 0;
            if (!ok) d.Append("no El Torito boot catalog; ");
            ok &= CheckEntry(isoPath, entries, PlatformBios, biosFile, "BIOS", d);
            ok &= CheckEntry(isoPath, entries, PlatformEfi, efiFile, "UEFI", d);
            detail = d.ToString().Trim().TrimEnd(';');
            return ok;
        }

        private static bool CheckEntry(string isoPath, List<ElToritoEntry> entries, int platform, string file, string name, StringBuilder d)
        {
            ElToritoEntry e = null;
            foreach (ElToritoEntry x in entries) if (x.Platform == platform && x.Bootable) { e = x; break; }
            if (string.IsNullOrEmpty(file))
            {
                if (e != null) { d.Append(name + " entry present but not expected; "); return false; }
                return true;
            }
            if (e == null) { d.Append(name + " entry missing; "); return false; }
            if (e.Media != 0) { d.Append(name + " entry uses floppy/hard-disk emulation; "); return false; }
            byte[] want = File.ReadAllBytes(file);
            byte[] got = new byte[want.Length];
            using (FileStream fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.Position = e.Rba * 2048;
                if (WimInfo.ReadFully(fs, got, got.Length) != got.Length) { d.Append(name + " boot image truncated; "); return false; }
            }
            for (int i = 0; i < want.Length; i++)
                if (want[i] != got[i]) { d.Append(name + " boot image differs at byte " + i + "; "); return false; }
            d.Append(name + " OK (" + want.Length + " bytes, " + e.Sectors + " sectors at block " + e.Rba + "); ");
            return true;
        }
    }

    // ==================== ISO MOUNTING (Mount-DiskImage, no admin needed) ====================
    internal static class DiskImage
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDevice(string deviceName, StringBuilder targetPath, int max);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstVolume(StringBuilder volumeName, int bufferLength);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextVolume(IntPtr handle, StringBuilder volumeName, int bufferLength);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FindVolumeClose(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetVolumePathNamesForVolumeName(string volumeName, [Out] char[] names, int bufferLength, out int returnLength);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetVolumeMountPoint(string mountPoint, string volumeName);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DeleteVolumeMountPoint(string mountPoint);

        /// <summary>Drive letters WinForge gave an ISO itself (only when Windows' automatic drive letters are off).</summary>
        private static readonly Dictionary<string, string> AssignedLetters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static string Quote(string s) { return "'" + (s ?? "").Replace("'", "''") + "'"; }

        /// <summary>The kernel device behind a DOS device name, e.g. "\Device\CdRom0" for "\\.\CDROM0" or "Volume{...}".</summary>
        internal static string NtDevice(string dosName)
        {
            if (string.IsNullOrEmpty(dosName)) return null;
            string d = dosName.Trim();
            if (d.StartsWith(@"\\.\", StringComparison.Ordinal) || d.StartsWith(@"\\?\", StringComparison.Ordinal)) d = d.Substring(4);
            d = d.TrimEnd('\\');
            StringBuilder sb = new StringBuilder(1024);
            return QueryDosDevice(d, sb, sb.Capacity) == 0 ? null : sb.ToString();
        }

        /// <summary>Finds the volume on a device. Returns its drive root ("E:\") or null; volumeName gets "\\?\Volume{...}\".</summary>
        internal static string FindRoot(string ntDevice, out string volumeName)
        {
            volumeName = null;
            if (string.IsNullOrEmpty(ntDevice)) return null;
            StringBuilder vn = new StringBuilder(1024);
            IntPtr h = FindFirstVolume(vn, vn.Capacity);
            if (h == new IntPtr(-1)) return null;
            try
            {
                do
                {
                    string v = vn.ToString();
                    if (!string.Equals(NtDevice(v), ntDevice, StringComparison.OrdinalIgnoreCase)) continue;
                    volumeName = v;
                    char[] buf = new char[4096];
                    int len;
                    if (GetVolumePathNamesForVolumeName(v, buf, buf.Length, out len))
                        foreach (string p in new string(buf, 0, Math.Max(0, Math.Min(len, buf.Length))).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                            if (p.Length == 3 && p[1] == ':' && p[2] == '\\') return p.ToUpperInvariant();
                    return null;
                } while (FindNextVolume(h, vn, vn.Capacity));
            }
            finally { FindVolumeClose(h); }
            return null;
        }

        private static string FreeLetter()
        {
            HashSet<char> used = new HashSet<char>();
            foreach (string d in Environment.GetLogicalDrives()) if (d.Length > 0) used.Add(char.ToUpperInvariant(d[0]));
            for (char c = 'Z'; c >= 'D'; c--) if (!used.Contains(c)) return c + @":\";
            return null;
        }

        private static bool Ready(string root)
        {
            try { return new DriveInfo(root).IsReady; } catch { return false; }
        }

        /// <summary>
        /// Attaches an ISO read-only (or reuses it if it is already attached) and returns its root, e.g. "E:\". The drive is found
        /// through the image's device (\\.\CDROMn), which also works where Windows' storage WMI cannot link an image to its volume.
        /// </summary>
        public static string Attach(string iso, out bool attachedByUs, Action<string> log)
        {
            attachedByUs = false;
            string script =
                "$p = " + Quote(iso) + "; $i = Get-DiskImage -ImagePath $p -ErrorAction Stop; " +
                "if (-not $i.Attached) { Mount-DiskImage -ImagePath $p -StorageType ISO -Access ReadOnly -ErrorAction Stop | Out-Null; 'WF_ATTACHED' }; " +
                "for ($n = 0; $n -lt 40; $n++) { $d = (Get-DiskImage -ImagePath $p).DevicePath; if ($d) { 'WF_DEV=' + $d; break }; Start-Sleep -Milliseconds 250 }";
            StringBuilder sb = new StringBuilder();
            int rc = WinNative.RunPowerShellEncoded(script, delegate(string l) { lock (sb) sb.AppendLine(l); }, null, 120000);
            string dev = null;
            foreach (string raw in sb.ToString().Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string l = raw.Trim();
                if (l == "WF_ATTACHED") attachedByUs = true;
                else if (l.StartsWith("WF_DEV=", StringComparison.Ordinal) && l.Length > 7) dev = l.Substring(7);
            }
            string root = null, volume = null;
            if (dev != null)
            {
                string nt = null;
                for (int i = 0; i < 80 && root == null; i++)     // the volume arrives a moment after the device
                {
                    if (nt == null) nt = NtDevice(dev);
                    if (nt != null) root = FindRoot(nt, out volume);
                    if (root == null) Thread.Sleep(250);
                }
                if (root == null && volume != null && WinNative.IsAdministrator())
                {
                    // Windows' automatic drive letters are switched off on this PC: give the ISO a free letter for this run
                    string letter = FreeLetter();
                    if (letter != null && SetVolumeMountPoint(letter, volume))
                    {
                        root = letter;
                        lock (AssignedLetters) AssignedLetters[iso] = letter;
                        if (log != null) log("[MicroWin] Automatic drive letters are off; using " + letter + " for the ISO.");
                    }
                }
            }
            if (root == null)
            {
                if (attachedByUs) Detach(iso, null);
                attachedByUs = false;
                string msg = sb.ToString().Trim().Replace("\r", " ").Replace("\n", " ");
                throw new IOException(dev == null
                    ? "Windows could not open the ISO as a drive" + (rc != 0 ? " (exit " + rc + ")" : "") + (msg.Length > 0 ? ": " + msg : ".")
                    : "Windows opened the ISO (" + dev + ") but gave it no drive letter - is a drive letter free?");
            }
            for (int i = 0; i < 40 && !Ready(root); i++) Thread.Sleep(250);
            if (log != null) log("[MicroWin] " + Path.GetFileName(iso) + " is open as " + root + (attachedByUs ? "" : " (it was already open)"));
            return root;
        }

        public static void Detach(string iso, Action<string> log)
        {
            string letter = null;
            lock (AssignedLetters)
                if (AssignedLetters.TryGetValue(iso, out letter)) AssignedLetters.Remove(iso);
            if (letter != null) { try { DeleteVolumeMountPoint(letter); } catch { } }
            int rc = WinNative.RunPowerShellEncoded("Dismount-DiskImage -ImagePath " + Quote(iso) + " -ErrorAction Stop | Out-Null", null, null, 120000);
            if (log != null) log(rc == 0 ? "[MicroWin] Closed " + Path.GetFileName(iso) + "." : "[MicroWin] Could not close " + Path.GetFileName(iso) + " (exit " + rc + ").");
        }

        /// <summary>True while the ISO is attached (for tests and the clean-up check).</summary>
        public static bool IsAttached(string iso)
        {
            StringBuilder sb = new StringBuilder();
            WinNative.RunPowerShellEncoded("(Get-DiskImage -ImagePath " + Quote(iso) + " -ErrorAction Stop).Attached", delegate(string l) { lock (sb) sb.AppendLine(l); }, null, 60000);
            return sb.ToString().IndexOf("True", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // ==================== DISM ====================
    internal static class DismTool
    {
        public static string Exe
        {
            get
            {
                string p = Path.Combine(Environment.SystemDirectory, "dism.exe");
                return File.Exists(p) ? p : "dism.exe";
            }
        }

        private static readonly Regex PctRx = new Regex(@"(\d{1,3}(?:[.,]\d+)?)\s*%", RegexOptions.Compiled);

        /// <summary>Recognises DISM progress bars such as "[=====    12.0%     ]".</summary>
        internal static bool TryParsePercent(string line, out double fraction)
        {
            fraction = 0;
            if (string.IsNullOrEmpty(line) || line.IndexOf('%') < 0 || line.IndexOf('[') < 0) return false;
            Match m = PctRx.Match(line);
            if (!m.Success) return false;
            double v;
            if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            fraction = Math.Max(0, Math.Min(100, v)) / 100.0;
            return true;
        }

        private static bool IsBanner(string l)
        {
            return l.StartsWith("Deployment Image Servicing and Management tool", StringComparison.OrdinalIgnoreCase) ||
                   l.StartsWith("Version: ", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Runs dism.exe /English. Output goes to capture when given (quiet), otherwise to the log; progress bars go to pct.</summary>
        public static int Run(string args, Action<string> log, Func<bool> cancelled, Action<double> pct, StringBuilder capture, int timeoutMs)
        {
            if (log != null) log("> dism " + args);
            List<string> tail = new List<string>();
            int rc = WinNative.RunProcessStreaming(Exe, "/English " + args, delegate(string line)
            {
                double p;
                if (TryParsePercent(line, out p)) { if (pct != null) pct(p); return; }
                if (capture != null)
                {
                    lock (capture) capture.AppendLine(line);
                    lock (tail) { tail.Add(line); if (tail.Count > 6) tail.RemoveAt(0); }
                }
                else if (log != null && !IsBanner(line)) log("  " + line);
            }, cancelled, timeoutMs);
            if (rc != 0 && capture != null && log != null)
                lock (tail) foreach (string t in tail) if (!IsBanner(t)) log("  " + t);
            if (rc != 0 && log != null && rc != WinNative.ExitCancelled) log("  dism exit code " + rc + " (0x" + rc.ToString("X8", CultureInfo.InvariantCulture) + ")");
            return rc;
        }

        private static IEnumerable<string> Lines(string text)
        {
            return (text ?? "").Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool KeyValue(string line, out string key, out string value)
        {
            key = value = null;
            int i = line.IndexOf(" : ", StringComparison.Ordinal);
            if (i <= 0) return false;
            key = line.Substring(0, i).Trim();
            value = line.Substring(i + 3).Trim();
            return key.Length > 0;
        }

        /// <summary>"DisplayName : X" / "PackageName : Y" pairs of dism /Get-ProvisionedAppxPackages.</summary>
        internal static List<KeyValuePair<string, string>> ParseProvisionedApps(string text)
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            string name = null;
            foreach (string line in Lines(text))
            {
                string k, v;
                if (!KeyValue(line, out k, out v)) continue;
                if (k.Equals("DisplayName", StringComparison.OrdinalIgnoreCase)) name = v;
                else if (k.Equals("PackageName", StringComparison.OrdinalIgnoreCase) && name != null && v.Length > 0)
                {
                    r.Add(new KeyValuePair<string, string>(name, v));
                    name = null;
                }
            }
            return r;
        }

        /// <summary>"Capability Identity : X" / "State : Y" pairs of dism /Get-Capabilities.</summary>
        internal static List<KeyValuePair<string, string>> ParseCapabilities(string text)
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            string id = null;
            foreach (string line in Lines(text))
            {
                string k, v;
                if (!KeyValue(line, out k, out v)) continue;
                if (k.Equals("Capability Identity", StringComparison.OrdinalIgnoreCase)) id = v;
                else if (k.Equals("State", StringComparison.OrdinalIgnoreCase) && id != null)
                {
                    r.Add(new KeyValuePair<string, string>(id, v));
                    id = null;
                }
            }
            return r;
        }

        /// <summary>"Mount Dir : X" lines of dism /Get-MountedImageInfo.</summary>
        internal static List<string> ParseMountDirs(string text)
        {
            List<string> r = new List<string>();
            foreach (string line in Lines(text))
            {
                string k, v;
                if (KeyValue(line, out k, out v) && k.Equals("Mount Dir", StringComparison.OrdinalIgnoreCase) && v.Length > 0) r.Add(v);
            }
            return r;
        }

        /// <summary>The "State : X" value of dism /Get-FeatureInfo, or "" when absent.</summary>
        internal static string ParseState(string text)
        {
            foreach (string line in Lines(text))
            {
                string k, v;
                if (KeyValue(line, out k, out v) && k.Equals("State", StringComparison.OrdinalIgnoreCase)) return v;
            }
            return "";
        }
    }

    // ==================== OFFLINE REGISTRY (HIVES OF A MOUNTED IMAGE) ====================
    internal enum OfflineHive { Software, System, DefaultUser, DefaultProfile, SetupSystem }

    internal sealed class OfflineRegEdit
    {
        public OfflineHive Hive;
        public string Path;
        public string Name;          // null with Delete = whole key
        public object Value;
        public RegistryValueKind Kind = RegistryValueKind.DWord;
        public bool Delete;

        public static OfflineRegEdit Dword(OfflineHive h, string path, string name, int value)
        {
            OfflineRegEdit e = new OfflineRegEdit();
            e.Hive = h; e.Path = path; e.Name = name; e.Value = value; e.Kind = RegistryValueKind.DWord;
            return e;
        }

        public static OfflineRegEdit DeleteValue(OfflineHive h, string path, string name)
        {
            OfflineRegEdit e = new OfflineRegEdit();
            e.Hive = h; e.Path = path; e.Name = name; e.Delete = true;
            return e;
        }

        public static OfflineRegEdit DeleteKey(OfflineHive h, string path)
        {
            OfflineRegEdit e = new OfflineRegEdit();
            e.Hive = h; e.Path = path; e.Delete = true;
            return e;
        }

        public override string ToString()
        {
            string where = Hive + "\\" + Path;
            if (Delete) return Name == null ? "delete key " + where : "delete " + where + " -> " + Name;
            return where + " -> " + Name + " = " + Convert.ToString(Value, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Registry edits that do not depend on a key's permissions: keys are opened with REG_OPTION_BACKUP_RESTORE while
    /// SeBackupPrivilege and SeRestorePrivilege are enabled (an elevated administrator holds both). Used for the few keys of an
    /// offline image that only TrustedInstaller may change, e.g. Microsoft\Windows\CurrentVersion\Communications since 24H2.
    /// The keys' own security descriptors stay exactly as they were, and the two privileges go back to their earlier state.
    /// </summary>
    internal static class BackupRestoreRegistry
    {
        private const int REG_OPTION_BACKUP_RESTORE = 4;
        private const int KEY_QUERY_VALUE = 0x0001, KEY_WOW64_64KEY = 0x0100;
        private const int ERROR_SUCCESS = 0, ERROR_FILE_NOT_FOUND = 2, ERROR_NO_MORE_ITEMS = 259;
        private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020, TOKEN_QUERY = 0x0008;
        private const int SE_PRIVILEGE_ENABLED = 2;
        private static readonly IntPtr HKLM = new IntPtr(unchecked((int)0x80000002));

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct TokenPrivilege { public int Count; public long Luid; public int Attributes; }

        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivilege state, int length, ref TokenPrivilege previous, out int returned);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegCreateKeyEx(IntPtr key, string subKey, int reserved, string cls, int options, int access, IntPtr security, out IntPtr result, out int disposition);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegOpenKeyEx(IntPtr key, string subKey, int options, int access, out IntPtr result);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegSetValueEx(IntPtr key, string name, int reserved, int type, byte[] data, int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegDeleteValue(IntPtr key, string name);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegEnumKeyEx(IntPtr key, int index, StringBuilder name, ref int nameLength, IntPtr reserved, IntPtr cls, IntPtr clsLength, IntPtr lastWrite);
        [DllImport("advapi32.dll")] private static extern int RegCloseKey(IntPtr key);
        [DllImport("ntdll.dll")] private static extern int NtDeleteKey(IntPtr key);

        /// <summary>Enables or disables one privilege of this process: its earlier state, or null when the token does not hold it.</summary>
        private static bool? SetPrivilege(string name, bool enable)
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token)) return null;
            try
            {
                long luid;
                if (!LookupPrivilegeValue(null, name, out luid)) return null;
                TokenPrivilege tp = new TokenPrivilege();
                tp.Count = 1; tp.Luid = luid; tp.Attributes = enable ? SE_PRIVILEGE_ENABLED : 0;
                TokenPrivilege previous = new TokenPrivilege();
                int returned;
                if (!AdjustTokenPrivileges(token, false, ref tp, Marshal.SizeOf(typeof(TokenPrivilege)), ref previous, out returned)) return null;
                if (Marshal.GetLastWin32Error() != ERROR_SUCCESS) return null;   // ERROR_NOT_ALL_ASSIGNED: not an elevated administrator
                return previous.Count == 0 ? enable : (previous.Attributes & SE_PRIVILEGE_ENABLED) != 0;
            }
            finally { CloseHandle(token); }
        }

        private static void WithPrivileges(Action action)
        {
            bool? backup = SetPrivilege("SeBackupPrivilege", true);
            bool? restore = SetPrivilege("SeRestorePrivilege", true);
            try
            {
                if (backup == null || restore == null)
                    throw new UnauthorizedAccessException("This registry key is protected; changing it needs WinForge to run as administrator.");
                action();
            }
            finally
            {
                if (backup == false) SetPrivilege("SeBackupPrivilege", false);
                if (restore == false) SetPrivilege("SeRestorePrivilege", false);
            }
        }

        private static bool Exists(string path)
        {
            IntPtr k;
            int rc = RegOpenKeyEx(HKLM, path, 0, KEY_QUERY_VALUE | KEY_WOW64_64KEY, out k);
            if (rc == ERROR_SUCCESS) { RegCloseKey(k); return true; }
            return rc != ERROR_FILE_NOT_FOUND;   // e.g. access denied: the key is there
        }

        /// <summary>Opens (or creates) a key with backup/restore access; the caller closes it.</summary>
        private static IntPtr Open(IntPtr parent, string subKey)
        {
            IntPtr k;
            int disposition;
            int rc = RegCreateKeyEx(parent, subKey, 0, null, REG_OPTION_BACKUP_RESTORE, KEY_WOW64_64KEY, IntPtr.Zero, out k, out disposition);
            if (rc != ERROR_SUCCESS) throw new System.ComponentModel.Win32Exception(rc);
            return k;
        }

        /// <summary>Sets a value under HKLM\path, creating missing keys.</summary>
        public static void SetValue(string path, string name, object value, RegistryValueKind kind)
        {
            byte[] data;
            int type;
            switch (kind)
            {
                case RegistryValueKind.DWord: data = BitConverter.GetBytes(Convert.ToInt32(value, CultureInfo.InvariantCulture)); type = 4; break;
                case RegistryValueKind.QWord: data = BitConverter.GetBytes(Convert.ToInt64(value, CultureInfo.InvariantCulture)); type = 11; break;
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    data = Encoding.Unicode.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) + "\0");
                    type = kind == RegistryValueKind.String ? 1 : 2;
                    break;
                default: throw new NotSupportedException("Registry value kind " + kind + " is not supported here.");
            }
            WithPrivileges(delegate
            {
                IntPtr k = Open(HKLM, path);
                try
                {
                    int rc = RegSetValueEx(k, name, 0, type, data, data.Length);
                    if (rc != ERROR_SUCCESS) throw new System.ComponentModel.Win32Exception(rc);
                }
                finally { RegCloseKey(k); }
            });
        }

        /// <summary>Deletes a value under HKLM\path; a missing key or value is not an error.</summary>
        public static void DeleteValue(string path, string name)
        {
            if (!Exists(path)) return;
            WithPrivileges(delegate
            {
                IntPtr k = Open(HKLM, path);
                try
                {
                    int rc = RegDeleteValue(k, name);
                    if (rc != ERROR_SUCCESS && rc != ERROR_FILE_NOT_FOUND) throw new System.ComponentModel.Win32Exception(rc);
                }
                finally { RegCloseKey(k); }
            });
        }

        /// <summary>Deletes HKLM\path with all its subkeys; a missing key is not an error.</summary>
        public static void DeleteKeyTree(string path)
        {
            if (!Exists(path)) return;
            WithPrivileges(delegate { DeleteTree(HKLM, path); });
        }

        private static void DeleteTree(IntPtr parent, string subKey)
        {
            IntPtr k = Open(parent, subKey);
            try
            {
                List<string> children = new List<string>();
                for (int i = 0; ; i++)
                {
                    StringBuilder name = new StringBuilder(256);
                    int length = name.Capacity;
                    int rc = RegEnumKeyEx(k, i, name, ref length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (rc == ERROR_NO_MORE_ITEMS) break;
                    if (rc != ERROR_SUCCESS) throw new System.ComponentModel.Win32Exception(rc);
                    children.Add(name.ToString(0, length));
                }
                foreach (string child in children) DeleteTree(k, child);
                int status = NtDeleteKey(k);
                if (status != 0)
                    throw new IOException("The registry key " + subKey + " could not be deleted (NTSTATUS 0x" + status.ToString("X8", CultureInfo.InvariantCulture) + ").");
            }
            finally { RegCloseKey(k); }
        }
    }

    internal static class OfflineRegistry
    {
        public const string Prefix = "WF_MW_";

        public static string KeyName(OfflineHive h) { return Prefix + h.ToString().ToUpperInvariant(); }

        public static string HiveFile(string imageRoot, OfflineHive h)
        {
            switch (h)
            {
                case OfflineHive.Software: return Path.Combine(imageRoot, @"Windows\System32\config\SOFTWARE");
                case OfflineHive.DefaultUser: return Path.Combine(imageRoot, @"Users\Default\NTUSER.DAT");
                case OfflineHive.DefaultProfile: return Path.Combine(imageRoot, @"Windows\System32\config\DEFAULT");
                default: return Path.Combine(imageRoot, @"Windows\System32\config\SYSTEM");
            }
        }

        private static int Reg(string args) { return WinNative.RunProcessStreaming("reg.exe", args, null, null, 120000); }

        public static bool Load(string keyName, string file, Action<string> log)
        {
            int rc = Reg("load \"HKLM\\" + keyName + "\" \"" + file + "\"");
            if (rc != 0 && log != null) log("[MicroWin] Could not load the registry hive " + file + " (reg exit " + rc + ").");
            return rc == 0;
        }

        /// <summary>Unloads a hive, retrying while handles are still being released.</summary>
        public static bool Unload(string keyName, Action<string> log)
        {
            for (int i = 0; i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                if (Reg("unload \"HKLM\\" + keyName + "\"") == 0) return true;
                if (!IsLoaded(keyName)) return true;
                Thread.Sleep(500);
            }
            if (log != null) log("[MicroWin] The registry hive HKLM\\" + keyName + " could not be unloaded.");
            return false;
        }

        public static bool IsLoaded(string keyName)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(keyName, false)) return k != null;
            }
            catch { return true; }
        }

        /// <summary>Unloads hives left behind by an interrupted run.</summary>
        public static void UnloadStale(Action<string> log)
        {
            string[] names;
            try { names = Registry.LocalMachine.GetSubKeyNames(); } catch { return; }
            foreach (string n in names)
                if (n.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (log != null) log("[MicroWin] Unloading a leftover registry hive: HKLM\\" + n);
                    Unload(n, log);
                }
        }

        /// <summary>
        /// Applies the edits of the given hives to the image at imageRoot. A hive that cannot be opened throws; the number of single
        /// edits that failed is returned.
        /// </summary>
        public static int Apply(string imageRoot, List<OfflineRegEdit> edits, OfflineHive[] hives, Action<string> log)
        {
            int failed = 0;
            foreach (OfflineHive h in hives)
            {
                List<OfflineRegEdit> mine = new List<OfflineRegEdit>();
                foreach (OfflineRegEdit e in edits) if (e.Hive == h) mine.Add(e);
                if (mine.Count == 0) continue;
                string key = KeyName(h);
                string file = HiveFile(imageRoot, h);
                if (!File.Exists(file)) throw new MicroWinException("The image has no registry hive " + file);
                if (IsLoaded(key)) Unload(key, log);
                if (!Load(key, file, log)) throw new MicroWinException("The registry hive " + file + " could not be opened.");
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(key, true))
                    {
                        if (root == null) throw new MicroWinException("The registry hive " + file + " could not be opened for writing.");
                        foreach (OfflineRegEdit e in mine)
                        {
                            try
                            {
                                string how = "";
                                try { ApplyOne(root, e); }
                                catch (UnauthorizedAccessException) { ApplyProtected(key, e); how = "  (protected key)"; }
                                catch (System.Security.SecurityException) { ApplyProtected(key, e); how = "  (protected key)"; }
                                if (log != null) log("  reg: " + e + how);
                            }
                            catch (Exception ex)
                            {
                                failed++;
                                if (log != null) log("  reg FAILED: " + e + " (" + ex.Message + ")");
                            }
                        }
                    }
                }
                finally
                {
                    if (!Unload(key, log)) failed++;
                }
            }
            return failed;
        }

        private static void ApplyOne(RegistryKey root, OfflineRegEdit e)
        {
            if (e.Delete && e.Name == null)
            {
                // DeleteSubKeyTree quietly skips a key it may not open for writing, and stops with an ArgumentException at such a
                // subkey: make sure the key is really gone
                try { root.DeleteSubKeyTree(e.Path, false); }
                catch (ArgumentException) { }
                bool left;
                try { using (RegistryKey k = root.OpenSubKey(e.Path, false)) left = k != null; }
                catch (System.Security.SecurityException) { left = true; }
                if (left) throw new UnauthorizedAccessException("Access to the registry key " + e.Path + " is denied.");
            }
            else if (e.Delete)
            {
                using (RegistryKey k = root.OpenSubKey(e.Path, true)) { if (k != null) k.DeleteValue(e.Name, false); }
            }
            else
            {
                using (RegistryKey k = root.CreateSubKey(e.Path)) k.SetValue(e.Name, e.Value, e.Kind);
            }
        }

        /// <summary>The same edit for a key whose permissions refuse administrators (only TrustedInstaller may change it).</summary>
        private static void ApplyProtected(string hiveKey, OfflineRegEdit e)
        {
            string path = hiveKey + "\\" + e.Path;
            if (e.Delete && e.Name == null) BackupRestoreRegistry.DeleteKeyTree(path);
            else if (e.Delete) BackupRestoreRegistry.DeleteValue(path, e.Name);
            else BackupRestoreRegistry.SetValue(path, e.Name, e.Value, e.Kind);
        }
    }

    // ==================== SHORTCUTS (.lnk) ====================
    internal static class ShellLink
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr findData, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int cch, out int icon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pathRel, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        /// <summary>Creates a shortcut; the target may be a path that only exists on the installed system (e.g. C:\Program Files\...).</summary>
        public static void Create(string lnkPath, string target, string workingDir, string description, string iconPath)
        {
            object o = new CShellLink();
            try
            {
                IShellLinkW l = (IShellLinkW)o;
                l.SetPath(target);
                if (!string.IsNullOrEmpty(workingDir)) l.SetWorkingDirectory(workingDir);
                if (!string.IsNullOrEmpty(description)) l.SetDescription(description);
                if (!string.IsNullOrEmpty(iconPath)) l.SetIconLocation(iconPath, 0);
                ((IPersistFile)o).Save(lnkPath, true);
            }
            finally { Marshal.FinalReleaseComObject(o); }
        }

        /// <summary>The raw target path stored in a shortcut.</summary>
        public static string ReadTarget(string lnkPath)
        {
            object o = new CShellLink();
            try
            {
                ((IPersistFile)o).Load(lnkPath, 0);
                StringBuilder sb = new StringBuilder(1024);
                ((IShellLinkW)o).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
                return sb.ToString();
            }
            finally { Marshal.FinalReleaseComObject(o); }
        }
    }

    // ==================== DRIVER PACKAGES ====================
    internal static class InfFile
    {
        /// <summary>The Class= value of an INF's [Version] section ("" when missing).</summary>
        public static string ReadClass(string infPath)
        {
            string text;
            try { text = File.ReadAllText(infPath); } catch { return ""; }
            bool inVersion = false;
            foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string l = raw;
                int sc = l.IndexOf(';');
                if (sc >= 0) l = l.Substring(0, sc);
                l = l.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("[", StringComparison.Ordinal))
                {
                    inVersion = l.Equals("[Version]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inVersion) continue;
                int eq = l.IndexOf('=');
                if (eq <= 0) continue;
                if (l.Substring(0, eq).Trim().Equals("Class", StringComparison.OrdinalIgnoreCase))
                    return l.Substring(eq + 1).Trim().Trim('"').Trim();
            }
            return "";
        }

        /// <summary>Storage controller drivers - the ones Windows Setup needs to see the disks.</summary>
        public static bool IsStorageClass(string cls)
        {
            return string.Equals(cls, "SCSIAdapter", StringComparison.OrdinalIgnoreCase) || string.Equals(cls, "HDC", StringComparison.OrdinalIgnoreCase);
        }
    }

    // ==================== MICROWIN ====================
    internal sealed class MicroWinOptions
    {
        public string IsoPath;
        public int ImageIndex;
        public string OutputIso;
        public string WorkDir;
        public string Lang = "en";
        public string WinForgeExe;           // copied into the image when CopyWinForge

        public bool RemoveApps = true;
        public bool RemoveLegacyComponents = true;
        public bool DisableRecall = true;
        public bool NoOneDrive = true;
        public bool BlockSponsoredApps = true;
        public bool BypassRequirements = true;
        public bool DisableAutoEncryption = true;
        public bool DisableReservedStorage = true;
        public bool SkipPrivacyQuestions = true;
        public bool LocalAccount;
        public string UserName = "";
        public string Password = "";
        public bool CopyWinForge = true;
        public string DriverFolder;          // null = none
        public bool ExportHostDrivers;
        public bool CleanupComponents = true;

        public MicroWinOptions Clone() { return (MicroWinOptions)MemberwiseClone(); }
    }

    internal enum MicroWinResult { Success, Cancelled, Failed }

    internal sealed class MicroWinException : Exception
    {
        public MicroWinException(string message) : base(message) { }
    }

    internal static class MicroWinEngine
    {
        /// <summary>Optional components removed with "legacy components": all deprecated and re-addable from Settings > Optional features.</summary>
        public static readonly string[] LegacyCapabilities =
        {
            "Browser.InternetExplorer", "MathRecognizer", "App.StepsRecorder", "Microsoft.Windows.WordPad",
            "Media.WindowsMediaPlayer", "Microsoft.Wallpapers.Extended", "XPS.Viewer", "App.Support.QuickAssist"
        };

        public const string ProgramDir = @"Program Files\WinForge";
        public const string InstalledExe = @"C:\Program Files\WinForge\WinForge.exe";
        public const long GB = 1024L * 1024 * 1024;

        /// <summary>The work folder always has this name and carries a marker file; only such a folder is ever deleted.</summary>
        public const string WorkFolderName = "WinForge-MicroWin";
        public const string MarkerName = "winforge-microwin.marker";

        private static readonly string[] ReservedAccountNames =
        {
            "administrator", "administrators", "guest", "guests", "users", "defaultaccount", "wdagutilityaccount", "defaultuser0",
            "system", "none", "everyone", "trustedinstaller", "network", "local", "localsystem", "networkservice", "localservice"
        };

        public static string DefaultWorkDir()
        {
            string root = Path.GetPathRoot(Environment.SystemDirectory);
            return WorkDirIn(string.IsNullOrEmpty(root) ? @"C:\" : root);
        }

        /// <summary>The work folder inside a folder or drive the user picked.</summary>
        public static string WorkDirIn(string parent)
        {
            string p = parent ?? "";
            if (string.Equals(Path.GetFileName(p.TrimEnd('\\')), WorkFolderName, StringComparison.OrdinalIgnoreCase)) return p.TrimEnd('\\');
            return Path.Combine(p, WorkFolderName);
        }

        /// <summary>Null when the work folder may be used (and later deleted), else an English reason.</summary>
        public static string CheckWorkDir(string workDir, string lang)
        {
            string full;
            try { full = Path.GetFullPath(workDir ?? "").TrimEnd('\\'); }
            catch (Exception ex) { return Loc.T(lang, "Invalid work folder: ", "Geçersiz çalışma klasörü: ", "工作文件夹无效：") + ex.Message; }
            if (full.Length <= 3 || !string.Equals(Path.GetFileName(full), WorkFolderName, StringComparison.OrdinalIgnoreCase))
                return string.Format(Loc.T(lang, "The work folder must be a folder named {0}.", "Çalışma klasörünün adı {0} olmalı.", "工作文件夹必须命名为 {0}。"), WorkFolderName);
            try
            {
                if (Directory.Exists(full) && !File.Exists(Path.Combine(full, MarkerName)) && Directory.GetFileSystemEntries(full).Length > 0)
                    return string.Format(Loc.T(lang, "{0} already exists and was not made by WinForge — choose another location.",
                        "{0} zaten var ve WinForge tarafından oluşturulmamış — başka bir konum seçin.",
                        "{0} 已存在且并非由 WinForge 创建 — 请选择其他位置。"), full);
            }
            catch (Exception ex) { return Loc.T(lang, "The work folder cannot be read: ", "Çalışma klasörü okunamıyor: ", "无法读取工作文件夹：") + ex.Message; }
            return null;
        }

        /// <summary>
        /// Free space the work folder needs. The peak is the serviced image plus its re-export (about twice the image) next to the
        /// copied media; measured: 15.7 GB with an 8.1 GB ISO (Windows 11 26H2), the new ISO written to the same drive.
        /// </summary>
        public static long RequiredWorkBytes(long isoBytes) { return Math.Max(0, isoBytes) * 2 + 10 * GB; }

        public static string DefaultOutputName(WimImageInfo img)
        {
            if (img == null) return "MicroWin.iso";
            string ed = img.EditionId.Length > 0 ? img.EditionId : ("Index" + img.Index);
            string lang = img.DefaultLanguage.Length > 0 ? "-" + img.DefaultLanguage : "";
            return "MicroWin-Win11-" + img.Build + "-" + ed + lang + ".iso";
        }

        /// <summary>Windows local account names: 1-20 characters, none of " / \ [ ] : ; | = , + * ? &lt; &gt; @, not only dots/spaces, not a built-in name.</summary>
        public static bool IsValidAccountName(string name, string lang, out string reason)
        {
            reason = null;
            string n = name ?? "";
            if (n.Trim().Length == 0) { reason = Loc.T(lang, "Enter a user name.", "Bir kullanıcı adı girin.", "请输入用户名。"); return false; }
            if (n.Length > 20) { reason = Loc.T(lang, "The user name can have at most 20 characters.", "Kullanıcı adı en fazla 20 karakter olabilir.", "用户名最多 20 个字符。"); return false; }
            if (n != n.Trim()) { reason = Loc.T(lang, "The user name cannot start or end with a space.", "Kullanıcı adı boşlukla başlayamaz veya bitemez.", "用户名不能以空格开头或结尾。"); return false; }
            foreach (char c in n)
                if (c < 32 || "\"/\\[]:;|=,+*?<>@%".IndexOf(c) >= 0)
                {
                    reason = Loc.T(lang, "The user name cannot contain ", "Kullanıcı adında şu karakter olamaz: ", "用户名不能包含：") + (c < 32 ? "control characters" : c.ToString()) + "  ( \" / \\ [ ] : ; | = , + * ? < > @ % )";
                    return false;
                }
            if (n.Trim('.', ' ').Length == 0 || n.EndsWith(".", StringComparison.Ordinal))
            { reason = Loc.T(lang, "The user name cannot end with a dot.", "Kullanıcı adı nokta ile bitemez.", "用户名不能以句点结尾。"); return false; }
            foreach (string r in ReservedAccountNames)
                if (string.Equals(n, r, StringComparison.OrdinalIgnoreCase))
                { reason = Loc.T(lang, "This name is reserved by Windows — choose another one.", "Bu ad Windows'a ayrılmış — başka bir ad seçin.", "此名称为 Windows 保留 — 请换一个。"); return false; }
            return true;
        }

        /// <summary>The answer file's &lt;Value&gt; for PlainText=false: Base64 of UTF-16LE (password + "Password").</summary>
        internal static string EncodeUnattendPassword(string password)
        {
            return Convert.ToBase64String(Encoding.Unicode.GetBytes((password ?? "") + "Password"));
        }

        /// <summary>
        /// autounattend.xml for the ISO root, or null when no answer file is wanted. Only the oobeSystem pass is configured,
        /// so Setup's own pages (language, product key, disk) stay interactive and nothing is ever erased automatically.
        /// </summary>
        public static string BuildUnattend(MicroWinOptions o)
        {
            bool account = o.LocalAccount && !string.IsNullOrEmpty(o.UserName);
            if (!o.SkipPrivacyQuestions && !account) return null;
            const string ns = "urn:schemas-microsoft-com:unattend";
            const string wcm = "http://schemas.microsoft.com/WMIConfig/2002/State";
            XmlWriterSettings ws = new XmlWriterSettings();
            ws.Indent = true;
            ws.Encoding = new UTF8Encoding(false);
            StringBuilder sb = new StringBuilder();
            using (StringWriter sw = new Utf8StringWriter(sb))
            using (XmlWriter w = XmlWriter.Create(sw, ws))
            {
                w.WriteStartDocument();
                w.WriteStartElement("unattend", ns);
                w.WriteAttributeString("xmlns", "wcm", null, wcm);
                w.WriteStartElement("settings", ns);
                w.WriteAttributeString("pass", "oobeSystem");
                w.WriteStartElement("component", ns);
                w.WriteAttributeString("name", "Microsoft-Windows-Shell-Setup");
                w.WriteAttributeString("processorArchitecture", "amd64");
                w.WriteAttributeString("publicKeyToken", "31bf3856ad364e35");
                w.WriteAttributeString("language", "neutral");
                w.WriteAttributeString("versionScope", "nonSxS");

                w.WriteStartElement("OOBE", ns);
                if (o.SkipPrivacyQuestions)
                {
                    w.WriteElementString("HideEULAPage", ns, "true");
                    w.WriteElementString("HideOEMRegistrationScreen", ns, "true");
                }
                if (account)
                {
                    w.WriteElementString("HideOnlineAccountScreens", ns, "true");
                    w.WriteElementString("HideWirelessSetupInOOBE", ns, "true");   // the account is local: no network page
                }
                if (o.SkipPrivacyQuestions) w.WriteElementString("ProtectYourPC", ns, "3");
                w.WriteEndElement(); // OOBE

                if (account)
                {
                    w.WriteStartElement("UserAccounts", ns);
                    w.WriteStartElement("LocalAccounts", ns);
                    w.WriteStartElement("LocalAccount", ns);
                    w.WriteAttributeString("action", wcm, "add");
                    w.WriteElementString("Name", ns, o.UserName);
                    w.WriteElementString("DisplayName", ns, o.UserName);
                    w.WriteElementString("Group", ns, "Administrators");
                    w.WriteStartElement("Password", ns);
                    w.WriteElementString("Value", ns, EncodeUnattendPassword(o.Password));
                    w.WriteElementString("PlainText", ns, "false");
                    w.WriteEndElement(); // Password
                    w.WriteEndElement(); // LocalAccount
                    w.WriteEndElement(); // LocalAccounts
                    w.WriteEndElement(); // UserAccounts
                }
                w.WriteEndElement(); // component
                w.WriteEndElement(); // settings
                w.WriteEndElement(); // unattend
                w.WriteEndDocument();
            }
            return sb.ToString();
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public Utf8StringWriter(StringBuilder sb) : base(sb, CultureInfo.InvariantCulture) { }
            public override Encoding Encoding { get { return new UTF8Encoding(false); } }
        }

        /// <summary>Registry changes made inside the image (and the Setup environment) for the chosen options.</summary>
        public static List<OfflineRegEdit> PlanRegistry(MicroWinOptions o)
        {
            List<OfflineRegEdit> r = new List<OfflineRegEdit>();
            const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
            if (o.BlockSponsoredApps)
            {
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1));
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Policies\Microsoft\Windows\CloudContent", "DisableConsumerAccountStateContent", 1));
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Microsoft\Windows\CurrentVersion\Communications", "ConfigureChatAutoInstall", 0));
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Policies\Microsoft\Windows\Windows Chat", "ChatIcon", 3));
                r.Add(OfflineRegEdit.DeleteKey(OfflineHive.Software, @"Microsoft\WindowsUpdate\Orchestrator\UScheduler_Oobe\OutlookUpdate"));
                r.Add(OfflineRegEdit.DeleteKey(OfflineHive.Software, @"Microsoft\WindowsUpdate\Orchestrator\UScheduler_Oobe\DevHomeUpdate"));
                string[] off =
                {
                    "ContentDeliveryAllowed", "FeatureManagementEnabled", "OemPreInstalledAppsEnabled", "PreInstalledAppsEnabled",
                    "PreInstalledAppsEverEnabled", "SilentInstalledAppsEnabled", "SoftLandingEnabled", "SubscribedContentEnabled",
                    "SubscribedContent-310093Enabled", "SubscribedContent-338387Enabled", "SubscribedContent-338388Enabled",
                    "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled",
                    "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled", "SystemPaneSuggestionsEnabled"
                };
                foreach (string v in off) r.Add(OfflineRegEdit.Dword(OfflineHive.DefaultUser, cdm, v, 0));
                r.Add(OfflineRegEdit.Dword(OfflineHive.DefaultUser, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0));
            }
            if (o.DisableRecall)
            {
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1));
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0));
            }
            if (o.NoOneDrive)
            {
                r.Add(OfflineRegEdit.DeleteValue(OfflineHive.DefaultUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDriveSetup"));
                r.Add(OfflineRegEdit.DeleteValue(OfflineHive.DefaultUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "OneDriveSetup"));
            }
            if (o.BypassRequirements)
            {
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Microsoft\Windows\CurrentVersion\OOBE", "BypassNRO", 1));
                foreach (OfflineHive h in new OfflineHive[] { OfflineHive.DefaultUser, OfflineHive.DefaultProfile })
                {
                    r.Add(OfflineRegEdit.Dword(h, @"Control Panel\UnsupportedHardwareNotificationCache", "SV1", 0));
                    r.Add(OfflineRegEdit.Dword(h, @"Control Panel\UnsupportedHardwareNotificationCache", "SV2", 0));
                }
                foreach (string v in new string[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassStorageCheck", "BypassCPUCheck" })
                    r.Add(OfflineRegEdit.Dword(OfflineHive.SetupSystem, @"Setup\LabConfig", v, 1));
                r.Add(OfflineRegEdit.Dword(OfflineHive.SetupSystem, @"Setup\MoSetup", "AllowUpgradesWithUnsupportedTPMOrCPU", 1));
                // the installed system keeps accepting in-place upgrades (setup.exe from a newer ISO) on the same PC
                r.Add(OfflineRegEdit.Dword(OfflineHive.System, @"Setup\MoSetup", "AllowUpgradesWithUnsupportedTPMOrCPU", 1));
            }
            if (o.DisableAutoEncryption)
                r.Add(OfflineRegEdit.Dword(OfflineHive.System, @"ControlSet001\Control\BitLocker", "PreventDeviceEncryption", 1));
            if (o.DisableReservedStorage)
                r.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves", 0));
            return r;
        }

        /// <summary>Provisioned packages to remove: the Debloat tab's preselected (safe) set, matched by package family name.</summary>
        public static List<string> SelectApps(List<KeyValuePair<string, string>> provisioned)
        {
            HashSet<string> remove = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BloatAppItem b in DebloatEngine.BuildCatalog()) if (b.DefaultSafeBloat) remove.Add(b.PackageName);
            List<string> r = new List<string>();
            foreach (KeyValuePair<string, string> p in provisioned)
                if (remove.Contains(p.Key) && !r.Contains(p.Value)) r.Add(p.Value);
            return r;
        }

        /// <summary>Installed capabilities whose name (the part before "~") is on the legacy list.</summary>
        public static List<string> SelectCapabilities(List<KeyValuePair<string, string>> capabilities)
        {
            List<string> r = new List<string>();
            foreach (KeyValuePair<string, string> c in capabilities)
            {
                if (!c.Value.Equals("Installed", StringComparison.OrdinalIgnoreCase)) continue;
                int t = c.Key.IndexOf('~');
                string name = t > 0 ? c.Key.Substring(0, t) : c.Key;
                foreach (string l in LegacyCapabilities)
                    if (name.Equals(l, StringComparison.OrdinalIgnoreCase)) { r.Add(c.Key); break; }
            }
            return r;
        }

        /// <summary>Checks everything that can be checked before the long build. Returns null when fine, else an English reason.</summary>
        public static string Validate(MicroWinOptions o, WimImageInfo img, long isoBytes)
        {
            if (o == null) return "no options";
            string L = o.Lang;
            CultureInfo ci = Loc.Culture(L);
            if (string.IsNullOrEmpty(o.IsoPath) || !File.Exists(o.IsoPath)) return Loc.T(L, "The source ISO was not found.", "Kaynak ISO bulunamadı.", "找不到源 ISO。");
            if (img == null || img.Index != o.ImageIndex) return Loc.T(L, "Choose a Windows edition first.", "Önce bir Windows sürümü seçin.", "请先选择 Windows 版本。");
            if (!img.IsX64) return string.Format(Loc.T(L, "MicroWin builds 64-bit (x64) Windows 11 ISOs; this edition is {0}.", "MicroWin 64 bit (x64) Windows 11 ISO'ları oluşturur; bu sürüm {0}.", "MicroWin 仅支持 64 位 (x64) Windows 11；此版本为 {0}。"), img.ArchName);
            if (!img.IsClient || !img.IsWindows11) return string.Format(Loc.T(L, "This is not a Windows 11 image (version {0}).", "Bu bir Windows 11 görüntüsü değil (sürüm {0}).", "这不是 Windows 11 映像（版本 {0}）。"), img.VersionText);
            if (string.IsNullOrEmpty(o.OutputIso) || !o.OutputIso.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return Loc.T(L, "Choose where to save the new ISO.", "Yeni ISO'nun kayıt yerini seçin.", "请选择新 ISO 的保存位置。");
            string outFull, isoFull, workFull;
            try { outFull = Path.GetFullPath(o.OutputIso); isoFull = Path.GetFullPath(o.IsoPath); workFull = Path.GetFullPath(o.WorkDir ?? "").TrimEnd('\\'); }
            catch (Exception ex) { return Loc.T(L, "Invalid path: ", "Geçersiz yol: ", "路径无效：") + ex.Message; }
            if (string.Equals(outFull, isoFull, StringComparison.OrdinalIgnoreCase)) return Loc.T(L, "The new ISO cannot overwrite the source ISO.", "Yeni ISO kaynak ISO'nun üzerine yazılamaz.", "新 ISO 不能覆盖源 ISO。");
            string outDir = Path.GetDirectoryName(outFull);
            if (string.IsNullOrEmpty(outDir) || !Directory.Exists(outDir)) return Loc.T(L, "The folder for the new ISO does not exist.", "Yeni ISO için seçilen klasör yok.", "新 ISO 的目标文件夹不存在。");
            string workWhy = CheckWorkDir(workFull, L);
            if (workWhy != null) return workWhy;
            if (outFull.StartsWith(workFull + "\\", StringComparison.OrdinalIgnoreCase)) return Loc.T(L, "Save the new ISO outside the work folder.", "Yeni ISO'yu çalışma klasörünün dışına kaydedin.", "请将新 ISO 保存在工作文件夹之外。");
            if (isoFull.StartsWith(workFull + "\\", StringComparison.OrdinalIgnoreCase)) return Loc.T(L, "The source ISO cannot be inside the work folder.", "Kaynak ISO çalışma klasörünün içinde olamaz.", "源 ISO 不能位于工作文件夹内。");
            DriveInfo wd, od;
            try { wd = new DriveInfo(Path.GetPathRoot(workFull)); od = new DriveInfo(Path.GetPathRoot(outFull)); }
            catch (Exception ex) { return Loc.T(L, "Invalid drive: ", "Geçersiz sürücü: ", "磁盘无效：") + ex.Message; }
            if (!wd.IsReady || wd.DriveType != DriveType.Fixed || !string.Equals(wd.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                return string.Format(Loc.T(L, "The work folder must be on a local NTFS drive ({0} is not).", "Çalışma klasörü yerel bir NTFS sürücüde olmalı ({0} değil).", "工作文件夹必须位于本地 NTFS 磁盘（{0} 不是）。"), wd.Name);
            long needWork = RequiredWorkBytes(isoBytes);
            if (wd.AvailableFreeSpace < needWork)
                return string.Format(ci, Loc.T(L, "Not enough free space on {0}: {1:0.0} GB free, about {2:0} GB needed.", "{0} sürücüsünde yeterli boş alan yok: {1:0.0} GB boş, yaklaşık {2:0} GB gerekli.", "{0} 可用空间不足：剩余 {1:0.0} GB，约需 {2:0} GB。"), wd.Name, wd.AvailableFreeSpace / (double)GB, needWork / (double)GB);
            if (!od.IsReady) return Loc.T(L, "The drive for the new ISO is not ready.", "Yeni ISO için seçilen sürücü hazır değil.", "新 ISO 的目标磁盘未就绪。");
            if (string.Equals(od.DriveFormat, "FAT32", StringComparison.OrdinalIgnoreCase) && isoBytes > 4L * GB - 1)
                return Loc.T(L, "The new ISO is larger than 4 GB and cannot be saved on a FAT32 drive.", "Yeni ISO 4 GB'tan büyük; FAT32 sürücüye kaydedilemez.", "新 ISO 大于 4 GB，无法保存到 FAT32 磁盘。");
            if (!string.Equals(od.Name, wd.Name, StringComparison.OrdinalIgnoreCase) && od.AvailableFreeSpace < isoBytes + GB)
                return string.Format(ci, Loc.T(L, "Not enough free space on {0} for the new ISO ({1:0.0} GB free).", "{0} sürücüsünde yeni ISO için yeterli alan yok ({1:0.0} GB boş).", "{0} 空间不足以保存新 ISO（剩余 {1:0.0} GB）。"), od.Name, od.AvailableFreeSpace / (double)GB);
            try
            {
                string probe = Path.Combine(outDir, ".winforge-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, new byte[0]);
                File.Delete(probe);
            }
            catch { return Loc.T(L, "WinForge cannot write to the folder for the new ISO — choose another one.", "WinForge yeni ISO için seçilen klasöre yazamıyor — başka bir klasör seçin.", "WinForge 无法写入新 ISO 的目标文件夹 — 请另选文件夹。"); }
            if (o.LocalAccount)
            {
                string why;
                if (!IsValidAccountName(o.UserName, L, out why)) return why;
                if ((o.Password ?? "").Length > 127) return Loc.T(L, "The password can have at most 127 characters.", "Parola en fazla 127 karakter olabilir.", "密码最多 127 个字符。");
            }
            if (!string.IsNullOrEmpty(o.DriverFolder) && !Directory.Exists(o.DriverFolder)) return Loc.T(L, "The driver folder was not found.", "Sürücü klasörü bulunamadı.", "找不到驱动文件夹。");
            if (o.CopyWinForge && (string.IsNullOrEmpty(o.WinForgeExe) || !File.Exists(o.WinForgeExe))) return Loc.T(L, "WinForge.exe was not found for copying.", "Kopyalanacak WinForge.exe bulunamadı.", "找不到要复制的 WinForge.exe。");
            return null;
        }

        // ---------------------------------------------------------------- build
        private sealed class Ctx
        {
            public MicroWinOptions O;
            public Action<string> Log;
            public Func<bool> Cancelled;
            public Action<double, string> Progress;
            public string SourceRoot;          // mounted source ISO, e.g. "E:\"
            public bool SourceAttachedByUs;
            public string MountedDir;          // image currently mounted with DISM
            public string Work, Media, Mount, WorkWim;
            public bool WorkCreated;           // this run made the work folder (only then is it removed)
            public bool OutputWritten;         // this run wrote OutputIso (only then is it removed after a failure)
            public double StepStart, StepSpan, Within;
            public string StepTitle = "";
            public int Warnings;
        }

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint flags);
        private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

        private static string T(Ctx c, string en, string tr, string zh) { return Loc.T(c.O.Lang, en, tr, zh); }

        private static void Step(Ctx c, double start, double span, string title)
        {
            if (c.Cancelled != null && c.Cancelled()) throw new OperationCanceledException();
            c.StepStart = start; c.StepSpan = span; c.StepTitle = title; c.Within = 0;
            if (c.Log != null) c.Log("[MicroWin] " + title + FreeNote(c.Work));
            Report(c, 0);
        }

        /// <summary>Progress never moves backwards, also when one step runs several DISM operations.</summary>
        private static void Report(Ctx c, double within)
        {
            c.Within = Math.Max(c.Within, Math.Max(0, Math.Min(1, within)));
            if (c.Progress != null) c.Progress(Math.Min(1.0, c.StepStart + c.StepSpan * c.Within), c.StepTitle);
        }

        private static string FreeNote(string dir)
        {
            try { return string.Format(CultureInfo.InvariantCulture, "  ({0:0.0} GB free)", new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace / (double)GB); }
            catch { return ""; }
        }

        private static int Dism(Ctx c, string args, int timeoutMs)
        {
            return DismTool.Run(args, c.Log, c.Cancelled, delegate(double p) { Report(c, p); }, null, timeoutMs);
        }

        private static string DismCapture(Ctx c, string args, int timeoutMs, out int rc)
        {
            StringBuilder sb = new StringBuilder();
            rc = DismTool.Run(args, c.Log, c.Cancelled, null, sb, timeoutMs);
            return sb.ToString();
        }

        private static void CheckCancel(Ctx c, int rc)
        {
            if (rc == WinNative.ExitCancelled || (c.Cancelled != null && c.Cancelled())) throw new OperationCanceledException();
        }

        private static void Warn(Ctx c, string msg)
        {
            c.Warnings++;
            if (c.Log != null) c.Log("[MicroWin] WARNING: " + msg);
        }

        private static string Q(string p) { return "\"" + p + "\""; }

        /// <summary>
        /// Builds the MicroWin ISO. The PC itself is never changed: everything happens on a copy of the ISO in the work folder,
        /// which is removed at the end (also after errors or Stop). Requires administrator rights (DISM).
        /// </summary>
        public static MicroWinResult Build(MicroWinOptions options, Action<string> log, Action<double, string> progress, Func<bool> cancelled, out string outputIso)
        {
            outputIso = null;
            Ctx c = new Ctx();
            c.O = options.Clone();
            c.Log = log;
            c.Cancelled = cancelled;
            c.Progress = progress;
            c.Work = Path.GetFullPath(string.IsNullOrEmpty(c.O.WorkDir) ? DefaultWorkDir() : c.O.WorkDir);
            c.Media = Path.Combine(c.Work, "media");
            c.Mount = Path.Combine(c.Work, "mount");
            c.WorkWim = Path.Combine(c.Work, "install.wim");
            bool ok = false, wasCancelled = false;
            DateTime started = DateTime.Now;
            try { SetThreadExecutionState(EsContinuous | EsSystemRequired); } catch { }
            try
            {
                if (!WinNative.IsAdministrator()) throw new MicroWinException("MicroWin needs administrator rights (DISM). Click 'Admin' and try again.");
                BuildCore(c);
                outputIso = c.O.OutputIso;
                ok = true;
                return MicroWinResult.Success;
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
                if (log != null) log("[MicroWin] Stopped by user - cleaning up.");
                return MicroWinResult.Cancelled;
            }
            catch (Exception ex)
            {
                Log.Error("microwin", ex);
                if (log != null) log("[MicroWin] FAILED: " + (ex is MicroWinException ? ex.Message : ex.GetType().Name + ": " + ex.Message));
                return MicroWinResult.Failed;
            }
            finally
            {
                Cleanup(c, !ok);
                try { SetThreadExecutionState(EsContinuous); } catch { }
                if (log != null)
                {
                    TimeSpan el = DateTime.Now - started;
                    log(string.Format(CultureInfo.InvariantCulture, "[MicroWin] {0} after {1:0} min {2:00} s{3}.",
                        ok ? "Finished" : (wasCancelled ? "Stopped" : "Ended with an error"), Math.Floor(el.TotalMinutes), el.Seconds,
                        c.Warnings > 0 ? ", " + c.Warnings + " warning(s) - see above" : ""));
                }
            }
        }

        private static void BuildCore(Ctx c)
        {
            MicroWinOptions o = c.O;
            long isoBytes = new FileInfo(o.IsoPath).Length;

            // 1. leftovers of an interrupted run (only ever inside a marked WinForge-MicroWin folder)
            Step(c, 0.00, 0.01, T(c, "Preparing the work folder...", "Çalışma klasörü hazırlanıyor...", "正在准备工作文件夹..."));
            string workWhy = CheckWorkDir(c.Work, c.O.Lang);
            if (workWhy != null) throw new MicroWinException(workWhy);
            CleanStale(c);
            Directory.CreateDirectory(c.Work);
            c.WorkCreated = true;
            File.WriteAllText(Path.Combine(c.Work, MarkerName), "WinForge MicroWin work folder - safe to delete.\r\n");
            Directory.CreateDirectory(c.Media);
            Directory.CreateDirectory(c.Mount);

            // 2. open the ISO and check the edition
            Step(c, 0.01, 0.01, T(c, "Opening the ISO...", "ISO açılıyor...", "正在打开 ISO..."));
            c.SourceRoot = DiskImage.Attach(o.IsoPath, out c.SourceAttachedByUs, c.Log);
            string srcImage = FindInstallImage(c.SourceRoot);
            if (srcImage == null) throw new MicroWinException("This ISO has no sources\\install.wim or install.esd - it is not a Windows installation ISO.");
            if (!File.Exists(Path.Combine(c.SourceRoot, @"sources\boot.wim"))) throw new MicroWinException("This ISO has no sources\\boot.wim.");
            if (!File.Exists(Path.Combine(c.SourceRoot, @"efi\microsoft\boot\efisys.bin"))) throw new MicroWinException("This ISO has no UEFI boot image (efi\\microsoft\\boot\\efisys.bin).");
            WimImageInfo img = null;
            foreach (WimImageInfo w in WimInfo.Read(srcImage)) if (w.Index == o.ImageIndex) img = w;
            string why = Validate(o, img, isoBytes);
            if (why != null) throw new MicroWinException(why);
            c.Log("[MicroWin] Source: " + img.Title + " · " + img.VersionText + " · " + img.ArchName + " · " + img.DefaultLanguage + " (index " + img.Index + " of " + Path.GetFileName(srcImage) + ")");
            string label = null;
            try { label = new DriveInfo(c.SourceRoot).VolumeLabel; } catch { }

            // 3. copy the installation media (everything except the big install image)
            Step(c, 0.02, 0.05, T(c, "Copying the installation files...", "Kurulum dosyaları kopyalanıyor...", "正在复制安装文件..."));
            CopyMedia(c, c.SourceRoot, c.Media);

            // 4. export the chosen edition (WIM or ESD) into a working image
            Step(c, 0.07, 0.10, T(c, "Extracting the chosen edition...", "Seçilen sürüm çıkarılıyor...", "正在提取所选版本..."));
            int rc = Dism(c, "/Export-Image /SourceImageFile:" + Q(srcImage) + " /SourceIndex:" + o.ImageIndex + " /DestinationImageFile:" + Q(c.WorkWim) + " /Compress:fast", 7200000);
            CheckCancel(c, rc);
            if (rc != 0 || !File.Exists(c.WorkWim)) throw new MicroWinException("DISM could not extract the edition (exit " + rc + ").");
            if (c.SourceAttachedByUs) { DiskImage.Detach(o.IsoPath, c.Log); c.SourceAttachedByUs = false; }
            c.SourceRoot = null;

            // 5. mount it
            Step(c, 0.17, 0.08, T(c, "Mounting the Windows image...", "Windows görüntüsü bağlanıyor...", "正在挂载 Windows 映像..."));
            Mount(c, c.WorkWim, 1, c.Mount);

            // 6. preinstalled apps
            if (o.RemoveApps)
            {
                Step(c, 0.25, 0.06, T(c, "Removing preinstalled apps...", "Önyüklü uygulamalar kaldırılıyor...", "正在移除预装应用..."));
                string txt = DismCapture(c, "/Image:" + Q(c.Mount) + " /Get-ProvisionedAppxPackages", 1800000, out rc);
                CheckCancel(c, rc);
                if (rc != 0) Warn(c, "could not list the preinstalled apps (exit " + rc + ").");
                else
                {
                    List<string> apps = SelectApps(DismTool.ParseProvisionedApps(txt));
                    c.Log("[MicroWin] " + apps.Count + " preinstalled app(s) to remove.");
                    for (int i = 0; i < apps.Count; i++)
                    {
                        Report(c, (double)i / Math.Max(1, apps.Count));
                        rc = DismTool.Run("/Image:" + Q(c.Mount) + " /Remove-ProvisionedAppxPackage /PackageName:" + apps[i], c.Log, c.Cancelled, null, new StringBuilder(), 900000);
                        CheckCancel(c, rc);
                        if (rc == 0) c.Log("  removed " + apps[i]);
                        else Warn(c, "could not remove " + apps[i] + " (exit " + rc + ").");
                    }
                }
            }

            // 7. legacy optional components
            if (o.RemoveLegacyComponents)
            {
                Step(c, 0.31, 0.05, T(c, "Removing legacy components...", "Eski bileşenler kaldırılıyor...", "正在移除旧版组件..."));
                string txt = DismCapture(c, "/Image:" + Q(c.Mount) + " /Get-Capabilities", 1800000, out rc);
                CheckCancel(c, rc);
                if (rc != 0) Warn(c, "could not list the optional components (exit " + rc + ").");
                else
                {
                    List<string> caps = SelectCapabilities(DismTool.ParseCapabilities(txt));
                    c.Log("[MicroWin] " + caps.Count + " legacy component(s) to remove.");
                    for (int i = 0; i < caps.Count; i++)
                    {
                        Report(c, (double)i / Math.Max(1, caps.Count));
                        rc = DismTool.Run("/Image:" + Q(c.Mount) + " /Remove-Capability /CapabilityName:" + caps[i], c.Log, c.Cancelled, null, new StringBuilder(), 3600000);
                        CheckCancel(c, rc);
                        if (rc == 0 || rc == 3010) c.Log("  removed " + caps[i]);
                        else Warn(c, "could not remove " + caps[i] + " (exit " + rc + ").");
                    }
                }
            }

            // 8. Recall
            if (o.DisableRecall)
            {
                Step(c, 0.36, 0.01, T(c, "Turning off Recall...", "Recall kapatılıyor...", "正在关闭 Recall..."));
                string txt = DismCapture(c, "/Image:" + Q(c.Mount) + " /Get-FeatureInfo /FeatureName:Recall", 600000, out rc);
                CheckCancel(c, rc);
                string state = rc == 0 ? DismTool.ParseState(txt) : "";
                if (state.StartsWith("Enabled", StringComparison.OrdinalIgnoreCase) || state.StartsWith("Enable Pending", StringComparison.OrdinalIgnoreCase))
                {
                    rc = Dism(c, "/Image:" + Q(c.Mount) + " /Disable-Feature /FeatureName:Recall", 1800000);
                    CheckCancel(c, rc);
                    if (rc == 0 || rc == 3010) c.Log("  Recall turned off.");
                    else Warn(c, "could not turn off Recall (exit " + rc + ").");
                }
                else if (state.Length == 0) c.Log("  Recall is not part of this image.");
                else c.Log("  Recall is already off in this image (state: " + state + "); the policy keeps it off.");
            }

            // 9. drivers
            List<string> storageInfs = new List<string>();
            if (!string.IsNullOrEmpty(o.DriverFolder) || o.ExportHostDrivers)
            {
                Step(c, 0.37, 0.03, T(c, "Adding drivers...", "Sürücüler ekleniyor...", "正在添加驱动程序..."));
                List<string> folders = new List<string>();
                if (o.ExportHostDrivers)
                {
                    string exp = Path.Combine(c.Work, "pc-drivers");
                    Directory.CreateDirectory(exp);
                    rc = Dism(c, "/Online /Export-Driver /Destination:" + Q(exp), 3600000);
                    CheckCancel(c, rc);
                    if (rc == 0) folders.Add(exp); else Warn(c, "could not export this PC's drivers (exit " + rc + ").");
                }
                if (!string.IsNullOrEmpty(o.DriverFolder)) folders.Add(o.DriverFolder);
                foreach (string f in folders)
                {
                    string[] infs;
                    try { infs = Directory.GetFiles(f, "*.inf", SearchOption.AllDirectories); }
                    catch (Exception ex) { Warn(c, "the driver folder " + f + " cannot be read: " + ex.Message); continue; }
                    if (infs.Length == 0) { Warn(c, "no driver (.inf) files in " + f); continue; }
                    foreach (string inf in infs) if (InfFile.IsStorageClass(InfFile.ReadClass(inf))) storageInfs.Add(inf);
                    rc = Dism(c, "/Image:" + Q(c.Mount) + " /Add-Driver /Driver:" + Q(f) + " /Recurse", 3600000);
                    CheckCancel(c, rc);
                    if (rc != 0) Warn(c, "some drivers from " + f + " could not be added (exit " + rc + ").");
                }
            }

            // 10. registry
            List<OfflineRegEdit> edits = PlanRegistry(o);
            Step(c, 0.40, 0.02, T(c, "Applying settings to the image...", "Ayarlar görüntüye uygulanıyor...", "正在将设置写入映像..."));
            int failed = OfflineRegistry.Apply(c.Mount, edits, new OfflineHive[] { OfflineHive.Software, OfflineHive.System, OfflineHive.DefaultUser, OfflineHive.DefaultProfile }, c.Log);
            if (failed > 0) Warn(c, failed + " registry change(s) could not be made (see above).");

            // 11. WinForge on the new system
            if (o.CopyWinForge)
            {
                Step(c, 0.42, 0.01, T(c, "Adding WinForge to the image...", "WinForge görüntüye ekleniyor...", "正在将 WinForge 放入映像..."));
                CopyWinForgeInto(c);
            }

            // 12. component store
            if (o.CleanupComponents)
            {
                Step(c, 0.43, 0.18, T(c, "Cleaning up the component store (the longest step)...", "Bileşen deposu temizleniyor (en uzun adım)...", "正在清理组件存储（耗时最长的一步）..."));
                rc = Dism(c, "/Image:" + Q(c.Mount) + " /Cleanup-Image /StartComponentCleanup /ResetBase", 10800000);
                CheckCancel(c, rc);
                if (rc != 0) Warn(c, "the component store cleanup did not finish (exit " + rc + "); the image is fine, only larger.");
            }

            // 13. save the image
            Step(c, 0.61, 0.08, T(c, "Saving the Windows image...", "Windows görüntüsü kaydediliyor...", "正在保存 Windows 映像..."));
            rc = Dism(c, "/Unmount-Image /MountDir:" + Q(c.Mount) + " /Commit", 7200000);
            CheckCancel(c, rc);
            if (rc != 0) throw new MicroWinException("DISM could not save the image (exit " + rc + ").");
            c.MountedDir = null;

            // 14. recompress into the media folder (drops the removed files for good)
            Step(c, 0.69, 0.14, T(c, "Compressing the image...", "Görüntü sıkıştırılıyor...", "正在压缩映像..."));
            string finalWim = Path.Combine(c.Media, @"sources\install.wim");
            if (File.Exists(finalWim)) File.Delete(finalWim);
            rc = Dism(c, "/Export-Image /SourceImageFile:" + Q(c.WorkWim) + " /SourceIndex:1 /DestinationImageFile:" + Q(finalWim) + " /Compress:max", 7200000);
            CheckCancel(c, rc);
            if (rc != 0 || !File.Exists(finalWim)) throw new MicroWinException("DISM could not compress the image (exit " + rc + ").");
            File.Delete(c.WorkWim);

            // 15. Windows Setup environment (boot.wim, index 2)
            List<OfflineRegEdit> setupEdits = new List<OfflineRegEdit>();
            foreach (OfflineRegEdit e in edits) if (e.Hive == OfflineHive.SetupSystem) setupEdits.Add(e);
            if (setupEdits.Count > 0 || storageInfs.Count > 0)
            {
                Step(c, 0.83, 0.08, T(c, "Updating Windows Setup...", "Windows Kurulumu güncelleniyor...", "正在更新 Windows 安装程序..."));
                string bootWim = Path.Combine(c.Media, @"sources\boot.wim");
                List<WimImageInfo> bootImgs = WimInfo.Read(bootWim);
                int setupIndex = bootImgs.Count >= 2 ? 2 : 1;
                Mount(c, bootWim, setupIndex, c.Mount);
                if (setupEdits.Count > 0)
                {
                    int f2 = OfflineRegistry.Apply(c.Mount, setupEdits, new OfflineHive[] { OfflineHive.SetupSystem }, c.Log);
                    if (f2 > 0) throw new MicroWinException("Windows Setup could not be updated (" + f2 + " registry change(s) failed).");
                }
                foreach (string inf in storageInfs)
                {
                    rc = DismTool.Run("/Image:" + Q(c.Mount) + " /Add-Driver /Driver:" + Q(inf), c.Log, c.Cancelled, null, new StringBuilder(), 1800000);
                    CheckCancel(c, rc);
                    if (rc == 0) c.Log("  storage driver added to Setup: " + Path.GetFileName(inf));
                    else Warn(c, "could not add " + Path.GetFileName(inf) + " to Windows Setup (exit " + rc + ").");
                }
                rc = Dism(c, "/Unmount-Image /MountDir:" + Q(c.Mount) + " /Commit", 3600000);
                CheckCancel(c, rc);
                if (rc != 0) throw new MicroWinException("DISM could not save Windows Setup (exit " + rc + ").");
                c.MountedDir = null;
            }

            // 16. answer file
            string unattendPath = Path.Combine(c.Media, "autounattend.xml");
            string unattend = BuildUnattend(o);
            if (File.Exists(unattendPath)) File.Delete(unattendPath);
            if (unattend != null)
            {
                File.WriteAllText(unattendPath, unattend, new UTF8Encoding(false));
                c.Log("[MicroWin] Added autounattend.xml (" + (o.LocalAccount ? "local account '" + o.UserName + "'" : "no account") + (o.SkipPrivacyQuestions ? ", privacy questions skipped" : "") + ").");
            }

            // 17. write the ISO
            Step(c, 0.91, 0.06, T(c, "Writing the ISO...", "ISO yazılıyor...", "正在写入 ISO..."));
            string bios = Path.Combine(c.Media, @"boot\etfsboot.com");
            string efi = Path.Combine(c.Media, @"efi\microsoft\boot\efisys.bin");
            if (!File.Exists(bios)) { bios = null; c.Log("[MicroWin] No BIOS boot file on this ISO - the new ISO starts on UEFI PCs only."); }
            long size = IsoFile.Write(c.Media, o.OutputIso, string.IsNullOrEmpty(label) ? "WINFORGE_MICROWIN" : label, bios, efi, delegate(double p) { Report(c, p); }, c.Cancelled);
            if (size < 0) throw new OperationCanceledException();
            c.OutputWritten = true;

            // 18. verify it like a PC and like Windows would
            Step(c, 0.97, 0.03, T(c, "Checking the new ISO...", "Yeni ISO denetleniyor...", "正在校验新 ISO..."));
            Verify(c, img, bios, efi, unattend != null);
            Report(c, 1);
            c.Log(string.Format(CultureInfo.InvariantCulture, "[MicroWin] Ready: {0} ({1:0.00} GB)", o.OutputIso, size / (double)GB));
        }

        private static string FindInstallImage(string root)
        {
            foreach (string n in new string[] { "install.wim", "install.esd" })
            {
                string p = Path.Combine(root, "sources\\" + n);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static void Mount(Ctx c, string wim, int index, string dir)
        {
            if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0) throw new MicroWinException("The mount folder is not empty: " + dir);
            Directory.CreateDirectory(dir);
            c.MountedDir = dir;     // set first: a half-finished mount must be discarded too
            int rc = Dism(c, "/Mount-Image /ImageFile:" + Q(wim) + " /Index:" + index + " /MountDir:" + Q(dir), 3600000);
            CheckCancel(c, rc);
            if (rc != 0) throw new MicroWinException("DISM could not mount " + Path.GetFileName(wim) + " (exit " + rc + ").");
            if (!Directory.Exists(Path.Combine(dir, "Windows"))) throw new MicroWinException("The mounted image has no Windows folder.");
        }

        private static void CopyMedia(Ctx c, string srcRoot, string dstRoot)
        {
            List<string> files = new List<string>();
            long total = 0;
            string skipDir = Path.Combine(srcRoot, "sources").TrimEnd('\\') + "\\";
            foreach (string f in Directory.GetFiles(srcRoot, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(f).ToLowerInvariant();
                bool installImage = f.StartsWith(skipDir, StringComparison.OrdinalIgnoreCase) && f.IndexOf('\\', skipDir.Length) < 0 &&
                                    (name == "install.wim" || name == "install.esd" || name == "install.swm");
                if (installImage) continue;
                files.Add(f);
                total += new FileInfo(f).Length;
            }
            foreach (string d in Directory.GetDirectories(srcRoot, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(dstRoot, d.Substring(srcRoot.Length)));
            byte[] buf = new byte[4 << 20];
            long done = 0;
            foreach (string f in files)
            {
                if (c.Cancelled != null && c.Cancelled()) throw new OperationCanceledException();
                string dst = Path.Combine(dstRoot, f.Substring(srcRoot.Length));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                using (FileStream i = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                using (FileStream w = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    while ((n = i.Read(buf, 0, buf.Length)) > 0)
                    {
                        w.Write(buf, 0, n);
                        done += n;
                        Report(c, total > 0 ? (double)done / total : 1);
                    }
                }
                File.SetAttributes(dst, FileAttributes.Normal);   // media files are read-only; DISM must write boot.wim
            }
            c.Log(string.Format(CultureInfo.InvariantCulture, "[MicroWin] Copied {0} files ({1:0.0} MB).", files.Count, total / 1048576.0));
        }

        private static void CopyWinForgeInto(Ctx c)
        {
            string dir = Path.Combine(c.Mount, ProgramDir);
            Directory.CreateDirectory(dir);
            File.Copy(c.O.WinForgeExe, Path.Combine(dir, "WinForge.exe"), true);
            string desk = Path.Combine(c.Mount, @"Users\Public\Desktop");
            string start = Path.Combine(c.Mount, @"ProgramData\Microsoft\Windows\Start Menu\Programs");
            foreach (string d in new string[] { desk, start })
            {
                try
                {
                    Directory.CreateDirectory(d);
                    ShellLink.Create(Path.Combine(d, "WinForge.lnk"), InstalledExe, @"C:\Program Files\WinForge", "WinForge - Windows utility", InstalledExe);
                }
                catch (Exception ex) { Warn(c, "could not create the WinForge shortcut in " + d + ": " + ex.Message); }
            }
            c.Log("[MicroWin] WinForge " + AppInfo.Version + " will be on the desktop and in Start of the new system.");
        }

        private static void Verify(Ctx c, WimImageInfo img, string bios, string efi, bool expectUnattend)
        {
            string detail;
            if (!IsoFile.BootImagesMatch(c.O.OutputIso, bios, efi, out detail)) throw new MicroWinException("The new ISO is not bootable: " + detail);
            c.Log("  boot catalog: " + detail);
            bool attached;
            string root = DiskImage.Attach(c.O.OutputIso, out attached, c.Log);
            try
            {
                string wim = Path.Combine(root, @"sources\install.wim");
                if (!File.Exists(wim)) throw new MicroWinException("The new ISO has no sources\\install.wim.");
                List<WimImageInfo> imgs = WimInfo.Read(wim);
                if (imgs.Count != 1 || imgs[0].Build != img.Build || imgs[0].Arch != img.Arch || !string.Equals(imgs[0].EditionId, img.EditionId, StringComparison.OrdinalIgnoreCase))
                    throw new MicroWinException("The new ISO's Windows image is not the chosen edition.");
                if (new FileInfo(wim).Length != new FileInfo(Path.Combine(c.Media, @"sources\install.wim")).Length)
                    throw new MicroWinException("The Windows image on the new ISO has the wrong size.");
                if (!File.Exists(Path.Combine(root, @"sources\boot.wim")) || (!File.Exists(Path.Combine(root, @"sources\setup.exe")) && !File.Exists(Path.Combine(root, "setup.exe"))))
                    throw new MicroWinException("The new ISO is missing Windows Setup files.");
                if (File.Exists(Path.Combine(root, "autounattend.xml")) != expectUnattend)
                    throw new MicroWinException("The answer file on the new ISO is not as expected.");
                int want = Directory.GetFiles(c.Media, "*", SearchOption.AllDirectories).Length;
                int got = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length;
                if (want != got) throw new MicroWinException("The new ISO has " + got + " files instead of " + want + ".");
                c.Log("  " + got + " files, " + imgs[0].Title + " " + imgs[0].VersionText + " - OK");
            }
            finally
            {
                if (attached) DiskImage.Detach(c.O.OutputIso, c.Log);
            }
        }

        // ---------------------------------------------------------------- cleanup
        private static void CleanStale(Ctx c)
        {
            OfflineRegistry.UnloadStale(c.Log);
            int rc;
            string info = DismCapture(c, "/Get-MountedImageInfo", 600000, out rc);
            string workPrefix = c.Work.TrimEnd('\\') + "\\";
            foreach (string dir in DismTool.ParseMountDirs(info))
            {
                if (!dir.StartsWith(workPrefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(dir.TrimEnd('\\'), c.Work.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                c.Log("[MicroWin] Discarding an image left mounted by an interrupted run: " + dir);
                DismTool.Run("/Unmount-Image /MountDir:" + Q(dir) + " /Discard", c.Log, null, null, null, 3600000);
            }
            if (Directory.Exists(c.Work))
            {
                // CheckWorkDir guaranteed that this folder is empty or carries WinForge's marker
                if (!TryDeleteDir(c.Work))
                {
                    DismTool.Run("/Cleanup-Mountpoints", c.Log, null, null, null, 3600000);
                    if (!TryDeleteDir(c.Work)) throw new MicroWinException("The old work folder could not be removed: " + c.Work + " - restart Windows and try again.");
                }
            }
        }

        private static bool TryDeleteDir(string dir)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return true;
                    foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    }
                    Directory.Delete(dir, true);
                    return true;
                }
                catch { Thread.Sleep(1000); }
            }
            return !Directory.Exists(dir);
        }

        private static void Cleanup(Ctx c, bool failed)
        {
            Action<string> log = c.Log ?? delegate(string s) { };
            try
            {
                OfflineRegistry.UnloadStale(log);
                if (c.MountedDir != null)
                {
                    log("[MicroWin] Discarding the mounted image...");
                    int rc = DismTool.Run("/Unmount-Image /MountDir:" + Q(c.MountedDir) + " /Discard", log, null, null, null, 3600000);
                    if (rc != 0)
                    {
                        // a file can still be held for a moment after DISM was stopped: try once more, then let DISM repair its mount list
                        Thread.Sleep(3000);
                        OfflineRegistry.UnloadStale(log);
                        rc = DismTool.Run("/Unmount-Image /MountDir:" + Q(c.MountedDir) + " /Discard", log, null, null, null, 3600000);
                        if (rc != 0) DismTool.Run("/Cleanup-Mountpoints", log, null, null, null, 3600000);
                    }
                    c.MountedDir = null;
                }
                if (c.SourceAttachedByUs) { DiskImage.Detach(c.O.IsoPath, log); c.SourceAttachedByUs = false; }
                if (failed && c.OutputWritten && File.Exists(c.O.OutputIso))
                {
                    // never leave an ISO behind that did not pass the final check
                    try { File.Delete(c.O.OutputIso); log("[MicroWin] Removed the unchecked ISO."); } catch { }
                }
                if (c.WorkCreated && Directory.Exists(c.Work))
                {
                    if (TryDeleteDir(c.Work)) log("[MicroWin] Work folder removed.");
                    else log("[MicroWin] The work folder could not be removed completely: " + c.Work + " - delete it after a restart.");
                }
            }
            catch (Exception ex) { Log.Error("microwin cleanup", ex); log("[MicroWin] Cleanup error: " + ex.Message); }
        }
    }
}
