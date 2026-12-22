using System.Windows.Controls;
using ThreeDScan.Infrastructure.Measure.Models;
using ThreeDScan.Lj3DViewHost;
using ThreeDScan.ViewModels;

namespace ThreeDScan.Views;

/// <remarks>
/// Keyence LjDev 元件沒有 CodeMeter 授權時，一載入就會結束整個程式（結束碼 101，無法攔截）。
/// 因此 3D 檢視等到真的有校正結果才建立，沒有授權的電腦仍可開啟其他畫面。
/// </remarks>
public partial class CalibrationMonitorView : UserControl
{
    private Lj3DViewportHost? _host;
    private LjViewportMeasureResult? _pending;

    public CalibrationMonitorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is CalibrationMonitorViewModel oldVm)
            oldVm.ViewportUpdated -= OnViewportUpdated;

        if (e.NewValue is CalibrationMonitorViewModel newVm)
            newVm.ViewportUpdated += OnViewportUpdated;
    }

    private void OnViewportUpdated(object? sender, CalibrationMonitorViewModel.LjViewportUpdateEventArgs e)
    {
        if (_host is { IsLoaded: true })
        {
            _host.ShowMeasureResult(e.Result);
            return;
        }

        // 檢視在 Loaded 時才初始化；先保留最新結果，載入後再顯示。
        _pending = e.Result;
        if (_host is null)
        {
            _host = new Lj3DViewportHost();
            _host.Loaded += OnHostLoaded;
            ViewportSlot.Content = _host;
        }
    }

    private void OnHostLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_pending is not { } result) return;
        _pending = null;
        _host!.ShowMeasureResult(result);
    }
}
