using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using AyoubTool.Models;
using AyoubTool.Parsers;
using AyoubTool.Services;
using Microsoft.Win32;

namespace AyoubTool.ViewModels;

public class RelayCommand : ICommand
{
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<object?> _execute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}

public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly CommandRunnerService _runner;
    private readonly EngineManagerService _engines;
    private readonly DeviceMonitorService _monitor;
    private readonly SerialAtService _serialAt;
    private readonly ArabizationService _arabization;
    private readonly PlatformModulesService _modules;
    private readonly WorkshopHistoryService _historyService;
    private readonly DevicePresetsService _presetsService;

    private CancellationTokenSource? _activeCts;
    private OperationModule _activeModule = OperationModule.AdbFastboot;
    private bool _isBusy;
    private int _progressValue;
    private string _statusMessage = "جاهز — كشف USB التلقائي نشط";
    private FlowDirection _appFlowDirection = FlowDirection.RightToLeft;
    private bool _isArabic = true;
    private ConnectedDevice? _selectedDevice;

    // ADB / Fastboot inputs
    private string _selectedPartitionName = "boot";
    private string _fastbootImagePath = string.Empty;
    private string _sideloadZipPath = string.Empty;
    private string _apkPath = string.Empty;
    private string _wirelessAdbAddress = "192.168.1.100:5555";
    private string _customCommandText = string.Empty;
    private bool _customCommandUseFastboot;
    private bool _disableVbmetaVerify = true;
    private string _selectedArabLocale = "ar-SA";
    private bool _forceRtl = true;
    private bool _rebootAfterArabization = true;

    // Samsung inputs
    private string _samsungComPort = string.Empty;
    private string _samsungBlPath = string.Empty;
    private string _samsungApPath = string.Empty;
    private string _samsungCpPath = string.Empty;
    private string _samsungCscPath = string.Empty;
    private string _samsungPitPath = string.Empty;
    private bool _samsungAutoReboot = true;
    private bool _samsungRepartition;

    // Xiaomi / Huawei / MTK / QCOM / SPD inputs
    private string _xiaomiScriptPath = string.Empty;
    private string _huaweiUpdateAppPath = string.Empty;
    private string _mtkScatterPath = string.Empty;
    private string _mtkLoaderPath = string.Empty;
    private string _mtkPreloaderPath = string.Empty;
    private string _mtkSinglePartName = "boot";
    private string _qcomLoaderPath = string.Empty;
    private string _qcomRawProgramPath = string.Empty;
    private string _qcomPatchXmlPath = string.Empty;
    private string _qcomMemoryType = "UFS";
    private string _qcomSinglePartName = "boot";
    private string _spdPacPath = string.Empty;
    private string _spdFdl1Path = string.Empty;
    private string _spdFdl1Addr = "0x5000";
    private string _spdFdl2Path = string.Empty;
    private string _spdFdl2Addr = "0x9efffe00";

    public ObservableCollection<LogEntry> Logs { get; } = new();
    public ObservableCollection<ConnectedDevice> ConnectedDevices { get; } = new();
    public ObservableCollection<EngineToolInfo> Engines { get; } = new();
    public ObservableCollection<UsbDriverInfo> Drivers { get; } = new();
    public ObservableCollection<ServiceHistoryEntry> WorkshopHistory { get; } = new();
    public ObservableCollection<PartitionItem> SamsungTarPartitions { get; } = new();
    public ObservableCollection<PartitionItem> MtkPartitions { get; } = new();
    public ObservableCollection<PartitionItem> QcomPartitions { get; } = new();
    public ObservableCollection<PartitionItem> HuaweiPartitions { get; } = new();
    public ObservableCollection<PartitionItem> SpdPartitions { get; } = new();
    public ObservableCollection<DevicePreset> FilteredPresets { get; } = new();
    public ObservableCollection<AndroidPackageItem> FilteredPackages { get; } = new();
    public ObservableCollection<DiagnosticItem> DiagnosticResults { get; } = new();
    private readonly System.Collections.Generic.List<AndroidPackageItem> _allPackages = new();
    public string[] PackageFilterModes { get; } = { "User", "All", "System", "Disabled" };

    private string _presetSearchQuery = string.Empty;
    public string PresetSearchQuery { get => _presetSearchQuery; set { _presetSearchQuery = value; OnPropertyChanged(); ApplyPresetFilter(); } }
    private DevicePreset? _selectedPreset;
    public DevicePreset? SelectedPreset { get => _selectedPreset; set { _selectedPreset = value; OnPropertyChanged(); } }

    private string _packageFilterMode = "User";
    public string PackageFilterMode { get => _packageFilterMode; set { _packageFilterMode = value; OnPropertyChanged(); } }
    private string _packageSearchQuery = string.Empty;
    public string PackageSearchQuery { get => _packageSearchQuery; set { _packageSearchQuery = value; OnPropertyChanged(); ApplyPackageFilter(); } }
    private AndroidPackageItem? _selectedPackage;
    public AndroidPackageItem? SelectedPackage { get => _selectedPackage; set { _selectedPackage = value; OnPropertyChanged(); } }

    public string[] StandardPartitions { get; } = { "boot", "init_boot", "recovery", "vbmeta", "vendor_boot", "dtbo", "system", "vendor", "super" };
    public string[] ArabicLocales { get; } = { "ar-SA", "ar-SY", "ar-EG", "ar-AE", "ar-JO" };
    public string[] QcomMemoryTypes { get; } = { "UFS", "eMMC" };

    public MainViewModel()
    {
        _runner = new CommandRunnerService();
        _engines = new EngineManagerService();
        _monitor = new DeviceMonitorService(_engines, _runner);
        _serialAt = new SerialAtService();
        _arabization = new ArabizationService(_runner, _engines);
        _modules = new PlatformModulesService(_runner, _engines, _serialAt, _arabization);
        _historyService = new WorkshopHistoryService();
        _presetsService = new DevicePresetsService();
        ApplyPresetFilter();

        foreach (var e in _engines.Catalog) Engines.Add(e);
        foreach (var d in _engines.Drivers) Drivers.Add(d);
        foreach (var h in _historyService.Load()) WorkshopHistory.Add(h);

        InitCommands();

        // Start real-time USB Hot-Plug monitoring
        _monitor.UsbTopologyChanged += () =>
        {
            AddLog(LogLevel.Info, "تم رصد تغيير في منافذ USB — تحديث الأجهزة تلقائياً...");
            _ = RefreshDevicesAsync();
        };
        _monitor.StartHotPlugMonitor();

        AddLog(LogLevel.Success, "مرحباً بك في Ayoub Tool v2.5.0 — منظومة أيوب الخطيب للسوفت وير (ayoub-alkhatib.netlify.app)");
        AddLog(LogLevel.Info, "مراقب USB اللحظي نشط، وتم تحميل الأقسام السبعة وفاحص سلامة الفلاشات وسجل الورشة.");
        _ = RefreshDevicesAsync();
    }

    public void Dispose() => _monitor.Dispose();

    // Core Properties
    public OperationModule ActiveModule { get => _activeModule; set { _activeModule = value; OnPropertyChanged(); } }
    public bool IsBusy { get => _isBusy; set { _isBusy = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsNotBusy)); } }
    public bool IsNotBusy => !IsBusy;
    public int ProgressValue { get => _progressValue; set { _progressValue = value; OnPropertyChanged(); } }
    public string StatusMessage { get => _statusMessage; set { _statusMessage = value; OnPropertyChanged(); } }
    public FlowDirection AppFlowDirection { get => _appFlowDirection; set { _appFlowDirection = value; OnPropertyChanged(); } }
    public bool IsArabic
    {
        get => _isArabic;
        set
        {
            _isArabic = value;
            AppFlowDirection = value ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            SwitchLanguageDictionary(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(LanguageToggleLabel));
        }
    }
    public string LanguageToggleLabel => IsArabic ? "EN" : "عربي";
    public ConnectedDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            _selectedDevice = value;
            OnPropertyChanged();
            if (value?.PortOrSerial.StartsWith("COM") == true) SamsungComPort = value.PortOrSerial;
        }
    }

    public string SelectedPartitionName { get => _selectedPartitionName; set { _selectedPartitionName = value; OnPropertyChanged(); } }
    public string FastbootImagePath { get => _fastbootImagePath; set { _fastbootImagePath = value; OnPropertyChanged(); } }
    public string SideloadZipPath { get => _sideloadZipPath; set { _sideloadZipPath = value; OnPropertyChanged(); } }
    public string ApkPath { get => _apkPath; set { _apkPath = value; OnPropertyChanged(); } }
    public string WirelessAdbAddress { get => _wirelessAdbAddress; set { _wirelessAdbAddress = value; OnPropertyChanged(); } }
    public string CustomCommandText { get => _customCommandText; set { _customCommandText = value; OnPropertyChanged(); } }
    public bool CustomCommandUseFastboot { get => _customCommandUseFastboot; set { _customCommandUseFastboot = value; OnPropertyChanged(); } }
    public bool DisableVbmetaVerify { get => _disableVbmetaVerify; set { _disableVbmetaVerify = value; OnPropertyChanged(); } }
    public string SelectedArabLocale { get => _selectedArabLocale; set { _selectedArabLocale = value; OnPropertyChanged(); } }
    public bool ForceRtl { get => _forceRtl; set { _forceRtl = value; OnPropertyChanged(); } }
    public bool RebootAfterArabization { get => _rebootAfterArabization; set { _rebootAfterArabization = value; OnPropertyChanged(); } }

    public string SamsungComPort { get => _samsungComPort; set { _samsungComPort = value; OnPropertyChanged(); } }
    public string SamsungBlPath { get => _samsungBlPath; set { _samsungBlPath = value; OnPropertyChanged(); } }
    public string SamsungApPath { get => _samsungApPath; set { _samsungApPath = value; OnPropertyChanged(); } }
    public string SamsungCpPath { get => _samsungCpPath; set { _samsungCpPath = value; OnPropertyChanged(); } }
    public string SamsungCscPath { get => _samsungCscPath; set { _samsungCscPath = value; OnPropertyChanged(); } }
    public string SamsungPitPath { get => _samsungPitPath; set { _samsungPitPath = value; OnPropertyChanged(); } }
    public bool SamsungAutoReboot { get => _samsungAutoReboot; set { _samsungAutoReboot = value; OnPropertyChanged(); } }
    public bool SamsungRepartition { get => _samsungRepartition; set { _samsungRepartition = value; OnPropertyChanged(); } }

    public string XiaomiScriptPath { get => _xiaomiScriptPath; set { _xiaomiScriptPath = value; OnPropertyChanged(); } }
    public string HuaweiUpdateAppPath { get => _huaweiUpdateAppPath; set { _huaweiUpdateAppPath = value; OnPropertyChanged(); } }
    public string MtkScatterPath { get => _mtkScatterPath; set { _mtkScatterPath = value; OnPropertyChanged(); } }
    public string MtkLoaderPath { get => _mtkLoaderPath; set { _mtkLoaderPath = value; OnPropertyChanged(); } }
    public string MtkPreloaderPath { get => _mtkPreloaderPath; set { _mtkPreloaderPath = value; OnPropertyChanged(); } }
    public string MtkSinglePartName { get => _mtkSinglePartName; set { _mtkSinglePartName = value; OnPropertyChanged(); } }

    public string QcomLoaderPath { get => _qcomLoaderPath; set { _qcomLoaderPath = value; OnPropertyChanged(); } }
    public string QcomRawProgramPath { get => _qcomRawProgramPath; set { _qcomRawProgramPath = value; OnPropertyChanged(); } }
    public string QcomPatchXmlPath { get => _qcomPatchXmlPath; set { _qcomPatchXmlPath = value; OnPropertyChanged(); } }
    public string QcomMemoryType { get => _qcomMemoryType; set { _qcomMemoryType = value; OnPropertyChanged(); } }
    public string QcomSinglePartName { get => _qcomSinglePartName; set { _qcomSinglePartName = value; OnPropertyChanged(); } }

    public string SpdPacPath { get => _spdPacPath; set { _spdPacPath = value; OnPropertyChanged(); } }
    public string SpdFdl1Path { get => _spdFdl1Path; set { _spdFdl1Path = value; OnPropertyChanged(); } }
    public string SpdFdl1Addr { get => _spdFdl1Addr; set { _spdFdl1Addr = value; OnPropertyChanged(); } }
    public string SpdFdl2Path { get => _spdFdl2Path; set { _spdFdl2Path = value; OnPropertyChanged(); } }
    public string SpdFdl2Addr { get => _spdFdl2Addr; set { _spdFdl2Addr = value; OnPropertyChanged(); } }

    // Commands
    public ICommand SelectModuleCommand { get; private set; } = null!;
    public ICommand ToggleLanguageCommand { get; private set; } = null!;
    public ICommand RefreshDevicesCommand { get; private set; } = null!;
    public ICommand CancelOperationCommand { get; private set; } = null!;
    public ICommand ClearLogCommand { get; private set; } = null!;
    public ICommand SaveLogCommand { get; private set; } = null!;
    public ICommand OpenWebsiteCommand { get; private set; } = null!;
    public ICommand BrowseFileCommand { get; private set; } = null!;

    // ADB & Fastboot
    public ICommand AdbInfoCommand { get; private set; } = null!;
    public ICommand FastbootInfoCommand { get; private set; } = null!;
    public ICommand RebootCommand { get; private set; } = null!;
    public ICommand FormatAdbCommand { get; private set; } = null!;
    public ICommand FormatFastbootCommand { get; private set; } = null!;
    public ICommand ArabizeCommand { get; private set; } = null!;
    public ICommand FastbootFlashCommand { get; private set; } = null!;
    public ICommand FastbootBootTempCommand { get; private set; } = null!;
    public ICommand SwitchSlotCommand { get; private set; } = null!;
    public ICommand AdbSideloadCommand { get; private set; } = null!;
    public ICommand AdbInstallApkCommand { get; private set; } = null!;
    public ICommand UnlockBootloaderCommand { get; private set; } = null!;
    public ICommand LockBootloaderCommand { get; private set; } = null!;
    public ICommand AdbWirelessConnectCommand { get; private set; } = null!;
    public ICommand AdbEnableTcpipCommand { get; private set; } = null!;
    public ICommand AdbBatteryStorageCommand { get; private set; } = null!;
    public ICommand AdbScreenshotCommand { get; private set; } = null!;
    public ICommand AdbLogcatCommand { get; private set; } = null!;
    public ICommand AdbDebloatCommand { get; private set; } = null!;
    public ICommand RunCustomCommand { get; private set; } = null!;
    public ICommand VerifyChecksumCommand { get; private set; } = null!;

    // Samsung
    public ICommand SamsungMtpInfoCommand { get; private set; } = null!;
    public ICommand SamsungCscBinaryCommand { get; private set; } = null!;
    public ICommand SamsungToDownloadCommand { get; private set; } = null!;
    public ICommand SamsungReadPitCommand { get; private set; } = null!;
    public ICommand SamsungFlashCommand { get; private set; } = null!;

    // Xiaomi
    public ICommand XiaomiInfoCommand { get; private set; } = null!;
    public ICommand XiaomiFlashRomCommand { get; private set; } = null!;

    // Huawei
    public ICommand HuaweiInfoCommand { get; private set; } = null!;
    public ICommand HuaweiERecoveryCommand { get; private set; } = null!;
    public ICommand HuaweiExtractOnlyCommand { get; private set; } = null!;
    public ICommand HuaweiExtractAndFlashCommand { get; private set; } = null!;
    public ICommand HuaweiPotatoNvCommand { get; private set; } = null!;

    // MTK
    public ICommand MtkReadGptCommand { get; private set; } = null!;
    public ICommand MtkFlashCommand { get; private set; } = null!;
    public ICommand MtkFormatCommand { get; private set; } = null!;
    public ICommand MtkSafeFormatCommand { get; private set; } = null!;
    public ICommand MtkBackupNvramCommand { get; private set; } = null!;
    public ICommand MtkBackupBootCommand { get; private set; } = null!;
    public ICommand MtkDumpPreloaderCommand { get; private set; } = null!;
    public ICommand MtkReadSinglePartCommand { get; private set; } = null!;
    public ICommand MtkUnlockBlCommand { get; private set; } = null!;
    public ICommand MtkLockBlCommand { get; private set; } = null!;
    public ICommand MtkResetCommand { get; private set; } = null!;

    // Qualcomm
    public ICommand QcomReadGptCommand { get; private set; } = null!;
    public ICommand QcomFlashXmlCommand { get; private set; } = null!;
    public ICommand QcomFormatCommand { get; private set; } = null!;
    public ICommand QcomBackupEfsCommand { get; private set; } = null!;
    public ICommand QcomDumpRawProgramCommand { get; private set; } = null!;
    public ICommand QcomReadSinglePartCommand { get; private set; } = null!;
    public ICommand QcomResetCommand { get; private set; } = null!;

    // SPD
    public ICommand SpdUnpackPacCommand { get; private set; } = null!;
    public ICommand SpdFlashPacCommand { get; private set; } = null!;
    public ICommand SpdFormatCommand { get; private set; } = null!;
    public ICommand SpdReadInfoCommand { get; private set; } = null!;
    public ICommand SpdBackupNvCommand { get; private set; } = null!;
    public ICommand SpdResetCommand { get; private set; } = null!;

    // Tools & History
    public ICommand DownloadPlatformToolsCommand { get; private set; } = null!;
    public ICommand InstallEngineCommand { get; private set; } = null!;
    public ICommand RefreshEnginesCommand { get; private set; } = null!;
    public ICommand OpenEngineUrlCommand { get; private set; } = null!;
    public ICommand ExportHistoryCsvCommand { get; private set; } = null!;
    public ICommand ClearHistoryCommand { get; private set; } = null!;
    public ICommand ApplyPresetCommand { get; private set; } = null!;
    public ICommand OpenLoadersFolderCommand { get; private set; } = null!;
    public ICommand ScanPackagesCommand { get; private set; } = null!;
    public ICommand PackageActionCommand { get; private set; } = null!;
    public ICommand RunDiagnosticsCommand { get; private set; } = null!;
    public ICommand ExportDiagnosticsHtmlCommand { get; private set; } = null!;

    private static void SwitchLanguageDictionary(bool arabic)
    {
        if (Application.Current == null) return;
        var dicts = Application.Current.Resources.MergedDictionaries;
        var existing = dicts.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Strings."));
        if (existing != null) dicts.Remove(existing);
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri(arabic ? "Resources/Strings.ar.xaml" : "Resources/Strings.en.xaml", UriKind.Relative)
        });
    }

    private static bool ConfirmDanger(string title, string message)
    {
        var result = MessageBox.Show(message, $"Ayoub Tool — {title}", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    private void InitCommands()
    {
        SelectModuleCommand = new RelayCommand(p => { if (p is string n && Enum.TryParse<OperationModule>(n, out var m)) ActiveModule = m; });
        ToggleLanguageCommand = new RelayCommand(_ => IsArabic = !IsArabic);
        RefreshDevicesCommand = new RelayCommand(_ => _ = RefreshDevicesAsync());
        CancelOperationCommand = new RelayCommand(_ => _activeCts?.Cancel());
        ClearLogCommand = new RelayCommand(_ => Logs.Clear());
        SaveLogCommand = new RelayCommand(_ => SaveLogToFile());
        OpenWebsiteCommand = new RelayCommand(_ => EngineManagerService.OpenUrl("https://ayoub-alkhatib.netlify.app/"));
        BrowseFileCommand = new RelayCommand(p => BrowseForTarget(p?.ToString() ?? string.Empty));

        // ADB & Fastboot
        AdbInfoCommand = new RelayCommand(_ => RunSafeAsync("ADB", "قراءة معلومات ADB", ct => _modules.AdbReadDeviceInfoAsync(AddLog, SetProgress, ct)));
        FastbootInfoCommand = new RelayCommand(_ => RunSafeAsync("Fastboot", "قراءة معلومات Fastboot", ct => _modules.FastbootReadInfoAsync(AddLog, SetProgress, ct)));
        RebootCommand = new RelayCommand(p =>
        {
            string spec = p?.ToString() ?? "adb:normal";
            var parts = spec.Split(':');
            bool fb = parts[0].Equals("fb", StringComparison.OrdinalIgnoreCase);
            string mode = parts.Length > 1 ? parts[1] : "normal";
            RunSafeAsync("Reboot", $"إعادة التشغيل ({mode})", ct => _modules.RebootDeviceAsync(mode, fb, AddLog, SetProgress, ct));
        });
        FormatAdbCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("تأكيد الفورمات", "سيتم مسح جميع بيانات المستخدم على الهاتف عبر ADB Recovery. هل أنت متأكد؟"))
                RunSafeAsync("ADB", "فورمات ADB", ct => _modules.FormatDeviceAdbOrFastbootAsync(false, AddLog, SetProgress, ct));
        });
        FormatFastbootCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("تأكيد الفورمات", "سيتم تنفيذ fastboot -w ومسح كامل بيانات المستخدم. هل أنت متأكد؟"))
                RunSafeAsync("Fastboot", "فورمات Fastboot", ct => _modules.FormatDeviceAdbOrFastbootAsync(true, AddLog, SetProgress, ct));
        });
        ArabizeCommand = new RelayCommand(_ => RunSafeAsync("Arabization", $"التعريب الشامل ({SelectedArabLocale})", ct => _modules.RunArabizationAsync(SelectedArabLocale, ForceRtl, RebootAfterArabization, AddLog, SetProgress, ct)));
        FastbootFlashCommand = new RelayCommand(_ => RunSafeAsync("Fastboot", $"تفليش {SelectedPartitionName}", ct => _modules.FastbootFlashPartitionAsync(SelectedPartitionName, FastbootImagePath, DisableVbmetaVerify, AddLog, SetProgress, ct)));
        FastbootBootTempCommand = new RelayCommand(_ => RunSafeAsync("Fastboot", "إقلاع مؤقت (fastboot boot)", ct => _modules.FastbootBootTempImageAsync(FastbootImagePath, AddLog, SetProgress, ct)));
        SwitchSlotCommand = new RelayCommand(p => RunSafeAsync("Fastboot", $"تبديل Slot إلى {p}", ct => _modules.FastbootSwitchSlotAsync(p?.ToString() ?? "a", AddLog, SetProgress, ct)));
        AdbSideloadCommand = new RelayCommand(_ => RunSafeAsync("ADB", "ADB Sideload OTA", ct => _modules.AdbSideloadAsync(SideloadZipPath, AddLog, SetProgress, ct)));
        AdbInstallApkCommand = new RelayCommand(_ => RunSafeAsync("ADB", "تثبيت APK", ct => _modules.AdbInstallApkAsync(ApkPath, AddLog, SetProgress, ct)));
        UnlockBootloaderCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فتح البوتلودر", "فتح البوتلودر يؤدي لمسح بيانات الهاتف بالكامل. هل تريد المتابعة؟"))
                RunSafeAsync("Fastboot", "فتح البوتلودر", ct => _modules.FastbootBootloaderActionAsync(true, AddLog, SetProgress, ct));
        });
        LockBootloaderCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("قفل البوتلودر", "تأكد أن النظام رسمي غير معدل قبل إعادة قفل البوتلودر. متابعة؟"))
                RunSafeAsync("Fastboot", "قفل البوتلودر", ct => _modules.FastbootBootloaderActionAsync(false, AddLog, SetProgress, ct));
        });
        AdbWirelessConnectCommand = new RelayCommand(_ => RunSafeAsync("ADB", $"اتصال لاسلكي {WirelessAdbAddress}", ct => _modules.AdbWirelessConnectAsync(WirelessAdbAddress, AddLog, SetProgress, ct)));
        AdbEnableTcpipCommand = new RelayCommand(_ => RunSafeAsync("ADB", "تفعيل TCP/IP 5555", ct => _modules.AdbEnableTcpipAsync(AddLog, SetProgress, ct)));
        AdbBatteryStorageCommand = new RelayCommand(_ => RunSafeAsync("ADB", "فحص البطارية والتخزين", ct => _modules.AdbDiagnosticsBatteryStorageAsync(AddLog, SetProgress, ct)));
        AdbScreenshotCommand = new RelayCommand(_ => RunSafeAsync("ADB", "التقاط صورة الشاشة", ct => _modules.AdbCaptureScreenshotAsync(AddLog, SetProgress, ct)));
        AdbLogcatCommand = new RelayCommand(_ => RunSafeAsync("ADB", "تصدير Logcat", ct => _modules.AdbExportLogcatAsync(AddLog, SetProgress, ct)));
        AdbDebloatCommand = new RelayCommand(p => RunSafeAsync("Debloat", $"تنظيف التطبيقات الزائدة ({p})", ct => _modules.AdbDebloatPresetAsync(p?.ToString() ?? "generic", AddLog, SetProgress, ct)));
        RunCustomCommand = new RelayCommand(_ => RunSafeAsync("Custom CLI", CustomCommandText, ct => _modules.RunCustomToolCommandAsync(CustomCommandUseFastboot, CustomCommandText, AddLog, SetProgress, ct)));
        VerifyChecksumCommand = new RelayCommand(p =>
        {
            string f = p?.ToString() switch
            {
                "SamsungAP" => SamsungApPath,
                "FastbootImg" => FastbootImagePath,
                _ => SamsungApPath
            };
            if (string.IsNullOrWhiteSpace(f))
            {
                var dlg = new OpenFileDialog { CheckFileExists = true, Filter = "All Firmware (*.*)|*.*" };
                if (dlg.ShowDialog() == true) f = dlg.FileName;
            }
            if (!string.IsNullOrWhiteSpace(f))
                RunSafeAsync("Safety", $"فحص Checksum: {Path.GetFileName(f)}", ct => _modules.VerifyFirmwareChecksumAsync(f, AddLog, SetProgress, ct));
        });

        // Samsung
        SamsungMtpInfoCommand = new RelayCommand(_ => RunSafeAsync("Samsung", "فحص MTP / AT", ct => _modules.SamsungReadMtpInfoAsync(SamsungComPort, AddLog, SetProgress, ct)));
        SamsungCscBinaryCommand = new RelayCommand(_ => RunSafeAsync("Samsung", "قراءة CSC و Binary", ct => _modules.SamsungReadCscAndBinaryAsync(AddLog, SetProgress, ct)));
        SamsungToDownloadCommand = new RelayCommand(_ => RunSafeAsync("Samsung", "دخول وضع Download", ct => _modules.SamsungRebootDownloadViaMtpAsync(SamsungComPort, AddLog, SetProgress, ct)));
        SamsungReadPitCommand = new RelayCommand(_ => RunSafeAsync("Samsung", "قراءة PIT سامسونج", ct => _modules.SamsungDetectDownloadAndPitAsync(AddLog, SetProgress, ct)));
        SamsungFlashCommand = new RelayCommand(_ =>
        {
            if (SamsungRepartition && !ConfirmDanger("تحذير Re-Partition", "خيار إعادة التقسيم (Re-Partition) حساس جداً وقد يتسبب في عطل إذا كان ملف PIT غير مطابق. هل أنت متأكد؟"))
                return;
            RunSafeAsync("Samsung", "تفليش سامسونج", ct => _modules.SamsungFlashFirmwareAsync(SamsungBlPath, SamsungApPath, SamsungCpPath, SamsungCscPath, SamsungPitPath, SamsungAutoReboot, SamsungRepartition, AddLog, SetProgress, ct));
        });

        // Xiaomi
        XiaomiInfoCommand = new RelayCommand(_ => RunSafeAsync("Xiaomi", "فحص شاومي + Anti-Rollback", ct => _modules.XiaomiCheckInfoAndArbAsync(AddLog, SetProgress, ct)));
        XiaomiFlashRomCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("تفليش روم شاومي", "تأكد من توافق مستوى Anti-Rollback (ARB) قبل تفليش روم Fastboot. هل تريد المتابعة؟"))
                RunSafeAsync("Xiaomi", "تفليش روم شاومي", ct => _modules.XiaomiFlashFastbootRomAsync(XiaomiScriptPath, AddLog, SetProgress, ct));
        });

        // Huawei
        HuaweiInfoCommand = new RelayCommand(_ => RunSafeAsync("Huawei", "فحص هواوي Fastboot", ct => _modules.HuaweiReadFastbootInfoAsync(AddLog, SetProgress, ct)));
        HuaweiERecoveryCommand = new RelayCommand(_ => RunSafeAsync("Huawei", "دخول eRecovery", ct => _modules.HuaweiRebootERecoveryAsync(AddLog, SetProgress, ct)));
        HuaweiExtractOnlyCommand = new RelayCommand(_ => RunSafeAsync("Huawei", "استخراج UPDATE.APP", ct => _modules.HuaweiExtractAndFlashUpdateAppAsync(HuaweiUpdateAppPath, HuaweiPartitions, false, AddLog, SetProgress, ct)));
        HuaweiExtractAndFlashCommand = new RelayCommand(_ => RunSafeAsync("Huawei", "استخراج وتفليش UPDATE.APP", ct => _modules.HuaweiExtractAndFlashUpdateAppAsync(HuaweiUpdateAppPath, HuaweiPartitions, true, AddLog, SetProgress, ct)));
        HuaweiPotatoNvCommand = new RelayCommand(_ => RunSafeAsync("Huawei", "تشغيل PotatoNV", ct => _modules.HuaweiLaunchPotatoNvAsync(AddLog, ct)));

        // MTK
        MtkReadGptCommand = new RelayCommand(_ => RunSafeAsync("MediaTek", "قراءة GPT", ct => _modules.MtkReadInfoAndGptAsync(MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct)));
        MtkFlashCommand = new RelayCommand(_ => RunSafeAsync("MediaTek", "تفليش Scatter", ct => _modules.MtkFlashSelectedPartitionsAsync(MtkPartitions, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct)));
        MtkFormatCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فورمات MTK", "سيتم مسح metadata و userdata بالكامل. هل تريد المتابعة؟"))
                RunSafeAsync("MediaTek", "فورمات شامل MTK", ct => _modules.MtkFormatUserdataAsync(false, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkSafeFormatCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فورمات آمن MTK", "سيتم مسح userdata فقط. هل تريد المتابعة؟"))
                RunSafeAsync("MediaTek", "فورمات آمن MTK", ct => _modules.MtkFormatUserdataAsync(true, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkBackupNvramCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("MTK_NVRAM");
            RunSafeAsync("MediaTek", "نسخ احتياطي NVRAM", ct => _modules.MtkBackupNvramAsync(dir, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkBackupBootCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("MTK_BootVbmeta");
            RunSafeAsync("MediaTek", "نسخ احتياطي Boot + Vbmeta", ct => _modules.MtkSinglePartitionActionAsync("backup_boot", "boot", dir, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkDumpPreloaderCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("MTK_Preloader");
            RunSafeAsync("MediaTek", "سحب Preloader", ct => _modules.MtkSinglePartitionActionAsync("dump_preloader", "preloader", dir, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkReadSinglePartCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("MTK_Part");
            string outFile = Path.Combine(dir, $"{MtkSinglePartName}.bin");
            RunSafeAsync("MediaTek", $"سحب قسم {MtkSinglePartName}", ct => _modules.MtkSinglePartitionActionAsync("read", MtkSinglePartName, outFile, MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkUnlockBlCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فتح بوتلودر MTK", "تأكيد تنفيذ da seccfg unlock؟"))
                RunSafeAsync("MediaTek", "فتح بوتلودر MTK", ct => _modules.MtkBootloaderAndRebootAsync("unlock", MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct));
        });
        MtkLockBlCommand = new RelayCommand(_ => RunSafeAsync("MediaTek", "قفل بوتلودر MTK", ct => _modules.MtkBootloaderAndRebootAsync("lock", MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct)));
        MtkResetCommand = new RelayCommand(_ => RunSafeAsync("MediaTek", "إعادة تشغيل MTK", ct => _modules.MtkBootloaderAndRebootAsync("reset", MtkLoaderPath, MtkPreloaderPath, AddLog, SetProgress, ct)));

        // Qualcomm
        QcomReadGptCommand = new RelayCommand(_ => RunSafeAsync("Qualcomm", "قراءة GPT 9008", ct => _modules.QualcommReadGptAsync(QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct)));
        QcomFlashXmlCommand = new RelayCommand(_ => RunSafeAsync("Qualcomm", "تفليش XML", ct => _modules.QualcommFlashXmlAsync(QcomRawProgramPath, QcomPatchXmlPath, QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct)));
        QcomFormatCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فورمات Qualcomm 9008", "سيتم مسح userdata و metadata عبر وضع EDL 9008. متابعة؟"))
                RunSafeAsync("Qualcomm", "فورمات EDL 9008", ct => _modules.QualcommFormatUserdataAsync(QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct));
        });
        QcomBackupEfsCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("QCOM_EFS");
            RunSafeAsync("Qualcomm", "نسخ احتياطي EFS", ct => _modules.QualcommBackupEfsAsync(dir, QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct));
        });
        QcomDumpRawProgramCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("QCOM_Dump");
            RunSafeAsync("Qualcomm", "سحب فلاشة RawProgram", ct => _modules.QualcommSinglePartitionActionAsync("dump_rawprogram", "all", dir, QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct));
        });
        QcomReadSinglePartCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("QCOM_Part");
            string outFile = Path.Combine(dir, $"{QcomSinglePartName}.bin");
            RunSafeAsync("Qualcomm", $"سحب قسم {QcomSinglePartName}", ct => _modules.QualcommSinglePartitionActionAsync("read", QcomSinglePartName, outFile, QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct));
        });
        QcomResetCommand = new RelayCommand(_ => RunSafeAsync("Qualcomm", "إعادة تشغيل Qualcomm", ct => _modules.QualcommResetAsync(QcomLoaderPath, QcomMemoryType, AddLog, SetProgress, ct)));

        // SPD
        SpdUnpackPacCommand = new RelayCommand(_ => RunSafeAsync("SPD/Unisoc", "فك حزمة PAC", ct => _modules.SpdUnpackAndFlashPacAsync(SpdPacPath, SpdPartitions, SpdFdl1Addr, SpdFdl2Addr, false, AddLog, SetProgress, ct)));
        SpdFlashPacCommand = new RelayCommand(_ => RunSafeAsync("SPD/Unisoc", "فك وتفليش PAC", ct => _modules.SpdUnpackAndFlashPacAsync(SpdPacPath, SpdPartitions, SpdFdl1Addr, SpdFdl2Addr, true, AddLog, SetProgress, ct)));
        SpdFormatCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("فورمات SPD/Unisoc", "سيتم مسح userdata و metadata لجهاز SPD. متابعة؟"))
                RunSafeAsync("SPD/Unisoc", "فورمات SPD", ct => _modules.SpdExecuteOperationAsync(SpdFdl1Path, SpdFdl1Addr, SpdFdl2Path, SpdFdl2Addr, "e userdata e metadata reset", AddLog, SetProgress, ct));
        });
        SpdReadInfoCommand = new RelayCommand(_ => RunSafeAsync("SPD/Unisoc", "قراءة أقسام SPD", ct => _modules.SpdExecuteOperationAsync(SpdFdl1Path, SpdFdl1Addr, SpdFdl2Path, SpdFdl2Addr, "partition_list", AddLog, SetProgress, ct)));
        SpdBackupNvCommand = new RelayCommand(_ =>
        {
            string dir = CreateBackupFolder("SPD_NV");
            RunSafeAsync("SPD/Unisoc", "نسخ احتياطي NV", ct => _modules.SpdBackupNvAsync(SpdFdl1Path, SpdFdl1Addr, SpdFdl2Path, SpdFdl2Addr, dir, AddLog, SetProgress, ct));
        });
        SpdResetCommand = new RelayCommand(_ => RunSafeAsync("SPD/Unisoc", "إعادة تشغيل SPD", ct => _modules.SpdExecuteOperationAsync(SpdFdl1Path, SpdFdl1Addr, SpdFdl2Path, SpdFdl2Addr, "reset", AddLog, SetProgress, ct)));

        // Tools & History
        DownloadPlatformToolsCommand = new RelayCommand(_ => RunSafeAsync("Tools", "تثبيت Android Platform-Tools", ct => _engines.DownloadPlatformToolsAsync(AddLog, SetProgress, ct)));
        InstallEngineCommand = new RelayCommand(p =>
        {
            if (p is EngineToolInfo tool)
                RunSafeAsync("Tools", $"تثبيت {tool.DisplayName}", ct => _engines.InstallEngineFromGitHubAsync(tool, AddLog, SetProgress, ct));
        });
        RefreshEnginesCommand = new RelayCommand(_ =>
        {
            _engines.RefreshStatuses();
            AddLog(LogLevel.Info, "تم تحديث حالة جميع المحركات مفتوحة المصدر.");
        });
        OpenEngineUrlCommand = new RelayCommand(p => { if (p is string url && !string.IsNullOrWhiteSpace(url)) EngineManagerService.OpenUrl(url); });
        ExportHistoryCsvCommand = new RelayCommand(_ => ExportHistoryCsv());
        ClearHistoryCommand = new RelayCommand(_ =>
        {
            if (ConfirmDanger("مسح سجل الورشة", "هل تريد مسح جميع سجلات العمليات المحفوظة؟"))
            {
                WorkshopHistory.Clear();
                _historyService.Save(WorkshopHistory);
            }
        });

        // v2.5 Device Presets & Loaders
        ApplyPresetCommand = new RelayCommand(_ => ApplySelectedPreset());
        OpenLoadersFolderCommand = new RelayCommand(_ => EngineManagerService.OpenUrl(_presetsService.LoadersDir));

        // v2.5 ADB Package Manager
        ScanPackagesCommand = new RelayCommand(_ => RunSafeAsync("Packages", $"فحص التطبيقات ({PackageFilterMode})", async ct =>
        {
            var found = await _modules.AdbListPackagesAsync(PackageFilterMode, AddLog, SetProgress, ct);
            Application.Current?.Dispatcher.Invoke(() =>
            {
                _allPackages.Clear();
                _allPackages.AddRange(found);
                ApplyPackageFilter();
            });
        }));

        PackageActionCommand = new RelayCommand(p =>
        {
            if (SelectedPackage == null)
            {
                AddLog(LogLevel.Warning, "اختر تطبيقاً من الجدول أولاً.");
                return;
            }
            string act = p?.ToString() ?? "disable";
            if (act is "uninstall" or "clear" && !ConfirmDanger("تأكيد العملية", $"تأكيد تنفيذ ({act}) على الحزمة {SelectedPackage.PackageName}؟"))
                return;
            var target = SelectedPackage;
            RunSafeAsync("Packages", $"{act}: {target.PackageName}", ct => _modules.AdbPackageActionAsync(act, target, AddLog, SetProgress, ct));
        });

        // v2.5 Full Diagnostics & Printable Customer Report
        RunDiagnosticsCommand = new RelayCommand(_ => RunSafeAsync("Diagnostics", "فحص شامل للجهاز", async ct =>
        {
            var results = await _modules.RunFullDiagnosticsAsync(AddLog, SetProgress, ct);
            Application.Current?.Dispatcher.Invoke(() =>
            {
                DiagnosticResults.Clear();
                foreach (var r in results) DiagnosticResults.Add(r);
            });
        }));

        ExportDiagnosticsHtmlCommand = new RelayCommand(_ =>
        {
            if (DiagnosticResults.Count == 0)
            {
                AddLog(LogLevel.Warning, "قم بتشغيل الفحص الشامل أولاً قبل تصدير التقرير.");
                return;
            }
            string dir = CreateBackupFolder("Customer_Report");
            string htmlFile = Path.Combine(dir, $"Ayoubi_Report_{DateTime.Now:yyyyMMdd_HHmmss}.html");
            PlatformModulesService.ExportDiagnosticsHtmlReport(DiagnosticResults, htmlFile);
            AddLog(LogLevel.Success, $"تم إنشاء تقرير الزبون وفتحه للطباعة: {htmlFile}");
            EngineManagerService.OpenUrl(htmlFile);
        });
    }

    private static string CreateBackupFolder(string prefix)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AyoubTool_Backups", $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void BrowseForTarget(string target)
    {
        var dlg = new OpenFileDialog { CheckFileExists = true };
        dlg.Filter = target switch
        {
            "FastbootImg" => "Partition Images (*.img;*.bin)|*.img;*.bin|All Files (*.*)|*.*",
            "SideloadZip" => "OTA Zip (*.zip)|*.zip|All Files (*.*)|*.*",
            "Apk" => "Android Package (*.apk)|*.apk",
            "SamsungBL" or "SamsungAP" or "SamsungCP" or "SamsungCSC" => "Samsung Firmware (*.tar;*.tar.md5;*.img;*.lz4)|*.tar;*.tar.md5;*.img;*.lz4|All Files (*.*)|*.*",
            "SamsungPIT" => "PIT File (*.pit)|*.pit",
            "XiaomiScript" => "Xiaomi Flash Script (flash_all*.bat)|flash_all*.bat|Batch Files (*.bat)|*.bat",
            "HuaweiUpdateApp" => "Huawei Firmware (UPDATE.APP;*.app)|*.app|All Files (*.*)|*.*",
            "MtkScatter" => "MTK Scatter (*scatter*.txt;*.xml)|*scatter*.txt;*.xml|All Files (*.*)|*.*",
            "MtkLoader" or "MtkPreloader" => "MTK Binary (*.bin;*.auth)|*.bin;*.auth|All Files (*.*)|*.*",
            "QcomLoader" => "Firehose Programmer (*.elf;*.mbn;*.bin)|*.elf;*.mbn;*.bin|All Files (*.*)|*.*",
            "QcomRawProgram" => "RawProgram XML (rawprogram*.xml)|rawprogram*.xml|XML Files (*.xml)|*.xml",
            "QcomPatchXml" => "Patch XML (patch*.xml)|patch*.xml|XML Files (*.xml)|*.xml",
            "SpdPac" => "SPD Firmware (*.pac)|*.pac|All Files (*.*)|*.*",
            "SpdFdl1" or "SpdFdl2" => "FDL Binary (*.bin)|*.bin|All Files (*.*)|*.*",
            _ => "All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() != true) return;
        string path = dlg.FileName;

        switch (target)
        {
            case "FastbootImg": FastbootImagePath = path; break;
            case "SideloadZip": SideloadZipPath = path; break;
            case "Apk": ApkPath = path; break;
            case "SamsungBL": SamsungBlPath = path; InspectSamsungTar(path); break;
            case "SamsungAP": SamsungApPath = path; InspectSamsungTar(path); break;
            case "SamsungCP": SamsungCpPath = path; InspectSamsungTar(path); break;
            case "SamsungCSC": SamsungCscPath = path; InspectSamsungTar(path); break;
            case "SamsungPIT": SamsungPitPath = path; break;
            case "XiaomiScript":
                XiaomiScriptPath = path;
                var steps = XiaomiScriptParser.ParseScript(path);
                AddLog(LogLevel.Info, $"تم تحميل سكربت شاومي ({Path.GetFileName(path)}): {steps.Count} خطوة.");
                break;
            case "HuaweiUpdateApp":
                HuaweiUpdateAppPath = path;
                HuaweiPartitions.Clear();
                foreach (var item in HuaweiUpdateAppParser.Parse(path)) HuaweiPartitions.Add(item);
                AddLog(LogLevel.Success, $"تم تحليل UPDATE.APP: {HuaweiPartitions.Count} قسم.");
                break;
            case "MtkScatter":
                MtkScatterPath = path;
                MtkPartitions.Clear();
                foreach (var item in ScatterParser.Parse(path)) MtkPartitions.Add(item);
                AddLog(LogLevel.Success, $"تم تحليل Scatter: {MtkPartitions.Count} قسم.");
                break;
            case "MtkLoader": MtkLoaderPath = path; break;
            case "MtkPreloader": MtkPreloaderPath = path; break;
            case "QcomLoader": QcomLoaderPath = path; break;
            case "QcomRawProgram":
                QcomRawProgramPath = path;
                QcomPartitions.Clear();
                foreach (var item in RawProgramXmlParser.Parse(path)) QcomPartitions.Add(item);
                string autoPatch = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, "patch0.xml");
                if (File.Exists(autoPatch)) QcomPatchXmlPath = autoPatch;
                AddLog(LogLevel.Success, $"تم تحليل rawprogram XML: {QcomPartitions.Count} قسم.");
                break;
            case "QcomPatchXml": QcomPatchXmlPath = path; break;
            case "SpdPac":
                SpdPacPath = path;
                SpdPartitions.Clear();
                var (prd, ver, parts) = SprdPacParser.Parse(path);
                foreach (var item in parts) SpdPartitions.Add(item);
                AddLog(LogLevel.Success, $"تم تحليل حزمة PAC ({prd} | {ver}): {SpdPartitions.Count} ملف.");
                break;
            case "SpdFdl1": SpdFdl1Path = path; break;
            case "SpdFdl2": SpdFdl2Path = path; break;
        }
    }

    private void InspectSamsungTar(string path)
    {
        if (!path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".md5", StringComparison.OrdinalIgnoreCase))
            return;
        var entries = SamsungTarMd5Parser.ParseEntries(path);
        SamsungTarPartitions.Clear();
        foreach (var e in entries) SamsungTarPartitions.Add(e);
        AddLog(LogLevel.Info, $"تم فحص أرشيف سامسونج ({Path.GetFileName(path)}): يحتوي على {entries.Count} ملف داخلي.");
    }

    private async Task RefreshDevicesAsync()
    {
        var found = await _monitor.ScanAllDevicesAsync();
        Application.Current?.Dispatcher.Invoke(() =>
        {
            ConnectedDevices.Clear();
            foreach (var d in found) ConnectedDevices.Add(d);
            SelectedDevice = ConnectedDevices.FirstOrDefault();
            StatusMessage = found.Count > 0
                ? $"تم اكتشاف {found.Count} جهاز / منفذ متصل"
                : "لا يوجد جهاز متصل حالياً — كشف USB التلقائي نشط";
        });
    }

    private async void RunSafeAsync(string moduleName, string operationName, Func<CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            AddLog(LogLevel.Warning, "توجد عملية قيد التنفيذ حالياً. انتظر انتهاءها أو اضغط إيقاف.");
            return;
        }

        IsBusy = true;
        ProgressValue = 0;
        StatusMessage = $"جاري التنفيذ: {operationName}...";
        _activeCts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        string status = "Completed";

        try
        {
            await action(_activeCts.Token);
        }
        catch (OperationCanceledException)
        {
            status = "Cancelled";
            AddLog(LogLevel.Warning, $"تم إلغاء العملية: {operationName}");
        }
        catch (Exception ex)
        {
            status = "Error";
            AddLog(LogLevel.Error, $"خطأ غير متوقع في '{operationName}': {ex.Message}");
        }
        finally
        {
            sw.Stop();
            RecordHistory(moduleName, operationName, status, $"{sw.Elapsed.TotalSeconds:0.1}s");
            IsBusy = false;
            StatusMessage = $"انتهت العملية: {operationName}";
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    private void RecordHistory(string module, string operation, string status, string duration)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            WorkshopHistory.Insert(0, new ServiceHistoryEntry
            {
                Timestamp = DateTime.Now,
                Module = module,
                Operation = operation,
                Device = SelectedDevice?.ToString() ?? "N/A",
                Status = status,
                Duration = duration
            });
            _historyService.Save(WorkshopHistory);
        });
    }

    private void ExportHistoryCsv()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"AyoubTool_WorkshopHistory_{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() != true) return;
        _historyService.ExportCsv(WorkshopHistory, dlg.FileName);
        AddLog(LogLevel.Success, $"تم تصدير سجل الورشة إلى: {dlg.FileName}");
    }

    private void AddLog(LogLevel level, string message)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            Logs.Add(new LogEntry { Level = level, Message = message });
            if (Logs.Count > 2500) Logs.RemoveAt(0);
        });
    }

    private void SetProgress(int value)
    {
        Application.Current?.Dispatcher.Invoke(() => ProgressValue = Math.Clamp(value, 0, 100));
    }

    private void SaveLogToFile()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Text Log (*.txt)|*.txt",
            FileName = $"AyoubTool_Log_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dlg.ShowDialog() != true) return;

        var sb = new StringBuilder();
        foreach (var l in Logs)
            sb.AppendLine($"[{l.FormattedTime}] [{l.Level}] {l.Message}");

        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        AddLog(LogLevel.Success, $"تم حفظ السجل في: {dlg.FileName}");
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void ApplyPresetFilter()
    {
        string q = _presetSearchQuery?.Trim() ?? string.Empty;
        FilteredPresets.Clear();
        foreach (var p in _presetsService.Presets)
        {
            if (string.IsNullOrEmpty(q) ||
                p.Brand.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Model.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Chipset.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPresets.Add(p);
            }
        }
    }

    private void ApplyPackageFilter()
    {
        string q = _packageSearchQuery?.Trim() ?? string.Empty;
        FilteredPackages.Clear();
        foreach (var pkg in _allPackages)
        {
            if (string.IsNullOrEmpty(q) || pkg.PackageName.Contains(q, StringComparison.OrdinalIgnoreCase))
                FilteredPackages.Add(pkg);
        }
    }

    private void ApplySelectedPreset()
    {
        if (SelectedPreset == null)
        {
            AddLog(LogLevel.Warning, "اختر موديلاً من القائمة أولاً.");
            return;
        }
        var p = SelectedPreset;
        QcomMemoryType = p.MemoryType;
        SpdFdl1Addr = p.Fdl1Addr;
        SpdFdl2Addr = p.Fdl2Addr;

        string? localLoader = _presetsService.FindLocalLoader(p.LoaderKeyword);
        if (!string.IsNullOrEmpty(localLoader))
        {
            if (p.TargetModule == OperationModule.MediaTek) MtkLoaderPath = localLoader;
            else if (p.TargetModule == OperationModule.Qualcomm) QcomLoaderPath = localLoader;
            AddLog(LogLevel.Success, $"تم تحميل اللودر المحلي تلقائياً: {Path.GetFileName(localLoader)}");
        }
        else
        {
            AddLog(LogLevel.Info, $"تلميح: ضع ملف اللودر المحتوي على '{p.LoaderKeyword}' داخل مجلد اللودرات المحلي ليتم تحميله تلقائياً مستقبلاً.");
        }

        AddLog(LogLevel.Success, $"تم تطبيق إعدادات: {p.Brand} {p.Model} ({p.Chipset}) | الذاكرة: {p.MemoryType}");
        AddLog(LogLevel.Info, $"طريقة التوصيل: {p.ConnectionMethod}");
        ActiveModule = p.TargetModule;
    }

}
