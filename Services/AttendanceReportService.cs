using System.Globalization;
using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>One week of attendance records for the signed-in person's scope, with the summary and the per-person counts.</summary>
public sealed record WeekReport(DateTime Start, WeekSummary Summary, List<AttendanceRow> Rows, List<PersonWeekRow> People);

/// <summary>
/// Attendance records and weekly summaries.
///   Faculty (and anyone who teaches, for their own records): own records, with a weekly summary and a bell notice every week.
///   Chairperson: the records of their department. Dean: the records of their school. IMS Personnel: every record.
/// A week runs Monday to Sunday. Records still waiting for their end check are counted separately because their status can still change.
/// </summary>
public sealed class AttendanceReportService
{
    private const int MaxRows = 300;

    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly NotificationService _notifications;
    private readonly RemarkService _remarks;

    public AttendanceReportService(JsonStorageService storage, SessionService session, NotificationService notifications, RemarkService remarks)
    {
        _storage = storage; _session = session; _notifications = notifications; _remarks = remarks;
    }

    public static DateTime WeekStartOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static string WeekLabel(DateTime start) =>
        $"{start.ToString("MMM d", CultureInfo.InvariantCulture)} - {start.AddDays(6).ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";

    private static Microsoft.Maui.Graphics.Color ColorOf(AttendanceStatus s) => s switch
    {
        AttendanceStatus.Present => Microsoft.Maui.Graphics.Colors.ForestGreen,
        AttendanceStatus.Late => Microsoft.Maui.Graphics.Colors.DarkOrange,
        _ => Microsoft.Maui.Graphics.Colors.Firebrick
    };

    private static WeekSummary Summarize(DateTime start, IEnumerable<AttendanceLog> logs)
    {
        var list = logs.ToList();
        return new WeekSummary(WeekLabel(start),
            list.Count(l => l.Status == AttendanceStatus.Present), list.Count(l => l.Status == AttendanceStatus.Late),
            list.Count(l => l.Status == AttendanceStatus.Absent), list.Count(l => !l.IsComplete));
    }

    private async Task<List<AttendanceLog>> WeekLogsAsync(DateTime start, Func<AttendanceLog, bool> inScope)
    {
        await _storage.InitializeAsync();
        var from = ScheduleRules.DateText(start);
        var to = ScheduleRules.DateText(start.AddDays(6));
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.Where(l => string.CompareOrdinal(l.Date, from) >= 0 && string.CompareOrdinal(l.Date, to) <= 0 && inScope(l))
            .OrderByDescending(l => l.Date).ThenBy(l => l.ScheduledStart).ToList();
    }

    // ------------------------------------------------------------------ the teaching person's own records

    public async Task<WeekReport> GetMyWeekAsync(DateTime weekStart)
    {
        var me = _session.CurrentUser;
        if (me is null) return new WeekReport(weekStart, Summarize(weekStart, Array.Empty<AttendanceLog>()), new(), new());
        var logs = await WeekLogsAsync(weekStart, l => l.FacultyUserId == me.Id);
        var remarks = await _remarks.GetForLogsAsync(logs.Select(l => l.Id));
        var rows = logs.Take(MaxRows).Select(l =>
        {
            remarks.TryGetValue(l.Id, out var remark);
            var canRemark = remark is null || remark.Status == RemarkStatus.Reviewed;
            return RowOf(l, false, remark, canRemark);
        }).ToList();
        return new WeekReport(weekStart, Summarize(weekStart, logs), rows, new());
    }

    // ------------------------------------------------------------------ Chairperson, Dean and IMS Personnel

    public async Task<WeekReport> GetUnitWeekAsync(DateTime weekStart)
    {
        var me = _session.CurrentUser;
        Func<AttendanceLog, bool> scope = me?.Role switch
        {
            UserRole.Chairperson => l => l.School == me.School && l.Department == me.Department,
            UserRole.Dean => l => l.School == me.School,
            UserRole.ImsPersonnel => _ => true,
            _ => _ => false
        };
        var logs = await WeekLogsAsync(weekStart, scope);
        var remarks = await _remarks.GetForLogsAsync(logs.Select(l => l.Id));
        var rows = logs.Take(MaxRows).Select(l => { remarks.TryGetValue(l.Id, out var remark); return RowOf(l, true, remark, false); }).ToList();

        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var people = logs.GroupBy(l => l.FacultyUserId).Select(g =>
        {
            var u = users.FirstOrDefault(x => x.Id == g.Key);
            var s = Summarize(weekStart, g);
            return new PersonWeekRow(g.First().FacultyName, u is null ? "" : RolePolicy.Describe(u.Role).DisplayName,
                $"{s.Present} present, {s.Late} late, {s.Absent} absent");
        }).OrderBy(p => p.Name).ToList();
        return new WeekReport(weekStart, Summarize(weekStart, logs), rows, people);
    }

    private static AttendanceRow RowOf(AttendanceLog l, bool showPerson, AttendanceRemark? remark, bool canRemark)
    {
        var subject = $"{l.SubjectCode} {l.SubjectTitle}";
        var detail = $"{RemarkService.DateText(l.Date)}, {ScheduleRules.Range(l.ScheduledStart, l.ScheduledEnd)}, {l.RoomLabel}"
                     + (l.Observation.Length > 0 ? $"\nObserved: {l.Observation}" : "");
        return new AttendanceRow(l.Id, showPerson ? $"{l.FacultyName}: {subject}" : subject, detail,
            l.Status + (l.IsComplete ? "" : " (end check pending)"), ColorOf(l.Status),
            remark is null ? "" : RemarkService.RemarkText(remark),
            remark is null ? new List<AttachmentLink>() : AttachmentService.Links(remark.Attachments), canRemark);
    }

    // ------------------------------------------------------------------ weekly summary notice

    /// <summary>
    /// Once per finished week, sends the signed-in teaching person a bell notice with last week's counts (only when they had records).
    /// Safe to call at every sign-in: the same week is never announced twice.
    /// </summary>
    public async Task EnsureWeeklyNoticeAsync()
    {
        var me = _session.CurrentUser;
        if (me is null || me.Role is not (UserRole.Faculty or UserRole.Chairperson or UserRole.Dean)) return;

        var lastWeek = WeekStartOf(DateTime.Today).AddDays(-7);
        var key = $"weekly-{me.Id}-{lastWeek:yyyyMMdd}";
        if ((await _notifications.GetMineAsync(300)).Any(n => n.RequestId == key)) return;

        var logs = await WeekLogsAsync(lastWeek, l => l.FacultyUserId == me.Id);
        if (logs.Count == 0) return;
        var s = Summarize(lastWeek, logs);
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientUserId = me.Id, Category = NotificationService.ForRequester, RequestId = key,
            Title = $"Your attendance last week ({s.Label})",
            Message = s.Text + "\nOpen the Attendance tab to see each record, or to send a remark about one that is wrong."
        });
    }
}
