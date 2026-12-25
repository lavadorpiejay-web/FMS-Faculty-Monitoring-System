using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Single source of truth for what each role may see.
/// Hierarchy: Dean > Chairperson > Faculty, and IMS Personnel > READS Scholar.
/// </summary>
public static class RolePolicy
{
    public static string HomeRoute(UserRole role) => $"//{role}Home";

    public static IReadOnlyList<UserRole> AllRoles { get; } = Enum.GetValues<UserRole>();

    public static UserRole? FromLabel(string? label) =>
        AllRoles.Cast<UserRole?>().FirstOrDefault(r => Describe(r!.Value).DisplayName == label);

    public static bool IsRouteAllowed(UserRole? role, string location)
    {
        location = location.Split('?')[0];                              // ignore query strings such as VerifyEmail?userId=...
        var segments = location.Split('/', StringSplitOptions.RemoveEmptyEntries)
                               .Where(s => !s.StartsWith("IMPL_", StringComparison.Ordinal))
                               .ToList();
        if (segments.Count == 0) return true;

        var first = segments[0];
        if (first == "..") return true;                                 // back navigation
        // Only when signed out.
        if (first is "Login" or "Register" or "VerifyEmail" or "ForgotPassword") return role is null;
        if (first == "Notifications") return role is not null;
        if (first == "Classrooms") return role == UserRole.ImsPersonnel;
        if (first == "Reports") return role is not null && role != UserRole.Faculty;
        return role is not null && first.StartsWith(role.Value.ToString(), StringComparison.Ordinal);
    }

    public static RoleInfo Describe(UserRole role) => role switch
    {
        UserRole.Faculty => new RoleInfo(
            "Faculty", "Teaches classes and requests schedule or room changes.",
            "Account and shell verification",
            ReportsTo: "Chairperson", Oversees: "",
            Allowed: new[] { "View your class schedule", "Request schedule changes (Chairperson approves) and room changes (your Dean approves; for a room on another school's floor, the Dean of that school does)", "Submit a resignation from the Profile page (Chairperson, then Dean, then IMS Personnel make it official)", "Attendance tab: your own attendance records week by week with a weekly summary (present, late, absent)", "Send a remark, with a letter or photo as evidence, about an attendance record you think is wrong", "Requests tab: send Sick leave, Vacation leave, Official business or Early dismissal requests with dates, affected classes, reason and documents, and follow the Chairperson's approval or rejection remarks" },
            Restricted: new[] { "Attendance checking controls", "Managing other users", "Administrative controls" }),

        UserRole.ReadsScholar => new RoleInfo(
            "READS", "Working student who checks faculty attendance in the classes of the school assigned by IMS Personnel, during their own Work Time.",
            "Infrastructure initialization",
            ReportsTo: "IMS Personnel (when assigned to the IMS Office)", Oversees: "",
            Allowed: new[] { "Enter your Work Time (your duty hours)", "Home: today's duty hours and completed checks", "Two checks per class (5 minutes after the start, last 15 minutes before the end) with notes", "Report attendance irregularities", "Submit a resignation from the Profile page (IMS Personnel make it official)", "Read-only directory of the Dean, Chairpersons and Faculty of your assigned school" },
            Restricted: new[] { "Classes outside your assigned school and Work Time", "Managing other users", "Administrative overrides" }),

        UserRole.ImsPersonnel => new RoleInfo(
            "IMS Personnel", "Manages the application and supervises READS.",
            "Infrastructure initialization",
            ReportsTo: "", Oversees: "The application and READS assigned to the IMS Office",
            Allowed: new[] { "Encode faculty schedules (and give the class to READS from their Work Time) and see room availability", "Apply approved schedule and room changes", "See the Work Time READS entered", "Master schedule, duty, attendance and audit oversight", "Records tab: every attendance record, week by week", "Review Faculty remarks about attendance records and their documents (Home tab), correct the record when the remark is right, and get a bell notice for remarks and requests", "Approve or decline the Deans' leave, official business and early dismissal requests with remarks (Home tab)", "Assign READS to a school (never their own)", "Approve new READS accounts", "Make Faculty, Chairperson, Dean and READS resignations official" },
            Restricted: new[] { "Active attendance logging", "Managing Faculty, Chairperson and Dean accounts", "Chairperson and Dean controls", "Administrative overrides on academic units" }),

        UserRole.Chairperson => new RoleInfo(
            "Chairperson", "Department-level infrastructure views for your academic unit.",
            "System initialization check",
            ReportsTo: "Dean", Oversees: "Faculty",
            Allowed: new[] { "Approve or decline Faculty schedule change requests", "Approve new Faculty accounts (CRE: its Chairperson is approved by IMS Personnel)", "Read-only list of the Faculty in your department with the subjects each one handles", "See your own schedule (classes you handle yourself)", "Forward or decline the resignation of a Faculty member of your department", "Submit your own resignation from the Profile page (goes straight to the Dean)", "Attendance tab: the attendance records and weekly counts of your department, with Faculty remarks and their documents", "Approve or decline Faculty Sick leave, Vacation leave, Official business and Early dismissal requests with remarks, after reviewing the documents (Home tab)", "Requests tab: send your own leave, official business or early dismissal requests (they go to the Dean)", "My schedule tab: request a Change of classroom or Change of schedule for your own classes (goes to your Dean, then IMS Personnel give the final approval)" },
            Restricted: new[] { "Checker-level attendance permissions", "Dean-level controls" }),

        _ => new RoleInfo(
            "Dean", "Oversees the departments of your school.",
            "Platform readiness verification",
            ReportsTo: "", Oversees: "Chairpersons and Faculty",
            Allowed: new[] { "Approve or decline classroom change requests, and the classroom and schedule change requests of your Chairpersons, including other schools asking to use a room on a floor your school owns", "Approve new Chairperson accounts", "Read-only list of the Chairpersons and Faculty in each department of your school", "See the subjects you handle yourself (for example general education or major subjects)", "Forward or decline the resignation of a Chairperson or Faculty member of your school", "Submit your own resignation from the Profile page (goes to IMS Personnel)", "Attendance tab: the attendance records and weekly counts of your school", "Approve or decline the leave, official business and early dismissal requests forwarded by your Chairpersons, with remarks (Home tab)", "Requests tab: send your own leave, official business or early dismissal requests (IMS Personnel approve them)" },
            Restricted: new[] { "Day-to-day attendance logging" })
    };
}
