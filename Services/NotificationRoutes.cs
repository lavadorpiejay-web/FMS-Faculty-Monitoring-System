using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>
/// Where tapping a notification takes the person: the page where they can act on it or see what it is about.
///   Approvals (a request, a remark, a resignation, a photo) wait on the Home tab, where the cards are.
///   Faculty and Chairperson: the result of a request opens the Requests tab; a weekly summary or the result of a remark opens the Attendance tab.
///   Chairperson and Dean: a Faculty remark opens the Attendance tab (the remark shows under its record).
/// Request ids start with F- (leave, official business, early dismissal), C- (classroom or schedule change), R- (attendance remark),
/// weekly- (weekly summary notice).
/// </summary>
public static class NotificationRoutes
{
    public static string For(UserRole role, AppNotification n)
    {
        var id = n.RequestId ?? "";
        var isAttendance = id.StartsWith("weekly-", StringComparison.Ordinal) || id.StartsWith("R-", StringComparison.Ordinal);
        var isRequest = id.StartsWith("F-", StringComparison.Ordinal) || id.StartsWith("C-", StringComparison.Ordinal);
        var ownResult = n.Category == NotificationService.ForRequester;
        var home = RolePolicy.HomeRoute(role);

        return role switch
        {
            UserRole.Faculty => isAttendance ? "//FacultyAttendance" : isRequest ? "//FacultyRequests" : home,
            UserRole.Chairperson =>
                n.Category == NotificationService.ForRemark || (ownResult && isAttendance) ? "//ChairpersonAttendance"
                : ownResult && isRequest ? "//ChairpersonRequests" : home,
            UserRole.Dean =>
                n.Category == NotificationService.ForRemark || (ownResult && isAttendance) ? "//DeanAttendance"
                : ownResult && isRequest ? "//DeanRequests" : home,
            _ => home
        };
    }
}
