using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>IMS Personnel: the master schedule with READS duty and monitoring assignments, plus attendance, irregularities and the audit trail.</summary>
public partial class MasterViewModel : PageViewModelBase
{
    private readonly ScheduleService _schedules;
    private readonly DutyService _duties;
    private readonly AttendanceService _attendance;
    private readonly AuditService _audit;
    private List<ClassSchedule> _all = new();
    private Dictionary<string, Classroom> _rooms = new();

    public MasterViewModel(ScheduleService schedules, DutyService duties, AttendanceService attendance, AuditService audit)
    {
        _schedules = schedules;
        _duties = duties;
        _attendance = attendance;
        _audit = audit;
        var filters = new List<string> { ScheduleRules.AllDepartments };
        filters.AddRange(AcademicCatalog.AllDepartments);
        DepartmentFilters = filters;
        SelectedDepartment = ScheduleRules.AllDepartments;
    }

    public IReadOnlyList<string> DepartmentFilters { get; }
    public ObservableCollection<ListRow> ScheduleRows { get; } = new();
    public ObservableCollection<ListRow> DutyRows { get; } = new();
    public ObservableCollection<ListRow> LogRows { get; } = new();
    public ObservableCollection<ListRow> IrregularityRows { get; } = new();
    public ObservableCollection<ListRow> AuditRows { get; } = new();

    [ObservableProperty] private string? _selectedDepartment;
    [ObservableProperty] private string _scheduleHeading = "Class schedules";
    [ObservableProperty] private string _dutyHeading = "READS duty and monitoring assignments";
    [ObservableProperty] private string _irregularityHeading = "Irregularity reports";
    [ObservableProperty] private string _logHeading = "Recent attendance entries";
    [ObservableProperty] private string _auditHeading = "Change history";

    // Every section is a drop-down that starts closed, so the page stays short.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScheduleArrow))] private bool _scheduleOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DutyArrow))] private bool _dutyOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IrregularityArrow))] private bool _irregularityOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LogArrow))] private bool _logOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AuditArrow))] private bool _auditOpen;

    public string ScheduleArrow => ScheduleOpen ? "▼" : "▶";
    public string DutyArrow => DutyOpen ? "▼" : "▶";
    public string IrregularityArrow => IrregularityOpen ? "▼" : "▶";
    public string LogArrow => LogOpen ? "▼" : "▶";
    public string AuditArrow => AuditOpen ? "▼" : "▶";

    [RelayCommand] private void ToggleSchedule() => ScheduleOpen = !ScheduleOpen;
    [RelayCommand] private void ToggleDuty() => DutyOpen = !DutyOpen;
    [RelayCommand] private void ToggleIrregularity() => IrregularityOpen = !IrregularityOpen;
    [RelayCommand] private void ToggleLog() => LogOpen = !LogOpen;
    [RelayCommand] private void ToggleAudit() => AuditOpen = !AuditOpen;

    partial void OnSelectedDepartmentChanged(string? value) => FillSchedules();

    private static int DayOrder(DayOfWeek d) => d == DayOfWeek.Sunday ? 7 : (int)d;

    /// <summary>M, T, W, Th, F, Sat, Sun: a class that meets on several days is written once, for example MWF or TTh.</summary>
    private static string DayCode(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "M",
        DayOfWeek.Tuesday => "T",
        DayOfWeek.Wednesday => "W",
        DayOfWeek.Thursday => "Th",
        DayOfWeek.Friday => "F",
        DayOfWeek.Saturday => "Sat",
        _ => "Sun"
    };

    /// <summary>
    /// One row per class, not per day: the same subject, faculty, time and room on several days (for example Monday, Wednesday and Friday)
    /// becomes "MWF 8:00 AM - 9:00 AM | CPE 1A2". Rows are ordered by their first day, then the time.
    /// </summary>
    private void FillSchedules()
    {
        ScheduleRows.Clear();
        var shown = _all.Where(s => SelectedDepartment is null || SelectedDepartment == ScheduleRules.AllDepartments || s.Department == SelectedDepartment);
        var groups = shown
            .GroupBy(s => (s.SubjectCode, s.FacultyUserId, s.FacultyName, s.Start, s.End, s.ClassroomId, s.Department))
            .Select(g => (Key: g.Key, Days: g.Select(x => x.Day).Distinct().OrderBy(DayOrder).ToList(), First: g.First()))
            .OrderBy(g => DayOrder(g.Days[0])).ThenBy(g => ScheduleRules.Minutes(g.Key.Start))
            .ThenBy(g => g.Key.SubjectCode, StringComparer.Ordinal);

        foreach (var g in groups)
        {
            _rooms.TryGetValue(g.Key.ClassroomId, out var room);
            var days = string.Concat(g.Days.Select(DayCode));
            ScheduleRows.Add(new ListRow(g.First.Id, $"{days} {ScheduleRules.Range(g.Key.Start, g.Key.End)} | {g.Key.SubjectCode}",
                $"{g.Key.FacultyName} | {ScheduleRules.RoomLabel(room)}", g.Key.Department));
        }
        ScheduleHeading = $"Class schedules ({ScheduleRows.Count})";
    }

    public async Task LoadAsync()
    {
        _all = await _schedules.GetVisibleAsync();
        _rooms = (await _schedules.GetRoomsAsync()).ToDictionary(r => r.Id);
        FillSchedules();

        DutyRows.Clear();
        foreach (var d in await _duties.GetOverviewAsync()) DutyRows.Add(new ListRow(d.Name, d.Name, $"{d.Assignment}\n{d.VacantSummary}"));

        LogRows.Clear();
        foreach (var l in await _attendance.GetRecentLogsForImsAsync(15))
            LogRows.Add(new ListRow(l.Id, $"{l.SubjectCode} - {l.Status} ({l.FacultyName})",
                $"{l.Date} {ScheduleRules.Range(l.ScheduledStart, l.ScheduledEnd)} | {l.RoomLabel} | checked by {(l.EndCheckerName.Length > 0 ? $"{l.CheckerName} (first) and {l.EndCheckerName} (end)" : l.CheckerName)} at {l.TimestampUtc.ToLocalTime():h:mm tt}"));

        IrregularityRows.Clear();
        foreach (var r in await _attendance.GetIrregularitiesForImsAsync(15))
        {
            var kind = r.Kind switch
            {
                IrregularityKind.FacultyNotInRoom => "Faculty not in assigned room",
                IrregularityKind.UnapprovedRoom => "Class held in an unapproved room",
                IrregularityKind.DifferentInstructor => "Someone else is teaching the class",
                IrregularityKind.MissedCheck => "Assigned check was not done",
                _ => "Entry outside assignment"
            };
            var room = r.ObservedRoom.Length > 0 ? $" | seen in {r.ObservedRoom}" : "";
            if (r.Kind == IrregularityKind.DifferentInstructor)
                room += r.ObservedPerson.Length > 0 ? $" | seen teaching: {r.ObservedPerson}" : " | the person was not identified";
            var notes = r.Notes.Length > 0 ? $"\n{r.Notes}" : "";
            IrregularityRows.Add(new ListRow(r.Id, $"{(r.Flagged ? "FLAGGED: " : "")}{kind}",
                $"{r.FacultyName} | {r.ScheduleLabel} | expected {r.ExpectedRoom}{room}\nReported by {r.CheckerName} on {r.Date}{notes}"));
        }

        AuditRows.Clear();
        foreach (var a in await _audit.RecentAsync(25))
            AuditRows.Add(new ListRow(a.Id, a.Action, $"{a.Details}\n{a.ActorName} | {a.TimestampUtc.ToLocalTime():MMM d, h:mm tt}"));

        DutyHeading = $"READS duty and monitoring assignments ({DutyRows.Count})";
        LogHeading = $"Recent attendance entries ({LogRows.Count})";
        IrregularityHeading = $"Irregularity reports ({IrregularityRows.Count})";
        AuditHeading = $"Change history ({AuditRows.Count})";
    }
}
