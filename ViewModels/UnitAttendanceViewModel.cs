using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>
/// Read-only attendance records and weekly counts.
/// Chairperson: the faculty of their department. Dean: the faculty of their school. IMS Personnel: everyone.
/// Faculty remarks (with their documents) show under the record they are about.
/// </summary>
public partial class UnitAttendanceViewModel : WeekViewModelBase
{
    private readonly AttendanceReportService _reports;
    private readonly SessionService _session;

    public UnitAttendanceViewModel(AttendanceReportService reports, SessionService session)
    {
        _reports = reports;
        _session = session;
    }

    public ObservableCollection<AttendanceRow> Rows { get; } = new();
    public ObservableCollection<PersonWeekRow> People { get; } = new();

    [ObservableProperty] private string _heading = "Attendance";
    [ObservableProperty] private string _explanation = "";
    [ObservableProperty] private bool _isEmpty;

    public override async Task LoadAsync()
    {
        var role = _session.Role;
        Heading = role switch
        {
            UserRole.Chairperson => "Department attendance",
            UserRole.Dean => "School attendance",
            _ => "Attendance records"
        };
        Explanation = role switch
        {
            UserRole.Chairperson => "Attendance of the Faculty in your department, week by week. A Faculty member's remark about a record shows under it, with the documents they attached.",
            UserRole.Dean => "Attendance of the Chairpersons and Faculty in your school, week by week. A remark about a record shows under it, with the documents attached.",
            _ => "Every attendance record the READS submitted, week by week. Remarks are reviewed from the Home tab."
        };

        var report = await _reports.GetUnitWeekAsync(WeekStart);
        ApplyHeader(report);
        Rows.Clear();
        foreach (var row in report.Rows) Rows.Add(row);
        People.Clear();
        foreach (var person in report.People) People.Add(person);
        IsEmpty = Rows.Count == 0;
    }
}
