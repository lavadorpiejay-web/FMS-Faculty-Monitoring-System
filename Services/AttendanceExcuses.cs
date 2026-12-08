using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Links approved requests to attendance. A class that was recorded Absent is EXCUSED when an approved request of that person covers it:
/// Sick leave, Vacation leave or Official business on that date (for the classes named in the request, or every class when none were named),
/// or an Early dismissal on that date for a class that ends after the time they asked to leave.
/// The record itself is never changed: the excuse is worked out whenever records are read, so a request approved after the absence was logged
/// excuses it too, and a withdrawn or declined request never does. Only Absent is excused (Present and Late stay as recorded).
/// </summary>
public static class AttendanceExcuses
{
    public static async Task<List<FormRequest>> LoadApprovedAsync(JsonStorageService storage)
    {
        await storage.InitializeAsync();
        return (await storage.LoadAsync<FormRequest>(JsonStorageService.FormRequestsFile)).Where(r => r.Stage == FormStage.Approved).ToList();
    }

    /// <summary>The approved request that covers this class on this date, or null.</summary>
    public static FormRequest? Find(IEnumerable<FormRequest> approved, string facultyUserId, string scheduleId, string date, string classEnd) =>
        approved.FirstOrDefault(r => r.RequesterUserId == facultyUserId
            && string.CompareOrdinal(r.FromDate, date) <= 0 && string.CompareOrdinal(r.ToDate, date) >= 0
            && (r.ScheduleIds.Count == 0 || r.ScheduleIds.Contains(scheduleId))
            && (r.Kind != FormKind.EarlyDismissal || r.DismissTime.Length == 0
                || ScheduleRules.Minutes(classEnd) > ScheduleRules.Minutes(r.DismissTime)));

    /// <summary>The classes whose weekday falls between the two dates (inclusive), in week order (Monday first).</summary>
    public static List<ClassSchedule> ClassesBetween(IEnumerable<ClassSchedule> schedules, DateTime from, DateTime to)
    {
        var days = new HashSet<DayOfWeek>();
        for (var d = from.Date; d <= to.Date && days.Count < 7; d = d.AddDays(1)) days.Add(d.DayOfWeek);
        return schedules.Where(s => days.Contains(s.Day)).OrderBy(s => ((int)s.Day + 6) % 7).ThenBy(s => ScheduleRules.Minutes(s.Start)).ToList();
    }

    /// <summary>The excuse of an attendance record (only a record that is Absent can be excused).</summary>
    public static FormRequest? For(AttendanceLog log, IEnumerable<FormRequest> approved) =>
        log.Status == AttendanceStatus.Absent ? Find(approved, log.FacultyUserId, log.ScheduleId, log.Date, log.ScheduledEnd) : null;
}
