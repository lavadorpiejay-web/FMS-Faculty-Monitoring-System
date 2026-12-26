using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Finds classes IMS assigned to a READS whose check was never done once its window closed, files a flagged
/// "missed check" report and alerts IMS Personnel and that READS. Each missed check is reported only once.
/// </summary>
public sealed class MissedCheckService
{
    private const string SweepKey = "missed_check_sweep_from";
    private readonly JsonStorageService _storage;
    private readonly ClockService _clock;
    private readonly NotificationService _notifications;

    public MissedCheckService(JsonStorageService storage, ClockService clock, NotificationService notifications)
    {
        _storage = storage;
        _clock = clock;
        _notifications = notifications;
    }

    public async Task SweepAsync()
    {
        try
        {
            await _storage.InitializeAsync();
            var now = DateTime.Now;   // always the real time: a test clock must not create or skip missed-check reports
            var today = now.Date;
            var from = DateTime.TryParse(Preferences.Default.Get(SweepKey, ""), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var saved) ? saved.Date : today;
            if (from < today.AddDays(-7)) from = today.AddDays(-7);

            var assignments = await _storage.LoadAsync<CheckAssignment>(JsonStorageService.CheckAssignmentsFile);
            if (assignments.Count > 0)
            {
                var schedules = (await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile)).ToDictionary(s => s.Id);
                var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
                var reports = await _storage.LoadAsync<IrregularityReport>(JsonStorageService.IrregularitiesFile);
                var users = (await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile)).ToDictionary(u => u.Id);
                var rooms = (await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile)).ToDictionary(r => r.Id);
                var approved = await AttendanceExcuses.LoadApprovedAsync(_storage);
                var changed = false;

                for (var day = from; day <= today; day = day.AddDays(1))
                {
                    var dateText = ScheduleRules.DateText(day);
                    var nowM = day == today ? ScheduleRules.Minutes(ScheduleRules.HHmm(now)) : int.MaxValue;
                    foreach (var a in assignments)
                    {
                        if (!schedules.TryGetValue(a.ScheduleId, out var s) || s.Day != day.DayOfWeek) continue;
                        if (AttendanceExcuses.Find(approved, s.FacultyUserId, s.Id, dateText, s.End) is not null) continue;
                        var log = logs.FirstOrDefault(l => l.ScheduleId == s.Id && l.Date == dateText);
                        var endM = ScheduleRules.Minutes(s.End);
                        var firstClosed = endM - AttendanceService.EndWindowMinutes;

                        string? part = null;
                        if (log is null && a.DoesStart && nowM >= firstClosed) part = "First check";
                        else if (a.DoesEnd && !a.DoesStart && log is null && nowM >= endM) part = "End check";
                        else if (a.DoesEnd && log is { IsComplete: false } && nowM >= endM) part = "End check";
                        if (part is null) continue;

                        var id = $"MISS-{s.Id}-{dateText}-{part.Split(' ')[0]}";
                        if (reports.Any(r => r.Id == id)) continue;
                        users.TryGetValue(a.ReadsUserId, out var reads);
                        var room = rooms.TryGetValue(s.ClassroomId, out var rm) ? ScheduleRules.RoomLabel(rm) : "";
                        reports.Add(new IrregularityReport
                        {
                            Id = id, Kind = IrregularityKind.MissedCheck, ScheduleId = s.Id, FacultyName = s.FacultyName,
                            ScheduleLabel = ScheduleRules.ScheduleLabel(s), ExpectedRoom = room, Date = dateText,
                            Notes = $"{part} was not done by the assigned READS.", Flagged = true, FlagReason = "Assigned check was not done",
                            CheckerUserId = a.ReadsUserId, CheckerName = reads?.FullName ?? "", TimestampUtc = DateTime.UtcNow
                        });
                        changed = true;
                        var text = $"{part} of {ScheduleRules.ScheduleLabel(s)} ({s.FacultyName}) on {dateText} was not done" + (reads is null ? "." : $" by {reads.FullName}.");
                        var n = new AppNotification { Category = NotificationService.ForIms, Title = "Missed attendance check", Message = text };
                        await _notifications.NotifyAsync(n with { RecipientRole = UserRole.ImsPersonnel });
                        await _notifications.NotifyAsync(n with { RecipientUserId = a.ReadsUserId, Category = NotificationService.ForChecker,
                            Message = $"You did not do the {part.ToLowerInvariant()} of {ScheduleRules.ScheduleLabel(s)} on {dateText}. IMS Personnel was told." });
                    }
                }
                if (changed) await _storage.SaveAsync(JsonStorageService.IrregularitiesFile, reports);
            }
            Preferences.Default.Set(SweepKey, ScheduleRules.DateText(today));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Missed-check sweep: {ex.Message}"); }
    }
}
