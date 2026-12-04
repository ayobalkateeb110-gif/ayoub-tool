using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AyoubTool.Models;
using AyoubTool.Parsers;

namespace AyoubTool.Services;

/// <summary>
/// Unified service implementing all 7 mobile servicing modules using open-source engines.
/// </summary>
public class PlatformModulesService
{
    private readonly CommandRunnerService _runner;
    private readonly EngineManagerService _engines;
    private readonly SerialAtService _serialAt;
    private readonly ArabizationService _arabization;

    public PlatformModulesService(
        CommandRunnerService runner,
        EngineManagerService engines,
        SerialAtService serialAt,
        ArabizationService arabization)
    {
        _runner = runner;
        _engines = engines;
        _serialAt = serialAt;
        _arabization = arabization;
    }

    private string? RequireEngine(string toolId, Action<LogLevel, string> log)
    {
        string? path = _engines.ResolveToolPath(toolId);
        if (string.IsNullOrEmpty(path))
        {
            log(LogLevel.Error, $"المحرك '{toolId}' غير مثبت حالياً. افتح تبويب 'مدير الأدوات' لتثبيته أو تحميله من مصدره الرسمي.");
            return null;
        }
        return path;
    }

    // =========================================================================
    // 1. ADB & FASTBOOT MODULE
    // =========================================================================
    public async Task AdbReadDeviceInfoAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;

        log(LogLevel.Info, "قراءة معلومات الجهاز عبر ADB...");
        progress(15);

        string[] props =
        {
            "ro.product.manufacturer", "ro.product.brand", "ro.product.model", "ro.product.device",
            "ro.build.version.release", "ro.build.version.security_patch", "ro.build.display.id",
            "ro.hardware", "ro.board.platform", "ro.product.cpu.abi", "ro.boot.verifiedbootstate",
            "gsm.version.baseband", "persist.sys.locale"
        };

        int i = 0;
        foreach (string p in props)
        {
            ct.ThrowIfCancellationRequested();
            var r = await _runner.RunAsync(adb, $"shell getprop {p}", (_, _) => { }, null, null, ct);
            string val = r.StdOut.Trim();
            if (!string.IsNullOrEmpty(val))
                log(LogLevel.Info, $"  {p} = {val}");
            i++;
            progress(15 + (int)(i * 80.0 / props.Length));
        }

        progress(100);
        log(LogLevel.Success, "اكتملت قراءة معلومات ADB.");
    }

    public async Task FastbootReadInfoAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        log(LogLevel.Info, "قراءة متغيرات Fastboot (getvar all)...");
        progress(30);
        var res = await _runner.RunAsync(fb, "getvar all", log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Warning,
            res.Success ? "تمت قراءة معلومات Fastboot بنجاح." : "تأكد من توصيل الجهاز بوضع Fastboot.");
    }

    public async Task RebootDeviceAsync(string mode, bool useFastboot, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string engineId = useFastboot ? "fastboot" : "adb";
        string? exe = RequireEngine(engineId, log);
        if (exe == null) return;

        string args = useFastboot
            ? mode switch
            {
                "normal" => "reboot",
                "bootloader" => "reboot-bootloader",
                "fastbootd" => "reboot fastboot",
                "recovery" => "reboot recovery",
                "edl" => "oem edl",
                _ => "reboot"
            }
            : mode switch
            {
                "normal" => "reboot",
                "recovery" => "reboot recovery",
                "bootloader" => "reboot bootloader",
                "fastbootd" => "reboot fastboot",
                "download" => "reboot download",
                "edl" => "reboot edl",
                "poweroff" => "shell reboot -p",
                _ => "reboot"
            };

        progress(40);
        var res = await _runner.RunAsync(exe, args, log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? $"تم إرسال أمر إعادة التشغيل ({mode}) بنجاح." : "فشل أمر إعادة التشغيل.");
    }

    public async Task FormatDeviceAdbOrFastbootAsync(bool useFastboot, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        if (useFastboot)
        {
            string? fb = RequireEngine("fastboot", log);
            if (fb == null) return;

            log(LogLevel.Warning, "بدء الفورمات الشامل بوضع Fastboot (fastboot -w)...");
            progress(30);
            var r1 = await _runner.RunAsync(fb, "-w", log, progress, null, ct);
            if (!r1.Success)
            {
                log(LogLevel.Info, "تجربة مسح أقسام userdata و metadata و cache مباشرة...");
                await _runner.RunAsync(fb, "erase userdata", log, null, null, ct);
                await _runner.RunAsync(fb, "erase metadata", log, null, null, ct);
                await _runner.RunAsync(fb, "erase cache", log, null, null, ct);
            }
            progress(100);
            log(LogLevel.Success, "تم تنفيذ أمر الفورمات عبر Fastboot.");
        }
        else
        {
            string? adb = RequireEngine("adb", log);
            if (adb == null) return;

            log(LogLevel.Warning, "إرسال أمر إعادة ضبط المصنع عبر ADB Recovery...");
            progress(40);
            await _runner.RunAsync(adb, "shell am broadcast -a android.intent.action.MASTER_CLEAR", log, null, null, ct);
            await _runner.RunAsync(adb, "reboot recovery", log, null, null, ct);
            progress(100);
            log(LogLevel.Success, "تم إرسال أمر الفورمات وإعادة التشغيل لوضع الاسترداد.");
        }
    }

    public async Task FastbootFlashPartitionAsync(string partition, string imagePath, bool disableVbmetaVerify, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;
        if (!File.Exists(imagePath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف صورة القسم (.img) أولاً.");
            return;
        }

        string flags = (partition.Contains("vbmeta", StringComparison.OrdinalIgnoreCase) && disableVbmetaVerify)
            ? "--disable-verity --disable-verification "
            : string.Empty;

        log(LogLevel.Info, $"تفليش القسم '{partition}' بالملف '{Path.GetFileName(imagePath)}'...");
        progress(20);
        var res = await _runner.RunAsync(fb, $"{flags}flash {partition} \"{imagePath}\"", log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? $"تم تفليش القسم {partition} بنجاح." : $"فشل تفليش القسم {partition}.");
    }

    public async Task AdbSideloadAsync(string zipPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        if (!File.Exists(zipPath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف التحديث (.zip) أولاً.");
            return;
        }

        log(LogLevel.Info, $"بدء تفليش حزمة OTA عبر ADB Sideload: {Path.GetFileName(zipPath)}");
        var res = await _runner.RunAsync(adb, $"sideload \"{zipPath}\"", log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تمت عملية ADB Sideload بنجاح." : "فشلت عملية Sideload.");
    }

    public async Task AdbInstallApkAsync(string apkPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        if (!File.Exists(apkPath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف APK أولاً.");
            return;
        }

        progress(30);
        var res = await _runner.RunAsync(adb, $"install -r \"{apkPath}\"", log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تم تثبيت التطبيق بنجاح." : "فشل تثبيت التطبيق.");
    }

    public async Task FastbootBootloaderActionAsync(bool unlock, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        string cmd = unlock ? "flashing unlock" : "flashing lock";
        log(LogLevel.Warning, unlock ? "إرسال طلب فتح البوتلودر (تأكد من تفعيل OEM Unlock والموافقة على شاشة الهاتف)..." : "إرسال طلب إعادة قفل البوتلودر...");
        progress(40);
        var res = await _runner.RunAsync(fb, cmd, log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Warning,
            res.Success ? "تم تنفيذ أمر البوتلودر بنجاح." : "تحقق من شاشة الهاتف أو دعم الجهاز للأمر القياسي.");
    }

    public Task<bool> RunArabizationAsync(string locale, bool forceRtl, bool rebootAfter, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct) =>
        _arabization.RunFullArabizationAsync(locale, forceRtl, rebootAfter, log, progress, ct);

    // =========================================================================
    // 2. SAMSUNG MODULE (MTP / AT Serial + Heimdall / Thor Download Mode)
    // =========================================================================
    public async Task SamsungReadMtpInfoAsync(string comPort, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(comPort))
        {
            log(LogLevel.Warning, "لم يتم تحديد منفذ COM لمودم سامسونج — سيتم القراءة عبر ADB كبديل.");
            await AdbReadDeviceInfoAsync(log, progress, ct);
            return;
        }

        log(LogLevel.Info, $"قراءة معلومات جهاز سامسونج عبر منفذ المودم {comPort} (AT+DEVCONINFO)...");
        progress(30);
        await _serialAt.SendAtCommandAsync(comPort, "AT+DEVCONINFO", log);
        progress(70);
        await _serialAt.SendAtCommandAsync(comPort, "AT+PRECONFIG=1,0", log);
        progress(100);
        log(LogLevel.Success, "اكتمل فحص منفذ سامسونج.");
    }

    public async Task SamsungRebootDownloadViaMtpAsync(string comPort, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(comPort))
        {
            log(LogLevel.Info, $"إدخال سامسونج لوضع Download Mode عبر المنفذ {comPort} (AT+FUS?)...");
            progress(45);
            await _serialAt.SendAtCommandAsync(comPort, "AT+FUS?", log);
            progress(100);
            log(LogLevel.Success, "تم إرسال أمر الدخول لوضع Download Mode عبر المودم.");
        }
        else
        {
            await RebootDeviceAsync("download", useFastboot: false, log, progress, ct);
        }
    }

    public async Task SamsungDetectDownloadAndPitAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? heimdall = RequireEngine("heimdall", log);
        if (heimdall == null) return;

        log(LogLevel.Info, "فحص اتصال سامسونج في وضع Download Mode وقراءة جدول PIT...");
        progress(30);
        var detect = await _runner.RunAsync(heimdall, "detect", log, null, null, ct);
        if (!detect.Success)
        {
            log(LogLevel.Warning, "لم يُكتشف الجهاز بوضع Download Mode. تأكد من تثبيت تعريف WinUSB/libusb عبر Zadig لـ Heimdall.");
            progress(100);
            return;
        }

        progress(65);
        await _runner.RunAsync(heimdall, "print-pit --no-reboot", log, progress, null, ct);
        progress(100);
        log(LogLevel.Success, "تمت قراءة جدول PIT لجهاز سامسونج بنجاح.");
    }

    public async Task SamsungFlashFirmwareAsync(
        string blPath, string apPath, string cpPath, string cscPath, string pitPath,
        bool autoReboot, bool repartition,
        Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? exe = RequireEngine("heimdall", log);
        if (exe == null) return;

        bool isThor = Path.GetFileName(exe).Contains("thor", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(blPath) && string.IsNullOrWhiteSpace(apPath) &&
            string.IsNullOrWhiteSpace(cpPath) && string.IsNullOrWhiteSpace(cscPath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف واحد على الأقل من ملفات الروم (BL / AP / CP / CSC).");
            return;
        }

        log(LogLevel.Info, $"بدء تفليش سامسونج باستخدام المحرك المفتوح: {Path.GetFileName(exe)}");
        progress(15);

        if (isThor)
        {
            var args = new List<string> { "flash" };
            if (!string.IsNullOrWhiteSpace(blPath)) args.Add($"--bl \"{blPath}\"");
            if (!string.IsNullOrWhiteSpace(apPath)) args.Add($"--ap \"{apPath}\"");
            if (!string.IsNullOrWhiteSpace(cpPath)) args.Add($"--cp \"{cpPath}\"");
            if (!string.IsNullOrWhiteSpace(cscPath)) args.Add($"--csc \"{cscPath}\"");
            if (!string.IsNullOrWhiteSpace(pitPath) && repartition) args.Add($"--pit \"{pitPath}\" --repartition");
            if (autoReboot) args.Add("--reboot");

            var res = await _runner.RunAsync(exe, string.Join(' ', args), log, progress, null, ct);
            progress(100);
            log(res.Success ? LogLevel.Success : LogLevel.Error,
                res.Success ? "اكتمل تفليش جهاز سامسونج بنجاح." : "حدث خطأ أثناء التفليش عبر Thor.");
        }
        else
        {
            // Heimdall direct partition flash / tar extraction guidance
            var args = new List<string> { "flash" };
            if (!string.IsNullOrWhiteSpace(pitPath) && repartition) args.Add($"--repartition --pit \"{pitPath}\"");
            if (!string.IsNullOrWhiteSpace(blPath)) args.Add($"--BOOTLOADER \"{blPath}\"");
            if (!string.IsNullOrWhiteSpace(apPath)) args.Add($"--APNHLOS \"{apPath}\"");
            if (!string.IsNullOrWhiteSpace(cpPath)) args.Add($"--MODEM \"{cpPath}\"");
            if (!string.IsNullOrWhiteSpace(cscPath)) args.Add($"--CSC \"{cscPath}\"");
            if (!autoReboot) args.Add("--no-reboot");

            var res = await _runner.RunAsync(exe, string.Join(' ', args), log, progress, null, ct);
            progress(100);
            log(res.Success ? LogLevel.Success : LogLevel.Warning,
                res.Success ? "اكتملت عملية Heimdall بنجاح." : "ملاحظة: لتفليش ملفات .tar.md5 الكاملة مباشرة يُفضل وضع thor.exe في مجلد tools.");
        }
    }

    // =========================================================================
    // 3. XIAOMI MODULE (Fastboot ROM Script, Anti-Rollback, Sideload, EDL)
    // =========================================================================
    public async Task XiaomiCheckInfoAndArbAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        log(LogLevel.Info, "فحص جهاز شاومي (Fastboot + Anti-Rollback + حالة البوتلودر)...");
        progress(25);
        await _runner.RunAsync(fb, "getvar product", log, null, null, ct);
        await _runner.RunAsync(fb, "getvar anti", log, null, null, ct);
        progress(65);
        await _runner.RunAsync(fb, "oem device-info", log, null, null, ct);
        progress(100);
        log(LogLevel.Success, "اكتمل فحص جهاز شاومي.");
    }

    public async Task XiaomiFlashFastbootRomAsync(string scriptPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        if (!File.Exists(scriptPath))
        {
            log(LogLevel.Error, "يرجى اختيار سكربت الفلاشة (flash_all.bat أو flash_all_except_storage.bat).");
            return;
        }

        var steps = XiaomiScriptParser.ParseScript(scriptPath);
        if (steps.Count == 0)
        {
            log(LogLevel.Error, "لم يتم العثور على أوامر fastboot صالحة داخل السكربت المحدد.");
            return;
        }

        log(LogLevel.Info, $"تم تحليل السكربت بنجاح: {steps.Count} خطوة تفليش لشاومي.");
        string workDir = Path.GetDirectoryName(scriptPath) ?? AppContext.BaseDirectory;

        int index = 0;
        foreach (var (cmdType, args) in steps)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            log(LogLevel.Info, $"[{index}/{steps.Count}] تنفيذ: fastboot {cmdType} {args}");
            var res = await _runner.RunAsync(fb, $"{cmdType} {args}", log, null, workDir, ct);
            progress((int)(index * 100.0 / steps.Count));

            if (!res.Success)
            {
                log(LogLevel.Error, $"توقف التفليش عند الخطوة {index} ({cmdType} {args}).");
                return;
            }
        }

        log(LogLevel.Success, "اكتمل تفليش روم شاومي Fastboot بالكامل بنجاح!");
    }

    // =========================================================================
    // 4. HUAWEI / HONOR MODULE (UPDATE.APP Native Extractor, Fastboot, Kirin COM)
    // =========================================================================
    public async Task HuaweiReadFastbootInfoAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        log(LogLevel.Info, "قراءة معلومات جهاز Huawei / Honor بوضع Fastboot...");
        string[] cmds =
        {
            "oem get-product-model",
            "oem get-build-number",
            "oem get-bootinfo",
            "oem oeminforead-SYSTEM_VERSION",
            "getvar vendorcountry"
        };

        int i = 0;
        foreach (string c in cmds)
        {
            ct.ThrowIfCancellationRequested();
            await _runner.RunAsync(fb, c, log, null, null, ct);
            i++;
            progress((int)(i * 100.0 / cmds.Length));
        }
        log(LogLevel.Success, "اكتملت قراءة معلومات هواوي.");
    }

    public async Task HuaweiExtractAndFlashUpdateAppAsync(
        string updateAppPath,
        IEnumerable<PartitionItem> partitions,
        bool flashAfterExtract,
        Action<LogLevel, string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        if (!File.Exists(updateAppPath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف UPDATE.APP أولاً.");
            return;
        }

        string extractDir = Path.Combine(
            Path.GetDirectoryName(updateAppPath) ?? Path.GetTempPath(),
            "AyoubTool_Extracted_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));

        log(LogLevel.Info, $"استخراج الأقسام المحددة من UPDATE.APP إلى: {extractDir}");
        var files = await HuaweiUpdateAppParser.ExtractSelectedAsync(
            updateAppPath,
            partitions,
            extractDir,
            msg => log(LogLevel.Info, msg),
            p => progress(flashAfterExtract ? p / 2 : p),
            ct);

        log(LogLevel.Success, $"تم استخراج {files.Count} ملف صورة بنجاح.");

        if (!flashAfterExtract)
        {
            progress(100);
            return;
        }

        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;

        int done = 0;
        foreach (string img in files)
        {
            ct.ThrowIfCancellationRequested();
            string part = Path.GetFileNameWithoutExtension(img).ToLowerInvariant();
            log(LogLevel.Info, $"تفليش قسم هواوي عبر Fastboot: {part}");
            await _runner.RunAsync(fb, $"flash {part} \"{img}\"", log, null, null, ct);
            done++;
            progress(50 + (int)(done * 50.0 / Math.Max(1, files.Count)));
        }
        log(LogLevel.Success, "اكتمل استخراج وتفليش أقسام UPDATE.APP.");
    }

    public async Task HuaweiLaunchPotatoNvAsync(Action<LogLevel, string> log, CancellationToken ct)
    {
        string? exe = RequireEngine("potatonv", log);
        if (exe == null) return;

        log(LogLevel.Info, "تشغيل محرك PotatoNV المفتوح المصدر لوضع Huawei USB COM 1.0 (Kirin)...");
        await Task.Run(() =>
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true
            });
        }, ct);
        log(LogLevel.Success, "تم فتح PotatoNV بنجاح.");
    }

    // =========================================================================
    // 5. MEDIATEK (MTK) MODULE — via bkerler/mtkclient
    // =========================================================================
    private string BuildMtkLoaderArgs(string loaderPath, string preloaderPath)
    {
        var sb = new List<string>();
        if (!string.IsNullOrWhiteSpace(loaderPath) && File.Exists(loaderPath))
            sb.Add($"--loader \"{loaderPath}\"");
        if (!string.IsNullOrWhiteSpace(preloaderPath) && File.Exists(preloaderPath))
            sb.Add($"--preloader \"{preloaderPath}\"");
        return string.Join(' ', sb);
    }

    public async Task MtkReadInfoAndGptAsync(string loaderPath, string preloaderPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;

        log(LogLevel.Info, "بانتظار توصيل جهاز MediaTek بوضع BROM أو Preloader (أطفئ الهاتف واضغط زري الصوت ووصّل USB)...");
        progress(20);
        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        var res = await _runner.RunAsync(mtk, $"printgpt {extra}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تمت قراءة جدول أقسام MediaTek (GPT) بنجاح." : "فشلت قراءة GPT — تحقق من تعريفات MTK/UsbDk.");
    }

    public async Task MtkFlashSelectedPartitionsAsync(
        IEnumerable<PartitionItem> partitions,
        string loaderPath,
        string preloaderPath,
        Action<LogLevel, string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;

        var selected = partitions.Where(p => p.IsSelected && File.Exists(p.FilePath)).ToList();
        if (selected.Count == 0)
        {
            log(LogLevel.Error, "لم يتم تحديد أي أقسام صالحة للتفليش (تأكد من تحميل ملف Scatter ووجود ملفات الصور).");
            return;
        }

        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        string partNames = string.Join(',', selected.Select(p => p.PartitionName));
        string filePaths = string.Join(',', selected.Select(p => $"\"{p.FilePath}\""));

        log(LogLevel.Info, $"تفليش {selected.Count} قسم عبر MTKClient: {partNames}");
        var res = await _runner.RunAsync(mtk, $"w {partNames} {filePaths} {extra}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "اكتمل تفليش أقسام MediaTek بنجاح." : "فشلت عملية تفليش MediaTek.");
    }

    public async Task MtkFormatUserdataAsync(bool safeFormat, string loaderPath, string preloaderPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;

        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        string targets = safeFormat ? "userdata" : "metadata,userdata,md_udc";
        log(LogLevel.Warning, $"بدء فورمات جهاز MediaTek ({targets}) عبر BROM/Preloader...");
        var res = await _runner.RunAsync(mtk, $"e {targets} {extra}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تمت عملية الفورمات بنجاح." : "فشلت عملية فورمات MTK.");
    }

    public async Task MtkBackupNvramAsync(string backupDir, string loaderPath, string preloaderPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;

        Directory.CreateDirectory(backupDir);
        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        string parts = "nvram,nvdata,nvcfg,protect1,protect2";
        string outs = string.Join(',', new[] { "nvram.bin", "nvdata.bin", "nvcfg.bin", "protect1.bin", "protect2.bin" }
            .Select(f => $"\"{Path.Combine(backupDir, f)}\""));

        log(LogLevel.Info, $"سحب نسخة احتياطية لملفات الشبكة NVRAM/NVDATA إلى: {backupDir}");
        var res = await _runner.RunAsync(mtk, $"r {parts} {outs} {extra}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تم حفظ النسخة الاحتياطية لـ NVRAM بنجاح." : "فشل سحب NVRAM.");
    }

    public async Task MtkBootloaderAndRebootAsync(string action, string loaderPath, string preloaderPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;

        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        string cmd = action switch
        {
            "unlock" => "da seccfg unlock",
            "lock" => "da seccfg lock",
            "reset" => "reset",
            _ => "reset"
        };

        log(LogLevel.Info, $"تنفيذ أمر MTK: {cmd}");
        var res = await _runner.RunAsync(mtk, $"{cmd} {extra}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تم تنفيذ أمر MediaTek بنجاح." : "فشل تنفيذ الأمر.");
    }

    // =========================================================================
    // 6. QUALCOMM (QCOM) MODULE — via bkerler/edl or strongtz/edl-ng (EDL 9008)
    // =========================================================================
    private string BuildEdlCommonArgs(string loaderPath, string memoryType)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(loaderPath) && File.Exists(loaderPath))
            args.Add($"--loader=\"{loaderPath}\"");
        if (!string.IsNullOrWhiteSpace(memoryType))
            args.Add($"--memory={memoryType.ToLowerInvariant()}");
        return string.Join(' ', args);
    }

    public async Task QualcommReadGptAsync(string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;

        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        log(LogLevel.Info, $"الاتصال بوضع Qualcomm EDL 9008 وقراءة GPT ({memoryType})...");
        var res = await _runner.RunAsync(edl, $"printgpt {common}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تمت قراءة جدول أقسام Qualcomm بنجاح." : "فشل الاتصال بوضع 9008 — تحقق من اللودر Firehose والتعريف.");
    }

    public async Task QualcommFlashXmlAsync(string rawProgramXml, string patchXml, string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;

        if (!File.Exists(rawProgramXml))
        {
            log(LogLevel.Error, "يرجى اختيار ملف rawprogram0.xml أولاً.");
            return;
        }

        string dir = Path.GetDirectoryName(rawProgramXml) ?? AppContext.BaseDirectory;
        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        bool isEdlNg = Path.GetFileName(edl).Contains("edl-ng", StringComparison.OrdinalIgnoreCase);

        string cmdArgs = isEdlNg
            ? $"{common} rawprogram \"{rawProgramXml}\""
            : $"qfil \"{rawProgramXml}\" \"{(File.Exists(patchXml) ? patchXml : "")}\" \"{dir}\" {common}";

        log(LogLevel.Info, $"بدء تفليش فلاشة Qualcomm XML عبر {Path.GetFileName(edl)}...");
        var res = await _runner.RunAsync(edl, cmdArgs.Trim(), log, progress, dir, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "اكتمل تفليش جهاز Qualcomm بنجاح!" : "فشل تفليش Qualcomm XML.");
    }

    public async Task QualcommFormatUserdataAsync(string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;

        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        bool isEdlNg = Path.GetFileName(edl).Contains("edl-ng", StringComparison.OrdinalIgnoreCase);

        log(LogLevel.Warning, "بدء فورمات جهاز Qualcomm بوضع EDL 9008 (userdata + metadata)...");
        string cmd1 = isEdlNg ? $"{common} erase-part userdata" : $"e userdata {common}";
        string cmd2 = isEdlNg ? $"{common} erase-part metadata" : $"e metadata {common}";

        var r1 = await _runner.RunAsync(edl, cmd1.Trim(), log, progress, null, ct);
        await _runner.RunAsync(edl, cmd2.Trim(), log, null, null, ct);
        progress(100);
        log(r1.Success ? LogLevel.Success : LogLevel.Error,
            r1.Success ? "تمت عملية فورمات Qualcomm بنجاح." : "فشلت عملية الفورمات.");
    }

    public async Task QualcommBackupEfsAsync(string backupDir, string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;

        Directory.CreateDirectory(backupDir);
        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        bool isEdlNg = Path.GetFileName(edl).Contains("edl-ng", StringComparison.OrdinalIgnoreCase);

        string[] efsParts = { "modemst1", "modemst2", "fsg", "fsc" };
        log(LogLevel.Info, $"سحب نسخة احتياطية لملفات الشبكة EFS إلى: {backupDir}");

        int i = 0;
        foreach (string part in efsParts)
        {
            ct.ThrowIfCancellationRequested();
            string outFile = Path.Combine(backupDir, $"{part}.bin");
            string cmd = isEdlNg ? $"{common} read-part {part} \"{outFile}\"" : $"r {part} \"{outFile}\" {common}";
            await _runner.RunAsync(edl, cmd.Trim(), log, null, null, ct);
            i++;
            progress((int)(i * 100.0 / efsParts.Length));
        }
        log(LogLevel.Success, "اكتمل سحب النسخة الاحتياطية لـ EFS.");
    }

    public async Task QualcommResetAsync(string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;

        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        var res = await _runner.RunAsync(edl, $"reset {common}".Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تمت إعادة تشغيل جهاز Qualcomm." : "فشل أمر إعادة التشغيل.");
    }

    // =========================================================================
    // 7. SPD / UNISOC (SPREADTRUM) MODULE — via spd_dump + Native .pac Unpacker
    // =========================================================================
    public async Task SpdExecuteOperationAsync(
        string fdl1Path, string fdl1Addr,
        string fdl2Path, string fdl2Addr,
        string spdCommand,
        Action<LogLevel, string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        string? spd = RequireEngine("spd_dump", log);
        if (spd == null) return;

        if (!File.Exists(fdl1Path) || !File.Exists(fdl2Path))
        {
            log(LogLevel.Error, "يرجى تحديد ملفي FDL1 و FDL2 (يمكن استخراجهما تلقائياً من ملف .pac).");
            return;
        }

        string addr1 = string.IsNullOrWhiteSpace(fdl1Addr) ? "0x5000" : fdl1Addr.Trim();
        string addr2 = string.IsNullOrWhiteSpace(fdl2Addr) ? "0x9efffe00" : fdl2Addr.Trim();

        string args = $"--wait 300 fdl \"{fdl1Path}\" {addr1} fdl \"{fdl2Path}\" {addr2} exec {spdCommand}";
        log(LogLevel.Info, "بانتظار توصيل جهاز SPD / Unisoc (أطفئ الهاتف واضغط زر خفض الصوت ووصّل USB)...");
        var res = await _runner.RunAsync(spd, args, log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error,
            res.Success ? "تم تنفيذ عملية SPD / Unisoc بنجاح." : "فشلت عملية SPD — تحقق من عناوين FDL وتعريف SPRD U2S Diag.");
    }

    public async Task SpdUnpackAndFlashPacAsync(
        string pacPath,
        IEnumerable<PartitionItem> partitions,
        string fdl1Addr,
        string fdl2Addr,
        bool flashAfterUnpack,
        Action<LogLevel, string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        if (!File.Exists(pacPath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف فلاشة .pac أولاً.");
            return;
        }

        string outDir = Path.Combine(
            Path.GetDirectoryName(pacPath) ?? Path.GetTempPath(),
            "AyoubTool_PAC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));

        await SprdPacParser.UnpackSelectedAsync(
            pacPath,
            partitions,
            outDir,
            m => log(LogLevel.Info, m),
            p => progress(flashAfterUnpack ? p / 2 : p),
            ct);

        log(LogLevel.Success, $"تم فك ملف .pac بنجاح في: {outDir}");
        if (!flashAfterUnpack)
        {
            progress(100);
            return;
        }

        string? fdl1 = Directory.GetFiles(outDir, "*fdl1*.bin", SearchOption.TopDirectoryOnly).FirstOrDefault();
        string? fdl2 = Directory.GetFiles(outDir, "*fdl2*.bin", SearchOption.TopDirectoryOnly).FirstOrDefault();

        if (fdl1 == null || fdl2 == null)
        {
            log(LogLevel.Warning, "تم فك ملف PAC ولكن لم يتم العثور على fdl1/fdl2 تلقائياً — حددهما يدوياً ثم ابدأ التفليش.");
            progress(100);
            return;
        }

        var writeCmds = new List<string>();
        foreach (var p in partitions.Where(x => x.IsSelected))
        {
            string f = Path.Combine(outDir, Path.GetFileName(p.FilePath));
            if (File.Exists(f) && !p.PartitionName.Contains("FDL", StringComparison.OrdinalIgnoreCase))
                writeCmds.Add($"w {p.PartitionName.ToLowerInvariant()} \"{f}\"");
        }
        writeCmds.Add("reset");

        await SpdExecuteOperationAsync(fdl1, fdl1Addr, fdl2, fdl2Addr, string.Join(' ', writeCmds), log, progress, ct);
    }

    // =========================================================================
    // V2.0 EXPANDED OPERATIONS ACROSS ALL 7 MODULES
    // =========================================================================

    // --- ADB & Fastboot Expanded ---
    public async Task AdbWirelessConnectAsync(string ipPort, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        if (string.IsNullOrWhiteSpace(ipPort))
        {
            log(LogLevel.Error, "أدخل عنوان IP:Port للجهاز أولاً (مثال: 192.168.1.15:5555).");
            return;
        }
        progress(35);
        var res = await _runner.RunAsync(adb, $"connect {ipPort.Trim()}", log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? "تم الاتصال عبر ADB اللاسلكي." : "فشل الاتصال اللاسلكي.");
    }

    public async Task AdbEnableTcpipAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        progress(40);
        var res = await _runner.RunAsync(adb, "tcpip 5555", log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? "تم تفعيل منفذ ADB اللاسلكي 5555 — يمكنك فصل الكابل والاتصال عبر IP." : "فشل تفعيل TCP/IP.");
    }

    public async Task AdbDiagnosticsBatteryStorageAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        log(LogLevel.Info, "فحص صحة البطارية وسعة التخزين عبر ADB...");
        progress(30);
        await _runner.RunAsync(adb, "shell dumpsys battery", log, null, null, ct);
        progress(70);
        await _runner.RunAsync(adb, "shell df -h /data /system", log, null, null, ct);
        progress(100);
        log(LogLevel.Success, "اكتمل فحص البطارية والتخزين.");
    }

    public async Task AdbCaptureScreenshotAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "AyoubTool_Screenshots");
        Directory.CreateDirectory(outDir);
        string remote = "/sdcard/ayoub_screen.png";
        string local = Path.Combine(outDir, $"Screen_{DateTime.Now:yyyyMMdd_HHmmss}.png");

        progress(30);
        await _runner.RunAsync(adb, $"shell screencap -p {remote}", log, null, null, ct);
        progress(70);
        var res = await _runner.RunAsync(adb, $"pull {remote} \"{local}\"", log, null, null, ct);
        await _runner.RunAsync(adb, $"shell rm -f {remote}", (_, _) => { }, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? $"تم حفظ لقطة الشاشة في: {local}" : "فشل التقاط الشاشة.");
    }

    public async Task AdbExportLogcatAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AyoubTool_Logs");
        Directory.CreateDirectory(outDir);
        string outFile = Path.Combine(outDir, $"Logcat_{DateTime.Now:yyyyMMdd_HHmmss}.txt");

        progress(35);
        var res = await _runner.RunAsync(adb, "logcat -d -t 500", (_, _) => { }, null, null, ct);
        if (res.Success)
        {
            await File.WriteAllTextAsync(outFile, res.StdOut, ct);
            progress(100);
            log(LogLevel.Success, $"تم تصدير سجل Logcat (آخر 500 سطر) إلى: {outFile}");
        }
        else
        {
            progress(100);
            log(LogLevel.Error, "فشل سحب Logcat.");
        }
    }

    public async Task AdbDebloatPresetAsync(string vendor, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;

        string[] pkgs = vendor switch
        {
            "samsung" => new[] { "com.facebook.katana", "com.facebook.system", "com.facebook.appmanager", "com.samsung.android.bixby.agent", "com.samsung.android.app.tips" },
            "xiaomi" => new[] { "com.miui.msa.global", "com.miui.analytics", "com.xiaomi.mipicks", "com.miui.yellowpage", "com.facebook.appmanager" },
            _ => new[] { "com.facebook.appmanager", "com.facebook.system", "com.facebook.services" }
        };

        log(LogLevel.Info, $"بدء إزالة التطبيقات الدعائية الزائدة (Debloat - {vendor}) للمستخدم الحالي بأمان...");
        int i = 0;
        foreach (string pkg in pkgs)
        {
            ct.ThrowIfCancellationRequested();
            await _runner.RunAsync(adb, $"shell pm uninstall -k --user 0 {pkg}", log, null, null, ct);
            i++;
            progress((int)(i * 100.0 / pkgs.Length));
        }
        log(LogLevel.Success, "اكتملت عملية تنظيف التطبيقات الزائدة بأمان.");
    }

    public async Task FastbootSwitchSlotAsync(string slot, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;
        progress(40);
        var res = await _runner.RunAsync(fb, $"--set-active={slot}", log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? $"تم تحويل الشريحة النشطة إلى Slot {slot.ToUpperInvariant()}." : "فشل تبديل الـ Slot.");
    }

    public async Task FastbootBootTempImageAsync(string imagePath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? fb = RequireEngine("fastboot", log);
        if (fb == null) return;
        if (!File.Exists(imagePath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف صورة (.img) للإقلاع المؤقت أولاً.");
            return;
        }
        progress(35);
        var res = await _runner.RunAsync(fb, $"boot \"{imagePath}\"", log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? "تم الإقلاع المؤقت بالصورة المحددة بنجاح." : "فشل الإقلاع المؤقت.");
    }

    public async Task RunCustomToolCommandAsync(bool useFastboot, string rawArgs, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? exe = RequireEngine(useFastboot ? "fastboot" : "adb", log);
        if (exe == null) return;
        if (string.IsNullOrWhiteSpace(rawArgs))
        {
            log(LogLevel.Warning, "أدخل الأمر المطلوب تنفيذه أولاً.");
            return;
        }
        progress(25);
        await _runner.RunAsync(exe, rawArgs.Trim(), log, progress, null, ct);
        progress(100);
    }

    // --- Samsung Expanded ---
    public async Task SamsungReadCscAndBinaryAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        log(LogLevel.Info, "قراءة بيانات الحماية والـ CSC والـ Binary (Bit) لجهاز Samsung...");
        string[] props = { "ro.csc.sales_code", "ril.sales_code", "ro.bootloader", "ro.build.PDA", "ro.boot.warranty_bit", "ro.security.keystore.keytype" };
        int i = 0;
        foreach (string p in props)
        {
            ct.ThrowIfCancellationRequested();
            var r = await _runner.RunAsync(adb, $"shell getprop {p}", (_, _) => { }, null, null, ct);
            if (!string.IsNullOrWhiteSpace(r.StdOut)) log(LogLevel.Info, $"  {p} = {r.StdOut.Trim()}");
            i++;
            progress((int)(i * 100.0 / props.Length));
        }
        log(LogLevel.Success, "اكتملت قراءة بيانات CSC وBinary لجهاز سامسونج.");
    }

    public async Task VerifyFirmwareChecksumAsync(string filePath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        if (!File.Exists(filePath))
        {
            log(LogLevel.Error, "يرجى اختيار ملف فلاشة للتحقق من سلامته أولاً.");
            return;
        }
        log(LogLevel.Info, $"جاري فحص سلامة الملف (MD5 / SHA-256): {Path.GetFileName(filePath)}...");
        var (hasMd5, isValid, computedMd5, expectedMd5) = await SamsungTarMd5Parser.VerifyTarMd5Async(filePath, progress, ct);
        log(LogLevel.Info, $"MD5 المحسوب: {computedMd5}");
        if (hasMd5)
        {
            log(isValid ? LogLevel.Success : LogLevel.Error,
                isValid ? $"توقيع tar.md5 مطابق وسليم 100% ({expectedMd5})." : $"تحذير خطير: الملف تالف! المتوقع {expectedMd5} والمحسوب {computedMd5}");
        }
        else
        {
            string sha = await SamsungTarMd5Parser.ComputeSha256Async(filePath, progress, ct);
            log(LogLevel.Success, $"SHA-256: {sha}");
        }
    }

    // --- Huawei Expanded ---
    public async Task HuaweiRebootERecoveryAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;
        progress(40);
        var res = await _runner.RunAsync(adb, "reboot erecovery", log, null, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? "تم إرسال أمر الدخول لوضع Huawei eRecovery." : "فشل أمر eRecovery.");
    }

    // --- MediaTek Expanded ---
    public async Task MtkSinglePartitionActionAsync(string action, string partitionName, string filePath, string loaderPath, string preloaderPath, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? mtk = RequireEngine("mtk", log);
        if (mtk == null) return;
        if (string.IsNullOrWhiteSpace(partitionName))
        {
            log(LogLevel.Error, "أدخل اسم القسم أولاً (مثل boot أو nvram أو preloader).");
            return;
        }
        string extra = BuildMtkLoaderArgs(loaderPath, preloaderPath);
        string bootOut = Path.Combine(filePath, "boot.img");
        string vbmetaOut = Path.Combine(filePath, "vbmeta.img");
        string preloaderOut = Path.Combine(filePath, "preloader.bin");
        string cmd = action switch
        {
            "read" => $"r {partitionName.Trim()} \"{filePath}\" {extra}",
            "erase" => $"e {partitionName.Trim()} {extra}",
            "backup_boot" => $"r boot,vbmeta \"{bootOut},{vbmetaOut}\" {extra}",
            "dump_preloader" => $"r preloader \"{preloaderOut}\" {extra}",
            _ => $"r {partitionName.Trim()} \"{filePath}\" {extra}"
        };
        var res = await _runner.RunAsync(mtk, cmd.Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? $"تمت عملية MTK ({action}) بنجاح." : "فشلت عملية MTK.");
    }

    // --- Qualcomm Expanded ---
    public async Task QualcommSinglePartitionActionAsync(string action, string partitionName, string filePath, string loaderPath, string memoryType, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? edl = RequireEngine("edl", log);
        if (edl == null) return;
        string common = BuildEdlCommonArgs(loaderPath, memoryType);
        bool isEdlNg = Path.GetFileName(edl).Contains("edl-ng", StringComparison.OrdinalIgnoreCase);
        string fullDump = Path.Combine(filePath, "full_dump.bin");

        string cmd = action switch
        {
            "read" => isEdlNg ? $"{common} read-part {partitionName} \"{filePath}\"" : $"r {partitionName} \"{filePath}\" {common}",
            "write" => isEdlNg ? $"{common} write-part {partitionName} \"{filePath}\"" : $"w {partitionName} \"{filePath}\" {common}",
            "erase" => isEdlNg ? $"{common} erase-part {partitionName}" : $"e {partitionName} {common}",
            "dump_rawprogram" => isEdlNg ? $"{common} dump-rawprogram \"{filePath}\"" : $"rf \"{fullDump}\" {common}",
            _ => $"printgpt {common}"
        };

        var res = await _runner.RunAsync(edl, cmd.Trim(), log, progress, null, ct);
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? $"تمت عملية Qualcomm ({action}) بنجاح." : "فشلت عملية Qualcomm.");
    }

    // --- SPD / Unisoc Expanded ---
    public async Task SpdBackupNvAsync(string fdl1Path, string fdl1Addr, string fdl2Path, string fdl2Addr, string outDir, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(outDir);
        string nv1 = Path.Combine(outDir, "l_fixnv1.bin");
        string nv2 = Path.Combine(outDir, "l_fixnv2.bin");
        string prod = Path.Combine(outDir, "prodnv.bin");
        string cmd = $"r l_fixnv1 \"{nv1}\" r l_fixnv2 \"{nv2}\" r prodnv \"{prod}\"";
        await SpdExecuteOperationAsync(fdl1Path, fdl1Addr, fdl2Path, fdl2Addr, cmd, log, progress, ct);
    }

    // =========================================================================
    // V2.5 WORKSHOP PACKAGE MANAGER & FULL DIAGNOSTICS REPORT
    // =========================================================================
    public async Task<List<AndroidPackageItem>> AdbListPackagesAsync(string filterMode, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        var list = new List<AndroidPackageItem>();
        string? adb = RequireEngine("adb", log);
        if (adb == null) return list;

        string flag = filterMode switch
        {
            "User" => "-3",
            "System" => "-s",
            "Disabled" => "-d",
            _ => ""
        };

        log(LogLevel.Info, $"جاري قراءة قائمة التطبيقات ({filterMode}) عبر ADB...");
        progress(35);
        var res = await _runner.RunAsync(adb, $"shell pm list packages -f {flag}".Trim(), (_, _) => { }, null, null, ct);
        if (res.Success)
        {
            foreach (string raw in res.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (!line.StartsWith("package:")) continue;
                string body = line["package:".Length..];
                int eq = body.LastIndexOf('=');
                if (eq <= 0) continue;
                string apkPath = body[..eq].Trim();
                string pkgName = body[(eq + 1)..].Trim();
                string cat = apkPath.StartsWith("/data/") ? "User" : "System";
                list.Add(new AndroidPackageItem { PackageName = pkgName, ApkPath = apkPath, Category = cat });
            }
            list = list.OrderBy(p => p.PackageName).ToList();
            log(LogLevel.Success, $"تم تحميل {list.Count} تطبيق من الجهاز.");
        }
        else
        {
            log(LogLevel.Error, "فشل قراءة قائمة التطبيقات — تأكد من اتصال ADB.");
        }
        progress(100);
        return list;
    }

    public async Task AdbPackageActionAsync(string action, AndroidPackageItem pkg, Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        string? adb = RequireEngine("adb", log);
        if (adb == null) return;

        progress(30);
        CommandResult res;
        switch (action)
        {
            case "disable":
                res = await _runner.RunAsync(adb, $"shell pm disable-user --user 0 {pkg.PackageName}", log, null, null, ct);
                break;
            case "enable":
                res = await _runner.RunAsync(adb, $"shell pm enable {pkg.PackageName}", log, null, null, ct);
                break;
            case "uninstall":
                res = await _runner.RunAsync(adb, $"shell pm uninstall -k --user 0 {pkg.PackageName}", log, null, null, ct);
                break;
            case "forcestop":
                res = await _runner.RunAsync(adb, $"shell am force-stop {pkg.PackageName}", log, null, null, ct);
                break;
            case "clear":
                res = await _runner.RunAsync(adb, $"shell pm clear {pkg.PackageName}", log, null, null, ct);
                break;
            case "pull":
                string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AyoubTool_APKs");
                Directory.CreateDirectory(outDir);
                string outFile = Path.Combine(outDir, $"{pkg.PackageName}.apk");
                res = await _runner.RunAsync(adb, $"pull \"{pkg.ApkPath}\" \"{outFile}\"", log, progress, null, ct);
                if (res.Success) log(LogLevel.Success, $"تم سحب ملف APK إلى: {outFile}");
                break;
            default:
                return;
        }
        progress(100);
        log(res.Success ? LogLevel.Success : LogLevel.Error, res.Success ? $"تمت العملية ({action}) على {pkg.PackageName}." : $"فشلت العملية ({action}).");
    }

    public async Task<List<DiagnosticItem>> RunFullDiagnosticsAsync(Action<LogLevel, string> log, Action<int> progress, CancellationToken ct)
    {
        var items = new List<DiagnosticItem>();
        string? adb = RequireEngine("adb", log);
        if (adb == null) return items;

        log(LogLevel.Info, "بدء الفحص الشامل للجهاز (الهاردوير، البطارية، التخزين، الحماية)...");
        progress(10);

        async Task<string> Prop(string key)
        {
            var r = await _runner.RunAsync(adb, $"shell getprop {key}", (_, _) => { }, null, null, ct);
            return string.IsNullOrWhiteSpace(r.StdOut) ? "-" : r.StdOut.Trim();
        }

        items.Add(new DiagnosticItem { Category = "Device", Label = "Manufacturer / Brand", Value = $"{await Prop("ro.product.manufacturer")} / {await Prop("ro.product.brand")}" });
        items.Add(new DiagnosticItem { Category = "Device", Label = "Model / Codename", Value = $"{await Prop("ro.product.model")} ({await Prop("ro.product.device")})" });
        items.Add(new DiagnosticItem { Category = "Device", Label = "Serial Number", Value = await Prop("ro.serialno") });
        items.Add(new DiagnosticItem { Category = "Device", Label = "Chipset / ABI", Value = $"{await Prop("ro.board.platform")} | {await Prop("ro.product.cpu.abi")}" });
        progress(35);

        items.Add(new DiagnosticItem { Category = "System", Label = "Android Version", Value = await Prop("ro.build.version.release") });
        items.Add(new DiagnosticItem { Category = "System", Label = "Security Patch", Value = await Prop("ro.build.version.security_patch") });
        items.Add(new DiagnosticItem { Category = "System", Label = "Build / PDA", Value = await Prop("ro.build.display.id") });
        items.Add(new DiagnosticItem { Category = "System", Label = "Baseband / Modem", Value = await Prop("gsm.version.baseband") });
        items.Add(new DiagnosticItem { Category = "System", Label = "Active Locale", Value = await Prop("persist.sys.locale") });
        progress(55);

        items.Add(new DiagnosticItem { Category = "Security", Label = "Verified Boot State", Value = await Prop("ro.boot.verifiedbootstate") });
        items.Add(new DiagnosticItem { Category = "Security", Label = "Knox / Warranty Bit", Value = await Prop("ro.boot.warranty_bit") });
        items.Add(new DiagnosticItem { Category = "Security", Label = "CSC Sales Code", Value = await Prop("ro.csc.sales_code") });
        progress(70);

        // Battery
        var bat = await _runner.RunAsync(adb, "shell dumpsys battery", (_, _) => { }, null, null, ct);
        string level = ExtractKeyValue(bat.StdOut, "level:");
        string tempRaw = ExtractKeyValue(bat.StdOut, "temperature:");
        string tempC = int.TryParse(tempRaw, out int tVal) ? $"{tVal / 10.0:0.1} °C" : "-";
        string volt = ExtractKeyValue(bat.StdOut, "voltage:");
        string health = ExtractKeyValue(bat.StdOut, "health:") switch { "2" => "Good (جيدة)", "3" => "Overheat", "4" => "Dead", "7" => "Cold", var x => x };
        items.Add(new DiagnosticItem { Category = "Battery", Label = "Battery Level", Value = $"{level}%" });
        items.Add(new DiagnosticItem { Category = "Battery", Label = "Battery Health", Value = health });
        items.Add(new DiagnosticItem { Category = "Battery", Label = "Temperature / Voltage", Value = $"{tempC} | {volt} mV" });
        progress(85);

        // Storage
        var df = await _runner.RunAsync(adb, "shell df -h /data", (_, _) => { }, null, null, ct);
        string storageLine = df.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "-";
        items.Add(new DiagnosticItem { Category = "Storage", Label = "/data Partition Usage", Value = storageLine });

        progress(100);
        log(LogLevel.Success, $"اكتمل الفحص الشامل ({items.Count} مؤشر) — يمكنك الآن تصدير تقرير الزبون.");
        return items;
    }

    public static string ExportDiagnosticsHtmlReport(IEnumerable<DiagnosticItem> items, string outPath)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='ar' dir='rtl'><head><meta charset='utf-8'><title>تقرير فحص الجهاز — مركز الأيوبي للاتصالات</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',Tahoma,sans-serif;background:#080B14;color:#F1F5F9;margin:0;padding:28px}.card{max-width:860px;margin:auto;background:#111827;border:1px solid #24324A;border-radius:16px;padding:28px}.hdr{display:flex;justify-content:space-between;align-items:center;border-bottom:2px solid #17D5FF;padding-bottom:14px;margin-bottom:20px}h1{margin:0;font-size:22px;color:#17D5FF}.sub{color:#94A3B8;font-size:13px}table{width:100%;border-collapse:collapse}th,td{padding:10px 12px;border-bottom:1px solid #1E293B;text-align:right;font-size:13.5px}th{background:#0D1422;color:#17D5FF}.cat{color:#7854FF;font-weight:700}.ftr{margin-top:20px;font-size:12px;color:#94A3B8;display:flex;justify-content:space-between}@media print{body{background:#fff;color:#000}.card{border:1px solid #ccc;background:#fff}th{background:#eee;color:#000}h1,.cat{color:#000}}</style></head><body>");
        sb.AppendLine("<div class='card'><div class='hdr'><div><h1>تقرير فحص وصيانة الجهاز — Ayoub Tool</h1><div class='sub'>مركز الأيوبي للاتصالات | الجيزة، درعا | ayoub-alkhatib.netlify.app</div></div>");
        sb.AppendLine($"<div class='sub'>التاريخ: {DateTime.Now:yyyy-MM-dd HH:mm}</div></div>");
        sb.AppendLine("<table><thead><tr><th>الفئة</th><th>المؤشر</th><th>القيمة</th></tr></thead><tbody>");
        foreach (var it in items)
            sb.AppendLine($"<tr><td class='cat'>{System.Net.WebUtility.HtmlEncode(it.Category)}</td><td>{System.Net.WebUtility.HtmlEncode(it.Label)}</td><td dir='ltr'>{System.Net.WebUtility.HtmlEncode(it.Value)}</td></tr>");
        sb.AppendLine("</tbody></table><div class='ftr'><span>تم التوليد تلقائياً بواسطة Ayoub Tool v2.5</span><span>واتساب المركز: +963 954 286 009</span></div></div></body></html>");
        File.WriteAllText(outPath, sb.ToString(), System.Text.Encoding.UTF8);
        return outPath;
    }

    private static string ExtractKeyValue(string text, string key)
    {
        foreach (string line in text.Split('\n'))
        {
            int idx = line.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) return line[(idx + key.Length)..].Trim();
        }
        return "-";
    }

}
