using System.Globalization;
using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Discrepancy reporting: a Faculty member (or a Chairperson or Dean, who teach too) sends a remark about an attendance record of their own
/// that they think is wrong, with supporting documents (a letter, a photo). IMS Personnel get a bell notice, review the remark and the
/// documents, and write a response the person sees. The record itself is not changed by a remark.
/// </summary>
public sealed class RemarkService
{
    public const int TextMaxLength = 500;

    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly AuditService _audit;
    private readonly NotificationService _notifications;

    public RemarkService(JsonStorageService storage, SessionService session, AuditService audit, NotificationService notifications)
    {
        _storage = storage; _session = session; _audit = audit; _notifications = notifications;
    }

    private static OperationResult Fail(string message) => new(false, message);
    private static bool Teaches(UserRole? role) => role is UserRole.Faculty or UserRole.Chairperson or UserRole.Dean;

    private async Task<List<AttendanceRemark>> LoadAsync()
    {
        await _storage.InitializeAsync();
        return await _storage.LoadAsync<AttendanceRemark>(JsonStorageService.RemarksFile);
    }

    public static string DateText(string yyyyMMdd) =>
        DateTime.TryParseExact(yyyyMMdd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : yyyyMMdd;

    /// <summary>How a remark reads on the screens: the text, then its status and IMS Personnel's response.</summary>
    public static string RemarkText(AttendanceRemark r) =>
        $"Remark: {r.Text}\n" + (r.Status == RemarkStatus.Pending
            ? "Waiting for IMS Personnel to review it."
            : $"Reviewed by {r.ReviewedByName}" + (r.Response.Length > 0 ? $": {r.Response}" : "."));

    // ------------------------------------------------------------------ the teaching person

    public async Task<OperationResult> SubmitAsync(string logId, string text, IReadOnlyList<string> attachments)
    {
        var me = _session.CurrentUser;
        if (me is null || !Teaches(me.Role)) return Fail("Only Faculty, Chairpersons and Deans can send remarks about their own attendance.");
        text = text.Trim();
        if (text.Length == 0) return Fail("Write what is wrong with the record.");
        if (text.Length > TextMaxLength) return Fail($"Keep the remark under {TextMaxLength} characters.");
        if (attachments.Count > AttachmentService.MaxPerItem) return Fail($"Attach at most {AttachmentService.MaxPerItem} documents.");

        await _storage.InitializeAsync();
        var logs = await _storage.LoadAsync<AttendanceLog>(JsonStorageService.AttendanceFile);
        var log = logs.FirstOrDefault(l => l.Id == logId && l.FacultyUserId == me.Id);
        if (log is null) return Fail("Choose one of your own attendance records.");

        var all = await LoadAsync();
        if (all.Any(r => r.LogId == logId && r.Status == RemarkStatus.Pending))
            return Fail("You already sent a remark about that record. IMS Personnel have not reviewed it yet.");

        var classText = $"{log.SubjectCode} {log.SubjectTitle}, {ScheduleRules.Range(log.ScheduledStart, log.ScheduledEnd)}";
        var remark = new AttendanceRemark
        {
            Id = ScheduleRules.NewId("R"), LogId = log.Id, FacultyUserId = me.Id, FacultyName = me.FullName,
            School = me.School, Department = me.Department, Date = log.Date, ClassText = classText,
            RecordedStatus = log.Status, Text = text, Attachments = attachments.ToList(),
            Status = RemarkStatus.Pending, CreatedUtc = DateTime.UtcNow
        };
        all.Add(remark);
        await _storage.SaveAsync(JsonStorageService.RemarksFile, all);
        await _audit.LogAsync("Attendance remark sent", $"{me.FullName}: {classText} on {DateText(log.Date)} (recorded {log.Status}). {attachments.Count} document(s) attached.");

        var title = $"Attendance remark from {me.FullName}";
        var message = $"{classText}\n{DateText(log.Date)}, recorded as {log.Status}\n{text}" + (attachments.Count > 0 ? $"\n{attachments.Count} document(s) attached." : "");
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientRole = UserRole.ImsPersonnel, Category = NotificationService.ForRemark, RequestId = remark.Id, Title = title, Message = message
        });
        // The Chairperson (or the Dean, for a Chairperson's own remark) of the person can read it too.
        if (me.Role != UserRole.Dean)
            await _notifications.NotifyAsync(new AppNotification
            {
                RecipientRole = me.Role == UserRole.Faculty ? UserRole.Chairperson : UserRole.Dean,
                RecipientSchool = me.School, RecipientDepartment = me.Role == UserRole.Faculty ? me.Department : "",
                Category = NotificationService.ForRemark, RequestId = remark.Id, Title = title, Message = message
            });
        return new OperationResult(true, "Remark sent. IMS Personnel will review it and the documents.");
    }

    /// <summary>The newest remark of each of the given records (by log id).</summary>
    public async Task<Dictionary<string, AttendanceRemark>> GetForLogsAsync(IEnumerable<string> logIds)
    {
        var ids = logIds.ToHashSet();
        return (await LoadAsync()).Where(r => ids.Contains(r.LogId))
            .GroupBy(r => r.LogId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CreatedUtc).First());
    }

    // ------------------------------------------------------------------ IMS Personnel

    private UserAccount? Ims => _session.CurrentUser is { Role: UserRole.ImsPersonnel } u ? u : null;

    public async Task<List<RemarkRow>> GetPendingForImsAsync()
    {
        if (Ims is null) return new();
        return (await LoadAsync()).Where(r => r.Status == RemarkStatus.Pending).OrderBy(r => r.CreatedUtc)
            .Select(r => new RemarkRow(r.Id, $"{r.FacultyName}: {r.ClassText}",
                $"{DateText(r.Date)}, recorded as {r.RecordedStatus}\n{r.Text}",
                $"Sent {r.CreatedUtc.ToLocalTime():MMM d, h:mm tt}", AttachmentService.Links(r.Attachments))).ToList();
    }

    public async Task<OperationResult> ReviewAsync(string remarkId, string? response)
    {
        var me = Ims;
        if (me is null) return Fail("Only IMS Personnel can review remarks.");
        response = (response ?? "").Trim();
        if (response.Length > 300) return Fail("Keep the response under 300 characters.");

        var all = await LoadAsync();
        var i = all.FindIndex(r => r.Id == remarkId && r.Status == RemarkStatus.Pending);
        if (i < 0) return Fail("That remark is no longer waiting for a review.");
        all[i] = all[i] with { Status = RemarkStatus.Reviewed, ReviewedByName = me.FullName, ReviewedUtc = DateTime.UtcNow, Response = response };
        var r = all[i];
        await _storage.SaveAsync(JsonStorageService.RemarksFile, all);
        await _audit.LogAsync("Attendance remark reviewed", $"{r.FacultyName}: {r.ClassText} on {DateText(r.Date)}. {response}");
        await _notifications.MarkRequestHandledAsync(remarkId, NotificationService.ForRemark);
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientUserId = r.FacultyUserId, Category = NotificationService.ForRequester, RequestId = remarkId,
            Title = "IMS Personnel reviewed your attendance remark",
            Message = $"{r.ClassText}, {DateText(r.Date)}" + (response.Length > 0 ? $"\n{response}" : "")
        });
        return new OperationResult(true, "Remark marked as reviewed. The person has been notified.");
    }
}
