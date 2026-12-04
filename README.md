# Ayoub Tool v2.0.0 — أداة أيوب للسوفت وير (النسخة الرسمية لنظام ويندوز)

منظومة برمجية متكاملة مبنية من الصفر بلغة **C# (.NET 8.0 WPF)** لإدارة عمليات السوفت وير وصيانة الهواتف الذكية عبر محركات مفتوحة المصدر، بهوية بصرية وشعار مستوحيين من **[مركز الأيوبي للاتصالات](https://ayoub-alkhatib.netlify.app/)**.

---

## الأقسام والعمليات المدعومة (7 أقسام متكاملة)

1. **ADB & Fastboot**:
   - قراءة معلومات الجهاز الشاملة (`getprop` / `fastboot getvar all`).
   - إعادة التشغيل بجميع الأوضاع (Normal / Recovery / Bootloader / Fastbootd / Download / EDL 9008 / Power Off).
   - **التعريب الشامل (Arabization)** عبر ADB (`system_locales`, `persist.sys.locale`, منح `CHANGE_CONFIGURATION`, تفعيل RTL).
   - الفورمات الشامل (`fastboot -w`, مسح `userdata`/`metadata`/`cache`, وADB Recovery Wipe).
   - تفليش الأقسام الفردية (`boot`, `init_boot`, `recovery`, `vbmeta`, `system`, `vendor`, `super`) + `ADB Sideload` + تثبيت `APK` + فتح/قفل البوتلودر.
2. **Samsung**:
   - وضع MTP / المودم: قراءة المعلومات (`AT+DEVCONINFO`) والدخول لوضع Download (`AT+FUS?`) مباشرة عبر منفذ COM.
   - وضع Download Mode عبر المحركات مفتوحة المصدر ([Heimdall](https://github.com/benjamin-dobell/Heimdall) / [Thor](https://github.com/Samsung-Loki/Thor)): قراءة PIT وتفليش رومات 4 ملفات (`BL`, `AP`, `CP`, `CSC`, `PIT`).
   - التعريب والفورمات وإعادة التشغيل.
3. **Xiaomi**:
   - محلل مدمج لسكربتات Fastboot (`flash_all.bat` / `flash_all_except_storage.bat` / `flash_all_lock.bat`) لتفليش رومات شاومي الرسمية خطوة بخطوة.
   - فحص Anti-Rollback (`getvar anti`) وحالة البوتلودر، وضع Mi Assistant Sideload، إدخال وضع EDL 9008، الفورمات والتعريب.
4. **Huawei / Honor**:
   - **محلل ومستخرج أصلي بلغة C# لملفات `UPDATE.APP`** (قراءة الرؤوس `0x55AA5AA5`، عرض جدول الأقسام، استخراج الصور وتفليشها عبر Fastboot).
   - قراءة معلومات هواوي عبر Fastboot، ودعم دمج [PotatoNV](https://github.com/kitsuned/PotatoNV) لوضع `HUAWEI USB COM 1.0` لمعالجات Kirin.
5. **MediaTek (MTK)**:
   - محلل مدمج لملفات `MTxxxx_Android_scatter.txt` مع جدول اختيار الأقسام.
   - تكامل كامل مع [bkerler/mtkclient](https://github.com/bkerler/mtkclient) بوضع BROM وPreloader (مع دعم `--loader` لمعالجات V6 و`--preloader`): قراءة GPT، تفليش الأقسام، الفورمات الشامل والآمن، نسخ احتياطي لـ `NVRAM/NVDATA`، فتح/قفل البوتلودر، وإعادة التشغيل.
6. **Qualcomm (EDL 9008)**:
   - محلل مدمج لملفات `rawprogram0.xml` و`patch0.xml` مع دعم ذواكر `UFS` و`eMMC`.
   - تكامل مع [bkerler/edl](https://github.com/bkerler/edl) و[strongtz/edl-ng](https://github.com/strongtz/edl-ng): قراءة GPT، تفليش XML، فورمات EDL 9008، نسخ احتياطي لـ `EFS` (`modemst1`/`modemst2`/`fsg`/`fsc`)، وإعادة التشغيل.
7. **SPD / Unisoc (Spreadtrum)**:
   - **محلل ومفكك أصلي بلغة C# لحزم `.pac`** لاستخراج `FDL1` و`FDL2` وملفات النظام مباشرة.
   - تكامل مع [ilyakurdyukov/spreadtrum_flash](https://github.com/ilyakurdyukov/spreadtrum_flash) (`spd_dump`): فك وتفليش `.pac`، قراءة جدول الأقسام، الفورمات وإعادة التشغيل.

---

## بناء نسخة التثبيت الرسمية لنظام ويندوز (`AyoubTool-Setup-v2.0.0.exe`)

الأداة مصممة كنسخة تثبيت رسمية في `C:\Program Files\Ayoub Tool` (وليست نسخة محمولة) مع اختصارات قائمة ابدأ وسطح المكتب، تسجيل رسمي في لوحة التحكم لإزالة التثبيت، ودمج أدوات `ADB/Fastboot` في متغير النظام `PATH`.

### الطريقة 1: البناء التلقائي عبر GitHub Actions (بدون إعداد محلي)
1. ارفع محتويات هذا المشروع إلى مستودع جديد على **GitHub**.
2. من تبويب **Actions** شغّل المسار **Build Ayoub Tool Windows Installer** (أو ادفع Tag مثل `v2.0.0`).
3. خلال دقائق سيبني GitHub ملف التثبيت الرسمي **`AyoubTool-Setup-v2.0.0.exe`** تلقائياً ويوفره للتحميل من **Artifacts / Releases**.

### الطريقة 2: البناء المحلي على نظام ويندوز
1. ثبّت [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) و[Inno Setup 6](https://jrsoftware.org/isinfo.php).
2. شغّل السكربت:
   ```bat
   scripts\build_installer.bat
   ```
3. ستجد ملف التثبيت الجاهز في:
   `dist\installer\AyoubTool-Setup-v2.0.0.exe`

---

## المراجع والمحركات مفتوحة المصدر المعتمدة
- **Google Android SDK Platform-Tools**: https://developer.android.com/tools/releases/platform-tools
- **Heimdall (Samsung)**: https://github.com/benjamin-dobell/Heimdall
- **Thor (Samsung C#)**: https://github.com/Samsung-Loki/Thor
- **XiaoMiToolV2**: https://github.com/francescotescari/XiaoMiToolV2
- **MTKClient**: https://github.com/bkerler/mtkclient
- **Qualcomm EDL / EDL-NG**: https://github.com/bkerler/edl | https://github.com/strongtz/edl-ng
- **Spreadtrum Flash (spd_dump)**: https://github.com/ilyakurdyukov/spreadtrum_flash
- **Huawei PotatoNV & huextract**: https://github.com/kitsuned/PotatoNV | https://github.com/echo-devim/huextract
