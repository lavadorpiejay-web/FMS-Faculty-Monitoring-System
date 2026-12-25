using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

public sealed record DutyView(string Id, string Title, string Detail, string State);

/// <summary>One of the signed-in person's own classes today, with what the READS recorded (Status is null until a first check exists).</summary>
public sealed record MyClassToday(string ScheduleId, string Subject, string Time, string Room, AttendanceStatus? Status, string State, string Checks);

/// <summary>
/// READS Scholars see their duty hours (their own Work Time) and the classes IMS Personnel assigned to them (classes of their school that lie
/// inside those Work Time, on the floors IMS chose).
/// Every class is checked twice: 5 minutes after it starts, and in the last 15 minutes before it ends.
///   In the room at the first check                       -> Present (the end check confirms they stayed).
///   Not in the room at the first check, in it at the end -> Late.
///   Not in the room at the end check                     -> Absent, wherever the faculty is (office included).
/// </summary>
public sealed class AttendanceService
{
    /// <summary>The first check opens this many minutes after the class starts.</summary>
    public const int CheckMinutes = 5;
    /// <summary>The end check opens this many minutes before the class ends (a window, so one Scholar can walk a whole floor of rooms that end together).</summary>
    public const int EndWindowMinutes = 15;

    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly ClockService _clock;
    private readonly AuditService _audit;

    public AttendanceService(JsonStorageService storage, SessionService session, ClockService clock, AuditService audit, NotificationService notifications)
    {
        _storage = storage;
        _session = session;
        _clock = clock;
        _audit = audit;
        _notifications = notifications;
    }

    private readonly NotificationService _notifications;

    // Tells IMS Personnel, the READS who checked, and the Faculty member.
    private async Task AlertAsync(UserAccount me, string facultyUserId, string title, string message)
    {
        var n = new AppNotification { Category = NotificationService.ForIms, Title = title, Message = message };
        await _notifications.NotifyAsync(n with { RecipientRole = UserRole.ImsPersonnel });
        await _notifications.NotifyAsync(n with { RecipientUserId = me.Id, Category = NotificationService.ForChecker });
        if (facultyUserId.Length > 0)
            await _notifications.NotifyAsync(n with { RecipientUserId = facultyUserId, Category = NotificationService.ForRequester, RequestId = "R-alert" });
    }

    private UserAccount? Reads => _session.CurrentUser is { Role: UserRole.ReadsScholar } u ? u : null;
    private static OperationResult Fail(string message) => new(false, message);
    private static string Hm(int minutes) => TimeFormat.To12h($"{minutes / 60:00}:{minutes % 60:00}");

    /// <summary>The signed-in READS Scholar, re-read from storage so an assignment made by IMS shows up without signing out.</summary>
    private async Task<UserAccount?> FreshMeAsync()
    {
        var me = Reads;
        if (me is null) return null;
        await _storage.InitializeAsync();
        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        return users.FirstOrDefault(u => u.Id == me.Id && u.Role == UserRole.ReadsScholar) ?? me;
    }

    private async Task<List<VacantSlot>> MyVacanciesAsync(UserAccount me)
    {
        var all = await _storage.LoadAsync<VacantSlot>(JsonStorageService.VacanciesFile);
        return all.Where(v => v.ReadsUserId == me.Id).ToList();
    }

    /// <summary>The classes IMS Personnel assigned to this Scholar.</summary>
    private async Task<Dictionary<string, CheckAssignment>> MyAssignedIdsAsync(UserAccount me)
    {
        var all = await _storage.LoadAsync<CheckAssignment>(JsonStorageService.CheckAssignmentsFile);
        return all.Where(a => a.ReadsUserId == me.Id).GroupBy(a => a.ScheduleId).ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>
    /// A class is in scope when IMS assigned it (or one of its two checks) to this Scholar, it belongs to the assigned school and it is today.
    /// Whether the Scholar is free at the moment of the check is tested when the check is done (they must be inside a Work Time).
    /// </summary>
    private static bool InScope(UserAccount me, IReadOnlyDictionary<string, CheckAssignment> assigned, ClassSchedule s, DateTime now) =>
        me.AssignedSchool.Length > 0 && s.School == me.AssignedSchool && s.Day == now.DayOfWeek && assigned.ContainsKey(s.Id);

    private static bool Mine(AttendanceLog l, UserAccount me) => l.CheckerUserId == me.Id || l.EndCheckerUserId == me.Id;

    /// <summary>How many classes IMS assigned to this Scholar and on which floors, for the Attendance page header.</summary>
    public async Task<(int ClassCount, string Floors)> GetMyAssignmentInfoAsync()
    {
        var me = await FreshMeAsync();
        if (me is null) return (0, "");
        var live = (await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile)).Select(x => x.Id).ToHashSet();
        var mine = (await _storage.LoadAsync<CheckAssignment>(JsonStorageService.CheckAssignmentsFile))
            .Where(a => a.ReadsUserId == me.Id && live.Contains(a.ScheduleId)).ToList();
        var floors = string.Join(", ", mine.Select(a => $"{a.Building} floor {a.Floor}").Distinct().OrderBy(f => f));
        return (mine.Count, floors);
    }

    // ------------------------------------------------------------ home

    public async Task<string> GetMonitoringSchoolAsync()
    {
        var me = await FreshMeAsync();
        return me?.AssignedSchool ?? "";
    }

    /// <summary>Today's duty hours (the Scholar's Work Time today): Current, Upcoming or Completed.</summary>
    public async Task<List<DutyView>> GetMyDutiesAsync()
    {
        var me = await FreshMeAsync();
        if (me is null) return new();
        var now = _clock.Now;
        var nowMinutes = ScheduleRules.Minutes(ScheduleRules.HHmm(now));

        var list = new List<DutyView>();
        foreach (var v in (await MyVacanciesAsync(me)).Where(v => v.Day == now.DayOfWeek).OrderBy(v => v.Start))
        {
            var state = nowMinutes >= ScheduleRules.Minutes(v.End) ? "Completed"
                      : nowMinutes >= ScheduleRules.Minutes(v.Start) ? "Current" : "Upcoming";
            list.Add(new DutyView(v.Id, TimeFormat.Range(v.Start, v.End),
                me.AssignedSchool.Length == 0 ? "No school assigned yet" : $"Monitoring: {me.AssignedSchool}", state));
        }
        return list;
    }

    /// <summary>The checks this Scholar completed today (first check, end check or both), newest first.</summary>
    public async Task<List<ListRow>> GetTodayChecksAsync()
    {
        var me = Reads;
        if (me is null) return new();
        await _storage.InitializeAsync();
        var dateText = ScheduleRules.DateText(_clock.Now);
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.Where(l => Mine(l, me) && l.Date == dateText)
            .OrderByDescending(l => l.EndCheckUtc ?? l.StartCheckUtc ?? l.TimestampUtc)
            .Select(l =>
            {
                var parts = new List<string>();
                if (l.StartCheckUtc is not null) parts.Add($"First check {l.StartCheckUtc.Value.ToLocalTime():h:mm tt}: {(l.StartInRoom == true ? "in the room" : "not in the room")}");
                if (l.EndCheckUtc is not null) parts.Add($"End check {l.EndCheckUtc.Value.ToLocalTime():h:mm tt}: {(l.EndInRoom == true ? "in the room" : "not in the room")}");
                var title = $"{l.SubjectCode} - {l.Status}{(l.IsComplete ? "" : " (end check pending)")}";
                return new ListRow(l.Id, title, $"{l.FacultyName} | {l.RoomLabel}", string.Join(" | ", parts));
            }).ToList();
    }

    // -------------------------------------------------------- monitoring

    /// <summary>Today's classes (or checks of classes) IMS assigned to the Scholar, with which check (if any) can be done now.</summary>
    public async Task<List<MonitorRow>> GetMonitorRowsAsync()
    {
        var me = await FreshMeAsync();
        if (me is null || me.AssignedSchool.Length == 0) return new();
        var now = _clock.Now;
        var dateText = ScheduleRules.DateText(now);
        var nowM = ScheduleRules.Minutes(ScheduleRules.HHmm(now));

        var vacancies = await MyVacanciesAsync(me);
        var todays = vacancies.Where(v => v.Day == now.DayOfWeek).ToList();
        if (todays.Count == 0) return new();
        var inVacantTime = todays.Any(v => ScheduleRules.NowWithin(now, v.Start, v.End));

        var schedules = await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile);
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var assigned = await MyAssignedIdsAsync(me);
        var people = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var approvedRequests = await AttendanceExcuses.LoadApprovedAsync(_storage);   // leave, official business, early dismissal

        var rows = new List<(MonitorRow Row, string Start, string Place)>();
        foreach (var s in schedules.Where(x => InScope(me, assigned, x, now)))
        {
            var room = rooms.FirstOrDefault(r => r.Id == s.ClassroomId);
            var startOpen = ScheduleRules.Minutes(s.Start) + CheckMinutes;
            var endOpen = ScheduleRules.Minutes(s.End) - EndWindowMinutes;
            var endM = ScheduleRules.Minutes(s.End);
            var log = logs.FirstOrDefault(l => l.ScheduleId == s.Id && l.Date == dateText);

            var title = $"{ScheduleRules.RoomLabel(room)} | {s.SubjectCode} {ScheduleRules.Range(s.Start, s.End)}";
            var detail = $"{s.SubjectTitle} | Scheduled: {s.FacultyName}";

            var part = assigned[s.Id];
            var doesStart = part.DoesStart;
            var doesEnd = part.DoesEnd;
            string state; var stage = 0;
            var finished = false;
            string finishedResult = "";
            if (log is { IsComplete: true })
            {
                state = $"Done: {log.Status}. {log.Observation}";
                finished = true;
                finishedResult = log.Status.ToString();
            }
            else if (log is null)
            {
                if (!doesStart)
                {
                    // Another Scholar does the first check (their shift covers the start). This Scholar takes over for the end check.
                    if (nowM >= endOpen) state = "The first check was not done by the other READS, so this class cannot be logged anymore";
                    else state = $"Another READS does the first check. Your end check opens at {Hm(endOpen)}";
                }
                else if (nowM < startOpen) state = $"First check opens at {Hm(startOpen)}";
                else if (nowM >= endOpen) state = "The first check was not done, so this class cannot be logged anymore";
                else if (!inVacantTime) state = "Ready, but you are outside your Work Time";
                else { state = "First check is open (5 minutes after the start)"; stage = 1; }
            }
            else
            {
                var first = log.StartInRoom == true ? "in the room" : "not in the room";
                if (!doesEnd)
                {
                    // This Scholar's part (the first check) is done; another Scholar finishes the class.
                    state = $"First check done ({first}). Another READS does the end check";
                    finished = true;
                    finishedResult = $"your first check is done ({first})";
                }
                else if (nowM < endOpen) state = $"First check done ({first}). End check opens at {Hm(endOpen)}";
                else if (nowM >= endM) { state = $"Class ended without the end check. Recorded as {log.Status}"; finished = true; finishedResult = log.Status.ToString(); }
                else if (!inVacantTime) state = $"First check done ({first}). Ready for the end check, but you are outside your Work Time";
                else { state = $"First check done ({first}). End check is open (15 minutes before the end)"; stage = 2; }
            }
            var teacher = people.FirstOrDefault(u => u.Id == s.FacultyUserId);
            var roleText = teacher?.Role switch { UserRole.Chairperson => "Chairperson", UserRole.Dean => "Dean", _ => "Faculty" };
            if (AttendanceExcuses.Find(approvedRequests, s.FacultyUserId, s.Id, dateText, s.End) is { } leave)
                state = $"{FormRequestService.KindText(leave.Kind).ToUpperInvariant()} (approved): {s.FacultyName} is not expected in this room and is marked ABSENT, excused. " + state;
            var row = new MonitorRow(s.Id, title, detail, state, stage > 0, stage)
            {
                Room = ScheduleRules.RoomLabel(room), Time = ScheduleRules.Range(s.Start, s.End),
                Subject = $"{s.SubjectCode} - {s.SubjectTitle}", Faculty = s.FacultyName, FacultyUserId = s.FacultyUserId,
                FacultyRole = roleText, Building = room?.Building ?? "", Floor = room?.Floor ?? "",
                LogId = log?.Id ?? "", IsFinished = finished, Result = finishedResult, Part = part.Part,
                Notes = log?.Notes ?? ""
            };
            rows.Add((row, s.Start, $"{room?.Building}|{room?.Floor}|{room?.RoomNo}"));
        }
        // Classes that can be checked right now come first, then the ones still to come, then the finished ones.
        return rows.OrderBy(r => r.Row.IsFinished ? 2 : r.Row.CanLog ? 0 : 1)
                   .ThenBy(r => r.Start).ThenBy(r => r.Place, StringComparer.Ordinal)
                   .Select(r => r.Row).ToList();
    }

    public async Task<List<ListRow>> GetMyLogsAsync(int count)
    {
        var me = Reads;
        if (me is null) return new();
        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.Where(l => Mine(l, me)).OrderByDescending(l => l.TimestampUtc).Take(count)
            .Select(l => new ListRow(l.Id, $"{l.SubjectCode} - {l.Status}{(l.IsComplete ? "" : " (pending)")}",
                $"{l.FacultyName} | {l.Date} | {l.Observation}")).ToList();
    }

    // -------------------------------------------------------------- checks

    /// <summary>Records the first check (no log yet for this class today) or the end check (a first check exists).</summary>
    public async Task<OperationResult> CheckAsync(string scheduleId, bool inRoom, string? notes)
    {
        var me = await FreshMeAsync();
        if (me is null) return Fail("Only READS can log attendance.");
        var now = _clock.Now;
        var dateText = ScheduleRules.DateText(now);
        var nowM = ScheduleRules.Minutes(ScheduleRules.HHmm(now));
        notes = (notes ?? "").Trim();

        var schedules = await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile);
        var s = schedules.FirstOrDefault(x => x.Id == scheduleId);
        if (s is null) return Fail("That class was not found.");
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var room = rooms.FirstOrDefault(r => r.Id == s.ClassroomId);
        var vacancies = await MyVacanciesAsync(me);
        var assigned = await MyAssignedIdsAsync(me);

        // A class IMS did not assign to this Scholar, or one outside the Work Time, is refused and flagged for IMS Personnel.
        if (!InScope(me, assigned, s, now))
        {
            await AddIrregularityAsync(me, IrregularityKind.OutsideAssignment, s, room, null,
                "Tried to log a class that IMS did not assign, or outside the Work Time.", now, true,
                "Entry does not match the checker's assigned schedule");
            return Fail("IMS Personnel did not assign this class to you (or it is outside your Work Time). The attempt was flagged for IMS Personnel.");
        }
        if (!vacancies.Any(v => v.Day == now.DayOfWeek && ScheduleRules.NowWithin(now, v.Start, v.End)))
            return Fail("You can check classes only during your Work Time.");
        var part = assigned[s.Id];

        var startOpen = ScheduleRules.Minutes(s.Start) + CheckMinutes;
        var endOpen = ScheduleRules.Minutes(s.End) - EndWindowMinutes;
        var endM = ScheduleRules.Minutes(s.End);

        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var log = logs.FirstOrDefault(l => l.ScheduleId == s.Id && l.Date == dateText);

        if (log is null)
        {
            if (!part.DoesStart) return Fail("The first check of this class belongs to another READS. You do the end check.");
            if (nowM < startOpen) return Fail($"The first check opens at {Hm(startOpen)}, 5 minutes after the class starts.");
            if (nowM >= endOpen) return Fail("The first check window has closed.");

            var clash = logs.FirstOrDefault(l => l.Date == dateText && l.ScheduleId != s.Id
                && ScheduleRules.Overlaps(l.ScheduledStart, l.ScheduledEnd, s.Start, s.End)
                && (l.FacultyUserId == s.FacultyUserId || l.ClassroomId == s.ClassroomId));
            if (clash is not null)
                return Fail($"This conflicts with an entry already logged for {clash.SubjectCode} ({clash.FacultyName}) in the same time slot.");

            logs.Add(new AttendanceLog
            {
                Id = ScheduleRules.NewId("L"), ScheduleId = s.Id, FacultyUserId = s.FacultyUserId, FacultyName = s.FacultyName,
                SubjectCode = s.SubjectCode, SubjectTitle = s.SubjectTitle, ClassroomId = s.ClassroomId,
                RoomLabel = ScheduleRules.RoomLabel(room), Campus = room is null ? "" : ScheduleRules.CampusOf(room),
                School = s.School, Department = s.Department, Building = room?.Building ?? "",
                Date = dateText, ScheduledStart = s.Start, ScheduledEnd = s.End,
                Status = inRoom ? AttendanceStatus.Present : AttendanceStatus.Absent,   // provisional until the end check
                CheckerUserId = me.Id, CheckerName = me.FullName, TimestampUtc = DateTime.UtcNow,
                StartInRoom = inRoom, StartCheckUtc = DateTime.UtcNow,
                Observation = inRoom ? "Faculty in the classroom at the first check" : "Faculty not in the classroom at the first check",
                Notes = notes
            });
            await _storage.SaveAsync(JsonStorageService.AttendanceFile, logs);
            if (!inRoom) await AddIrregularityAsync(me, IrregularityKind.FacultyNotInRoom, s, room, null, notes, now, false, "");
            await _audit.LogAsync("First check logged", $"{s.FacultyName}, {ScheduleRules.ScheduleLabel(s)}, {dateText}: {(inRoom ? "in the room" : "not in the room")}");
            return new OperationResult(true, inRoom
                ? $"First check saved: {s.FacultyName} is in the room. Do the end check from {Hm(endOpen)}."
                : $"First check saved: {s.FacultyName} is not in the room. Do the end check from {Hm(endOpen)}.");
        }

        if (log.IsComplete) return Fail($"Already finished: {log.Status}.");
        if (!part.DoesEnd) return Fail("Your part of this class (the first check) is done. Another READS does the end check.");
        if (nowM < endOpen) return Fail($"The end check opens at {Hm(endOpen)}, 15 minutes before the class ends.");
        if (nowM >= endM) return Fail("The class has already ended.");

        AttendanceStatus status;
        string observation;
        if (log.StatusAdjusted)
        {
            status = log.Status;          // the checker set it by hand (for example a bathroom break): the end check keeps it
            observation = log.Observation;
        }
        else if (log.StartInRoom == true)
        {
            status = AttendanceStatus.Present;
            observation = inRoom ? "Faculty in the classroom at the start and at the end"
                                 : "Faculty was in the classroom at the start but not at the end (left early)";
        }
        else
        {
            status = inRoom ? AttendanceStatus.Late : AttendanceStatus.Absent;
            observation = inRoom ? "Faculty not in the classroom at the start, arrived before the end"
                                 : "Faculty not in the classroom at the start or at the end";
        }

        var allNotes = string.Join(" | ", new[] { log.Notes, notes }.Where(n => n.Length > 0));
        var index = logs.FindIndex(l => l.Id == log.Id);
        logs[index] = log with
        {
            Status = status, EndInRoom = inRoom, EndCheckUtc = DateTime.UtcNow, TimestampUtc = DateTime.UtcNow,
            EndCheckerUserId = log.CheckerUserId == me.Id ? "" : me.Id, EndCheckerName = log.CheckerUserId == me.Id ? "" : me.FullName,
            Observation = observation, Notes = allNotes
        };
        await _storage.SaveAsync(JsonStorageService.AttendanceFile, logs);
        if (!inRoom) await AddIrregularityAsync(me, IrregularityKind.FacultyNotInRoom, s, room, null, notes, now, false, "");
        await _audit.LogAsync("End check logged", $"{s.FacultyName}, {ScheduleRules.ScheduleLabel(s)}, {dateText}: {status}");
        if (status != AttendanceStatus.Present)
            await AlertAsync(me, s.FacultyUserId, $"Recorded {status}", $"{s.FacultyName}: {s.SubjectCode} on {dateText}.");
        return new OperationResult(true, $"{s.SubjectCode} ({s.FacultyName}) recorded as {status}.");
    }

    // ------------------------------------------- the person's own attendance today

    /// <summary>The signed-in person's own classes today and what the READS logged for each (Present, Late or Absent), earliest first.</summary>
    public async Task<List<MyClassToday>> GetMyClassesTodayAsync()
    {
        var me = _session.CurrentUser;
        var result = new List<MyClassToday>();
        if (me is null) return result;
        await _storage.InitializeAsync();

        var now = _clock.Now;
        var dateText = ScheduleRules.DateText(now);
        var nowM = ScheduleRules.Minutes(ScheduleRules.HHmm(now));
        var schedules = await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile);
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var approvedRequests = await AttendanceExcuses.LoadApprovedAsync(_storage);

        foreach (var s in schedules.Where(x => x.FacultyUserId == me.Id && x.Day == now.DayOfWeek)
                     .OrderBy(x => ScheduleRules.Minutes(x.Start)))
        {
            var room = rooms.FirstOrDefault(r => r.Id == s.ClassroomId);
            var log = logs.FirstOrDefault(l => l.ScheduleId == s.Id && l.Date == dateText);
            var startM = ScheduleRules.Minutes(s.Start);
            var endM = ScheduleRules.Minutes(s.End);

            string state;
            var checks = "";
            if (log is not null)
            {
                state = log.IsComplete ? "Final" : "End check pending";
                var parts = new List<string>();
                if (log.StartCheckUtc is not null)
                    parts.Add($"First check {log.StartCheckUtc.Value.ToLocalTime():h:mm tt}: {(log.StartInRoom == true ? "in the room" : "not in the room")}");
                if (log.EndCheckUtc is not null)
                    parts.Add($"End check {log.EndCheckUtc.Value.ToLocalTime():h:mm tt}: {(log.EndInRoom == true ? "in the room" : "not in the room")}");
                checks = string.Join("\n", parts);
            }
            else if (nowM < startM + CheckMinutes) state = "Not checked yet";
            else if (nowM < endM) state = "Waiting for the first check";
            else state = "No check was recorded";

            // An approved request that covers this class, and a correction by IMS Personnel, show next to the state.
            if (AttendanceExcuses.Find(approvedRequests, s.FacultyUserId, s.Id, dateText, s.End) is { } leave)
                state += log is null ? $". Approved {FormRequestService.KindText(leave.Kind).ToLowerInvariant()}: you are excused"
                                     : log.Status == AttendanceStatus.Absent ? $". Excused: approved {FormRequestService.KindText(leave.Kind).ToLowerInvariant()}" : "";
            if (log?.CorrectedFrom is not null) state += $". Corrected by IMS Personnel (was {log.CorrectedFrom})";

            result.Add(new MyClassToday(s.Id, $"{s.SubjectCode} {s.SubjectTitle}".Trim(),
                ScheduleRules.Range(s.Start, s.End), ScheduleRules.RoomLabel(room), log?.Status, state, checks));
        }
        return result;
    }

    // ------------------------------------------- notes and status (Directory)

    /// <summary>This Scholar's own entries about one Faculty member, newest first (the notes written when checking their classes).</summary>
    public async Task<List<ListRow>> GetNotesForFacultyAsync(string facultyUserId, int count = 30)
    {
        var me = Reads;
        if (me is null || facultyUserId.Length == 0) return new();
        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.Where(l => Mine(l, me) && l.FacultyUserId == facultyUserId)
            .OrderByDescending(l => l.Date).ThenByDescending(l => l.TimestampUtc).Take(count)
            .Select(l => new ListRow(l.Id,
                $"{l.SubjectCode} - {l.Status}{(l.StatusAdjusted ? " (set by you)" : "")}{(l.IsComplete ? "" : " (end check pending)")}",
                $"{l.Date} | {ScheduleRules.Range(l.ScheduledStart, l.ScheduledEnd)} | {l.RoomLabel}",
                l.Notes.Length > 0 ? $"Notes: {l.Notes}" : "No notes yet"))
            .ToList();
    }

    /// <summary>The notes text of one of this Scholar's entries (to prefill the editor).</summary>
    public async Task<string> GetLogNotesAsync(string logId)
    {
        var me = Reads;
        if (me is null) return "";
        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.FirstOrDefault(l => l.Id == logId && Mine(l, me))?.Notes ?? "";
    }

    private const string AdjustMarker = " | Checker set the status";

    /// <summary>
    /// Changes the notes of one of this Scholar's entries and, optionally, its status. Real life: students say the instructor is on a
    /// bathroom break or in a meeting with the Chairperson, so the checker can keep the faculty Present although they are not in the
    /// room, or mark Late or Absent. Only the checker who made the entry can change it. Written to the audit trail.
    /// </summary>
    public async Task<OperationResult> UpdateLogAsync(string logId, AttendanceStatus? newStatus, string? reason, string? notes)
    {
        var me = await FreshMeAsync();
        if (me is null) return Fail("Only READS can change attendance notes.");
        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var i = logs.FindIndex(l => l.Id == logId && Mine(l, me));
        if (i < 0) return Fail("That entry was not found, or it was made by another checker.");

        var log = logs[i];
        var status = log.Status;
        var observation = log.Observation;
        var adjusted = log.StatusAdjusted;
        if (newStatus is not null)
        {
            var cut = observation.IndexOf(AdjustMarker, StringComparison.Ordinal);
            var baseText = cut >= 0 ? observation[..cut] : observation;
            var why = (reason ?? "").Trim();
            status = newStatus.Value;
            adjusted = true;
            observation = $"{baseText}{AdjustMarker} to {status}{(why.Length > 0 ? $": {why}" : "")}";
        }

        logs[i] = log with { Status = status, StatusAdjusted = adjusted, Observation = observation, Notes = (notes ?? "").Trim(), TimestampUtc = DateTime.UtcNow };
        await _storage.SaveAsync(JsonStorageService.AttendanceFile, logs);
        await _audit.LogAsync(newStatus is null ? "Attendance note edited" : "Attendance status set by checker",
            $"{me.FullName}: {log.FacultyName} {log.SubjectCode} {log.Date} -> {status}{(string.IsNullOrWhiteSpace(reason) ? "" : $" ({reason!.Trim()})")}");
        return new OperationResult(true, newStatus is null ? "Note saved." : $"{log.SubjectCode} ({log.FacultyName}) is now {status}.");
    }

    // ------------------------------------------------------- irregularities

    private async Task AddIrregularityAsync(UserAccount me, IrregularityKind kind, ClassSchedule s, Classroom? expectedRoom,
        Classroom? observedRoom, string notes, DateTime now, bool flagged, string flagReason, string observedPerson = "")
    {
        var list = await _storage.LoadAsync<IrregularityReport>(JsonStorageService.IrregularitiesFile);
        list.Add(new IrregularityReport
        {
            Id = ScheduleRules.NewId("I"), Kind = kind, ScheduleId = s.Id, FacultyName = s.FacultyName,
            ScheduleLabel = ScheduleRules.ScheduleLabel(s), ExpectedRoom = ScheduleRules.RoomLabel(expectedRoom),
            ObservedRoom = observedRoom is null ? "" : ScheduleRules.RoomLabel(observedRoom), ObservedPerson = observedPerson, Notes = notes,
            Date = ScheduleRules.DateText(now), Flagged = flagged, FlagReason = flagReason,
            CheckerUserId = me.Id, CheckerName = me.FullName, TimestampUtc = DateTime.UtcNow
        });
        await _storage.SaveAsync(JsonStorageService.IrregularitiesFile, list);
        await AlertAsync(me, "", "Attendance irregularity", $"{s.FacultyName}: {ScheduleRules.ScheduleLabel(s)} ({kind}).");
        // The Chairperson of the department and the Dean of the school oversee irregularities too.
        var unit = new AppNotification { Category = NotificationService.ForRemark, Title = "Attendance irregularity", RecipientSchool = s.School,
            Message = $"{s.FacultyName}: {ScheduleRules.ScheduleLabel(s)} ({kind}). See Reports." };
        await _notifications.NotifyAsync(unit with { RecipientRole = UserRole.Chairperson, RecipientDepartment = s.Department });
        await _notifications.NotifyAsync(unit with { RecipientRole = UserRole.Dean });
    }

    public async Task<OperationResult> ReportAsync(IrregularityKind kind, string scheduleId, string? observedRoomId, string notes, string observedPerson = "")
    {
        var me = await FreshMeAsync();
        if (me is null) return Fail("Only READS can report irregularities.");
        if (kind == IrregularityKind.OutsideAssignment) return Fail("Choose what you observed.");
        var now = _clock.Now;

        var schedules = await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile);
        var s = schedules.FirstOrDefault(x => x.Id == scheduleId);
        if (s is null) return Fail("Choose a class.");
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var expected = rooms.FirstOrDefault(r => r.Id == s.ClassroomId);

        Classroom? observed = null;
        if (kind == IrregularityKind.UnapprovedRoom)
        {
            observed = rooms.FirstOrDefault(r => r.Id == observedRoomId);
            if (observed is null) return Fail("Choose the room where the class was held.");
            if (observed.Id == s.ClassroomId) return Fail("That is the assigned room. Choose the room you actually saw.");
        }

        observedPerson = (observedPerson ?? "").Trim();
        if (kind == IrregularityKind.DifferentInstructor && observedPerson.Equals(s.FacultyName, StringComparison.OrdinalIgnoreCase))
            return Fail("That is the person assigned to this class. If they were missing, use Not in the Room instead.");

        var inScope = InScope(me, await MyAssignedIdsAsync(me), s, now);
        await AddIrregularityAsync(me, kind, s, expected, observed, notes.Trim(), now, !inScope,
            inScope ? "" : "Report does not match the checker's assigned schedule", observedPerson);
        return new OperationResult(true, inScope
            ? "Irregularity report submitted to IMS Personnel."
            : "Report submitted and flagged, because IMS did not assign this class to you (or it is outside your Work Time).");
    }

    // ------------------------------------------------- IMS oversight lists

    public async Task<List<AttendanceLog>> GetRecentLogsForImsAsync(int count)
    {
        if (_session.Role != UserRole.ImsPersonnel) return new();
        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        return logs.OrderByDescending(l => l.TimestampUtc).Take(count).ToList();
    }

    /// <summary>Every room, for "the class is held in a different room".</summary>
    public async Task<List<ListRow>> GetReportRoomsAsync()
    {
        await _storage.InitializeAsync();
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        return rooms.OrderBy(r => r.Building).ThenBy(r => r.Floor).ThenBy(r => r.RoomNo, StringComparer.Ordinal)
            .Select(r => new ListRow(r.Id, ScheduleRules.RoomLabel(r), "")).ToList();
    }

    /// <summary>The Deans, Chairpersons and Faculty of the Scholar's assigned school, to say who was seen teaching (Id = the person's name).</summary>
    public async Task<List<ListRow>> GetReportPeopleAsync()
    {
        var me = await FreshMeAsync();
        if (me is null || me.AssignedSchool.Length == 0) return new();
        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var usable = users.Where(u => u.IsUsable).Select(u => u.Id).ToHashSet();
        var faculty = await _storage.LoadAsync<FacultyMember>(JsonStorageService.FacultyFile);

        var list = new List<ListRow>();
        list.AddRange(users.Where(u => u.IsUsable && u.School == me.AssignedSchool && u.Role is UserRole.Dean or UserRole.Chairperson)
            .Select(u => new ListRow(u.FullName, u.Role == UserRole.Dean ? $"{u.FullName} (Dean)" : $"{u.FullName} (Chairperson, {u.Department})", "")));
        list.AddRange(faculty.Where(f => f.School == me.AssignedSchool && (f.UserId is null || usable.Contains(f.UserId)))
            .Select(f => new ListRow(f.FullName, $"{f.FullName} (Faculty, {f.Department})", "")));
        return list.GroupBy(r => r.Id).Select(g => g.First()).OrderBy(r => r.Title).ToList();
    }

    public async Task<List<IrregularityReport>> GetIrregularitiesForImsAsync(int count)
    {
        if (_session.Role != UserRole.ImsPersonnel) return new();
        await _storage.InitializeAsync();
        var list = await _storage.LoadAsync<IrregularityReport>(JsonStorageService.IrregularitiesFile);
        return list.OrderByDescending(r => r.Flagged).ThenByDescending(r => r.TimestampUtc).Take(count).ToList();
    }
}
