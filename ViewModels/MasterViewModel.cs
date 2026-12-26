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
        SelectedSchool = AllSchools;
        SelectedDepartment = ScheduleRules.AllDepartments;
        SelectedBuilding = AllBuildings;
        SelectedFloor = AllFloors;
    }

    private const string AllSchools = "All schools";
    private const string AllBuildings = "All buildings";
    private const string AllFloors = "All floors";
    private bool _filling;

    [ObservableProperty] private IReadOnlyList<string> _schoolFilters = new[] { AllSchools };
    [ObservableProperty] private IReadOnlyList<string> _departmentFilters = new[] { ScheduleRules.AllDepartments };
    [ObservableProperty] private IReadOnlyList<string> _buildingFilters = new[] { AllBuildings };
    [ObservableProperty] private IReadOnlyList<string> _floorFilters = new[] { AllFloors };
    [ObservableProperty] private string? _selectedSchool;
    [ObservableProperty] private string? _selectedBuilding;
    [ObservableProperty] private string? _selectedFloor;
    public ObservableCollection<ScheduleTableRow> ScheduleTable { get; } = new();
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

    partial void OnSelectedSchoolChanged(string? value) { if (!_filling) { RefreshFilters(); FillSchedules(); } }
    partial void OnSelectedDepartmentChanged(string? value) { if (!_filling) FillSchedules(); }
    partial void OnSelectedBuildingChanged(string? value) { if (!_filling) { RefreshFilters(); FillSchedules(); } }
    partial void OnSelectedFloorChanged(string? value) { if (!_filling) FillSchedules(); }

    /// <summary>The department list follows the school, and the floor list follows the building.</summary>
    private void RefreshFilters()
    {
        _filling = true;
        try
        {
            SchoolFilters = new[] { AllSchools }.Concat(_all.Select(s => s.School).Where(x => x.Length > 0).Distinct().Order()).ToList();
            var inSchool = _all.Where(s => SelectedSchool is null || SelectedSchool == AllSchools || s.School == SelectedSchool);
            DepartmentFilters = new[] { ScheduleRules.AllDepartments }.Concat(inSchool.Select(s => s.Department).Where(x => x.Length > 0).Distinct().Order()).ToList();
            if (SelectedDepartment is null || !DepartmentFilters.Contains(SelectedDepartment)) SelectedDepartment = ScheduleRules.AllDepartments;
            var used = _all.Where(s => _rooms.ContainsKey(s.ClassroomId)).Select(s => _rooms[s.ClassroomId]).ToList();
            BuildingFilters = new[] { AllBuildings }.Concat(used.Select(r => r.Building).Distinct().Order()).ToList();
            if (SelectedBuilding is null || !BuildingFilters.Contains(SelectedBuilding)) SelectedBuilding = AllBuildings;
            FloorFilters = new[] { AllFloors }.Concat(used.Where(r => SelectedBuilding == AllBuildings || r.Building == SelectedBuilding)
                .Select(r => r.Floor).Distinct().Order().Select(f => $"Floor {f}")).ToList();
            if (SelectedFloor is null || !FloorFilters.Contains(SelectedFloor)) SelectedFloor = AllFloors;
        }
        finally { _filling = false; }
    }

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
        ScheduleTable.Clear();
        bool InRoom(ClassSchedule s) => _rooms.TryGetValue(s.ClassroomId, out var r)
            && (SelectedBuilding is null || SelectedBuilding == AllBuildings || r.Building == SelectedBuilding)
            && (SelectedFloor is null || SelectedFloor == AllFloors || $"Floor {r.Floor}" == SelectedFloor);
        var shown = _all.Where(s => (SelectedSchool is null || SelectedSchool == AllSchools || s.School == SelectedSchool)
            && (SelectedDepartment is null || SelectedDepartment == ScheduleRules.AllDepartments || s.Department == SelectedDepartment)
            && ((SelectedBuilding is null || SelectedBuilding == AllBuildings) && (SelectedFloor is null || SelectedFloor == AllFloors) || InRoom(s)));
        var groups = shown
            .GroupBy(s => (s.SubjectCode, s.FacultyUserId, s.FacultyName, s.Start, s.End, s.ClassroomId, s.Department, s.School))
            .Select(g => (Key: g.Key, Days: g.Select(x => x.Day).Distinct().OrderBy(DayOrder).ToList()))
            .OrderBy(g => g.Key.School, StringComparer.Ordinal).ThenBy(g => g.Key.Department, StringComparer.Ordinal)
            .ThenBy(g => DayOrder(g.Days[0])).ThenBy(g => ScheduleRules.Minutes(g.Key.Start));

        foreach (var g in groups)
        {
            _rooms.TryGetValue(g.Key.ClassroomId, out var room);
            ScheduleTable.Add(new ScheduleTableRow(string.Concat(g.Days.Select(DayCode)), ScheduleRules.Range(g.Key.Start, g.Key.End), g.Key.SubjectCode,
                room is null ? "" : $"{room.Building} {room.RoomNo} (Floor {room.Floor})", g.Key.FacultyName, g.Key.School, g.Key.Department));
        }
        ScheduleHeading = $"Class schedules ({ScheduleTable.Count})";
    }

    public async Task LoadAsync()
    {
        _all = await _schedules.GetVisibleAsync();
        _rooms = (await _schedules.GetRoomsAsync()).ToDictionary(r => r.Id);
        RefreshFilters();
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

/// <summary>One line of the IMS class schedule table.</summary>
public sealed record ScheduleTableRow(string Days, string Time, string Subject, string Room, string Instructor, string School, string Department);
