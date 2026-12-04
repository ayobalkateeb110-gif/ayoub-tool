using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AyoubTool.Models;

namespace AyoubTool.Services;

public class DevicePresetsService
{
    public string LoadersDir { get; }
    public List<DevicePreset> Presets { get; }

    public DevicePresetsService()
    {
        LoadersDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AyoubTool", "loaders");
        Directory.CreateDirectory(LoadersDir);

        Presets = new List<DevicePreset>
        {
            // Samsung (MTK / Qualcomm / Exynos)
            new() { Brand = "Samsung", Model = "Galaxy A05 / A05s (MTK/QCOM)", Chipset = "MT6768 Helio G85 / SM6225", TargetModule = OperationModule.Samsung, MemoryType = "eMMC", LoaderKeyword = "a05", ConnectionMethod = "Download Mode: Vol+ & Vol- + USB" },
            new() { Brand = "Samsung", Model = "Galaxy A06 / A07", Chipset = "MT6768 Helio G85", TargetModule = OperationModule.MediaTek, MemoryType = "eMMC", LoaderKeyword = "mt6768", ConnectionMethod = "BROM/Preloader: Power Off + Vol+ & Vol- + USB" },
            new() { Brand = "Samsung", Model = "Galaxy A15 / A16 (4G)", Chipset = "MT6789 Helio G99 (V6)", TargetModule = OperationModule.MediaTek, MemoryType = "UFS", LoaderKeyword = "mt6789", ConnectionMethod = "Preloader V6 Mode (Use V6 DA Loader)" },
            new() { Brand = "Samsung", Model = "Galaxy A24 / A25 / A34", Chipset = "MT6789 / Exynos 1280 / MT6877", TargetModule = OperationModule.Samsung, MemoryType = "UFS", LoaderKeyword = "a24", ConnectionMethod = "Download Mode: Vol+ & Vol- + USB" },
            new() { Brand = "Samsung", Model = "Galaxy A54 / A55 5G", Chipset = "Exynos 1380 / Exynos 1480", TargetModule = OperationModule.Samsung, MemoryType = "UFS", LoaderKeyword = "a55", ConnectionMethod = "Download Mode: Vol+ & Vol- + USB" },
            new() { Brand = "Samsung", Model = "Galaxy S23 / S24 Ultra", Chipset = "Snapdragon 8 Gen 2 / Gen 3", TargetModule = OperationModule.Qualcomm, MemoryType = "UFS", LoaderKeyword = "s23", ConnectionMethod = "Download Mode or EDL 9008 Cable" },

            // Xiaomi / Redmi / Poco
            new() { Brand = "Xiaomi", Model = "Redmi 12 / 13C / 14C", Chipset = "MT6768 Helio G85/G88/G81", TargetModule = OperationModule.MediaTek, MemoryType = "eMMC", LoaderKeyword = "mt6768", ConnectionMethod = "BROM: Vol+ & Vol- + USB | Fastboot: Vol- + Power" },
            new() { Brand = "Xiaomi", Model = "Redmi Note 11 / 12 / 13 (4G)", Chipset = "Snapdragon 680 / 685 (SM6225)", TargetModule = OperationModule.Qualcomm, MemoryType = "UFS", LoaderKeyword = "6225", ConnectionMethod = "Fastboot: Vol- + Power | EDL: Testpoint 9008" },
            new() { Brand = "Xiaomi", Model = "Redmi Note 12S / 13 Pro 4G / 14", Chipset = "MT6789 Helio G96/G99 (V6)", TargetModule = OperationModule.MediaTek, MemoryType = "UFS", LoaderKeyword = "mt6789", ConnectionMethod = "Preloader Mode + V6 Loader or Fastboot" },
            new() { Brand = "Xiaomi", Model = "Poco X6 / Redmi Note 13 Pro 5G", Chipset = "Snapdragon 7s Gen 2 (SM7435)", TargetModule = OperationModule.Xiaomi, MemoryType = "UFS", LoaderKeyword = "7435", ConnectionMethod = "Fastboot: Vol- + Power | Mi Assistant Sideload" },
            new() { Brand = "Xiaomi", Model = "Redmi A2 / A3 / A3x", Chipset = "Helio G36 / Unisoc T603", TargetModule = OperationModule.SpdUnisoc, MemoryType = "eMMC", Fdl1Addr = "0x65000800", Fdl2Addr = "0x9efffe00", LoaderKeyword = "t603", ConnectionMethod = "SPD Diag: Vol- + USB | MTK BROM: Vol+ & Vol-" },

            // Infinix & Tecno (MTK / Unisoc)
            new() { Brand = "Infinix", Model = "Hot 30 / Hot 40 / Note 30 / Note 40", Chipset = "MT6768 / MT6789 Helio G88/G99", TargetModule = OperationModule.MediaTek, MemoryType = "UFS", LoaderKeyword = "mt6789", ConnectionMethod = "Preloader/BROM: Power Off + Vol+ & Vol- + USB" },
            new() { Brand = "Infinix", Model = "Smart 7 / Smart 8 / Smart 9", Chipset = "Unisoc T606 / Helio G50", TargetModule = OperationModule.SpdUnisoc, MemoryType = "eMMC", Fdl1Addr = "0x65000800", Fdl2Addr = "0x9efffe00", LoaderKeyword = "t606", ConnectionMethod = "SPRD U2S Diag: Power Off + Vol- + USB" },
            new() { Brand = "Tecno", Model = "Spark 10 / 20 / 30 / Camon 20 / 30", Chipset = "MT6768 / MT6789 Helio G85/G99", TargetModule = OperationModule.MediaTek, MemoryType = "UFS", LoaderKeyword = "mt6789", ConnectionMethod = "BROM/Preloader: Power Off + Vol+ & Vol- + USB" },
            new() { Brand = "Tecno", Model = "Spark Go 2024 / Pop 8 / Pop 9", Chipset = "Unisoc T606 / T615", TargetModule = OperationModule.SpdUnisoc, MemoryType = "eMMC", Fdl1Addr = "0x65000800", Fdl2Addr = "0x9efffe00", LoaderKeyword = "t606", ConnectionMethod = "SPRD Diag: Power Off + Vol- + USB" },

            // Realme / Itel / Nokia
            new() { Brand = "Realme", Model = "Realme C51 / C53 / C61 / Note 50", Chipset = "Unisoc T612", TargetModule = OperationModule.SpdUnisoc, MemoryType = "eMMC", Fdl1Addr = "0x65000800", Fdl2Addr = "0x9efffe00", LoaderKeyword = "t612", ConnectionMethod = "SPRD Diag: Power Off + Vol- + USB" },
            new() { Brand = "Realme", Model = "Realme C55 / C65 / C67", Chipset = "Helio G88 / Snapdragon 685", TargetModule = OperationModule.MediaTek, MemoryType = "eMMC", LoaderKeyword = "mt6768", ConnectionMethod = "MTK BROM or Fastboot Mode" },
            new() { Brand = "Itel", Model = "Itel A70 / P55 / S23", Chipset = "Unisoc T603 / T606", TargetModule = OperationModule.SpdUnisoc, MemoryType = "eMMC", Fdl1Addr = "0x65000800", Fdl2Addr = "0x9efffe00", LoaderKeyword = "t606", ConnectionMethod = "SPRD Diag: Power Off + Vol- + USB" },

            // Huawei & Honor
            new() { Brand = "Huawei", Model = "Y9 2018 / P20 Lite / Mate 10 Lite", Chipset = "HiSilicon Kirin 659", TargetModule = OperationModule.Huawei, MemoryType = "eMMC", LoaderKeyword = "kirin659", ConnectionMethod = "Fastboot: Vol- + USB | Testpoint: HUAWEI USB COM 1.0 (PotatoNV)" },
            new() { Brand = "Huawei", Model = "Nova 9 / Nova 10 / Nova 11 / Y90", Chipset = "Snapdragon 680 / 778G", TargetModule = OperationModule.Qualcomm, MemoryType = "UFS", LoaderKeyword = "huawei", ConnectionMethod = "EDL 9008 Testpoint or Fastboot UPDATE.APP" },
            new() { Brand = "Honor", Model = "Honor X6a / X6b / X7b / X8b / X9b", Chipset = "Helio G36 / G85 / Snapdragon 680 / 6 Gen 1", TargetModule = OperationModule.Huawei, MemoryType = "UFS", LoaderKeyword = "honor", ConnectionMethod = "Fastboot: Vol- + USB | MTK/QCOM Mode" }
        };
    }

    public string? FindLocalLoader(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword) || !Directory.Exists(LoadersDir)) return null;
        return Directory.GetFiles(LoadersDir, "*.*", SearchOption.AllDirectories)
            .FirstOrDefault(f => Path.GetFileName(f).Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }
}
