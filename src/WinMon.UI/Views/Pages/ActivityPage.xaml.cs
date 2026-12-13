using System.Windows;
using System.Windows.Controls;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;

namespace WinMon.UI.Views.Pages;

public partial class ActivityPage : UserControl
{
    public sealed record SummaryVm(string ProcessName, string DurationText, double SharePercent);
    public sealed record SessionVm(string ProcessName, string WindowTitle, string DurationText);

    private readonly Func<ModuleId, bool, Task> _onToggleModule;

    public ActivityPage(Func<ModuleId, bool, Task> onToggleModule)
    {
        InitializeComponent();
        _onToggleModule = onToggleModule;
    }

    public void SetModuleEnabled(bool enabled)
    {
        DisabledPanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ActivePanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateDetails(ActivityDetailsDto details)
    {
        TxtActiveTime.Text = FormatDuration(details.TotalActiveSecondsToday);
        TxtIdleTime.Text = FormatDuration(details.TotalIdleSecondsToday);
        TxtCurrentApp.Text = details.CurrentlyIdle ? "空闲" : (string.IsNullOrEmpty(details.CurrentApp) ? "--" : details.CurrentApp);

        SummaryList.ItemsSource = details.Summaries
            .Select(s => new SummaryVm(s.ProcessName, $"{FormatDuration(s.ActiveSeconds)} ({s.SharePercent:F1}%)", s.SharePercent))
            .ToList();

        SessionsList.ItemsSource = details.RecentSessions
            .Select(s => new SessionVm(
                s.IsIdle ? $"{s.ProcessName} (空闲)" : s.ProcessName,
                s.WindowTitle,
                FormatDuration(s.ActiveSeconds)))
            .ToList();
    }

    private void Seg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ViewRanking.Visibility = ReferenceEquals(sender, SegRanking) ? Visibility.Visible : Visibility.Collapsed;
        ViewTimeline.Visibility = ReferenceEquals(sender, SegTimeline) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FormatDuration(long sec)
    {
        if (sec >= 3600)
            return $"{sec / 3600} 小时 {(sec % 3600) / 60} 分";
        if (sec >= 60)
            return $"{sec / 60} 分 {sec % 60} 秒";
        return $"{sec} 秒";
    }

    private async void BtnEnableModule_Click(object sender, RoutedEventArgs e)
    {
        BtnEnableModule.IsEnabled = false;
        try { await _onToggleModule(ModuleId.Activity, true); }
        finally { BtnEnableModule.IsEnabled = true; }
    }
}
