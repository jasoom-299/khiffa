using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Khiffa
{
    public enum Goal { Fps, Light, Input, Net, Privacy }
    public enum Effect { Clear, Small, Depends }
    public enum Need { None, Explorer, SignOut, Restart }

    // ---------- registry access (always 64-bit view, always the signed-in user's hive) ----------
    public static class Reg
    {
        static string sid; static bool sidRead;
        static string UserSid()
        {
            if (sidRead) return sid;
            sidRead = true;
            try
            {
                int me = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    if (p.SessionId != me) continue;
                    IntPtr tok;
                    if (!OpenProcessToken(p.Handle, 8, out tok)) continue;
                    try { using (var id = new WindowsIdentity(tok)) sid = id.User.Value; } finally { CloseHandle(tok); }
                    break;
                }
                if (sid != null) using (var k = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64).OpenSubKey(sid)) if (k == null) sid = null;
            }
            catch { sid = null; }
            return sid;
        }
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint a, out IntPtr t);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public static RegistryKey Root(string root, ref string path)
        {
            if (root == "HKLM") return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            var s = UserSid();
            if (s == null) return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            path = s + "\\" + path;
            return RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
        }
        public static RegistryKey Open(string root, string path, bool write = false)
        {
            using (var b = Root(root, ref path)) return b.OpenSubKey(path, write);
        }
        public static RegistryKey Create(string root, string path)
        {
            using (var b = Root(root, ref path)) return b.CreateSubKey(path);
        }
        public static object Get(string root, string path, string name)
        {
            try { using (var k = Open(root, path)) return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); }
            catch { return null; }
        }
        // first missing key on the way down to path, or null when the whole path exists
        public static string FirstMissing(string root, string path)
        {
            var parts = path.Split('\\'); string cur = "";
            foreach (var p in parts)
            {
                cur = cur == "" ? p : cur + "\\" + p;
                using (var k = Open(root, cur)) if (k == null) return cur;
            }
            return null;
        }
        // delete keys that we created, from the leaf up, only while they are empty
        public static void Prune(string root, string path, string top)
        {
            while (path.Length >= top.Length && top.Length > 0)
            {
                using (var k = Open(root, path)) if (k != null && (k.ValueCount > 0 || k.SubKeyCount > 0)) return;
                string p = path;
                using (var b = Root(root, ref p)) b.DeleteSubKey(p, false);
                int i = path.LastIndexOf('\\'); if (i < 0) return;
                path = path.Substring(0, i);
            }
        }
    }

    public static class Sys
    {
        public static int Run(string exe, string args, int timeoutMs = 30000)
        {
            string full = System.IO.Path.Combine(Environment.SystemDirectory, exe);
            using (var p = Process.Start(new ProcessStartInfo(full, args) { UseShellExecute = false, CreateNoWindow = true }))
            {
                if (!p.WaitForExit(timeoutMs)) return -1;
                return p.ExitCode;
            }
        }
        public static int Build
        {
            get { int b; int.TryParse(Reg.Get("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber") as string, out b); return b; }
        }
        public static bool Win11 { get { return Build >= 22000; } }
        [StructLayout(LayoutKind.Sequential)] struct PS { public byte AC, Flag, Pct, S; public int L, F; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PS s);
        public static bool Laptop { get { PS s; return GetSystemPowerStatus(out s) && s.Flag != 128 && s.Flag != 255; } }
        public static bool OnBattery { get { PS s; return GetSystemPowerStatus(out s) && s.AC == 0; } }
        public static string Cpu { get { return ((Reg.Get("HKLM", @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") as string) ?? "").Trim(); } }
        static List<string> gpus;
        public static List<string> Gpus
        {
            get
            {
                if (gpus != null) return gpus;
                var l = new List<string>();
                try
                {
                    const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                    using (var k = Reg.Open("HKLM", cls))
                        if (k != null) foreach (var n in k.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                        {
                            var d = Reg.Get("HKLM", cls + "\\" + n, "DriverDesc") as string;
                            if (!string.IsNullOrEmpty(d) && !d.Contains("Basic") && !l.Contains(d)) l.Add(d);
                        }
                }
                catch { }
                return gpus = l;
            }
        }
        // dual-chiplet X3D parts rely on the Balanced plan to park the slower chiplet
        public static bool DualX3D { get { return Regex.IsMatch(Cpu, @"(79[05]0|99[05]0)X3D"); } }
        public static bool ModernGpu { get { return Gpus.Any(g => Regex.IsMatch(g, @"RTX\s?(40|50|60)\d\d|RX\s?(7|9)\d{3}")); } }
    }

    // ---------- backup ----------
    public static class Backup
    {
        public const string Base = @"SOFTWARE\Khiffa\Backup";
        public static bool Has(string id) { using (var k = Reg.Open("HKLM", Base + "\\" + id)) return k != null; }
        public static List<string> Ids() { using (var k = Reg.Open("HKLM", Base)) return k == null ? new List<string>() : k.GetSubKeyNames().ToList(); }
        public static string When(string id) { return Reg.Get("HKLM", Base + "\\" + id, "when") as string ?? ""; }
        public static void Drop(string id) { using (var k = Reg.Open("HKLM", Base, true)) if (k != null) k.DeleteSubKeyTree(id, false); }
        public static void Start(string id)
        {
            using (var k = Reg.Create("HKLM", Base + "\\" + id))
                if (k.GetValue("when") == null) k.SetValue("when", DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        }
        // returns null if this entry is already saved: the first original always wins
        public static RegistryKey NewEntry(string id, string entry)
        {
            string p = Base + "\\" + id + "\\" + entry;
            using (var k = Reg.Open("HKLM", p)) if (k != null && k.GetValue("done") != null) return null;
            return Reg.Create("HKLM", p);
        }
        public static IEnumerable<string> Entries(string id) { using (var k = Reg.Open("HKLM", Base + "\\" + id)) return k == null ? new string[0] : k.GetSubKeyNames(); }
    }

    // ---------- operations ----------
    public abstract class Op
    {
        public abstract string Key { get; }
        public abstract bool IsApplied();
        public abstract void Save(string id);
        public abstract void Write();
        public abstract void Default();
        public abstract string Describe();
        public virtual bool Available() { return true; }

        public static void RestoreEntry(string id, string entry)
        {
            using (var e = Reg.Open("HKLM", Backup.Base + "\\" + id + "\\" + entry))
            {
                if (e == null || e.GetValue("done") == null) return;
                switch (e.GetValue("type") as string)
                {
                    case "reg": RegOp.Restore(e); break;
                    case "flag": FlagOp.Restore(e); break;
                    case "svc": SvcOp.Restore(e); break;
                    case "hiber": HiberOp.Restore(e); break;
                    case "plan": PlanOp.Back((string)e.GetValue("value")); break;
                }
            }
        }
    }

    public class RegOp : Op
    {
        public string Root, Path, Name; public object Target, Def; public RegistryValueKind Kind; public bool MissingOk; public string PruneTop;
        public RegOp(string root, string path, string name, object target, object def, bool missingOk = false)
        { Root = root; Path = path; Name = name; Target = target; Def = def; MissingOk = missingOk; Kind = target is string ? RegistryValueKind.String : RegistryValueKind.DWord; }
        public override string Key { get { return "reg_" + Regex.Replace(Root + "_" + Path + "_" + Name, @"[^\w]", "_"); } }
        public override bool IsApplied()
        {
            var v = Reg.Get(Root, Path, Name);
            if (v == null) return MissingOk;
            return string.Equals(v.ToString(), Target.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        public override void Save(string id)
        {
            using (var e = Backup.NewEntry(id, Key))
            {
                if (e == null) return;
                e.SetValue("type", "reg"); e.SetValue("root", Root); e.SetValue("path", Path); e.SetValue("name", Name);
                var miss = Reg.FirstMissing(Root, Path); if (miss != null) e.SetValue("created", miss);
                using (var k = Reg.Open(Root, Path))
                {
                    object v = k == null ? null : k.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    e.SetValue("existed", v == null ? 0 : 1);
                    if (v != null) e.SetValue("value", v, k.GetValueKind(Name));
                }
                e.SetValue("done", 1);
            }
        }
        public override void Write() { using (var k = Reg.Create(Root, Path)) k.SetValue(Name, Target, Kind); }
        public static void Restore(RegistryKey e)
        {
            string root = (string)e.GetValue("root"), path = (string)e.GetValue("path"), name = (string)e.GetValue("name");
            if ((int)e.GetValue("existed") == 1)
                using (var k = Reg.Create(root, path)) k.SetValue(name, e.GetValue("value", null, RegistryValueOptions.DoNotExpandEnvironmentNames), e.GetValueKind("value"));
            else
            {
                using (var k = Reg.Open(root, path, true)) if (k != null) k.DeleteValue(name, false);
                var top = e.GetValue("created") as string; if (top != null) Reg.Prune(root, path, top);
            }
        }
        public override void Default()
        {
            if (Def != null) { using (var k = Reg.Create(Root, Path)) k.SetValue(Name, Def, Kind); return; }
            using (var k = Reg.Open(Root, Path, true)) if (k != null) k.DeleteValue(Name, false);
            if (PruneTop != null) Reg.Prune(Root, Path, PruneTop);
        }
        public override string Describe() { return Root + "\\" + Path + "\n" + (Name == "" ? "(Default)" : Name) + " = " + (Target.ToString() == "" ? "\"\"" : Target); }
    }

    // one switch inside a "A=1;B=0;" string
    public class FlagOp : Op
    {
        const string P = @"Software\Microsoft\DirectX\UserGpuPreferences", N = "DirectXUserGlobalSettings";
        string flag, target;
        public FlagOp(string f, string t) { flag = f; target = t; }
        static Dictionary<string, string> Read()
        {
            var d = new Dictionary<string, string>();
            foreach (var x in ((Reg.Get("HKCU", P, N) as string) ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            { var i = x.IndexOf('='); if (i > 0) d[x.Substring(0, i)] = x.Substring(i + 1); }
            return d;
        }
        static void Put(string f, string v)
        {
            var d = Read(); if (v == null) d.Remove(f); else d[f] = v;
            using (var k = Reg.Create("HKCU", P))
                if (d.Count == 0) k.DeleteValue(N, false); else k.SetValue(N, string.Concat(d.Select(x => x.Key + "=" + x.Value + ";")));
        }
        public override string Key { get { return "flag_" + flag; } }
        public override bool IsApplied() { string v; return Read().TryGetValue(flag, out v) && v == target; }
        public override void Save(string id)
        {
            using (var e = Backup.NewEntry(id, Key))
            {
                if (e == null) return; string v; bool had = Read().TryGetValue(flag, out v);
                e.SetValue("type", "flag"); e.SetValue("name", flag); e.SetValue("existed", had ? 1 : 0); if (had) e.SetValue("value", v);
                var miss = Reg.FirstMissing("HKCU", P); if (miss != null) e.SetValue("created", miss); e.SetValue("done", 1);
            }
        }
        public override void Write() { Put(flag, target); }
        public static void Restore(RegistryKey e) { Put((string)e.GetValue("name"), (int)e.GetValue("existed") == 1 ? (string)e.GetValue("value") : null); var top = e.GetValue("created") as string; if (top != null) Reg.Prune("HKCU", P, top); }
        public override void Default() { Put(flag, null); }
        public override string Describe() { return "HKCU\\" + P + "\n" + N + ": " + flag + "=" + target; }
    }

    public class SvcOp : Op
    {
        string name; int target, def;
        public SvcOp(string n, int t, int d) { name = n; target = t; def = d; }
        static object Cur(string n) { return Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Services\" + n, "Start"); }
        public override string Key { get { return "svc_" + name; } }
        public override bool Available() { return Cur(name) != null; }
        public override bool IsApplied() { var c = Cur(name); return c is int && (int)c == target; }
        public override void Save(string id)
        {
            using (var e = Backup.NewEntry(id, Key))
            { if (e == null) return; e.SetValue("type", "svc"); e.SetValue("name", name); e.SetValue("value", (int)Cur(name)); e.SetValue("done", 1); }
        }
        public static void SetStart(string n, int s)
        {
            string w = s == 2 ? "auto" : s == 3 ? "demand" : "disabled";
            if (Sys.Run("sc.exe", "config " + n + " start= " + w) != 0) throw new Exception("sc config " + n);
            Sys.Run("sc.exe", (s == 4 ? "stop " : s == 2 ? "start " : "query ") + n);
        }
        public static void Restore(RegistryKey e) { var c = Cur((string)e.GetValue("name")); int v = (int)e.GetValue("value"); if (c is int && (int)c != v) SetStart((string)e.GetValue("name"), v); }
        public override void Write() { SetStart(name, target); }
        public override void Default() { SetStart(name, def); }
        public override string Describe() { return "Service: " + name + "\nStartup type = " + (target == 4 ? "Disabled" : target == 3 ? "Manual" : "Automatic"); }
    }

    public class HiberOp : Op
    {
        static object Cur() { return Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled"); }
        [DllImport("powrprof.dll")] static extern bool GetPwrCapabilities([Out] byte[] c);
        // offered only where the machine can hibernate (SystemS4, or a hibernation file is there)
        public override bool Available() { var c = new byte[128]; try { return GetPwrCapabilities(c) && (c[6] != 0 || c[8] != 0); } catch { return false; } }
        public override string Key { get { return "hiber"; } }
        public override bool IsApplied() { var c = Cur(); return c is int && (int)c == 0; }
        public override void Save(string id)
        { using (var e = Backup.NewEntry(id, Key)) { if (e == null) return; var c = Cur(); e.SetValue("type", "hiber"); e.SetValue("value", c is int ? (int)c : 1); e.SetValue("done", 1); } }
        public static void Restore(RegistryKey e) { int v = (int)e.GetValue("value"); var c = Cur(); if ((c is int ? (int)c : 1) == v) return; if (Sys.Run("powercfg.exe", v == 0 ? "/hibernate off" : "/hibernate on") != 0) throw new Exception("powercfg /hibernate"); }
        public override void Write() { if (Sys.Run("powercfg.exe", "/hibernate off") != 0) throw new Exception("powercfg /hibernate off"); }
        public override void Default() { Sys.Run("powercfg.exe", "/hibernate on"); }
        public override string Describe() { return "powercfg /hibernate off"; }
    }

    public class PlanOp : Op
    {
        const string Ours = "4b686966-6661-4c69-8768-740000000001", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61", High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr r, out IntPtr g);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static string Cur()
        {
            IntPtr p; if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return "";
            try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); } finally { LocalFree(p); }
        }
        public override string Key { get { return "plan"; } }
        public override bool IsApplied() { var c = Cur(); return c == Ours || c == Ultimate || c == High; }
        public override void Save(string id)
        { using (var e = Backup.NewEntry(id, Key)) { if (e == null) return; e.SetValue("type", "plan"); e.SetValue("value", Cur()); e.SetValue("done", 1); } }
        public override void Write()
        {
            if (Sys.Run("powercfg.exe", "/setactive " + Ours) == 0) return;
            if (Sys.Run("powercfg.exe", "/duplicatescheme " + Ultimate + " " + Ours) != 0 && Sys.Run("powercfg.exe", "/duplicatescheme " + High + " " + Ours) != 0)
                throw new Exception("powercfg /duplicatescheme");
            Sys.Run("powercfg.exe", "/changename " + Ours + " \"Khiffa - Max performance\"");
            if (Sys.Run("powercfg.exe", "/setactive " + Ours) != 0) throw new Exception("powercfg /setactive");
        }
        public static void Back(string g)
        {
            Guid x; if (!Guid.TryParse(g, out x)) x = new Guid(Balanced);
            if (g != Ours && (Cur() == g || Cur() == x.ToString())) { try { Sys.Run("powercfg.exe", "/delete " + Ours); } catch { } return; }
            if (Sys.Run("powercfg.exe", "/setactive " + x) != 0 && Sys.Run("powercfg.exe", "/setactive " + Balanced) != 0) throw new Exception("powercfg /setactive");
            Sys.Run("powercfg.exe", "/delete " + Ours);
        }
        public override void Default() { Back(Balanced); }
        public override string Describe() { return "powercfg /duplicatescheme (Ultimate Performance)\npowercfg /setactive"; }
    }

    // ---------- tweak ----------
    public class Tweak
    {
        public string Id, Title, Tech, Desc, Note; public Goal Goal; public Effect Effect; public Need Need;
        public Func<List<Op>> Make; public Func<bool> Rec = () => true, Show = () => true; public bool Live;
        public List<Op> Ops() { return Make().Where(o => o.Available()).ToList(); }
        public bool Visible { get { return Show() && Ops().Count > 0; } }
        public bool IsApplied { get { var o = Ops(); return o.Count > 0 && o.All(x => x.IsApplied()); } }
        public void Apply()
        {
            var ops = Ops(); bool had = Backup.Has(Id);
            try
            {
                Backup.Start(Id);
                foreach (var o in ops) o.Save(Id);
                foreach (var o in ops) if (!o.IsApplied()) o.Write();
                var bad = ops.FirstOrDefault(o => !o.IsApplied());
                if (bad != null) throw new Exception(bad.Describe().Replace("\n", "  "));
            }
            catch { if (!had) try { Revert(); } catch { } throw; }
            if (Live) LiveApply.Push();
        }
        public void Revert()
        {
            if (Backup.Has(Id)) 
            {
                // restore everything that can be restored; keep the backup if anything failed so it can be retried
                Exception fail = null;
                foreach (var e in Backup.Entries(Id).ToList()) try { Op.RestoreEntry(Id, e); } catch (Exception x) { fail = x; }
                if (fail != null) throw fail;
                Backup.Drop(Id);
            }
            else foreach (var o in Ops()) o.Default();
            if (Live) LiveApply.Push();
        }
    }

    // pushes mouse / keyboard / animation settings into the running session, so no sign-out is needed
    public static class LiveApply
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint a, uint b, int[] c, uint f);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint a, uint b, IntPtr c, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint f, uint t, out IntPtr r);
        static int I(string path, string name, int d) { int x; return int.TryParse(Convert.ToString(Reg.Get("HKCU", path, name)), out x) ? x : d; }
        public static void Push()
        {
            try
            {
                const string M = @"Control Panel\Mouse", A = @"Control Panel\Accessibility\";
                SystemParametersInfo(0x0004, 0, new[] { I(M, "MouseThreshold1", 6), I(M, "MouseThreshold2", 10), I(M, "MouseSpeed", 1) }, 0);
                SystemParametersInfo(0x0017, (uint)I(@"Control Panel\Keyboard", "KeyboardDelay", 1), IntPtr.Zero, 0);
                SystemParametersInfo(0x0049, 8, new[] { 8, I(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", 1) }, 0);
                SystemParametersInfo(0x006B, (uint)I(@"Control Panel\Desktop", "MenuShowDelay", 400), IntPtr.Zero, 0);
                SystemParametersInfo(0x003B, 8, new[] { 8, I(A + "StickyKeys", "Flags", 510) }, 0);
                SystemParametersInfo(0x0035, 8, new[] { 8, I(A + "ToggleKeys", "Flags", 62) }, 0);
                IntPtr r; SendMessageTimeout((IntPtr)0xffff, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 300, out r);
            }
            catch { }
        }
    }
}
