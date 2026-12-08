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
    private readonly ClockService _clock;

    public AttendanceReportService(JsonStorageService storage, SessionService session, NotificationService notifications, RemarkService remarks, ClockService clock)
    {
        _storage = storage; _session = session; _notifications = notifications; _remarks = remarks; _clock = clock;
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

    /// <summary>Counts of the logs. Logs in <paramref name="excused"/> (Absent, but covered by an approved request) are counted as Excused, not Absent.</summary>
    private static WeekSummary Summarize(DateTime start, IEnumerable<AttendanceLog> logs, IReadOnlyDictionary<string, FormRequest>? excused = null)
    {
        var list = logs.ToList();
        bool IsExcused(AttendanceLog l) => excused is not null && excused.ContainsKey(l.Id);
        return new WeekSummary(WeekLabel(start),
            list.Count(l => l.Status == AttendanceStatus.Present), list.Count(l => l.Status == AttendanceStatus.Late),
            list.Count(l => l.Status == AttendanceStatus.Absent && !IsExcused(l)), list.Count(IsExcused), list.Count(l => !l.IsComplete));
    }

    /// <summary>Which of these logs are excused (log id -> the approved request that covers it).</summary>
    private async Task<Dictionary<string, FormRequest>> ExcusesAsync(IEnumerable<AttendanceLog> logs)
    {
        var approved = await AttendanceExcuses.LoadApprovedAsync(_storage);
        var result = new Dictionary<string, FormRequest>();
        if (approved.Count == 0) return result;
        foreach (var l in logs)
            if (AttendanceExcuses.For(l, approved) is { } request) result[l.Id] = request;
        return result;
    }

    private async Task<List<AttendanceLog>> WeekLogsAsync(DateTime start, Func<AttendanceLog, bool> inScope)
    {
        await _storage.InitializeAsync();
        var from = ScheduleRules.DateText(start);
        var to = ScheduleRules.DateText(start.AddDays(6));
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var real = logs.Where(l => string.CompareOrdinal(l.Date, from) >= 0 && string.CompareOrdinal(l.Date, to) <= 0).ToList();
        var result = real.Where(inScope).ToList();
        result.AddRange(await LeaveLogsAsync(start, real, inScope));
        return result.OrderByDescending(l => l.Date).ThenBy(l => l.ScheduledStart).ToList();
    }

    /// <summary>
    /// Classes covered by an approved request that have no real check: listed as Absent so everyone sees the person was not in the room, and
    /// excused with the reason (vacation leave, sick leave...). Only classes that already started (by the app's clock) are listed. A real check,
    /// when a READS logs one, replaces the entry. These entries are worked out here and are never saved.
    /// </summary>
    private async Task<List<AttendanceLog>> LeaveLogsAsync(DateTime start, List<AttendanceLog> real, Func<AttendanceLog, bool> inScope)
    {
        var result = new List<AttendanceLog>();
        var approved = await AttendanceExcuses.LoadApprovedAsync(_storage);
        if (approved.Count == 0) return result;

        var people = approved.Select(r => r.RequesterUserId).ToHashSet();
        var schedules = (await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile)).Where(s => people.Contains(s.FacultyUserId)).ToList();
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var now = _clock.Now;

        for (var i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            if (day.Date > now.Date) break;
            var dateText = ScheduleRules.DateText(day);
            foreach (var s in schedules.Where(x => x.Day == day.DayOfWeek))
            {
                if (day.Date == now.Date && ScheduleRules.Minutes(s.Start) > now.Hour * 60 + now.Minute) continue;   // has not started yet
                if (real.Any(l => l.ScheduleId == s.Id && l.Date == dateText)) continue;                              // a real check wins
                if (AttendanceExcuses.Find(approved, s.FacultyUserId, s.Id, dateText, s.End) is not { } request) continue;
                var log = new AttendanceLog
                {
                    Id = LeaveLogPrefix + $"{request.Id}-{s.Id}-{dateText}", ScheduleId = s.Id, FacultyUserId = s.FacultyUserId,
                    FacultyName = s.FacultyName, SubjectCode = s.SubjectCode, SubjectTitle = s.SubjectTitle, ClassroomId = s.ClassroomId,
                    RoomLabel = ScheduleRules.RoomLabel(rooms.FirstOrDefault(r => r.Id == s.ClassroomId)),
                    School = s.School, Department = s.Department, Date = dateText, ScheduledStart = s.Start, ScheduledEnd = s.End,
                    Status = AttendanceStatus.Absent, EndCheckUtc = DateTime.UtcNow
                };
                if (inScope(log)) result.Add(log);
            }
        }
        return result;
    }

    private const string LeaveLogPrefix = "leave-";

    // ------------------------------------------------------------------ the teaching person's own records

    public async Task<WeekReport> GetMyWeekAsync(DateTime weekStart)
    {
        var me = _session.CurrentUser;
        if (me is null) return new WeekReport(weekStart, Summarize(weekStart, Array.Empty<AttendanceLog>()), new(), new());
        var logs = await WeekLogsAsync(weekStart, l => l.FacultyUserId == me.Id);
        var remarks = await _remarks.GetForLogsAsync(logs.Select(l => l.Id));
        var excused = await ExcusesAsync(logs);
        var rows = logs.Take(MaxRows).Select(l =>
        {
            remarks.TryGetValue(l.Id, out var remark);
            excused.TryGetValue(l.Id, out var excuse);
            var canRemark = !l.Id.StartsWith(LeaveLogPrefix, StringComparison.Ordinal) && (remark is null || remark.Status == RemarkStatus.Reviewed);
            return RowOf(l, false, remark, canRemark, excuse);
        }).ToList();
        rows.InsertRange(0, await LeaveRowsAsync(weekStart, r => r.RequesterUserId == me.Id, false));
        return new WeekReport(weekStart, Summarize(weekStart, logs, excused), rows, new());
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
        var excused = await ExcusesAsync(logs);
        var rows = logs.Take(MaxRows).Select(l =>
        {
            remarks.TryGetValue(l.Id, out var remark);
            excused.TryGetValue(l.Id, out var excuse);
            return RowOf(l, true, remark, false, excuse);
        }).ToList();

        Func<FormRequest, bool> requestScope = me?.Role switch
        {
            UserRole.Chairperson => r => r.School == me.School && r.Department == me.Department,
            UserRole.Dean => r => r.School == me.School,
            UserRole.ImsPersonnel => _ => true,
            _ => _ => false
        };
        rows.InsertRange(0, await LeaveRowsAsync(weekStart, requestScope, true));

        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var people = logs.GroupBy(l => l.FacultyUserId).Select(g =>
        {
            var u = users.FirstOrDefault(x => x.Id == g.Key);
            var s = Summarize(weekStart, g, excused);
            return new PersonWeekRow(g.First().FacultyName, u is null ? "" : RolePolicy.Describe(u.Role).DisplayName, s.CountsText);
        }).OrderBy(p => p.Name).ToList();
        return new WeekReport(weekStart, Summarize(weekStart, logs, excused), rows, people);
    }

    /// <summary>The APPROVED requests (leave, official business, early dismissal) that touch this week, as rows of their own.</summary>
    private async Task<List<AttendanceRow>> LeaveRowsAsync(DateTime weekStart, Func<FormRequest, bool> inScope, bool showPerson)
    {
        var from = ScheduleRules.DateText(weekStart);
        var to = ScheduleRules.DateText(weekStart.AddDays(6));
        return (await AttendanceExcuses.LoadApprovedAsync(_storage))
            .Where(r => inScope(r) && string.CompareOrdinal(r.FromDate, to) <= 0 && string.CompareOrdinal(r.ToDate, from) >= 0)
            .OrderBy(r => r.FromDate)
            .Select(r => new AttendanceRow("", (showPerson ? $"{r.RequesterName}: " : "") + $"Approved {FormRequestService.KindText(r.Kind).ToLowerInvariant()}",
                $"{FormRequestService.DatesText(r)}\nClasses: {r.ScheduleText}\nReason: {r.Reason}\nApproved by {r.DecidedByName} ({r.DecidedByRole})"
                    + (r.Remarks.Length > 0 ? $"\nRemarks: {r.Remarks}" : "")
                    + "\nA class of these dates that was recorded Absent counts as excused.",
                "Approved request", Microsoft.Maui.Graphics.Colors.SteelBlue, "", AttachmentService.Links(r.Attachments), false))
            .ToList();
    }

    private static AttendanceRow RowOf(AttendanceLog l, bool showPerson, AttendanceRemark? remark, bool canRemark, FormRequest? excuse)
    {
        var subject = $"{l.SubjectCode} {l.SubjectTitle}";
        var detail = $"{RemarkService.DateText(l.Date)}, {ScheduleRules.Range(l.ScheduledStart, l.ScheduledEnd)}, {l.RoomLabel}"
                     + (l.Observation.Length > 0 ? $"\nObserved: {l.Observation}" : "")
                     + (l.CorrectedFrom is not null
                         ? $"\nCorrected by {l.CorrectedByName} (IMS Personnel): was recorded as {l.CorrectedFrom}." + (l.CorrectionNote.Length > 0 ? $" {l.CorrectionNote}" : "")
                         : "")
                     + (excuse is not null ? $"\nExcused: approved {FormRequestService.KindText(excuse.Kind).ToLowerInvariant()} ({FormRequestService.DatesText(excuse)})." : "");
        var statusText = excuse is not null ? $"Absent, excused ({FormRequestService.KindText(excuse.Kind)})" : l.Status.ToString();
        return new AttendanceRow(l.Id, showPerson ? $"{l.FacultyName}: {subject}" : subject, detail,
            statusText + (l.IsComplete ? "" : " (end check pending)"), excuse is not null ? Microsoft.Maui.Graphics.Colors.SteelBlue : ColorOf(l.Status),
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
        var s = Summarize(lastWeek, logs, await ExcusesAsync(logs));
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientUserId = me.Id, Category = NotificationService.ForRequester, RequestId = key,
            Title = $"Your attendance last week ({s.Label})",
            Message = s.Text + "\nOpen the Attendance tab to see each record, or to send a remark about one that is wrong."
        });
    }
}
