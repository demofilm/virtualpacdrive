using System.Diagnostics;
using System.Text.RegularExpressions;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.UsbIp;

/// <summary>One device the USB/IP client driver has imported: its port number and where it came from ("usbip://127.0.0.1:3240/1-1").</summary>
public sealed record UsbIpPort(int Port, string Url);

/// <summary>What this program needs from usbip-win2's command line tool. A fake stands in for it in the tests.</summary>
public interface IUsbIpTool
{
    /// <summary>Is the USB/IP client driver (usbip-win2) installed?</summary>
    bool Installed { get; }

    /// <summary>The devices the driver has imported right now.</summary>
    IReadOnlyList<UsbIpPort> Ports();

    /// <summary>Attaches a device of a USB/IP server. Null when it worked, else what went wrong.</summary>
    string? Attach(int serverPort, string busId);

    string? Detach(int port);
}

/// <summary>
/// usbip.exe of usbip-win2 (https://github.com/vadimgrn/usbip-win2, BSD-2-Clause): the Windows driver that turns a USB/IP server into
/// USB devices. Attaching and detaching need no administrator rights; installing the driver does (see the installer).
/// </summary>
public sealed partial class UsbIpTool : IUsbIpTool
{
    public const string Host = "127.0.0.1";

    private const int TimeoutMs = 15_000;

    /// <summary>Where the driver's installer puts the tool, or null.</summary>
    public static string? FindExe()
    {
        foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (!string.IsNullOrEmpty(root))
            {
                string path = Path.Combine(root, "USBip", "usbip.exe");
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }

    public bool Installed => FindExe() is not null;

    /// <summary>Where the driver installer is looked for instead of "drivers" next to the program (the tests use this).</summary>
    public static string? DriversFolder { get; set; }

    /// <summary>The usbip-win2 installer this program ships (next to the program, in "drivers"), or null.</summary>
    public static string? BundledInstaller()
    {
        string folder = DriversFolder ?? Path.Combine(AppContext.BaseDirectory, "drivers");
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder, "USBip-*-x64.exe").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            : null;
    }

    /// <summary>
    /// Runs the bundled driver installer silently (the caller must be elevated: it installs a kernel driver). Returns the installer's
    /// exit code, or -1 when there is no installer or it would not start.
    /// </summary>
    public static int InstallDriver()
    {
        string? installer = BundledInstaller();
        if (installer is null)
        {
            Log.Error("usbip-win2 installer not found next to the program");
            return -1;
        }

        try
        {
            var info = new ProcessStartInfo(installer, "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES") { UseShellExecute = false, CreateNoWindow = true };
            using var process = Process.Start(info);
            if (process is null)
            {
                return -1;
            }

            process.WaitForExit();
            Log.Info($"usbip-win2 installer finished with exit code {process.ExitCode}");
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("usbip-win2 installer could not be started", ex);
            return -1;
        }
    }

    public IReadOnlyList<UsbIpPort> Ports()
    {
        var (ok, output) = Run("port");
        return ok ? ParsePorts(output) : [];
    }

    public string? Attach(int serverPort, string busId)
    {
        var (ok, output) = Run("-t", serverPort.ToString(), "attach", "-r", Host, "-b", busId, "--once");
        return ok ? null : Last(output, "attach failed");
    }

    public string? Detach(int port)
    {
        var (ok, output) = Run("detach", "-p", port.ToString());
        return ok ? null : Last(output, "detach failed");
    }

    /// <summary>Reads the output of "usbip port": a "Port 01: ..." line followed by "-> usbip://host:port/busid".</summary>
    public static IReadOnlyList<UsbIpPort> ParsePorts(string output)
    {
        var result = new List<UsbIpPort>();
        int current = -1;
        foreach (string raw in output.Split('\n'))
        {
            string line = raw.Trim();
            var port = PortLine().Match(line);
            if (port.Success)
            {
                current = int.Parse(port.Groups[1].Value);
                continue;
            }

            var url = UrlLine().Match(line);
            if (url.Success && current >= 0)
            {
                result.Add(new UsbIpPort(current, url.Groups[1].Value));
                current = -1;
            }
        }

        return result;
    }

    [GeneratedRegex(@"^Port\s+(\d+)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex PortLine();

    [GeneratedRegex(@"->\s*(usbip://\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex UrlLine();

    private static string Last(string output, string fallback)
    {
        string? line = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return line ?? fallback;
    }

    private static (bool Ok, string Output) Run(params string[] args)
    {
        string? exe = FindExe();
        if (exe is null)
        {
            return (false, "usbip.exe was not found (the USB/IP driver is not installed)");
        }

        try
        {
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string arg in args)
            {
                info.ArgumentList.Add(arg);
            }

            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }

                return (false, "usbip.exe did not answer in time");
            }

            string text = stdout.Result + stderr.Result;
            if (process.ExitCode != 0)
            {
                Log.Debug($"usbip {string.Join(' ', args)} -> exit {process.ExitCode}: {text.Trim()}");
            }

            return (process.ExitCode == 0, text);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return (false, ex.Message);
        }
    }
}
