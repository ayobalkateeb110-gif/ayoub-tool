using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AyoubTool.Models;

namespace AyoubTool.Services;

/// <summary>
/// Asynchronous external CLI process runner with real-time streaming, progress parsing, and cancellation.
/// </summary>
public class CommandRunnerService
{
    private static readonly Regex PercentRegex = new(@"(\d{1,3})\s*%", RegexOptions.Compiled);

    public async Task<CommandResult> RunAsync(
        string executable,
        string arguments,
        Action<LogLevel, string> log,
        Action<int>? onProgress = null,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        log(LogLevel.Command, $"> {Path.GetFileName(executable)} {arguments}");

        var psi = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? AppContext.BaseDirectory : workingDirectory
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        try
        {
            if (!process.Start())
            {
                log(LogLevel.Error, $"فشل تشغيل المحرك: {executable}");
                return new CommandResult { ExitCode = -1, StdErr = "Failed to start process" };
            }
        }
        catch (Exception ex)
        {
            log(LogLevel.Error, $"تعذر تشغيل '{executable}': {ex.Message}");
            return new CommandResult { ExitCode = -1, StdErr = ex.Message };
        }

        using var reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch { /* ignored */ }
        });

        Task readOut = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                stdout.AppendLine(line);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    log(LogLevel.Output, line);
                    ParseProgress(line, onProgress);
                }
            }
        }, CancellationToken.None);

        Task readErr = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                stderr.AppendLine(line);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var lvl = line.Contains("FAILED", StringComparison.OrdinalIgnoreCase) ||
                              line.Contains("error", StringComparison.OrdinalIgnoreCase)
                        ? LogLevel.Error
                        : LogLevel.Output;
                    log(lvl, line);
                    ParseProgress(line, onProgress);
                }
            }
        }, CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(ct);
            await Task.WhenAll(readOut, readErr);
            return new CommandResult
            {
                ExitCode = process.ExitCode,
                StdOut = stdout.ToString(),
                StdErr = stderr.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            log(LogLevel.Warning, "تم إيقاف العملية من قبل المستخدم.");
            return new CommandResult { ExitCode = -2, Cancelled = true, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
        }
    }

    private static void ParseProgress(string line, Action<int>? onProgress)
    {
        if (onProgress == null) return;
        var m = PercentRegex.Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out int pct) && pct >= 0 && pct <= 100)
            onProgress(pct);
    }
}

/// <summary>
/// Manages open-source servicing engines (including GitHub Releases one-click installation) and USB drivers.
/// </summary>
public class EngineManagerService
{
    public string ProgramToolsDir { get; }
    public string UserToolsDir { get; }
    public List<EngineToolInfo> Catalog { get; }
    public List<UsbDriverInfo> Drivers { get; }

    public EngineManagerService()
    {
        ProgramToolsDir = Path.Combine(AppContext.BaseDirectory, "tools");
        UserToolsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AyoubTool", "tools");
        Directory.CreateDirectory(UserToolsDir);

        Catalog = new List<EngineToolInfo>
        {
            new()
            {
                ToolId = "adb",
                DisplayName = "Android SDK Platform-Tools (ADB)",
                Category = "ADB / Fastboot / All",
                ExecutableName = "adb.exe",
                License = "Apache 2.0 (Google)",
                RepoUrl = "https://developer.android.com/tools/releases/platform-tools",
                DirectDownloadUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip",
                DescriptionAr = "المحرك الرسمي من Google لعمليات ADB، التعريب، Sideload، اللاسلكي، والتشخيص."
            },
            new()
            {
                ToolId = "fastboot",
                DisplayName = "Android SDK Platform-Tools (Fastboot)",
                Category = "Fastboot / Xiaomi / Huawei",
                ExecutableName = "fastboot.exe",
                License = "Apache 2.0 (Google)",
                RepoUrl = "https://developer.android.com/tools/releases/platform-tools",
                DirectDownloadUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip",
                DescriptionAr = "المحرك الرسمي للتفليش والفورمات وتبديل A/B Slot وإدارة البوتلودر."
            },
            new()
            {
                ToolId = "heimdall",
                DisplayName = "Thor / Heimdall (Samsung Open-Source)",
                Category = "Samsung Download Mode",
                ExecutableName = "thor.exe",
                License = "MPL-2.0 / MIT",
                RepoUrl = "https://github.com/Samsung-Loki/Thor",
                GitHubRepoSlug = "Samsung-Loki/Thor",
                AssetMatchKeyword = "win",
                DescriptionAr = "محرك مفتوح المصدر لتفليش أجهزة سامسونج وقراءة PIT عبر Download Mode."
            },
            new()
            {
                ToolId = "mtk",
                DisplayName = "MTKClient (bkerler/mtkclient)",
                Category = "MediaTek BROM / Preloader",
                ExecutableName = "mtk.exe",
                License = "GPL-3.0",
                RepoUrl = "https://github.com/bkerler/mtkclient",
                GitHubRepoSlug = "bkerler/mtkclient",
                AssetMatchKeyword = "win",
                DescriptionAr = "محرك مفتوح المصدر لتفليش وفورمات وسحب أقسام NVRAM لمعالجات MediaTek."
            },
            new()
            {
                ToolId = "edl",
                DisplayName = "Qualcomm EDL-NG / EDL",
                Category = "Qualcomm EDL 9008",
                ExecutableName = "edl-ng.exe",
                License = "MIT / GPL-3.0",
                RepoUrl = "https://github.com/strongtz/edl-ng",
                GitHubRepoSlug = "strongtz/edl-ng",
                AssetMatchKeyword = "win",
                DescriptionAr = "محرك مفتوح المصدر لبروتوكولات Sahara وFirehose لتفليش وفورمات Qualcomm 9008."
            },
            new()
            {
                ToolId = "spd_dump",
                DisplayName = "Spreadtrum Flash (spd_dump)",
                Category = "SPD / Unisoc BROM & Diag",
                ExecutableName = "spd_dump.exe",
                License = "GPL-3.0",
                RepoUrl = "https://github.com/ilyakurdyukov/spreadtrum_flash",
                GitHubRepoSlug = "ilyakurdyukov/spreadtrum_flash",
                AssetMatchKeyword = "win",
                DescriptionAr = "محرك مفتوح المصدر لمعالجات Spreadtrum / Unisoc وتحميل FDL وتفليش الأقسام."
            },
            new()
            {
                ToolId = "potatonv",
                DisplayName = "PotatoNV (Huawei Kirin COM 1.0)",
                Category = "Huawei / Honor HiSilicon",
                ExecutableName = "PotatoNV.exe",
                License = "MIT",
                RepoUrl = "https://github.com/kitsuned/PotatoNV",
                GitHubRepoSlug = "kitsuned/PotatoNV",
                AssetMatchKeyword = "win",
                DescriptionAr = "أداة مفتوحة المصدر لأجهزة Huawei بمعالجات Kirin عبر وضع USB COM 1.0."
            }
        };

        Drivers = new List<UsbDriverInfo>
        {
            new() { Name = "Google USB Driver (ADB / Fastboot)", TargetChipsets = "Android Universal", Notes = "التعريف الرسمي لوضعي ADB وFastboot على ويندوز.", OfficialUrl = "https://developer.android.com/studio/run/win-usb" },
            new() { Name = "Samsung Android USB Driver", TargetChipsets = "Samsung MTP & Download", Notes = "ضروري لأوضاع MTP والمودم وDownload Mode.", OfficialUrl = "https://developer.samsung.com/android-usb-driver" },
            new() { Name = "UsbDk (Windows USB Development Kit)", TargetChipsets = "MTKClient / EDL / LibUSB", Notes = "تعريف مفتوح المصدر مطلوب لتشغيل MTKClient بوضع BROM/Preloader.", OfficialUrl = "https://github.com/daynix/UsbDk/releases" },
            new() { Name = "Zadig (WinUSB / libusb-win32)", TargetChipsets = "Heimdall / SPD / EDL", Notes = "أداة مفتوحة المصدر لتثبيت تعريف WinUSB لأجهزة Download Mode وSPD.", OfficialUrl = "https://zadig.akeo.ie/" },
            new() { Name = "Qualcomm HS-USB QDLoader 9008", TargetChipsets = "Qualcomm Snapdragon EDL", Notes = "يُظهر الجهاز كمنفذ QDLoader 9008 (VID_05C6&PID_9008).", OfficialUrl = "https://github.com/strongtz/edl-ng#prerequisites" }
        };

        RefreshStatuses();
    }

    public void RefreshStatuses()
    {
        foreach (var tool in Catalog)
        {
            string? resolved = ResolveToolPath(tool.ToolId);
            tool.ResolvedPath = resolved ?? string.Empty;
            tool.IsInstalled = !string.IsNullOrEmpty(resolved);
        }
    }

    public string? ResolveToolPath(string toolId)
    {
        var tool = Catalog.FirstOrDefault(t => t.ToolId.Equals(toolId, StringComparison.OrdinalIgnoreCase));
        if (tool == null) return null;

        var names = new List<string> { tool.ExecutableName };
        if (toolId == "edl") names.AddRange(new[] { "edl.exe", "edl.bat" });
        else if (toolId == "mtk") names.AddRange(new[] { "mtk.bat", "mtk_console.exe" });
        else if (toolId == "heimdall") names.AddRange(new[] { "heimdall.exe", "thor.exe" });

        foreach (string root in new[] { ProgramToolsDir, UserToolsDir })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string exeName in names)
            {
                string direct = Path.Combine(root, exeName);
                if (File.Exists(direct)) return direct;
                string sub = Path.Combine(root, toolId, exeName);
                if (File.Exists(sub)) return sub;
                string pt = Path.Combine(root, "platform-tools", exeName);
                if (File.Exists(pt)) return pt;
            }
            // Recursive shallow scan inside tool subfolder
            string toolFolder = Path.Combine(root, toolId);
            if (Directory.Exists(toolFolder))
            {
                foreach (string exeName in names)
                {
                    string? found = Directory.GetFiles(toolFolder, exeName, SearchOption.AllDirectories).FirstOrDefault();
                    if (found != null) return found;
                }
            }
        }

        // Check system PATH
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                foreach (string exeName in names)
                {
                    try
                    {
                        string full = Path.Combine(dir.Trim(), exeName);
                        if (File.Exists(full)) return full;
                    }
                    catch { /* ignore */ }
                }
            }
        }
        return null;
    }

    public async Task<bool> DownloadPlatformToolsAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        const string url = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
        string zipPath = Path.Combine(UserToolsDir, "platform-tools-latest-windows.zip");

        try
        {
            log(LogLevel.Info, "جاري تحميل Android SDK Platform-Tools الرسمية من Google...");
            await DownloadFileAsync(url, zipPath, progress, ct);
            log(LogLevel.Info, "جاري فك ضغط Platform-Tools...");
            ZipFile.ExtractToDirectory(zipPath, UserToolsDir, overwriteFiles: true);
            File.Delete(zipPath);
            RefreshStatuses();
            log(LogLevel.Success, "تم تثبيت Android Platform-Tools بنجاح.");
            return true;
        }
        catch (Exception ex)
        {
            log(LogLevel.Error, $"فشل تحميل Platform-Tools: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> InstallEngineFromGitHubAsync(EngineToolInfo tool, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        if (tool.ToolId is "adb" or "fastboot")
            return await DownloadPlatformToolsAsync(log, progress, ct);

        if (string.IsNullOrWhiteSpace(tool.GitHubRepoSlug))
        {
            OpenUrl(tool.RepoUrl);
            return false;
        }

        try
        {
            log(LogLevel.Info, $"البحث عن أحدث إصدار ويندوز لـ {tool.DisplayName} عبر GitHub Releases...");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AyoubTool/2.0");

            string apiUrl = $"https://api.github.com/repos/{tool.GitHubRepoSlug}/releases/latest";
            string json = await http.GetStringAsync(apiUrl, ct);
            using var doc = JsonDocument.Parse(json);

            string? assetUrl = null;
            string? assetName = null;

            if (doc.RootElement.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.GetProperty("name").GetString() ?? string.Empty;
                    string dl = asset.GetProperty("browser_download_url").GetString() ?? string.Empty;
                    bool isWin = name.Contains("win", StringComparison.OrdinalIgnoreCase) ||
                                 name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    bool isSupported = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                       name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    if (isWin && isSupported)
                    {
                        assetName = name;
                        assetUrl = dl;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(assetUrl) || string.IsNullOrEmpty(assetName))
            {
                log(LogLevel.Warning, $"لم يُعثر على ملف ويندوز مباشر في أحدث إصدار — تم فتح صفحة {tool.DisplayName} للتحميل اليدوي.");
                OpenUrl(tool.RepoUrl + "/releases");
                return false;
            }

            string targetDir = Path.Combine(UserToolsDir, tool.ToolId);
            Directory.CreateDirectory(targetDir);
            string dlPath = Path.Combine(targetDir, assetName);

            log(LogLevel.Info, $"جاري تحميل {assetName}...");
            await DownloadFileAsync(assetUrl, dlPath, progress, ct);

            if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                log(LogLevel.Info, $"جاري فك ضغط {assetName}...");
                ZipFile.ExtractToDirectory(dlPath, targetDir, overwriteFiles: true);
                File.Delete(dlPath);
            }

            RefreshStatuses();
            log(LogLevel.Success, $"تم تثبيت {tool.DisplayName} بنجاح في مجلد المحركات.");
            return true;
        }
        catch (Exception ex)
        {
            log(LogLevel.Warning, $"تعذر التحميل التلقائي لـ {tool.DisplayName}: {ex.Message}. يمكنك تحميله من الرابط الرسمي.");
            OpenUrl(tool.RepoUrl + "/releases");
            return false;
        }
    }

    private static async Task DownloadFileAsync(string url, string destination, Action<int> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AyoubTool/2.0");
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long? total = resp.Content.Headers.ContentLength;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);

        byte[] buffer = new byte[65536];
        long downloaded = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;
            if (total.HasValue && total.Value > 0)
                progress((int)(downloaded * 100 / total.Value));
        }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch { /* ignored */ }
    }
}

/// <summary>
/// Real-time device detector with Windows WMI USB Hot-Plug monitoring (ManagementEventWatcher).
/// </summary>
public class DeviceMonitorService : IDisposable
{
    private readonly EngineManagerService _engines;
    private readonly CommandRunnerService _runner;
    private ManagementEventWatcher? _usbWatcher;
    private Timer? _debounceTimer;

    public event Action? UsbTopologyChanged;

    public DeviceMonitorService(EngineManagerService engines, CommandRunnerService runner)
    {
        _engines = engines;
        _runner = runner;
    }

    public void StartHotPlugMonitor()
    {
        try
        {
            var query = new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent WHERE EventType = 2 OR EventType = 3");
            _usbWatcher = new ManagementEventWatcher(query);
            _usbWatcher.EventArrived += (_, _) =>
            {
                _debounceTimer?.Dispose();
                _debounceTimer = new Timer(_ => UsbTopologyChanged?.Invoke(), null, 750, Timeout.Infinite);
            };
            _usbWatcher.Start();
        }
        catch
        {
            // Fallback silently if WMI event subscription is restricted
        }
    }

    public void Dispose()
    {
        _debounceTimer?.Dispose();
        if (_usbWatcher != null)
        {
            try { _usbWatcher.Stop(); } catch { }
            _usbWatcher.Dispose();
        }
    }

    public async Task<List<ConnectedDevice>> ScanAllDevicesAsync(CancellationToken ct = default)
    {
        var devices = new List<ConnectedDevice>();

        // 1. Scan ADB devices
        string? adb = _engines.ResolveToolPath("adb");
        if (!string.IsNullOrEmpty(adb))
        {
            var res = await _runner.RunAsync(adb, "devices -l", (_, _) => { }, null, null, ct);
            if (res.Success)
            {
                foreach (string line in res.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
                    var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        string serial = parts[0];
                        string state = parts[1];
                        string model = parts.FirstOrDefault(p => p.StartsWith("model:"))?.Replace("model:", "") ?? "Android Device";
                        devices.Add(new ConnectedDevice
                        {
                            Id = $"ADB:{serial}",
                            Mode = state.Equals("sideload", StringComparison.OrdinalIgnoreCase) ? "ADB Sideload" :
                                   state.Equals("recovery", StringComparison.OrdinalIgnoreCase) ? "ADB Recovery" : "ADB",
                            DisplayName = model,
                            PortOrSerial = serial,
                            Details = $"State: {state}",
                            BadgeColor = state == "device" ? "#10B981" : "#F59E0B"
                        });
                    }
                }
            }
        }

        // 2. Scan Fastboot devices
        string? fb = _engines.ResolveToolPath("fastboot");
        if (!string.IsNullOrEmpty(fb))
        {
            var res = await _runner.RunAsync(fb, "devices", (_, _) => { }, null, null, ct);
            if (res.Success)
            {
                foreach (string line in res.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Trim().Split('\t', ' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        devices.Add(new ConnectedDevice
                        {
                            Id = $"FB:{parts[0]}",
                            Mode = "Fastboot",
                            DisplayName = "Fastboot Device",
                            PortOrSerial = parts[0],
                            Details = parts[1],
                            BadgeColor = "#17D5FF"
                        });
                    }
                }
            }
        }

        // 3. Scan Windows PnP / COM Ports via WMI
        await Task.Run(() =>
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT Name, DeviceID, Caption FROM Win32_PnPEntity WHERE Caption LIKE '%(COM%' OR DeviceID LIKE '%VID_04E8%' OR DeviceID LIKE '%VID_05C6%' OR DeviceID LIKE '%VID_0E8D%' OR DeviceID LIKE '%VID_1782%' OR DeviceID LIKE '%VID_12D1%'");

                foreach (ManagementObject obj in searcher.Get())
                {
                    string name = obj["Caption"]?.ToString() ?? obj["Name"]?.ToString() ?? string.Empty;
                    string devId = obj["DeviceID"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    string comPort = ExtractComPort(name);
                    string mode;
                    string color;

                    if (devId.Contains("VID_05C6&PID_9008", StringComparison.OrdinalIgnoreCase) || name.Contains("9008", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = "Qualcomm EDL 9008";
                        color = "#3B82F6";
                    }
                    else if (devId.Contains("VID_0E8D", StringComparison.OrdinalIgnoreCase) || name.Contains("MediaTek", StringComparison.OrdinalIgnoreCase) || name.Contains("PreLoader", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = name.Contains("PreLoader", StringComparison.OrdinalIgnoreCase) ? "MTK Preloader" : "MTK BROM";
                        color = "#F59E0B";
                    }
                    else if (devId.Contains("VID_1782", StringComparison.OrdinalIgnoreCase) || name.Contains("SPRD", StringComparison.OrdinalIgnoreCase) || name.Contains("Spreadtrum", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = "SPD / Unisoc Diag";
                        color = "#7854FF";
                    }
                    else if (devId.Contains("VID_04E8", StringComparison.OrdinalIgnoreCase) || name.Contains("SAMSUNG", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = name.Contains("Modem", StringComparison.OrdinalIgnoreCase) ? "Samsung MTP/Modem" : "Samsung Download";
                        color = "#17D5FF";
                    }
                    else if (devId.Contains("VID_12D1", StringComparison.OrdinalIgnoreCase) || name.Contains("HUAWEI", StringComparison.OrdinalIgnoreCase))
                    {
                        mode = name.Contains("COM 1.0", StringComparison.OrdinalIgnoreCase) ? "Huawei COM 1.0" : "Huawei USB";
                        color = "#EF4444";
                    }
                    else if (!string.IsNullOrEmpty(comPort))
                    {
                        mode = "Serial COM";
                        color = "#94A3B8";
                    }
                    else
                    {
                        continue;
                    }

                    devices.Add(new ConnectedDevice
                    {
                        Id = $"PNP:{devId}",
                        Mode = mode,
                        DisplayName = name,
                        PortOrSerial = string.IsNullOrEmpty(comPort) ? "USB" : comPort,
                        Details = devId,
                        BadgeColor = color
                    });
                }
            }
            catch
            {
                foreach (string port in SerialPort.GetPortNames())
                {
                    devices.Add(new ConnectedDevice
                    {
                        Id = $"COM:{port}",
                        Mode = "Serial COM",
                        DisplayName = $"Serial Port ({port})",
                        PortOrSerial = port,
                        Details = "Detected via SerialPort",
                        BadgeColor = "#94A3B8"
                    });
                }
            }
        }, ct);

        return devices;
    }

    private static string ExtractComPort(string caption)
    {
        var m = Regex.Match(caption, @"\((COM\d+)\)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : string.Empty;
    }
}

/// <summary>
/// Native C# Serial AT command helper for Samsung MTP / Modem ports.
/// </summary>
public class SerialAtService
{
    public async Task<string> SendAtCommandAsync(string comPort, string command, Action<LogLevel, string> log, int timeoutMs = 3000)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var port = new SerialPort(comPort, 115200, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = timeoutMs,
                    WriteTimeout = timeoutMs,
                    DtrEnable = true,
                    RtsEnable = true,
                    NewLine = "\r\n"
                };

                log(LogLevel.Command, $"[{comPort}] TX -> {command}");
                port.Open();
                port.DiscardInBuffer();
                port.WriteLine(command);
                Thread.Sleep(400);

                string response = port.ReadExisting().Trim();
                if (!string.IsNullOrEmpty(response))
                    log(LogLevel.Output, $"[{comPort}] RX <- {response}");
                else
                    log(LogLevel.Warning, $"[{comPort}] لم يرد الجهاز على الأمر {command}.");

                return response;
            }
            catch (Exception ex)
            {
                log(LogLevel.Error, $"خطأ في الاتصال بالمنفذ {comPort}: {ex.Message}");
                return string.Empty;
            }
        });
    }
}

/// <summary>
/// Comprehensive Arabization (التعريب الشامل) service over ADB.
/// </summary>
public class ArabizationService
{
    private readonly CommandRunnerService _runner;
    private readonly EngineManagerService _engines;

    public ArabizationService(CommandRunnerService runner, EngineManagerService engines)
    {
        _runner = runner;
        _engines = engines;
    }

    public async Task<bool> RunFullArabizationAsync(
        string localeCode,
        bool forceRtl,
        bool rebootAfter,
        Action<LogLevel, string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        string? adb = _engines.ResolveToolPath("adb");
        if (string.IsNullOrEmpty(adb))
        {
            log(LogLevel.Error, "أداة ADB غير مثبتة. يرجى تثبيتها من تبويب 'المحركات والتعريفات' أولاً.");
            return false;
        }

        string country = localeCode.Contains('-') ? localeCode.Split('-')[1] : "SA";

        log(LogLevel.Info, $"بدء عملية التعريب الشامل ({localeCode}) عبر وضع ADB...");
        progress(10);

        var check = await _runner.RunAsync(adb, "get-state", log, null, null, ct);
        if (!check.Success || !check.StdOut.Contains("device"))
        {
            log(LogLevel.Error, "لم يتم العثور على جهاز متصل بوضع ADB المصرح له.");
            return false;
        }

        var ver = await _runner.RunAsync(adb, "shell getprop ro.build.version.release", log, null, null, ct);
        var model = await _runner.RunAsync(adb, "shell getprop ro.product.model", log, null, null, ct);
        log(LogLevel.Info, $"الجهاز: {model.StdOut.Trim()} | إصدار Android: {ver.StdOut.Trim()}");
        progress(25);

        await _runner.RunAsync(adb, $"shell settings put system system_locales {localeCode}", log, null, null, ct);
        await _runner.RunAsync(adb, $"shell setprop persist.sys.locale {localeCode}", log, null, null, ct);
        await _runner.RunAsync(adb, "shell setprop persist.sys.language ar", log, null, null, ct);
        await _runner.RunAsync(adb, $"shell setprop persist.sys.country {country}", log, null, null, ct);
        progress(55);

        string[] localeHelpers =
        {
            "jp.co.c_lis.ccl.morelocale",
            "com.wanam.languageenabler",
            "com.sightidea.locale",
            "com.android.settings"
        };
        foreach (string pkg in localeHelpers)
        {
            ct.ThrowIfCancellationRequested();
            await _runner.RunAsync(adb, $"shell pm grant {pkg} android.permission.CHANGE_CONFIGURATION", (_, _) => { }, null, null, ct);
        }
        log(LogLevel.Info, "تم منح صلاحية CHANGE_CONFIGURATION لحزم اللغة المدعومة.");
        progress(75);

        if (forceRtl)
        {
            await _runner.RunAsync(adb, "shell settings put global debug.force_rtl 1", log, null, null, ct);
            log(LogLevel.Info, "تم تفعيل اتجاه الواجهة من اليمين إلى اليسار (RTL).");
        }

        await _runner.RunAsync(adb, "shell am broadcast -a android.intent.action.LOCALE_CHANGED", (_, _) => { }, null, null, ct);
        var currentLocale = await _runner.RunAsync(adb, "shell settings get system system_locales", log, null, null, ct);
        log(LogLevel.Success, $"اللغة الحالية المسجلة في النظام: {currentLocale.StdOut.Trim()}");

        if (rebootAfter)
        {
            log(LogLevel.Info, "جاري إعادة تشغيل الجهاز لتطبيق التعريب بالكامل...");
            await _runner.RunAsync(adb, "reboot", log, null, null, ct);
        }

        progress(100);
        log(LogLevel.Success, "اكتملت عملية التعريب بنجاح.");
        return true;
    }
}

/// <summary>
/// Persists workshop servicing history in %LocalAppData%\AyoubTool\workshop_history.json and supports CSV export.
/// </summary>
public class WorkshopHistoryService
{
    private readonly string _historyFile;

    public WorkshopHistoryService()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AyoubTool");
        Directory.CreateDirectory(dir);
        _historyFile = Path.Combine(dir, "workshop_history.json");
    }

    public List<ServiceHistoryEntry> Load()
    {
        try
        {
            if (!File.Exists(_historyFile)) return new List<ServiceHistoryEntry>();
            string json = File.ReadAllText(_historyFile, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<ServiceHistoryEntry>>(json) ?? new List<ServiceHistoryEntry>();
        }
        catch
        {
            return new List<ServiceHistoryEntry>();
        }
    }

    public void Save(IEnumerable<ServiceHistoryEntry> entries)
    {
        try
        {
            string json = JsonSerializer.Serialize(entries.Take(500), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_historyFile, json, Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    public void ExportCsv(IEnumerable<ServiceHistoryEntry> entries, string csvPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Module,Operation,Device,Status,Duration");
        foreach (var e in entries)
        {
            sb.AppendLine($"\"{e.FormattedDate}\",\"{e.Module}\",\"{e.Operation.Replace("\"", "'")}\",\"{e.Device.Replace("\"", "'")}\",\"{e.Status}\",\"{e.Duration}\"");
        }
        File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}
