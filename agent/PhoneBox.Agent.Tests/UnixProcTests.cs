using PhoneBox.Agent;
using Xunit;

public sealed class UnixProcTests
{
    [Theory]
    [InlineData("(WindowServer)", "", "WindowServer")]
    [InlineData("/System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer",
        "/System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer", "WindowServer")]
    [InlineData("Cursor Helper (Renderer)", "", "Cursor Helper (Renderer)")]
    [InlineData("  (launchd)  ", "", "launchd")]
    public void SplitPsComm_KeepsPathsSeparateFromCanonicalNames(string raw, string path, string comm)
    {
        var got = UnixProc.SplitPsComm(raw);
        Assert.Equal(path, got.Path);
        Assert.Equal(comm, got.Comm);
    }

    [Fact]
    public void ParsePsCommLine_ParenthesizedCommandIsCanonicalNameNotPath()
    {
        var row = UnixProc.ParsePsCommLine("  88   0  12345   0:00.00 (WindowServer)");
        Assert.NotNull(row);
        Assert.Equal(88, row.Value.Pid);
        Assert.Equal(0u, row.Value.Uid);
        Assert.Equal(12345, row.Value.RssKb);
        Assert.Equal("", row.Value.Path);
        Assert.Equal("WindowServer", row.Value.Comm);
        Assert.Contains(row.Value.Comm, UnixProc.Protected);
    }

    [Theory]
    [InlineData("0:00.01", 10)]
    [InlineData("225:07.72", 13_507_720)] // macOS ps counts minutes past 59
    [InlineData("1:02:03.50", 3_723_500)]
    [InlineData("2-01:00:00", 176_400_000)]
    public void ParsePsCommLine_ReadsTheCpuTime(string time, long expectedMs)
    {
        var row = UnixProc.ParsePsCommLine($"  419    88 112560 {time} /System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer");
        Assert.NotNull(row);
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), row.Value.CpuTime);
        Assert.Equal("WindowServer", row.Value.Comm);
    }

    [Fact]
    public void ParsePsCommLine_KeepsARowWhoseCpuTimeIsUnreadable()
    {
        var row = UnixProc.ParsePsCommLine("  419    88 112560 - /System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer");
        Assert.NotNull(row);
        Assert.Null(row.Value.CpuTime);
        Assert.Equal("WindowServer", row.Value.Comm);
    }

    [Theory]
    [InlineData("Google Chrome Helper (Renderer)",
        "/Applications/Google Chrome.app/Contents/Frameworks/Google Chrome Framework.framework/Helpers/Google Chrome Helper (Renderer).app/Contents/MacOS/Google Chrome Helper (Renderer)", null, "Google Chrome")]
    [InlineData("Autoupdate", "/Applications/Example.app/Contents/Frameworks/Sparkle.framework/Versions/B/Autoupdate", null, "Example")]
    [InlineData("2.1.332", "/Users/me/.local/bin/claude", "/Users/me/.local/share/claude/versions/2.1.332", "claude")]
    [InlineData("claude-1", "", "/Users/me/.local/bin/claude-1", "claude")]
    [InlineData("python3.12", "/Users/me/.local/share/uv/python/cpython-3.12.13-macos-aarch64-none/bin/python3.12", null, "python")]
    [InlineData("Python", "/opt/homebrew/Cellar/python@3.14/3.14.7/Frameworks/Python.framework/Versions/3.14/Resources/Python.app/Contents/MacOS/Python", null, "Python")]
    [InlineData("Xcode", "/Applications/Xcode 26.1.app/Contents/MacOS/Xcode", null, "Xcode")]
    [InlineData("WindowServer", "/System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer", null, "WindowServer")]
    [InlineData("python3", "", null, "python3")]
    [InlineData("X11", "", null, "X11")]
    [InlineData("md5", "", null, "md5")]
    public void AppName_IsTheAppWithoutAVersion(string name, string path, string? executable, string expected) =>
        Assert.Equal(expected, UnixProc.AppName(name, path.Length > 0 ? path : null, () => executable));

    [Fact]
    public void AppName_ReadsTheExecutableOnlyWhenTheNameIsAVersion() =>
        Assert.Equal("Safari", UnixProc.AppName("Safari", "/Applications/Safari.app/Contents/MacOS/Safari", () => throw new InvalidOperationException()));

    [Theory]
    // argv0 is matched whole, so a path with spaces leaves no fragment of itself behind
    [InlineData("/Applications/Visual Studio Code.app/Contents/Frameworks/Code Helper (GPU).app/Contents/MacOS/Code Helper (GPU) --type=gpu-process --lang=en-US",
        "/Applications/Visual Studio Code.app/Contents/Frameworks/Code Helper (GPU).app/Contents/MacOS/Code Helper (GPU)", "Code Helper (GPU) --type=gpu-process --lang=en-US")]
    // an interpreter's own flags give way to the script it runs
    [InlineData("/usr/bin/python3 -I /Users/me/tools/report.py", "/usr/bin/python3", "/Users/me/tools/report.py")]
    [InlineData("/x/Python -E /Users/me/.local/bin/mytool sync now", "/x/Python", "/Users/me/.local/bin/mytool sync now")]
    [InlineData("python3 -u fetch.py apple", "python3", "fetch.py apple")]
    // otherwise options follow the program's name
    [InlineData("/x/Python -c print(1)", "/x/Python", "Python -c print(1)")]
    [InlineData("node --inspect", "node", "node --inspect")]
    [InlineData("/Users/me/.local/share/claude/versions/2.1.332 --print", "/Users/me/.local/share/claude/versions/2.1.332", "claude --print")]
    [InlineData("/System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer -daemon", "WindowServer", "WindowServer -daemon")]
    [InlineData("/Users/me/.local/bin/claude mcp serve", "/Users/me/.local/bin/claude", "mcp serve")]
    [InlineData("/Applications/Safari.app/Contents/MacOS/Safari", "/Applications/Safari.app/Contents/MacOS/Safari", null)]
    public void InstanceArgs_StartWithWhatTellsTheInstanceApart(string cmd, string argv0, string? expected) =>
        Assert.Equal(expected, UnixProc.InstanceArgs(cmd, argv0, f => f.StartsWith("/Users/me/", StringComparison.Ordinal)));

    [Theory]
    [InlineData("Processes: 812 total\nLoad Avg: 2.1, 2.4, 2.6\n\nPID TIME    \n0   02:49:57\n", 10_197_000)]
    [InlineData("PID TIME\n0   12:34.56\n", 754_560)]
    public void ParseTopKernelTime_ReadsTheLastLine(string output, long expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), UnixProc.ParseTopKernelTime(output));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("PID TIME\n")]
    [InlineData("PID TIME\n88  00:01.00\n")]
    public void ParseTopKernelTime_IsNullWithoutAKernelRow(string? output) =>
        Assert.Null(UnixProc.ParseTopKernelTime(output));
}
