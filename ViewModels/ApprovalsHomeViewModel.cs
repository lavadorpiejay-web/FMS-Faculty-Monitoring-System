using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>
/// Home page of the three roles that approve things.
/// Chairperson: Faculty accounts + schedule change requests of the department.
/// Dean: Chairperson accounts + classroom change requests of the school's Faculty.
/// IMS Personnel: READS Scholar accounts + approved changes waiting for their availability check and final approval.
/// Every role also sees the resignations waiting for it (Chairperson: Faculty of the department, Dean: Chairpersons and Faculty of the school,
/// IMS Personnel: the ones forwarded by the Dean, who make them official).
/// All rules stay in ApprovalService, ChangeRequestService and ResignationService; this page only shows their lists and calls them.
/// </summary>
public partial class ApprovalsHomeViewModel : PageViewModelBase
{
    private readonly ApprovalService _approvals;
    private readonly ChangeRequestService _changes;
    private readonly ResignationService _resignations;
    private readonly SessionService _session;
    private readonly PhotoService _photos;
    private readonly FormRequestService _forms;
    private readonly RemarkService _remarks;

    public ApprovalsHomeViewModel(ApprovalService approvals, ChangeRequestService changes, ResignationService resignations, SessionService session,
        PhotoService photos, FormRequestService forms, RemarkService remarks)
    {
        _forms = forms;
        _remarks = remarks;
        _approvals = approvals;
        _changes = changes;
        _resignations = resignations;
        _session = session;
        _photos = photos;
    }

    public ObservableCollection<PhotoReview> PhotoReviews { get; } = new();
    [ObservableProperty] private string _photoReviewsHeading = "Photos to check";
    [ObservableProperty] private bool _photoReviewsEmpty;

    public ObservableCollection<PendingApproval> Accounts { get; } = new();
    public ObservableCollection<RequestRow> Requests { get; } = new();
    public ObservableCollection<RequestRow> FormRequests { get; } = new();
    public ObservableCollection<RemarkRow> RemarkReviews { get; } = new();
    [ObservableProperty] private string _formRequestsHeading = "Leave and other requests";
    [ObservableProperty] private bool _formRequestsEmpty;
    [ObservableProperty] private bool _showFormRequests;
    [ObservableProperty] private string _remarkReviewsHeading = "Attendance remarks";
    [ObservableProperty] private bool _remarkReviewsEmpty;
    public ObservableCollection<ListRow> Resignations { get; } = new();

    [ObservableProperty] private string _welcome = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _accountsHeading = "Accounts waiting for approval";
    [ObservableProperty] private string _accountsExplanation = "";
    [ObservableProperty] private bool _accountsEmpty;
    [ObservableProperty] private string _requestsHeading = "Requests";
    [ObservableProperty] private string _requestsExplanation = "";
    [ObservableProperty] private string _requestsEmptyText = "";
    [ObservableProperty] private bool _requestsEmpty;
    [ObservableProperty] private string _resignationsHeading = "Resignations";
    [ObservableProperty] private string _resignationsExplanation = "";
    [ObservableProperty] private bool _resignationsEmpty;
    [ObservableProperty] private string _resignationApproveText = "Forward";
    [ObservableProperty] private string _pendingText = "";
    [ObservableProperty] private bool _hasPendingText;

    /// <summary>Chairperson and Dean approve or decline requests; IMS Personnel apply the approved ones.</summary>
    [ObservableProperty] private bool _isApprover;
    [ObservableProperty] private bool _isIms;

    /// <summary>Called when the page appears: clears old messages and reloads.</summary>
    public async Task LoadAsync()
    {
        ClearMessages();
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var role = _session.Role;
        var me = _session.CurrentUser;
        IsIms = role == UserRole.ImsPersonnel;
        IsApprover = role is UserRole.Chairperson or UserRole.Dean;
        Welcome = me is null ? "Welcome" : $"Welcome, {me.FullName}";

        // ---- Accounts waiting for approval
        var who = role is null ? "Accounts" : ApprovalService.WhatApproved(role.Value);
        AccountsExplanation = role switch
        {
            UserRole.Dean => "Chairpersons of your school who confirmed their email. They cannot sign in until you approve them.",
            UserRole.ImsPersonnel => "READS, and the Chairperson of the Center for Religious Education (CRE has no Dean), who confirmed their email. They cannot sign in until you approve them.",
            _ => "Faculty of your department who confirmed their email. They cannot sign in until you approve them."
        };
        Accounts.Clear();
        foreach (var p in await _approvals.GetPendingAsync()) Accounts.Add(p);
        AccountsEmpty = Accounts.Count == 0;
        AccountsHeading = Accounts.Count == 0 ? $"{who} accounts" : $"{who} accounts waiting ({Accounts.Count})";

        // ---- Change requests
        Requests.Clear();
        if (role == UserRole.ImsPersonnel)
        {
            RequestsExplanation = "Faculty requests already approved by a Chairperson or Dean. Check the availability, then approve them to update the master schedule, or decline them.";
            RequestsEmptyText = "No approved changes are waiting.";
            foreach (var r in await _changes.GetApprovedForImsAsync())
            {
                var by = r.ApproverRole == UserRole.Dean ? "Dean" : "Chairperson";
                var check = await _changes.GetAvailabilityNoteAsync(r);
                Requests.Add(new RequestRow(r.Id, $"{r.RequesterName}: {r.ScheduleLabel}",
                    $"{r.Summary}\nReason: {r.Reason}" + (r.AffectedDate.Length > 0 ? $"\nFor: {RemarkService.DatesText(r.AffectedDate)}" : "")
                        + $"\nApproved by {by} {r.DecidedByName}" + (r.DecisionRemarks.Length > 0 ? $" (remarks: {r.DecisionRemarks})" : "") + $"\n{check}",
                    r.Kind == ChangeKind.Room ? "Room change" : "Schedule change", AttachmentService.Links(r.Attachments)));
            }
            RequestsHeading = Requests.Count == 0 ? "Approved changes" : $"Approved changes ({Requests.Count})";

            var open = await _changes.CountOpenAsync();
            PendingText = open == 0 ? "" : open == 1
                ? "1 request is still waiting for a Chairperson or Dean."
                : $"{open} requests are still waiting for a Chairperson or Dean.";
        }
        else
        {
            var dean = role == UserRole.Dean;
            RequestsExplanation = dean
                ? "Faculty of your school asking to move a class into another room, and requests from other schools (or IMS Personnel) to use a room on a floor your school owns. After you approve a room change, IMS Personnel check the availability and give the final approval; an approved room permission saves the class straight away."
                : "Faculty of your department asking to change the day, time or subject of a class. After you approve, IMS Personnel check the availability and give the final approval.";
            RequestsEmptyText = "No requests are waiting for you.";
            foreach (var r in await _changes.GetPendingForMeAsync())
                Requests.Add(new RequestRow(r.Id, $"{r.RequesterName}: {r.ScheduleLabel}",
                    $"{r.Summary}\nReason: {r.Reason}" + (r.AffectedDate.Length > 0 ? $"\nFor: {RemarkService.DatesText(r.AffectedDate)}" : ""),
                    $"Sent {r.CreatedUtc.ToLocalTime():MMM d, h:mm tt}", AttachmentService.Links(r.Attachments)));
            var name = dean ? "Classroom requests" : "Schedule change requests";
            RequestsHeading = Requests.Count == 0 ? name : $"{name} ({Requests.Count})";
            PendingText = "";
        }
        RequestsEmpty = Requests.Count == 0;
        HasPendingText = PendingText.Length > 0;

        // ---- Resignations
        ResignationApproveText = role switch
        {
            UserRole.Chairperson => "Forward to Dean",
            UserRole.Dean => "Forward to IMS",
            _ => "Make official"
        };
        ResignationsExplanation = role switch
        {
            UserRole.Chairperson => "Faculty of your department who want to resign. Forward the resignation to your Dean, or decline it with a reason.",
            UserRole.Dean => "Chairpersons and Faculty of your school who want to resign, after their Chairperson forwarded them. Forward the resignation to IMS Personnel, or decline it with a reason.",
            _ => "Resignations forwarded by the Dean (a Dean's or a READS' own resignation comes straight to you). Making one official turns the account inactive, so the person can no longer sign in."
        };
        Resignations.Clear();
        foreach (var row in await _resignations.GetRowsForMeAsync()) Resignations.Add(row);
        ResignationsEmpty = Resignations.Count == 0;
        ResignationsHeading = Resignations.Count == 0 ? "Resignations" : $"Resignations waiting ({Resignations.Count})";

        // ---- Photos (IMS Personnel compare each one with the hard-copy records)
        PhotoReviews.Clear();
        if (role == UserRole.ImsPersonnel)
            foreach (var review in await _photos.GetPendingForImsAsync()) PhotoReviews.Add(review);
        PhotoReviewsEmpty = PhotoReviews.Count == 0;
        PhotoReviewsHeading = PhotoReviews.Count == 0 ? "Photos to check" : $"Photos to check ({PhotoReviews.Count})";

        // ---- Leave, official business and early dismissal requests (Chairperson, Dean)
        FormRequests.Clear();
        ShowFormRequests = IsApprover || IsIms;   // IMS Personnel decide the Deans' requests
        if (ShowFormRequests)
            foreach (var row in await _forms.GetPendingRowsForMeAsync()) FormRequests.Add(row);
        FormRequestsEmpty = FormRequests.Count == 0;
        FormRequestsHeading = FormRequests.Count == 0 ? "Leave and other requests" : $"Leave and other requests ({FormRequests.Count})";

        // ---- Attendance remarks from Faculty (IMS Personnel review them and the documents)
        RemarkReviews.Clear();
        if (IsIms)
            foreach (var row in await _remarks.GetPendingForImsAsync()) RemarkReviews.Add(row);
        RemarkReviewsEmpty = RemarkReviews.Count == 0;
        RemarkReviewsHeading = RemarkReviews.Count == 0 ? "Attendance remarks" : $"Attendance remarks ({RemarkReviews.Count})";

        var total = Accounts.Count + Requests.Count + Resignations.Count + PhotoReviews.Count + FormRequests.Count + RemarkReviews.Count;
        Summary = total == 0 ? "Nothing is waiting for you."
            : total == 1 ? "1 item is waiting for you." : $"{total} items are waiting for you.";
    }

    // ------------------------------------------------------------- Accounts

    [RelayCommand]
    private Task ApproveAccountAsync(PendingApproval? item) => DecideAccountAsync(item, true);

    [RelayCommand]
    private async Task DeclineAccountAsync(PendingApproval? item)
    {
        if (item is null) return;
        var yes = await Shell.Current.DisplayAlertAsync("Decline registration",
            $"Decline {item.Name}? They will have to register again.", "Decline", "Cancel");
        if (yes) await DecideAccountAsync(item, false);
    }

    private async Task DecideAccountAsync(PendingApproval? item, bool approve)
    {
        if (item is null || IsBusy) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            var (ok, text) = await _approvals.DecideAsync(item.UserId, approve);
            if (ok) SuccessMessage = text; else ErrorMessage = text;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------- Photos

    [RelayCommand]
    private async Task VerifyPhotoAsync(PhotoReview? review)
    {
        if (review is null || IsBusy) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _photos.VerifyAsync(review.UserId));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RejectPhotoAsync(PhotoReview? review)
    {
        if (review is null || IsBusy) return;
        var reason = await Shell.Current.DisplayPromptAsync("Reject photo",
            $"Why does the photo of {review.Name} not match their records? They will see this reason.", "Reject", "Cancel", "Reason", 200);
        if (reason is null) return;   // cancelled
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _photos.RejectAsync(review.UserId, reason));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------- Resignations

    /// <summary>Chairperson and Dean forward the resignation; IMS Personnel make it official (the account becomes inactive).</summary>
    [RelayCommand]
    private async Task ApproveResignationAsync(ListRow? row)
    {
        if (row is null || IsBusy) return;
        if (IsIms)
        {
            var yes = await Shell.Current.DisplayAlertAsync("Make resignation official",
                $"{row.Title}\n\nThe account becomes inactive and the person can no longer sign in. Continue?", "Make official", "Cancel");
            if (!yes) return;
        }
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _resignations.ApproveAsync(row.Id));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DeclineResignationAsync(ListRow? row)
    {
        if (row is null || IsBusy) return;
        var reason = await Shell.Current.DisplayPromptAsync("Decline resignation",
            $"Why are you declining the resignation of {row.Title}? They will see this reason.", "Decline", "Cancel", "Reason", 200);
        if (reason is null) return;   // cancelled
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _resignations.DeclineAsync(row.Id, reason));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------- Leave, official business, early dismissal

    [RelayCommand]
    private async Task ApproveFormRequestAsync(RequestRow? row)
    {
        if (row is null || IsBusy) return;
        var remarks = await Shell.Current.DisplayPromptAsync("Approve request", $"Remarks for {row.Title} (optional):", "Approve", "Cancel", "Remarks", 300);
        if (remarks is null) return;   // cancelled
        await DecideFormRequestAsync(row, true, remarks);
    }

    [RelayCommand]
    private async Task DeclineFormRequestAsync(RequestRow? row)
    {
        if (row is null || IsBusy) return;
        var remarks = await Shell.Current.DisplayPromptAsync("Decline request", $"Why are you declining {row.Title}? They will see your remarks.", "Decline", "Cancel", "Remarks", 300);
        if (remarks is null) return;   // cancelled
        await DecideFormRequestAsync(row, false, remarks);
    }

    private async Task DecideFormRequestAsync(RequestRow row, bool approve, string remarks)
    {
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _forms.DecideAsync(row.Id, approve, remarks));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------- Attendance remarks (IMS Personnel)

    /// <summary>The remark is right: choose the new status and the reason. The record is changed, and the person and the checker are told.</summary>
    [RelayCommand]
    private async Task CorrectRemarkAsync(RemarkRow? row)
    {
        if (row is null || IsBusy) return;
        var options = Enum.GetValues<AttendanceStatus>().Where(s => s != row.Recorded).Select(s => s.ToString()).ToArray();
        var choice = await Shell.Current.DisplayActionSheetAsync($"Correct the record (now {row.Recorded}) to:", "Cancel", null, options);
        if (choice is null || choice == "Cancel" || !Enum.TryParse<AttendanceStatus>(choice, out var status)) return;
        var note = await Shell.Current.DisplayPromptAsync("Correct the record",
            $"Why is the record of {row.Title} changed to {status}? The person and the checker will see this.", "Correct", "Cancel", "Reason", 300);
        if (note is null) return;   // cancelled
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _remarks.CorrectAsync(row.Id, status, note));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>The remark is read but the record stays as it was recorded.</summary>
    [RelayCommand]
    private async Task ReviewRemarkAsync(RemarkRow? row)
    {
        if (row is null || IsBusy) return;
        var response = await Shell.Current.DisplayPromptAsync("Keep the record as recorded",
            $"Your response to {row.Title} (optional, for example why the record is right). The person will see it.", "Reviewed", "Cancel", "Response", 300);
        if (response is null) return;   // cancelled
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _remarks.ReviewAsync(row.Id, response));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------- Requests

    [RelayCommand]
    private async Task ApproveRequestAsync(RequestRow? row)
    {
        if (row is null) return;
        var remarks = await Shell.Current.DisplayPromptAsync("Approve request", $"Remarks for {row.Title} (optional):", "Approve", "Cancel", "Remarks", 300);
        if (remarks is null) return;   // cancelled
        await DecideRequestAsync(row, true, remarks);
    }

    [RelayCommand]
    private async Task DeclineRequestAsync(RequestRow? row)
    {
        if (row is null) return;
        var remarks = await Shell.Current.DisplayPromptAsync("Decline request", $"Why are you declining {row.Title}? They will see your remarks.", "Decline", "Cancel", "Remarks", 300);
        if (remarks is null) return;   // cancelled
        await DecideRequestAsync(row, false, remarks);
    }

    private async Task DecideRequestAsync(RequestRow? row, bool approve, string remarks)
    {
        if (row is null || IsBusy) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _changes.DecideAsync(row.Id, approve, remarks));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>IMS Personnel: decline an approved change (for example the room is not available).</summary>
    [RelayCommand]
    private async Task ImsDeclineAsync(RequestRow? row)
    {
        if (row is null || IsBusy) return;
        var reason = await Shell.Current.DisplayPromptAsync("Decline request", $"Why are you declining {row.Title}? The Faculty member will see this reason. Nothing will be changed in the schedule.",
            "Decline", "Cancel", "Reason", 200);
        if (reason is null) return;   // cancelled
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _changes.DeclineAsync(row.Id, reason));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>IMS Personnel: give the final approval and apply an approved change to the master schedule.</summary>
    [RelayCommand]
    private async Task ApplyChangeAsync(RequestRow? row)
    {
        if (row is null || IsBusy) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _changes.ApplyAsync(row.Id));
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }
}
