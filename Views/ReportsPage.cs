using FacultyMonitoring.Models;
using FacultyMonitoring.Services;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace FacultyMonitoring.Views;

/// <summary>Filterable attendance report with trends. IMS: all records. Dean: school. Chairperson: department. READS: own checks.</summary>
public sealed class ReportsPage : ContentPage
{
    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly DatePicker _from = new() { Date = DateTime.Today.AddDays(-30) };
    private readonly DatePicker _to = new() { Date = DateTime.Today };
    private readonly Picker _faculty = new(), _department = new(), _room = new(), _subject = new(), _status = new(), _checker = new();
    private readonly Label _output = new();
    private List<AttendanceLog> _all = new();
    private List<FormRequest> _approved = new();
    private List<IrregularityReport> _irregular = new();
    private readonly MissedCheckService _missed;

    public ReportsPage(JsonStorageService storage, SessionService session, MissedCheckService missed)
    {
        _missed = missed;
        _storage = storage;
        _session = session;
        Title = "Reports";
        var stack = new VerticalStackLayout { Padding = 16, Spacing = 8 };
        stack.Add(new Label { Text = "From", TextColor = Color.FromArgb("#0B4D2C") });
        stack.Add(_from);
        stack.Add(new Label { Text = "To", TextColor = Color.FromArgb("#0B4D2C") });
        stack.Add(_to);
        var ink = Color.FromArgb("#16221B");
        _from.TextColor = ink;
        _to.TextColor = ink;
        _output.TextColor = ink;
        foreach (var (p, name) in new[] { (_faculty, "Faculty"), (_department, "Department"), (_room, "Classroom"),
                     (_subject, "Subject"), (_status, "Status"), (_checker, "Checked by (assignment)") })
        {
            p.Title = name;
            p.TextColor = ink;
            p.TitleColor = Color.FromArgb("#8FA096");
            stack.Add(new Label { Text = name, TextColor = Color.FromArgb("#0B4D2C") });
            stack.Add(p);
        }
        var show = new Button { Text = "Show report" };
        show.Clicked += (_, _) => _output.Text = Build();
        var share = new Button { Text = "Share report" };
        share.Clicked += async (_, _) => await Share.Default.RequestAsync(new ShareTextRequest(Build(), "Attendance report"));
        stack.Add(show);
        stack.Add(share);
        stack.Add(_output);
        Content = new ScrollView { Content = stack };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var me = _session.CurrentUser;
        if (me is null) return;
        await _storage.InitializeAsync();
        await _missed.SweepAsync();
        var schedules = (await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile)).ToDictionary(s => s.Id);
        _irregular = (await _storage.LoadAsync<IrregularityReport>(JsonStorageService.IrregularitiesFile)).Where(r => me.Role switch
        {
            UserRole.ImsPersonnel => true,
            UserRole.Dean => schedules.TryGetValue(r.ScheduleId, out var s1) && s1.School == me.School,
            UserRole.Chairperson => schedules.TryGetValue(r.ScheduleId, out var s2) && s2.School == me.School && s2.Department == me.Department,
            UserRole.ReadsScholar => r.CheckerUserId == me.Id,
            _ => false
        }).ToList();
        _all = (await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile)).Where(l => me.Role switch
        {
            UserRole.ImsPersonnel => true,
            UserRole.Dean => l.School == me.School,
            UserRole.Chairperson => l.School == me.School && l.Department == me.Department,
            UserRole.ReadsScholar => l.CheckerUserId == me.Id || l.EndCheckerUserId == me.Id,
            _ => false
        }).ToList();
        _approved = await AttendanceExcuses.LoadApprovedAsync(_storage);
        Fill(_faculty, _all.Select(l => l.FacultyName));
        Fill(_department, _all.Select(l => l.Department));
        Fill(_room, _all.Select(l => l.RoomLabel));
        Fill(_subject, _all.Select(l => l.SubjectCode));
        Fill(_status, Enum.GetNames<AttendanceStatus>());
        Fill(_checker, _all.Select(l => l.CheckerName));
        _output.Text = Build();
    }

    private static void Fill(Picker p, IEnumerable<string> values)
    {
        p.ItemsSource = new[] { "All" }.Concat(values.Where(v => v.Length > 0).Distinct().Order()).ToList();
        p.SelectedIndex = 0;
    }

    private static bool Match(Picker p, string value) => p.SelectedIndex <= 0 || (string)p.SelectedItem == value;

    private bool Excused(AttendanceLog l) => l.Status == AttendanceStatus.Absent
        && AttendanceExcuses.Find(_approved, l.FacultyUserId, l.ScheduleId, l.Date, l.ScheduledEnd) is not null;

    private string Counts(IEnumerable<AttendanceLog> logs)
    {
        var list = logs.ToList();
        int N(AttendanceStatus s) => list.Count(l => l.Status == s && !Excused(l));
        return $"Present {N(AttendanceStatus.Present)}, Late {N(AttendanceStatus.Late)}, Absent {N(AttendanceStatus.Absent)}, Excused {list.Count(Excused)}";
    }

    private static string KindText(IrregularityKind k) => k switch
    {
        IrregularityKind.FacultyNotInRoom => "Faculty not in room",
        IrregularityKind.UnapprovedRoom => "Unapproved room",
        IrregularityKind.DifferentInstructor => "Different instructor",
        IrregularityKind.MissedCheck => "Assigned check not done",
        _ => "Outside assignment"
    };

    private string Build()
    {
        var from = ScheduleRules.DateText((DateTime)_from.Date);
        var to = ScheduleRules.DateText((DateTime)_to.Date);
        var rows = _all.Where(l => string.CompareOrdinal(l.Date, from) >= 0 && string.CompareOrdinal(l.Date, to) <= 0
            && Match(_faculty, l.FacultyName) && Match(_department, l.Department) && Match(_room, l.RoomLabel)
            && Match(_subject, l.SubjectCode) && Match(_status, l.Status.ToString()) && Match(_checker, l.CheckerName))
            .OrderByDescending(l => l.Date).ThenBy(l => l.ScheduledStart).ToList();
        var irr = _irregular.Where(r => string.CompareOrdinal(r.Date, from) >= 0 && string.CompareOrdinal(r.Date, to) <= 0
            && Match(_faculty, r.FacultyName) && Match(_checker, r.CheckerName)).OrderByDescending(r => r.Date).ToList();
        var irrText = "\n\nIRREGULARITIES AND MISSED CHECKS (" + irr.Count + ")\n" + (irr.Count == 0 ? "None" : string.Join("\n",
            irr.GroupBy(r => r.Kind).Select(g => $"{KindText(g.Key)}: {g.Count()}")) + "\n" + string.Join("\n", irr.Take(100).Select(r =>
            $"{r.Date} {r.FacultyName}, {r.ScheduleLabel}: {KindText(r.Kind)}" + (r.CheckerName.Length > 0 ? $" (READS {r.CheckerName})" : ""))));
        if (rows.Count == 0) return "No attendance records match these filters." + irrText;

        var weeks = rows.GroupBy(l => AttendanceReportService.WeekStartOf(DateTime.Parse(l.Date, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(g => g.Key).Select(g => $"{AttendanceReportService.WeekLabel(g.Key)}: {Counts(g)}");
        var frequent = rows.Where(l => l.Status != AttendanceStatus.Present && !Excused(l)).GroupBy(l => l.FacultyName)
            .Where(g => g.Count() >= 3).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}: {Counts(g)}").ToList();

        return $"ATTENDANCE REPORT {from} to {to}\n{rows.Count} records\n{Counts(rows)}"
            + $"\n\nWEEKLY TREND\n{string.Join("\n", weeks)}"
            + $"\n\nFREQUENT LATE OR ABSENT (3 or more)\n{(frequent.Count > 0 ? string.Join("\n", frequent) : "None")}"
            + irrText + "\n\nRECORDS\n" + string.Join("\n", rows.Take(200).Select(l =>
                $"{l.Date} {l.FacultyName}, {l.SubjectCode}, {l.RoomLabel}: {(Excused(l) ? "Excused" : l.Status.ToString())}"));
    }
}
