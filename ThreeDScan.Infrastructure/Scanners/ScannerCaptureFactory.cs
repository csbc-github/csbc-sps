using Microsoft.Extensions.Options;
using ThreeDScan.Domain.Abstractions;
using ThreeDScan.Domain.Models;
using ThreeDScan.Infrastructure.Configuration;
using ThreeDScan.Infrastructure.Export;

namespace ThreeDScan.Infrastructure.Scanners;

/// <summary>依 appsettings 建立各掃描器的 LJS8 擷取服務實例。</summary>
public sealed class ScannerCaptureFactory : IScannerCaptureFactory
{
    private readonly Dictionary<string, Ljs8SurfaceScannerCapture> _captures;

    /// <summary>依註冊表建立各掃描器擷取實例。</summary>
    public ScannerCaptureFactory(
        IOptions<ScannerRegistryOptions> options,
        IOptions<StorageOptions> storageOptions,
        ISurfaceScanPipeline pipeline)
    {
        var exportRoot = CaptureExportPath.ResolveRoot(storageOptions.Value.ExportRoot);
        Directory.CreateDirectory(exportRoot);

        _captures = options.Value.ToDictionary(
            kv => kv.Key,
            kv => new Ljs8SurfaceScannerCapture(kv.Key, kv.Value, exportRoot, pipeline),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public ISurfaceScannerCapture GetCapture(string scannerId)
    {
        // Keyence LJ-S8 SDK（LJS8_IF.dll 等）只有 Windows 版；Linux 容器不能實拍，
        // 明確回錯誤碼，避免載入原生 DLL 時才以 DllNotFoundException 變成 SYS_INTERNAL。
        // 回放模式（SurfaceScan:UseExistingPly=true）不經過這裡。
        if (!OperatingSystem.IsWindows())
        {
            throw new ScanTaskException(400, "SCANNER_SDK_UNAVAILABLE",
                "此部署為 Linux 容器版，不含 Keyence 掃描器 SDK，無法實拍；請改用 Windows 主機部署，或設定 SurfaceScan:UseExistingPly 回放既有 PLY。");
        }

        if (_captures.TryGetValue(scannerId, out var capture))
            return capture;
        throw new InvalidOperationException($"未知 ScannerId: {scannerId}");
    }
}
