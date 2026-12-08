using System.Globalization;
using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Sick leave, Vacation leave, Official Business and Early dismissal requests, each with dates, the affected classes, a reason and supporting documents.
///   Faculty      : the Chairperson of the department approves or declines (the Dean when the department has no Chairperson).
///   Chairperson  : forwarded automatically to the Dean of the school.
///   Dean         : IMS Personnel approve or decline.
/// The approver gives remarks (required when declining). IMS Personnel get a bell notice only when a Faculty or Chairperson request is APPROVED.
/// The approver's school and department always come from the signed-in account, never from the screen.
/// </summary>
public sealed class FormRequestService
{
    public const int ReasonMaxLength = 500;

    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;

    public FormRequestService(JsonStorageService storage, SessionService session, AuditService audit, NotificationService notifications)
    {
        _storage = storage; _session = session; _audit = audit; _notifications = notifications;
    }

    private static OperationResult Fail(string message) => new(false, message);

    public static bool CanSubmit(UserRole? role) => role is UserRole.Faculty or UserRole.Chairperson or UserRole.Dean;

    public static string KindText(FormKind kind) => kind switch
    {
        FormKind.SickLeave => "Sick leave",
        FormKind.VacationLeave => "Vacation leave",
        FormKind.OfficialBusiness => "Official business",
        _ => "Early dismissal"
    };

    public static FormKind? ParseKind(string? text) =>
        Enum.GetValues<FormKind>().Cast<FormKind?>().FirstOrDefault(k => KindText(k!.Value) == text);

    private static string RoleText(UserRole role) => role == UserRole.Chairperson ? "Chairperson" : role == UserRole.Dean ? "Dean" : "Faculty";

    private static DateTime ParseDate(string text) => DateTime.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string DatesText(FormRequest r)
    {
        var from = ParseDate(r.FromDate);
        var to = ParseDate(r.ToDate);
        var text = from == to ? from.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
            : $"{from.ToString("MMM d", CultureInfo.InvariantCulture)} - {to.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
        return r.Kind == FormKind.EarlyDismissal && r.DismissTime.Length > 0 ? $"{text}, leaving at {ScheduleRules.Pretty(r.DismissTime)}" : text;
    }

    private async Task<List<FormRequest>> LoadAsync()
    {
        await _storage.InitializeAsync();
        return await _storage.LoadAsync<FormRequest>(JsonStorageService.FormRequestsFile);
    }

    private static bool Has(List<UserAccount> users, UserRole role, string school, string? department, string exceptUserId) =>
        users.Any(u => u.IsUsable && u.Role == role && u.School == school
                       && (department is null || u.Department == department) && u.Id != exceptUserId);

    // ------------------------------------------------------------------ text for the screens

    private static string StatusText(FormRequest r) => r.Stage switch
    {
        FormStage.WaitingChairperson => "Waiting for your Chairperson",
        FormStage.WaitingDean => r.Role == UserRole.Chairperson ? "Forwarded to your Dean, waiting for a decision" : "Waiting for your Dean",
        FormStage.WaitingIms => "Waiting for IMS Personnel",
        FormStage.Approved => $"Approved by {r.DecidedByName} ({r.DecidedByRole})" + (r.Remarks.Length > 0 ? $"\nRemarks: {r.Remarks}" : ""),
        FormStage.Declined => $"Declined by {r.DecidedByName} ({r.DecidedByRole})" + (r.Remarks.Length > 0 ? $"\nRemarks: {r.Remarks}" : ""),
        _ => "Withdrawn"
    };

    /// <summary>A request as its owner sees it (status and the approver's remarks).</summary>
    public static RequestRow RowForOwner(FormRequest r) =>
        new(r.Id, $"{KindText(r.Kind)}: {DatesText(r)}", $"Classes: {r.ScheduleText}\nReason: {r.Reason}", StatusText(r),
            AttachmentService.Links(r.Attachments), r.IsOpen || ApprovedNotStarted(r));

    /// <summary>An approved request that has not started yet can still be withdrawn (a postponed leave).</summary>
    private static bool ApprovedNotStarted(FormRequest r) =>
        r.Stage == FormStage.Approved && string.CompareOrdinal(r.FromDate, ScheduleRules.DateText(DateTime.Today)) > 0;

    /// <summary>A request as an approver sees it (who sent it, with the documents to review).</summary>
    public static RequestRow RowForApprover(FormRequest r) =>
        new(r.Id, $"{r.RequesterName} ({RoleText(r.Role)}): {KindText(r.Kind)}, {DatesText(r)}", $"Classes: {r.ScheduleText}\nReason: {r.Reason}",
            $"Sent {r.CreatedUtc.ToLocalTime():MMM d, h:mm tt}", AttachmentService.Links(r.Attachments));

    // ------------------------------------------------------------------ the person's own requests

    public async Task<List<FormRequest>> GetMineAsync()
    {
        var me = _session.CurrentUser;
        if (me is null || !CanSubmit(me.Role)) return new();
        return (await LoadAsync()).Where(r => r.RequesterUserId == me.Id).OrderByDescending(r => r.CreatedUtc).ToList();
    }

    public async Task<OperationResult> SubmitAsync(FormKind kind, DateTime from, DateTime to, string? dismissTime,
        IReadOnlyList<string> scheduleIds, string reason, IReadOnlyList<string> attachments)
    {
        var me = _session.CurrentUser;
        if (me is null || !CanSubmit(me.Role)) return Fail("Only Faculty, Chairpersons and Deans can send these requests.");
        reason = reason.Trim();
        if (reason.Length == 0) return Fail("Give a short reason for the request.");
        if (reason.Length > ReasonMaxLength) return Fail($"Keep the reason under {ReasonMaxLength} characters.");

        from = from.Date;
        to = kind == FormKind.EarlyDismissal ? from : to.Date;
        if (to < from) return Fail("The last date cannot be before the first date.");
        if ((to - from).TotalDays > 120) return Fail("A request can cover at most 120 days.");
        if (from < DateTime.Today.AddDays(-30)) return Fail("The first date cannot be more than 30 days in the past.");
        if (kind == FormKind.EarlyDismissal && string.IsNullOrEmpty(dismissTime)) return Fail("Choose the time you need to leave.");
        if (attachments.Count > AttachmentService.MaxPerItem) return Fail($"Attach at most {AttachmentService.MaxPerItem} documents.");

        await _storage.InitializeAsync();
        var schedules = await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile);
        var chosen = schedules.Where(s => s.FacultyUserId == me.Id && scheduleIds.Contains(s.Id)).ToList();
        if (chosen.Count != scheduleIds.Count) return Fail("Choose only your own classes.");
        var onThoseDates = AttendanceExcuses.ClassesBetween(schedules.Where(s => s.FacultyUserId == me.Id), from, to);
        if (chosen.Any(c => !onThoseDates.Any(o => o.Id == c.Id))) return Fail("Choose only classes that fall on those dates.");

        var all = await LoadAsync();
        var fromText = ScheduleRules.DateText(from);
        var toText = ScheduleRules.DateText(to);
        var overlap = all.FirstOrDefault(r => r.RequesterUserId == me.Id && r.Kind == kind
            && r.Stage is FormStage.WaitingChairperson or FormStage.WaitingDean or FormStage.Approved
            && string.CompareOrdinal(r.FromDate, toText) <= 0 && string.CompareOrdinal(r.ToDate, fromText) >= 0);
        if (overlap is not null) return Fail($"You already have a {KindText(kind).ToLowerInvariant()} request for those dates ({DatesText(overlap)}).");

        // Who decides: Faculty -> Chairperson (the Dean if the department has none). Chairperson -> Dean.
        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        FormStage stage;
        if (me.Role == UserRole.Dean)
        {
            if (!users.Any(u => u.IsUsable && u.Role == UserRole.ImsPersonnel)) return Fail("No IMS Personnel account is active yet, so your request has nowhere to go.");
            stage = FormStage.WaitingIms;
        }
        else if (me.Role == UserRole.Faculty && Has(users, UserRole.Chairperson, me.School, me.Department, me.Id)) stage = FormStage.WaitingChairperson;
        else if (Has(users, UserRole.Dean, me.School, null, me.Id)) stage = FormStage.WaitingDean;
        else return Fail(me.Role == UserRole.Chairperson
            ? "Your school has no Dean in the app yet, so your request has nowhere to go."
            : "Your department has no Chairperson and your school has no Dean in the app yet, so your request has nowhere to go.");

        var request = new FormRequest
        {
            Id = ScheduleRules.NewId("F"), RequesterUserId = me.Id, RequesterName = me.FullName, Role = me.Role,
            School = me.School, Department = me.Department, Kind = kind, FromDate = fromText, ToDate = toText,
            DismissTime = kind == FormKind.EarlyDismissal ? dismissTime! : "",
            ScheduleIds = chosen.Select(s => s.Id).ToList(),
            ScheduleText = chosen.Count > 0 ? string.Join("; ", chosen.Select(ScheduleRules.ScheduleLabel))
                : onThoseDates.Count == 0 ? "no class of yours falls on those dates" : "all classes on those dates",
            Reason = reason, Attachments = attachments.ToList(), Stage = stage, CreatedUtc = DateTime.UtcNow
        };
        all.Add(request);
        await _storage.SaveAsync(JsonStorageService.FormRequestsFile, all);
        await _audit.LogAsync($"{KindText(kind)} requested", $"{me.FullName}: {DatesText(request)}. {attachments.Count} document(s) attached.");

        var title = $"{KindText(kind)} request from {me.FullName}";
        var message = $"{DatesText(request)}\nClasses: {request.ScheduleText}\nReason: {reason}" + (attachments.Count > 0 ? $"\n{attachments.Count} document(s) attached." : "");
        if (stage == FormStage.WaitingIms)
        {
            // IMS Personnel decide a Dean's request, so their notice is the approval one (cleared once decided).
            await _notifications.NotifyAsync(new AppNotification
            {
                RecipientRole = UserRole.ImsPersonnel, Category = NotificationService.ForApprover, RequestId = request.Id,
                Title = title, Message = message
            });
        }
        else
        {
            await _notifications.NotifyAsync(new AppNotification
            {
                RecipientRole = stage == FormStage.WaitingChairperson ? UserRole.Chairperson : UserRole.Dean,
                RecipientSchool = me.School,
                RecipientDepartment = stage == FormStage.WaitingChairperson ? me.Department : "",
                Category = NotificationService.ForApprover, RequestId = request.Id, Title = title, Message = message
            });
            // IMS Personnel are told only once the request is APPROVED (see DecideAsync), not when it is sent.
        }

        return new OperationResult(true, stage switch
        {
            FormStage.WaitingChairperson => "Request sent to your Chairperson.",
            FormStage.WaitingIms => "Request sent to IMS Personnel.",
            _ => me.Role == UserRole.Chairperson ? "Request sent to your Dean." : "Request sent to your Dean (your department has no Chairperson)."
        });
    }

    public async Task<OperationResult> WithdrawAsync(string requestId)
    {
        var me = _session.CurrentUser;
        if (me is null) return Fail("Sign in again.");
        var all = await LoadAsync();
        var i = all.FindIndex(r => r.Id == requestId && r.RequesterUserId == me.Id);
        if (i < 0) return Fail("That request was not found.");
        var before = all[i];
        var wasApproved = before.Stage == FormStage.Approved;
        if (!before.IsOpen && !ApprovedNotStarted(before))
            return Fail(wasApproved ? "That leave has already started, so it can no longer be withdrawn. Ask IMS Personnel." : "That request is already decided.");
        all[i] = before with { Stage = FormStage.Withdrawn };
        await _storage.SaveAsync(JsonStorageService.FormRequestsFile, all);
        await _notifications.MarkRequestHandledAsync(requestId, NotificationService.ForApprover, NotificationService.ForIms);
        await _audit.LogAsync($"{KindText(before.Kind)} withdrawn", $"{me.FullName}: {DatesText(before)}." + (wasApproved ? " It had been approved." : ""));

        if (wasApproved)
        {
            // The ones who approved it, and IMS Personnel (who were told of the approval), hear that it is withdrawn.
            var title = $"{KindText(before.Kind)} withdrawn by {me.FullName}";
            var message = $"{DatesText(before)}\nIt had been approved. Those classes are no longer excused.";
            if (before.DecidedByRole != "IMS Personnel")
                await _notifications.NotifyAsync(new AppNotification
                {
                    RecipientRole = before.DecidedByRole == "Dean" ? UserRole.Dean : UserRole.Chairperson, RecipientSchool = before.School,
                    RecipientDepartment = before.DecidedByRole == "Dean" ? "" : before.Department,
                    Category = NotificationService.ForIms, RequestId = requestId, Title = title, Message = message
                });
            await _notifications.NotifyAsync(new AppNotification
            {
                RecipientRole = UserRole.ImsPersonnel, Category = NotificationService.ForIms, RequestId = requestId, Title = title, Message = message
            });
        }
        return new OperationResult(true, wasApproved ? "Leave withdrawn. Your classes on those dates are no longer excused." : "Request withdrawn.");
    }

    // ------------------------------------------------------------------ Chairperson / Dean

    public async Task<List<FormRequest>> GetPendingForMeAsync()
    {
        var me = _session.CurrentUser;
        if (me is null) return new();
        var all = await LoadAsync();
        var pending = me.Role switch
        {
            UserRole.Chairperson => all.Where(r => r.Stage == FormStage.WaitingChairperson && r.School == me.School && r.Department == me.Department),
            UserRole.Dean => all.Where(r => r.Stage == FormStage.WaitingDean && r.School == me.School),
            UserRole.ImsPersonnel => all.Where(r => r.Stage == FormStage.WaitingIms),
            _ => Enumerable.Empty<FormRequest>()
        };
        return pending.Where(r => r.RequesterUserId != me.Id).OrderBy(r => r.CreatedUtc).ToList();
    }

    public async Task<List<RequestRow>> GetPendingRowsForMeAsync() =>
        (await GetPendingForMeAsync()).Select(RowForApprover).ToList();

    public async Task<OperationResult> DecideAsync(string requestId, bool approve, string? remarks)
    {
        var me = _session.CurrentUser;
        if (me is null) return Fail("Sign in again.");
        remarks = (remarks ?? "").Trim();
        if (!approve && remarks.Length == 0) return Fail("Write the remarks, so the person knows why it was declined.");
        if (remarks.Length > 300) return Fail("Keep the remarks under 300 characters.");
        if (!(await GetPendingForMeAsync()).Any(r => r.Id == requestId)) return Fail("That request is not waiting for you.");

        var all = await LoadAsync();
        var i = all.FindIndex(r => r.Id == requestId);
        var role = me.Role == UserRole.Dean ? "Dean" : me.Role == UserRole.ImsPersonnel ? "IMS Personnel" : "Chairperson";
        all[i] = all[i] with
        {
            Stage = approve ? FormStage.Approved : FormStage.Declined,
            DecidedByName = me.FullName, DecidedByRole = role, DecidedUtc = DateTime.UtcNow, Remarks = remarks
        };
        var r = all[i];
        await _storage.SaveAsync(JsonStorageService.FormRequestsFile, all);
        await _audit.LogAsync(approve ? $"{KindText(r.Kind)} approved" : $"{KindText(r.Kind)} declined", $"{r.RequesterName}: {DatesText(r)}. {remarks}");

        await _notifications.MarkRequestHandledAsync(requestId, NotificationService.ForApprover);
        var word = approve ? "approved" : "declined";
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientUserId = r.RequesterUserId, Category = NotificationService.ForRequester, RequestId = requestId,
            Title = $"Your {KindText(r.Kind).ToLowerInvariant()} request was {word} by " + (me.Role == UserRole.ImsPersonnel ? role : $"the {role}"),
            Message = DatesText(r) + (remarks.Length > 0 ? $"\nRemarks: {remarks}" : "")
        });
        if (approve && me.Role != UserRole.ImsPersonnel)   // IMS Personnel hear about approved requests only
            await _notifications.NotifyAsync(new AppNotification
            {
                RecipientRole = UserRole.ImsPersonnel, Category = NotificationService.ForIms, RequestId = requestId,
                Title = $"{KindText(r.Kind)} {word}: {r.RequesterName}",
                Message = $"{DatesText(r)}\nClasses: {r.ScheduleText}\nDecided by {me.FullName} ({role})." + (remarks.Length > 0 ? $"\nRemarks: {remarks}" : "")
            });

        return new OperationResult(true, approve
            ? (me.Role == UserRole.ImsPersonnel ? "Approved. The person has been notified." : "Approved. The person and IMS Personnel have been notified.")
            : "Declined. The person will see your remarks.");
    }
}
