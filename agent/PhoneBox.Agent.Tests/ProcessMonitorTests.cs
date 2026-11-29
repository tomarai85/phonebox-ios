using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class ProcessMonitorTests
{
    private static ProcessMonitor NewMonitor() =>
        new(NullLogger<ProcessMonitor>.Instance, new SessionMonitor(NullLogger<SessionMonitor>.Instance));

    private static void SampleTwice(ProcessMonitor mon)
    {
        mon.Sample();
        mon.Sample();
    }

    [Fact]
    public void KernelTaskAndWindowServerAreProtectedFromKill()
    {
        Assert.Contains("kernel_task", UnixProc.Protected);
        Assert.Contains("WindowServer", UnixProc.Protected);

        var mon = NewMonitor();
        var byName = mon.Kill("kernel_task");
        Assert.Equal(0, byName.Killed);
        Assert.Contains("protected", byName.Error, StringComparison.OrdinalIgnoreCase);

        byName = mon.Kill("WindowServer");
        Assert.Equal(0, byName.Killed);
        Assert.Contains("protected", byName.Error, StringComparison.OrdinalIgnoreCase);

        // Request spelling must not bypass Ordinal protected entries (e.g. "Finder").
        byName = mon.Kill("finder");
        Assert.Equal(0, byName.Killed);
        Assert.Contains("protected", byName.Error, StringComparison.OrdinalIgnoreCase);

        var byPid = mon.KillPid(0);
        Assert.Equal(0, byPid.Killed);
        Assert.Contains("protected", byPid.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PID 0", byPid.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void MacOsKernelTaskAppearsInSnapshotWhenEnumerated()
    {
        if (!OperatingSystem.IsMacOS()) return;

        var mon = NewMonitor();
        SampleTwice(mon);
        var groups = mon.Snapshot();
        var kernel = Assert.Single(groups, g => g.Name.Equals("kernel_task", StringComparison.Ordinal));
        Assert.True(kernel.Locked);
        Assert.True(kernel.MemMb > 0); // wired memory via vm_stat

        // GetProcessesByName("kernel_task") misses PID 0 when ProcessName is empty; Detail must still resolve it.
        var detail = mon.Detail("kernel_task");
        var instance = Assert.Single(detail.Instances, i => i.Pid == 0);
        Assert.True(instance.Locked);
        Assert.True(instance.MemMb > 0);
        Assert.True(detail.Locked);
    }

    [Fact]
    public void MacOsWindowServerHasPositiveMemoryWhenRunning()
    {
        if (!OperatingSystem.IsMacOS()) return;
        // Skip only when the OS process is absent; a missing snapshot entry while it runs is a failure.
        if (!WindowServerIsRunning()) return;

        var mon = NewMonitor();
        SampleTwice(mon);
        var windowServer = Assert.Single(mon.Snapshot(),
            g => g.Name.Equals("WindowServer", StringComparison.Ordinal));
        Assert.True(windowServer.MemMb > 0);
    }

    [Fact]
    public void MacOsAnotherUsersProcessShowsTheCpuPsMeasures()
    {
        // WindowServer runs as _windowserver: .NET cannot read its CPU time, ps (setuid root) can
        if (!OperatingSystem.IsMacOS() || !WindowServerIsRunning()) return;

        var mon = NewMonitor();
        var before = PsCpuTime("WindowServer");
        var start = Stopwatch.GetTimestamp();
        mon.Sample();
        Thread.Sleep(2000);
        mon.Sample();
        var used = PsCpuTime("WindowServer") - before;
        var expected = used.TotalSeconds / Stopwatch.GetElapsedTime(start).TotalSeconds / Environment.ProcessorCount * 100;
        if (expected < 0.2) return; // too idle to tell a reading from 0

        var windowServer = Assert.Single(mon.Snapshot(), g => g.Name.Equals("WindowServer", StringComparison.Ordinal));
        Assert.InRange(windowServer.Cpu, expected * 0.5, expected * 1.5 + 0.1);
    }

    [Fact]
    public void MacOsAVersionNamedProgramIsOneRowUnderItsInstallFolder()
    {
        // Claude Code's binary is …/claude/versions/2.1.332: a copy of sleep stands in for it
        if (!OperatingSystem.IsMacOS()) return;
        var root = Path.Combine(Path.GetTempPath(), "pb-" + Guid.NewGuid().ToString("N"));
        var exe = Path.Combine(root, "pbtool", "versions", "1.2.3");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.Copy("/bin/sleep", exe);
        using (var sign = Process.Start("/usr/bin/codesign", ["--force", "--sign", "-", exe])) sign.WaitForExit(); // a copied system binary is killed unsigned
        var running = new[] { Process.Start(exe, "30"), Process.Start(exe, "30") };
        try
        {
            var mon = NewMonitor();
            SampleTwice(mon);
            var groups = mon.Snapshot();
            var row = Assert.Single(groups, g => g.Name == "pbtool");
            Assert.Equal("pbtool", row.Title);
            Assert.True(row.Count >= 2);
            Assert.DoesNotContain(groups, g => g.Name == "1.2.3" || g.Title == "1.2.3");

            var detail = mon.Detail("pbtool");
            Assert.Equal("pbtool", detail.Name);
            var pids = detail.Instances.Select(i => i.Pid).ToList();
            Assert.Contains(running[0].Id, pids);
            Assert.Contains(running[1].Id, pids);
        }
        finally
        {
            foreach (var p in running) { try { p.Kill(); p.WaitForExit(); } catch { } p.Dispose(); }
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The CPU time <c>ps</c> reports for the process named <paramref name="name"/>, read here rather than through UnixProc.</summary>
    private static TimeSpan PsCpuTime(string name)
    {
        using var ps = Process.Start(new ProcessStartInfo("/bin/ps", "-axww -o time=,comm=") { RedirectStandardOutput = true })!;
        var lines = ps.StandardOutput.ReadToEnd().Split('\n');
        ps.WaitForExit();
        var line = lines.Select(l => l.Trim().Split(' ', 2)).First(f => f.Length == 2 && Path.GetFileName(f[1].Trim()) == name);
        var parts = line[0].Split(':'); // minutes:seconds.hundredths
        return TimeSpan.FromMinutes(int.Parse(parts[0])) + TimeSpan.FromSeconds(double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>True when a live process is WindowServer by .NET name or <c>ps</c> comm — not via Snapshot().</summary>
    private static bool WindowServerIsRunning()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.ProcessName.Equals("WindowServer", StringComparison.OrdinalIgnoreCase)) return true;
                    if ((UnixProc.Comm(p.Id) ?? "").Equals("WindowServer", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
            }
        }
        return false;
    }

    [Fact]
    public void MacOsKernelWiredBytes_ReadsVmStat()
    {
        if (!OperatingSystem.IsMacOS()) return;
        Assert.True(UnixProc.KernelWiredBytes() > 0);
    }

    [Fact]
    public void NonMacOsDoesNotListPid0InSnapshot()
    {
        if (OperatingSystem.IsMacOS()) return;

        var mon = NewMonitor();
        SampleTwice(mon);
        Assert.DoesNotContain(mon.Snapshot(), g => g.Name.Equals("Idle", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(mon.Snapshot(), g => g.Name.Equals("kernel_task", StringComparison.OrdinalIgnoreCase));
    }
}
