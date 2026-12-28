using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Khiffa;
using Microsoft.Win32;

// Run on a throwaway Windows (the build machine): it applies every tweak for real, undoes it, and checks nothing is left.
class Tests
{
    static int fails;
    static void Ok(bool c, string m) { if (c) return; fails++; Console.WriteLine("FAIL  " + m); }

    // everything a tweak touches: value, kind and which part of the key path exists
    static string State(Tweak t)
    {
        var l = new List<string>();
        foreach (var o in t.Ops())
        {
            var r = o as RegOp;
            if (r == null) { l.Add(o.Key + "=" + Other(o)); continue; }
            using (var k = Reg.Open(r.Root, r.Path))
            {
                object v = k == null ? null : k.GetValue(r.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                l.Add(r.Path + "|" + r.Name + "|" + (Reg.FirstMissing(r.Root, r.Path) ?? "-") + "|" + (v == null ? "none" : k.GetValueKind(r.Name) + ":" + v));
            }
        }
        return string.Join("\n", l);
    }
    static string Other(Op o)
    {
        if (o is SvcOp) return Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start") + "";
        if (o is HiberOp) return Convert.ToString(Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") ?? 1);
        if (o is PlanOp) return Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme") + "";
        return Reg.Get("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") + "";
    }
    static void Set(string root, string path, string name, object v, RegistryValueKind k) { using (var x = Reg.Create(root, path)) x.SetValue(name, v, k); }

    static void Tweaks(string phase)
    {
        foreach (var t in Catalog.All)
        {
            if (!t.Visible) { Console.WriteLine("      hidden here: " + t.Id); continue; }
            string before = State(t); bool was = t.IsApplied;
            try
            {
                t.Apply(); Ok(t.IsApplied, phase + " " + t.Id + " did not apply"); Ok(Backup.Has(t.Id), t.Id + " has no backup");
                t.Apply(); t.Revert();
                string after = State(t); Ok(after == before, phase + " " + t.Id + " not restored\n--- before\n" + before + "\n--- after\n" + after);
                Ok(t.IsApplied == was, t.Id + " state after undo"); Ok(!Backup.Has(t.Id), t.Id + " backup left behind");
                Console.WriteLine("ok    " + phase + " " + t.Id);
            }
            catch (Exception x)
            {
                bool hw = t.Id == "hibernate" || t.Id == "power_plan"; // a virtual machine may not support these
                if (!hw) Ok(false, phase + " " + t.Id + ": " + x.Message); else Console.WriteLine("skip  " + t.Id + ": " + x.Message);
                Ok(State(t) == before, t.Id + " not rolled back after a failure");
            }
        }
    }

    static int Main(string[] args)
    {
        Console.WriteLine("Windows " + Sys.Build + ", " + Catalog.All.Count + " tweaks, " + Catalog.ActiveNics().Count() + " network cards");
        Ok(Catalog.All.Select(t => t.Id).Distinct().Count() == Catalog.All.Count, "tweak ids are not unique");
        Tweaks("clean");
        // values someone set by hand must come back exactly
        Set("HKCU", @"Control Panel\Mouse", "MouseSpeed", "2", RegistryValueKind.String); Set("HKCU", @"Control Panel\Desktop", "MenuShowDelay", "%X%", RegistryValueKind.ExpandString);
        Set("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;", RegistryValueKind.String); Set("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "Other", 5, RegistryValueKind.DWord);
        Tweaks("custom");

        // startup switch
        Set("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "KhiffaTest", "\"C:\\a b\\c.exe\" /min", RegistryValueKind.String);
        var it = Startup.List().First(x => x.Name == "KhiffaTest"); Ok(it.Enabled, "startup starts on"); it.Set(false); Ok(!it.Enabled, "startup off"); it.Set(true); Ok(it.Enabled, "startup on again");

        // cleaning keeps new files and never follows links
        var tmp = Path.Combine(Path.GetTempPath(), "khiffa-test"); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp + "\\old");
        File.WriteAllBytes(tmp + "\\old\\f.bin", new byte[5000]); File.SetLastWriteTimeUtc(tmp + "\\old\\f.bin", DateTime.UtcNow.AddDays(-3)); File.WriteAllBytes(tmp + "\\new.bin", new byte[7000]);
        var ci = new CleanItem { Dirs = new[] { tmp }, OlderHours = 24 }; ci.Measure(); Ok(ci.Size == 5000, "measured " + ci.Size); Ok(ci.Clean() == 5000 && File.Exists(tmp + "\\new.bin") && !File.Exists(tmp + "\\old\\f.bin"), "clean");

        // DNS there and back
        if (args.Contains("--dns") && Dns2.Nic() != null)
        {
            string key = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + Dns2.Nic().Id, a = Reg.Get("HKLM", key, "NameServer") as string ?? "";
            Dns2.Set(Dns2.Known()[0]); string on = Reg.Get("HKLM", key, "NameServer") as string ?? ""; Ok(on.Contains("1.1.1.1") && on.Contains("1.0.0.1"), "dns set: " + on);
            Dns2.Revert(); string b = Reg.Get("HKLM", key, "NameServer") as string ?? ""; Ok(a == b, "dns back: [" + a + "] -> [" + b + "]"); Console.WriteLine("ok    dns");
        }
        foreach (var h in Health.Run()) Console.WriteLine("      health " + h.State);

        if (args.Length > 0 && File.Exists(args[0])) { Jit(args[0]); Update(args[0]); }
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED"); return fails == 0 ? 0 : 1;
    }

    // compile every method: a call this Windows does not have fails here instead of on someone's computer
    static void Jit(string exe)
    {
        var f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly; int n = 0;
        foreach (var t in Assembly.LoadFrom(Path.GetFullPath(exe)).GetTypes()) foreach (var m in t.GetMethods(f).Cast<MethodBase>().Concat(t.GetConstructors(f)))
            { if (m.IsAbstract || m.ContainsGenericParameters || (m.Attributes & MethodAttributes.PinvokeImpl) != 0) continue; n++; try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch (Exception x) { Ok(false, "jit " + t.Name + "." + m.Name + ": " + x.Message); } }
        Console.WriteLine("ok    " + n + " methods compile");
    }

    static void Update(string exe)
    {
        var data = File.ReadAllBytes(exe); string sha; using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        var v = AssemblyName.GetAssemblyName(Path.GetFullPath(exe)).Version; var ver = new Version(v.Major, v.Minor, v.Build);
        var r = Updater.Parse("{\"tag_name\":\"v" + ver + "\",\"assets\":[{\"name\":\"x\"},{\"name\":\"Khiffa.exe\",\"browser_download_url\":\"https://github.com/a\",\"digest\":\"sha256:" + sha + "\"}]}");
        Ok(r != null && r.Version == ver && r.Sha256 == sha, "release parsed"); Ok(Updater.Parse("{\"tag_name\":\"v9.9.9\",\"assets\":[{\"name\":\"Khiffa.exe\",\"browser_download_url\":\"x\",\"digest\":null}]}") == null, "a release without a checksum is refused");

        // replace a program while it is running
        var dir = Path.Combine(Path.GetTempPath(), "khiffa-upd"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); var target = Path.Combine(dir, "Khiffa.exe"); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), target);
        using (var p = Process.Start(new ProcessStartInfo(target, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true }))
        {
            long len = new FileInfo(target).Length;
            foreach (var bad in new[] { new Updater.Release { Version = ver, Sha256 = new string('0', 64) }, new Updater.Release { Version = new Version(9, 9, 9), Sha256 = sha } })
            { bool threw = false; try { Updater.Swap(data, bad, target); } catch { threw = true; } Ok(threw && new FileInfo(target).Length == len && !File.Exists(target + ".new"), "a bad update must change nothing"); }
            Updater.Swap(data, r, target); Ok(File.ReadAllBytes(target).SequenceEqual(data) && File.Exists(target + ".old"), "update swapped"); try { p.Kill(); } catch { }
        }
        Console.WriteLine("ok    update");
    }
}
