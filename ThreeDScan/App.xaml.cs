using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using ThreeDScan.Auth;
using ThreeDScan.Domain.Models;
using ThreeDScan.Services;
using ThreeDScan.Views;

namespace ThreeDScan;

public partial class App : System.Windows.Application
{
    /// <summary>
    /// 啟動入口：若 <c>Authentication:Enabled=true</c>，先取得 IdP Token 再開主視窗。
    /// <list type="bullet">
    /// <item><c>Flow=ClientCredentials</c>：無人全自動換 token（失敗則結束）。</item>
    /// <item><c>Flow=Interactive</c>：顯示登入視窗（授權碼）。</item>
    /// </list>
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var config = AppConfiguration.Load();
        var auth = config.GetSection(AuthenticationOptions.SectionName).Get<AuthenticationOptions>()
                   ?? new AuthenticationOptions();

        if (auth.Enabled)
        {
            if (auth.IsClientCredentialsFlow)
            {
                if (!await TryClientCredentialsLoginAsync(auth))
                {
                    Shutdown();
                    return;
                }
            }
            else
            {
                var login = new LoginWindow(config);
                var ok = login.ShowDialog() == true && !string.IsNullOrEmpty(AuthSession.Current.AccessToken);
                if (!ok)
                {
                    Shutdown();
                    return;
                }
            }
        }

        WarnIfMonitorFolderUnavailable(config);

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }

    /// <summary>監看資料夾無法使用時提示一次；主視窗照常開啟，只是不會自動顯示掃描結果。</summary>
    private static void WarnIfMonitorFolderUnavailable(IConfiguration config)
    {
        var contentsRoot = config["Storage:ContentsRoot"];
        if (string.IsNullOrWhiteSpace(contentsRoot))
            return;

        var folder = Path.Combine(contentsRoot, ScanMonitorPaths.DirectoryName);
        if (MonitorFolder.TryEnsure(folder, out var error))
            return;

        MessageBox.Show(
            $"無法使用掃描內容資料夾，畫面不會自動顯示掃描結果：\n{folder}\n\n{error}\n\n" +
            "請把 Storage:ContentsRoot 設為這台電腦可寫入的路徑，並與 API 相同。",
            "掃描內容資料夾",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    /// <summary>Client Credentials 全自動換票；失敗時提示並回 <c>false</c>。</summary>
    private static async Task<bool> TryClientCredentialsLoginAsync(AuthenticationOptions auth)
    {
        try
        {
            using var service = new ClientCredentialsLoginService(auth);
            var ok = await service.LoginAsync();
            if (ok && !string.IsNullOrEmpty(AuthSession.Current.AccessToken))
                return true;

            MessageBox.Show(
                "Client Credentials 自動取得 Token 失敗。\n" +
                $"請查看 Log：\n{AuthDebugLog.FilePath}",
                "身分驗證",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Client Credentials 自動登入錯誤：\n{ex.Message}\n\n" +
                $"Log：{AuthDebugLog.FilePath}",
                "身分驗證",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }
}
