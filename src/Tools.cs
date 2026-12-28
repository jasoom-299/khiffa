using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Khiffa
{
    // ---------- device check ----------
    public class Check { public string Title, Text, Button, Link; public int State; /* 0 good, 1 look, 2 info */ }

    public static class Health
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Drv, Size, Extra; public int Fields;
            public int X, Y, Orient, Fixed; public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public short LogPix; public int Bpp, W, H, Flags, Hz, a, b, c, d, e, f, g, h;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DD { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Str; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string KeyName; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string d, int m, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string d, uint i, ref DD dd, uint f);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        static List<ManagementBaseObject> Wmi(string q, string scope = @"root\cimv2")
        {
            using (var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(q), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(12) }))
                return s.Get().Cast<ManagementBaseObject>().ToList();
        }
        static uint N(object o) { try { return o == null ? 0 : Convert.ToUInt32(o); } catch { return 0; } }

        public static List<Check> Run()
        {
            var r = new List<Check>();
            foreach (var f in new Action<List<Check>>[] { Refresh, WrongPort, Ram, Integrity, Driver, Uptime, Disk, Battery }) try { f(r); } catch { }
            return r.OrderBy(c => c.State == 1 ? 0 : c.State == 2 ? 1 : 2).ToList();
        }
        static void Refresh(List<Check> r)
        {
            for (uint i = 0; ; i++)
            {
                var d = new DD(); d.cb = Marshal.SizeOf(d);
                if (!EnumDisplayDevices(null, i, ref d, 0)) break;
                if ((d.Flags & 1) == 0) continue;
                var cur = new DEVMODE(); cur.Size = (short)Marshal.SizeOf(cur);
                if (!EnumDisplaySettings(d.Name, -1, ref cur) || cur.Hz < 24) continue;
                int max = cur.Hz; var m = new DEVMODE(); m.Size = cur.Size;
                for (int k = 0; EnumDisplaySettings(d.Name, k, ref m); k++) if (m.W == cur.W && m.H == cur.H && m.Hz > max) max = m.Hz;
                string scr = "الشاشة " + (i + 1);
                if (max > cur.Hz + 1) r.Add(new Check { State = 1, Title = scr + " شغالة على " + cur.Hz + " هرتز وتقدر توصل " + max, Text = "هذا أكبر فرق ممكن تحسه بالخفة. غيّرها من إعدادات الشاشة.", Button = "افتح إعدادات الشاشة", Link = "ms-settings:display-advanced" });
                else r.Add(new Check { State = 0, Title = scr + " على أعلى تردد: " + cur.Hz + " هرتز", Text = "على دقة " + Fmt.Ltr(cur.W + " × " + cur.H) + "." });
            }
        }
        static void WrongPort(List<Check> r)
        {
            if (Sys.Laptop) return;
            var v = Wmi("SELECT Name, CurrentHorizontalResolution FROM Win32_VideoController");
            var strong = v.FirstOrDefault(x => Regex.IsMatch(x["Name"] + "", @"GeForce|Radeon RX|Arc\(?.*[AB]\d{3}") );
            if (strong == null || N(strong["CurrentHorizontalResolution"]) > 0) return;
            if (v.Any(x => x != strong && N(x["CurrentHorizontalResolution"]) > 0 && Regex.IsMatch(x["Name"] + "", "Intel|Radeon")))
                r.Add(new Check { State = 1, Title = "يمكن الشاشة موصلة باللوحة الأم، مو بالكرت", Text = "عندك " + strong["Name"] + " بس ما عليه شاشة. تأكد إن الكيبل راكب بمخرج الكرت نفسه." });
        }
        static void Ram(List<Check> r)
        {
            var m = Wmi("SELECT Speed, ConfiguredClockSpeed, Capacity FROM Win32_PhysicalMemory"); if (m.Count == 0) return;
            uint rated = m.Min(x => N(x["Speed"])), now = m.Min(x => N(x["ConfiguredClockSpeed"]));
            if (now > 0 && rated > now + 50) r.Add(new Check { State = 1, Title = "الرام شغالة على " + now + " وسرعتها " + rated, Text = "على الأغلب XMP أو EXPO مطفي. شغله من البيوس. فرقه أكبر من أغلب التويكات." });
            else if (now > 0) r.Add(new Check { State = 0, Title = "سرعة الرام " + Fmt.Ltr(now + " MT/s"), Text = "إذا المكتوب على علبة الرام أعلى من هذا الرقم، شغل XMP أو EXPO من البيوس." });
            if (m.Count == 1 && !Sys.Laptop) r.Add(new Check { State = 1, Title = "عندك قطعة رام وحدة بس", Text = "قطعتين متطابقتين تشتغل Dual Channel وترفع الأداء، خصوصاً إذا المعالج هو اللي يحدك." });
        }
        static void Integrity(List<Check> r)
        {
            bool on;
            try { var g = Wmi("SELECT SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard").First(); on = ((g["SecurityServicesRunning"] as uint[]) ?? new uint[0]).Contains(2u); }
            catch { on = N(Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled")) == 1; }
            if (on) r.Add(new Check { State = 2, Title = "عزل النواة (Memory Integrity) شغال", Text = "حماية من برامج النواة الخبيثة، وتاخذ من الأداء تقريباً 5% بالمتوسط وأكثر ببعض الألعاب. ما نطفيها عنك لأنها حماية، وبعض الألعاب التنافسية تطلبها. القرار لك.", Button = "افتح الإعداد", Link = "windowsdefender://coreisolation" });
            else r.Add(new Check { State = 2, Title = "عزل النواة (Memory Integrity) مطفي", Text = "ما ياخذ من أدائك شي. بالمقابل حماية جهازك من برامج النواة الخبيثة أقل.", Button = "افتح الإعداد", Link = "windowsdefender://coreisolation" });
        }
        static void Driver(List<Check> r)
        {
            foreach (var v in Wmi("SELECT Name, DriverDate FROM Win32_VideoController"))
            {
                string n = Fmt.Ltr(v["Name"]), d = v["DriverDate"] as string; if (d == null || !Regex.IsMatch(n, "NVIDIA|AMD|Radeon|Intel")) continue;
                int days = (int)(DateTime.Now - ManagementDateTimeConverter.ToDateTime(d)).TotalDays;
                if (days > 180) r.Add(new Check { State = 1, Title = "تعريف " + n + " عمره " + days / 30 + " شهر", Text = "نزل آخر تعريف من موقع الشركة. التعريفات الجديدة تحسن الألعاب الجديدة بالذات." });
                else r.Add(new Check { State = 0, Title = "تعريف " + n + " حديث", Text = "عمره " + days + " يوم." });
            }
        }
        static void Uptime(List<Check> r)
        {
            int d = (int)(GetTickCount64() / 86400000UL);
            if (d >= 5) r.Add(new Check { State = 1, Title = "الجهاز ما أعيد تشغيله من " + d + " يوم", Text = "سوّ إعادة تشغيل، مو إغلاق. الإغلاق العادي ما يصفر ويندوز." });
            else r.Add(new Check { State = 0, Title = "الجهاز أعيد تشغيله قريب", Text = "ما يحتاج شي." });
        }
        static void Disk(List<Check> r)
        {
            var c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); double pct = 100.0 * c.AvailableFreeSpace / c.TotalSize; string gb = Fmt.Size(c.AvailableFreeSpace);
            if (pct < 12) r.Add(new Check { State = 1, Title = "قرص ويندوز قرب يمتلي، باقي " + gb, Text = "الـ SSD يبطئ إذا امتلى. نظف الملفات المؤقتة أو انقل لعبة لقرص ثاني." });
            else r.Add(new Check { State = 0, Title = "مساحة قرص ويندوز زينة", Text = "الفاضي " + gb + "." });
        }
        static void Battery(List<Check> r) { if (Sys.OnBattery) r.Add(new Check { State = 1, Title = "اللابتوب على البطارية", Text = "وصل الشاحن قبل اللعب. الكرت والمعالج ينزلون أداءهم على البطارية." }); }
    }

    public static class Fmt
    {
        // LRM marks keep "8 GB" from flipping to "GB 8" inside Arabic text
        public static string Ltr(object s) { return "\u200E" + s + "\u200E"; }
        public static string Size(long b) { return Ltr(b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : b >= 1 << 20 ? (b / 1048576) + " MB" : b > 0 ? Math.Max(1, b / 1024) + " KB" : "0 MB"); }
    }

    // ---------- startup programs (same switch Task Manager uses) ----------
    public class StartItem
    {
        public string Name, Cmd, Root, Approved, Value;
        public bool Enabled { get { var b = Reg.Get(Root, Approved, Value) as byte[]; return b == null || b.Length == 0 || (b[0] & 1) == 0; } }
        public void Set(bool on)
        {
            var b = new byte[12]; b[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(b, 4);
            using (var k = Reg.Create(Root, Approved)) k.SetValue(Value, b, RegistryValueKind.Binary);
        }
    }
    public static class Startup
    {
        const string A = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\", R = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static List<StartItem> List()
        {
            var l = new List<StartItem>();
            Keys(l, "HKCU", R, A + "Run"); Keys(l, "HKLM", R, A + "Run"); Keys(l, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", A + "Run32");
            Folder(l, "HKCU", Environment.SpecialFolder.Startup); Folder(l, "HKLM", Environment.SpecialFolder.CommonStartup);
            return l.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        static void Keys(List<StartItem> l, string root, string path, string app)
        {
            using (var k = Reg.Open(root, path)) if (k != null) foreach (var n in k.GetValueNames())
                    if (n != "" && n != "SecurityHealth") l.Add(new StartItem { Name = Nice(n), Cmd = k.GetValue(n) + "", Root = root, Approved = app, Value = n });
        }
        static string Nice(string n) { return Regex.Replace(n, @"(_[0-9A-Fa-f]{16,}|AutoLaunch_.*)$", m => m.Value.StartsWith("AutoLaunch") ? "AutoLaunch" : ""); }
        static void Folder(List<StartItem> l, string root, Environment.SpecialFolder f)
        {
            var d = Environment.GetFolderPath(f); if (!Directory.Exists(d)) return;
            foreach (var x in Directory.GetFiles(d).Where(x => !x.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                l.Add(new StartItem { Name = Path.GetFileNameWithoutExtension(x), Cmd = x, Root = root, Approved = A + "StartupFolder", Value = Path.GetFileName(x) });
        }
    }

    // ---------- before you play ----------
    public class AppUse { public string Name, Exe; public long Mem; public List<int> Pids = new List<int>(); }
    public static class Apps
    {
        static readonly Regex Keep = new Regex(@"^(Khiffa|explorer|vgtray|vgc|EasyAntiCheat.*|BEService|nvcontainer|NVIDIA.*|NVDisplay.*|Radeon.*|AMDRS.*|RtkAud.*|Nahimic.*|SteelSeries.*|lghub.*|iCUE|Razer.*|MSIAfterburner|RTSS|ctfmon|SecurityHealth.*)$", RegexOptions.IgnoreCase);
        public static List<AppUse> List()
        {
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows); int ses = Process.GetCurrentProcess().SessionId; var d = new Dictionary<string, AppUse>();
            foreach (var p in Process.GetProcesses())
                try
                {
                    if (p.SessionId != ses || Keep.IsMatch(p.ProcessName)) continue;
                    string path = p.MainModule.FileName; if (path.StartsWith(win, StringComparison.OrdinalIgnoreCase)) continue;
                    AppUse a; if (!d.TryGetValue(p.ProcessName, out a))
                    {
                        string n = p.MainModule.FileVersionInfo.FileDescription; if (string.IsNullOrWhiteSpace(n)) n = p.ProcessName;
                        d[p.ProcessName] = a = new AppUse { Name = n.Trim(), Exe = p.ProcessName };
                    }
                    a.Mem += p.PrivateMemorySize64; a.Pids.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            return d.Values.Where(a => a.Mem > 40 << 20).OrderByDescending(a => a.Mem).ToList();
        }
        // asks windows to close first; only what is left with no window is ended. Returns names still open.
        public static List<string> Close(List<AppUse> l)
        {
            foreach (var a in l) foreach (var p in Procs(a)) using (p) try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { }
            System.Threading.Thread.Sleep(4000);
            var left = new List<string>();
            foreach (var a in l)
            {
                var ps = Procs(a);
                if (ps.Any(p => { try { return !p.HasExited && p.MainWindowHandle != IntPtr.Zero; } catch { return false; } })) { left.Add(a.Name); continue; }
                foreach (var p in ps) using (p) try { p.Kill(); } catch { }
            }
            return left;
        }
        static List<Process> Procs(AppUse a) { return Process.GetProcessesByName(a.Exe).Where(p => a.Pids.Contains(p.Id)).ToList(); }
    }

    public static class Memory
    {
        [StructLayout(LayoutKind.Sequential)] struct MS { public uint Len, Load; public ulong Total, Avail, a, b, c, d, e; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MS m);
        [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int c, ref int v, int len);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint a, out IntPtr t);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValue(string s, string n, out long l);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TP { public int Count; public long Luid; public int Attr; }
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr t, bool d, ref TP n, int l, IntPtr p, IntPtr r);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static MS Get() { var m = new MS(); m.Len = (uint)Marshal.SizeOf(m); GlobalMemoryStatusEx(ref m); return m; }
        public static long Total { get { return (long)Get().Total; } }
        public static long Used { get { var m = Get(); return (long)(m.Total - m.Avail); } }
        static PerformanceCounter[] sb;
        public static long Standby
        {
            get
            {
                try
                {
                    if (sb == null) sb = new[] { "Standby Cache Core Bytes", "Standby Cache Normal Priority Bytes", "Standby Cache Reserve Bytes" }.Select(n => new PerformanceCounter("Memory", n)).ToArray();
                    return sb.Sum(c => c.RawValue);
                }
                catch { return -1; }
            }
        }
        public static bool PurgeStandby()
        {
            IntPtr t; if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out t)) return false;
            try { long l; if (LookupPrivilegeValue(null, "SeProfileSingleProcessPrivilege", out l)) { var tp = new TP { Count = 1, Luid = l, Attr = 2 }; AdjustTokenPrivileges(t, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero); } }
            finally { CloseHandle(t); }
            int cmd = 4; return NtSetSystemInformation(80, ref cmd, 4) == 0;
        }
    }

    // ---------- cleaning ----------
    public class CleanItem
    {
        public string Title, Text; public string[] Dirs = new string[0]; public int OlderHours; public bool On, Bin; public string[] Services = new string[0]; public long Size;
        [StructLayout(LayoutKind.Sequential, Pack = 8)] struct BIN { public int cb; public long Size, Num; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string r, ref BIN b);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr h, string r, uint f);
        public void Measure()
        {
            if (Bin) { var b = new BIN(); b.cb = Marshal.SizeOf(b); Size = SHQueryRecycleBin(null, ref b) == 0 ? b.Size : 0; return; }
            Size = Dirs.Sum(d => Walk(d, false));
        }
        public long Clean()
        {
            if (Bin) { long s = Size; return SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0 ? s : 0; }
            var running = new List<string>();
            foreach (var s in Services) try { using (var c = new System.ServiceProcess.ServiceController(s)) if (c.Status == System.ServiceProcess.ServiceControllerStatus.Running) { c.Stop(); c.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(25)); running.Add(s); } } catch { }
            try { return Dirs.Sum(d => Walk(d, true)); }
            finally { foreach (var s in running) try { using (var c = new System.ServiceProcess.ServiceController(s)) c.Start(); } catch { } }
        }
        // links and junctions are never followed, so nothing outside the listed folder can be removed
        long Walk(string dir, bool del)
        {
            long n = 0; var di = new DirectoryInfo(dir);
            try { if (!di.Exists || (di.Attributes & FileAttributes.ReparsePoint) != 0) return 0; } catch { return 0; }
            FileSystemInfo[] all; try { all = di.GetFileSystemInfos(); } catch { return 0; }
            var limit = DateTime.UtcNow.AddHours(-OlderHours);
            foreach (var x in all)
                try
                {
                    if ((x.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var sub = x as DirectoryInfo;
                    if (sub != null) { n += Walk(sub.FullName, del); if (del && sub.LastWriteTimeUtc < limit && sub.GetFileSystemInfos().Length == 0) sub.Delete(); continue; }
                    var f = (FileInfo)x; if (OlderHours > 0 && f.LastWriteTimeUtc > limit) continue;
                    long len = f.Length; if (del) { if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); }
                    n += len;
                }
                catch { }
            return n;
        }
        public static List<CleanItem> All()
        {
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), w = Environment.GetFolderPath(Environment.SpecialFolder.Windows), pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new List<CleanItem> {
                new CleanItem { On=true, OlderHours=24, Title="الملفات المؤقتة", Text="بقايا البرامج والتثبيتات. نترك اللي عمره أقل من يوم.", Dirs=new[]{ Path.Combine(la,"Temp"), Path.Combine(w,"Temp") } },
                new CleanItem { On=true, Title="ملفات تحديثات ويندوز القديمة", Text="تحديثات نزلت وتركبت. ويندوز ينزل اللي يحتاجه من جديد.", Dirs=new[]{ Path.Combine(w,@"SoftwareDistribution\Download"), Path.Combine(w,@"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") }, Services=new[]{"wuauserv","bits","dosvc"} },
                new CleanItem { Title="تقارير الأعطال", Text="ملفات يكتبها ويندوز إذا كرش برنامج. خلها إذا كنت تحل مشكلة.", Dirs=new[]{ Path.Combine(la,"CrashDumps"), Path.Combine(la,@"Microsoft\Windows\WER\ReportArchive"), Path.Combine(la,@"Microsoft\Windows\WER\ReportQueue"), Path.Combine(pd,@"Microsoft\Windows\WER\ReportArchive"), Path.Combine(pd,@"Microsoft\Windows\WER\ReportQueue") } },
                new CleanItem { Title="كاش الشيدر", Text="امسحه بس إذا صار تقطيع بعد تحديث التعريف. أول تشغيل لكل لعبة بيكون أبطأ لين ينبني من جديد.", Dirs=new[]{ Path.Combine(la,"D3DSCache"), Path.Combine(la,@"NVIDIA\DXCache"), Path.Combine(la,@"NVIDIA\GLCache"), Path.Combine(la,@"AMD\DxCache"), Path.Combine(la,@"AMD\DxcCache"), Path.Combine(la,@"AMD\VkCache") } },
                new CleanItem { Bin=true, Title="سلة المحذوفات", Text="تأكد إن ما فيها شي تحتاجه. ما يرجع بعد المسح." } };
        }
    }

    // ---------- DNS ----------
    public class DnsServer { public string Name, A, B; public double Ms = -1; }
    public static class Dns2
    {
        const string I = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";
        public static List<DnsServer> Known() { return new List<DnsServer> { new DnsServer{Name="Cloudflare",A="1.1.1.1",B="1.0.0.1"}, new DnsServer{Name="Google",A="8.8.8.8",B="8.8.4.4"}, new DnsServer{Name="Quad9",A="9.9.9.9",B="149.112.112.112"}, new DnsServer{Name="OpenDNS",A="208.67.222.222",B="208.67.220.220"} }; }
        public static NetworkInterface Nic() { return Catalog.ActiveNics().FirstOrDefault(); }
        public static List<string> Current() { var n = Nic(); return n == null ? new List<string>() : n.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList(); }
        // median time of real DNS lookups
        public static double Measure(string ip)
        {
            var t = new List<double>(); string[] hosts = { "www.google.com", "store.steampowered.com", "www.youtube.com", "discord.com", "www.microsoft.com", "www.epicgames.com", "www.twitch.tv" };
            using (var u = new UdpClient())
            {
                u.Client.ReceiveTimeout = 1000; u.Connect(IPAddress.Parse(ip), 53); ushort id = (ushort)new Random().Next(1, 60000);
                foreach (var h in hosts)
                {
                    id++; var q = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                    foreach (var p in h.Split('.')) { q.Add((byte)p.Length); q.AddRange(System.Text.Encoding.ASCII.GetBytes(p)); }
                    q.AddRange(new byte[] { 0, 0, 1, 0, 1 }); var sw = Stopwatch.StartNew();
                    try
                    {
                        u.Send(q.ToArray(), q.Count);
                        while (sw.ElapsedMilliseconds < 1000) { var ep = new IPEndPoint(IPAddress.Any, 0); var a = u.Receive(ref ep); if (a.Length > 2 && a[0] == (byte)(id >> 8) && a[1] == (byte)id) { t.Add(sw.Elapsed.TotalMilliseconds); break; } }
                    }
                    catch (SocketException) { }
                }
            }
            if (t.Count < 4) return -1; t.Sort(); return t[t.Count / 2];
        }
        static void Netsh(string a) { if (Sys.Run("netsh.exe", a) != 0) throw new Exception("netsh " + a); }
        public static void Set(DnsServer s)
        {
            var n = Nic(); if (n == null) throw new Exception("ما فيه شبكة متصلة");
            int ix = n.GetIPProperties().GetIPv4Properties().Index; Backup.Start("dns");
            using (var e = Backup.NewEntry("dns", n.Id.Trim('{', '}')))
                if (e != null) { e.SetValue("servers", (Reg.Get("HKLM", I + n.Id, "NameServer") as string) ?? ""); e.SetValue("index", ix); e.SetValue("done", 1); }
            Put(ix, new[] { s.A, s.B });
        }
        static void Put(int ix, string[] ips)
        {
            if (ips.Length == 0) Netsh("interface ipv4 set dnsservers name=" + ix + " source=dhcp");
            else
            {
                Netsh("interface ipv4 set dnsservers name=" + ix + " source=static address=" + ips[0] + " register=primary validate=no");
                for (int i = 1; i < ips.Length; i++) Netsh("interface ipv4 add dnsservers name=" + ix + " address=" + ips[i] + " index=" + (i + 1) + " validate=no");
            }
            Flush();
        }
        public static void Revert()
        {
            foreach (var x in Backup.Entries("dns").ToList())
            {
                string p = Backup.Base + @"\dns\" + x; var ips = ((Reg.Get("HKLM", p, "servers") as string) ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(i => { IPAddress a; return IPAddress.TryParse(i, out a); }).ToArray();
                var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id.Trim('{', '}').Equals(x, StringComparison.OrdinalIgnoreCase));
                Put(nic != null ? nic.GetIPProperties().GetIPv4Properties().Index : (int)Reg.Get("HKLM", p, "index"), ips);
            }
            Backup.Drop("dns");
        }
        public static void Flush() { Sys.Run("ipconfig.exe", "/flushdns"); }
    }

    // ---------- system restore point ----------
    public static class RestorePoint
    {
        static uint Last()
        {
            using (var q = new ManagementObjectSearcher(new ManagementScope(@"root\default"), new ObjectQuery("SELECT SequenceNumber FROM SystemRestore")))
                return q.Get().Cast<ManagementBaseObject>().Select(x => Convert.ToUInt32(x["SequenceNumber"])).DefaultIfEmpty(0u).Max();
        }
        public static bool Enable()
        {
            try
            {
                using (var c = new ManagementClass(new ManagementScope(@"root\default"), new ManagementPath("SystemRestore"), null)) using (var a = c.GetMethodParameters("Enable"))
                { a["Drive"] = Path.GetPathRoot(Environment.SystemDirectory); using (var r = c.InvokeMethod("Enable", a, null)) return Convert.ToUInt32(r["ReturnValue"]) == 0; }
            }
            catch { return false; }
        }
        // true only when windows really lists a new point afterwards
        public static bool Create()
        {
            uint before; try { before = Last(); } catch { return false; }
            return Call() && Last() > before;
        }
        static bool Call()
        {
            const string P = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", N = "SystemRestorePointCreationFrequency"; object old = Reg.Get("HKLM", P, N);
            try
            {
                using (var k = Reg.Create("HKLM", P)) k.SetValue(N, 0, RegistryValueKind.DWord);
                using (var c = new ManagementClass(new ManagementScope(@"root\default"), new ManagementPath("SystemRestore"), null))
                using (var a = c.GetMethodParameters("CreateRestorePoint"))
                {
                    a["Description"] = "Khiffa"; a["RestorePointType"] = 12; a["EventType"] = 100;
                    using (var r = c.InvokeMethod("CreateRestorePoint", a, new InvokeMethodOptions { Timeout = TimeSpan.FromMinutes(3) })) return Convert.ToUInt32(r["ReturnValue"]) == 0;
                }
            }
            catch { return false; }
            finally { try { using (var k = Reg.Create("HKLM", P)) if (old == null) k.DeleteValue(N, false); else k.SetValue(N, old); } catch { } }
        }
    }
}
