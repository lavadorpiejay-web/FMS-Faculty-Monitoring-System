using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>Week navigation (Monday to Sunday) shared by the Attendance tabs.</summary>
public abstract partial class WeekViewModelBase : PageViewModelBase
{
    protected DateTime WeekStart = AttendanceReportService.WeekStartOf(DateTime.Today);

    [ObservableProperty] private string _weekLabel = "";
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private bool _canGoNext;

    public abstract Task LoadAsync();

    protected void ApplyHeader(WeekReport report)
    {
        WeekLabel = report.Summary.Label;
        SummaryText = report.Summary.Text;
        CanGoNext = WeekStart < AttendanceReportService.WeekStartOf(DateTime.Today);
    }

    [RelayCommand]
    private async Task PreviousWeekAsync()
    {
        WeekStart = WeekStart.AddDays(-7);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NextWeekAsync()
    {
        if (WeekStart >= AttendanceReportService.WeekStartOf(DateTime.Today)) return;
        WeekStart = WeekStart.AddDays(7);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ThisWeekAsync()
    {
        WeekStart = AttendanceReportService.WeekStartOf(DateTime.Today);
        await LoadAsync();
    }
}
