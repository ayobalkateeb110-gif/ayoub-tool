using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AyoubTool.Models;

public enum OperationModule
{
    AdbFastboot,
    Samsung,
    Xiaomi,
    Huawei,
    MediaTek,
    Qualcomm,
    SpdUnisoc,
    ToolsManager,
    WorkshopHistory
}

public enum LogLevel
{
    Info,
    Command,
    Output,
    Success,
    Warning,
    Error
}

public class LogEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Message { get; init; } = string.Empty;
    public string FormattedTime => Timestamp.ToString("HH:mm:ss");
}

public class ConnectedDevice
{
    public string Id { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PortOrSerial { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string BadgeColor { get; set; } = "#17D5FF";

    public override string ToString() => $"{DisplayName} ({PortOrSerial}) [{Mode}]";
}

public class PartitionItem : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private string _filePath = string.Empty;

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    public string PartitionName { get; set; } = string.Empty;
    public string FilePath
    {
        get => _filePath;
        set { _filePath = value; OnPropertyChanged(); }
    }

    public string StartAddress { get; set; } = string.Empty;
    public string SizeInfo { get; set; } = string.Empty;
    public string LunOrType { get; set; } = "0";
    public long OffsetBytes { get; set; }
    public long LengthBytes { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class EngineToolInfo : INotifyPropertyChanged
{
    private bool _isInstalled;
    private string _resolvedPath = string.Empty;
    private string _statusText = "غير مثبت / Not Installed";

    public string ToolId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string ExecutableName { get; init; } = string.Empty;
    public string License { get; init; } = string.Empty;
    public string RepoUrl { get; init; } = string.Empty;
    public string GitHubRepoSlug { get; init; } = string.Empty; // e.g. "strongtz/edl-ng"
    public string AssetMatchKeyword { get; init; } = "win";
    public string DirectDownloadUrl { get; init; } = string.Empty;
    public string DescriptionAr { get; init; } = string.Empty;

    public bool IsInstalled
    {
        get => _isInstalled;
        set
        {
            _isInstalled = value;
            StatusText = value ? "جاهز / Ready" : "غير مثبت / Missing";
            OnPropertyChanged();
        }
    }

    public string ResolvedPath
    {
        get => _resolvedPath;
        set { _resolvedPath = value; OnPropertyChanged(); }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class UsbDriverInfo
{
    public string Name { get; init; } = string.Empty;
    public string TargetChipsets { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public string OfficialUrl { get; init; } = string.Empty;
}

public class ServiceHistoryEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Module { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string Device { get; set; } = "-";
    public string Status { get; set; } = "Success";
    public string Duration { get; set; } = "0s";
    public string FormattedDate => Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
}

public class CommandResult
{
    public int ExitCode { get; init; }
    public string StdOut { get; init; } = string.Empty;
    public string StdErr { get; init; } = string.Empty;
    public bool Cancelled { get; init; }
    public bool Success => !Cancelled && ExitCode == 0;
}
