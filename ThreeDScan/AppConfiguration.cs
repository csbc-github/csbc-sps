using Microsoft.Extensions.Configuration;

namespace ThreeDScan;

/// <summary>載入 appsettings；Debug 建置時疊加 appsettings.Development.json。</summary>
internal static class AppConfiguration
{
    public static IConfigurationRoot Load()
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);

#if DEBUG
        builder.AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: true);
#endif

        // 資料庫密碼等機密以環境變數提供（例如 ConnectionStrings__ThreeDScan），優先於 appsettings。
        builder.AddEnvironmentVariables();

        return builder.Build();
    }
}
