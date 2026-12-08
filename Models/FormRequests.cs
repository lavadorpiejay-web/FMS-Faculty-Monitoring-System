namespace FacultyMonitoring.Models;

/// <summary>The request types of the Requests tab. (Change of Classroom and Change of Schedule stay on the Schedule tab: see ChangeRequest.)</summary>
public enum FormKind { SickLeave, VacationLeave, OfficialBusiness, EarlyDismissal }

/// <summary>Where a request is. Waiting* = needs that person's decision; Approved, Declined and Withdrawn are final.</summary>
public enum FormStage { WaitingChairperson, WaitingDean, Approved, Declined, Withdrawn, WaitingIms }

/// <summary>
/// A Sick leave, Vacation leave, Official Business or Early dismissal request. Saved in formrequests.json.
/// Faculty -> the department's Chairperson (the Dean when the department has none). Chairperson -> the Dean. Dean -> IMS Personnel.
/// </summary>
public sealed record FormRequest
{
    public string Id { get; init; } = "";
    public string RequesterUserId { get; init; } = "";
    public string RequesterName { get; init; } = "";
    public UserRole Role { get; init; }
    public string School { get; init; } = "";
    public string Department { get; init; } = "";
    public FormKind Kind { get; init; }
    /// <summary>First and last affected date, yyyy-MM-dd. Early dismissal is one day (both the same).</summary>
    public string FromDate { get; init; } = "";
    public string ToDate { get; init; } = "";
    /// <summary>Early dismissal only: the time the person asks to leave, HH:mm.</summary>
    public string DismissTime { get; init; } = "";
    /// <summary>The classes affected (ids of ClassSchedule). Empty = every class on those dates.</summary>
    public List<string> ScheduleIds { get; init; } = new();
    public string ScheduleText { get; init; } = "";
    public string Reason { get; init; } = "";
    /// <summary>Stored file names of the supporting documents (see AttachmentService).</summary>
    public List<string> Attachments { get; init; } = new();
    public FormStage Stage { get; init; }
    public DateTime CreatedUtc { get; init; }
    public string DecidedByName { get; init; } = "";
    public string DecidedByRole { get; init; } = "";
    public DateTime? DecidedUtc { get; init; }
    /// <summary>The approver's remarks (required when declining).</summary>
    public string Remarks { get; init; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOpen => Stage is FormStage.WaitingChairperson or FormStage.WaitingDean or FormStage.WaitingIms;
}

public enum RemarkStatus { Pending, Reviewed }

/// <summary>A teaching person's remark about an attendance record they think is wrong, with optional evidence. IMS Personnel review it. Saved in remarks.json.</summary>
public sealed record AttendanceRemark
{
    public string Id { get; init; } = "";
    public string LogId { get; init; } = "";
    public string FacultyUserId { get; init; } = "";
    public string FacultyName { get; init; } = "";
    public string School { get; init; } = "";
    public string Department { get; init; } = "";
    public string Date { get; init; } = "";
    public string ClassText { get; init; } = "";
    public AttendanceStatus RecordedStatus { get; init; }
    public string Text { get; init; } = "";
    public List<string> Attachments { get; init; } = new();
    public RemarkStatus Status { get; init; }
    public string ReviewedByName { get; init; } = "";
    public DateTime? ReviewedUtc { get; init; }
    public string Response { get; init; } = "";
    /// <summary>Set when IMS Personnel corrected the attendance record because of this remark.</summary>
    public AttendanceStatus? CorrectedFrom { get; init; }
    public AttendanceStatus? CorrectedTo { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>One supporting document shown as a tappable link.</summary>
public sealed record AttachmentLink(string FileName, string DisplayName)
{
    public string Label => "📎 " + DisplayName;
}

/// <summary>One request on a screen (the person's own list, or an approver's list).</summary>
public sealed record RequestRow(string Id, string Title, string Detail, string Extra, IReadOnlyList<AttachmentLink> Attachments, bool CanWithdraw = false);

/// <summary>One remark waiting for IMS Personnel.</summary>
public sealed record RemarkRow(string Id, string Title, string Detail, string Extra, IReadOnlyList<AttachmentLink> Attachments,
    AttendanceStatus Recorded, bool CanCorrect);

/// <summary>One attendance record on the Attendance tabs.</summary>
public sealed record AttendanceRow(string LogId, string Title, string Detail, string StatusText,
    Microsoft.Maui.Graphics.Color StatusColor, string RemarkText, IReadOnlyList<AttachmentLink> Attachments, bool CanRemark)
{
    public bool HasRemark => RemarkText.Length > 0;
}

/// <summary>Counts for one week of attendance records.</summary>
public sealed record WeekSummary(string Label, int Present, int Late, int Absent, int Excused, int InProgress)
{
    public int Total => Present + Late + Absent + Excused;
    /// <summary>Excused = recorded Absent, but an approved request (leave, official business, early dismissal) covers that class.</summary>
    public string CountsText => $"{Present} present, {Late} late, {Absent} absent" + (Excused > 0 ? $", {Excused} excused (approved request)" : "");
    public string Text => Total == 0 && InProgress == 0
        ? "No attendance records this week."
        : CountsText + (InProgress > 0 ? $" ({InProgress} still waiting for the end check)" : "");
}

/// <summary>One person's counts for the week (Chairperson, Dean and IMS views).</summary>
public sealed record PersonWeekRow(string Name, string RoleText, string Counts);
