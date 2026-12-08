using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>One of the person's own classes with a tick box (the classes a request affects).</summary>
public sealed partial class ClassChoice : ObservableObject
{
    public ClassChoice(string id, string label)
    {
        Id = id;
        Label = label;
    }

    public string Id { get; }
    public string Label { get; }

    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Faculty and Chairperson: send a Sick leave, Vacation leave, Official business or Early dismissal request (dates, affected classes, reason,
/// supporting documents) and follow every request with the approver's remarks. A Faculty member's Change of classroom / Change of schedule
/// requests (sent from the Schedule tab) are listed here too, so all requests can be followed in one place.
/// </summary>
public partial class MyRequestsViewModel : PageViewModelBase
{
    private readonly FormRequestService _forms;
    private readonly ChangeRequestService _changes;
    private readonly ScheduleService _schedules;
    private readonly SessionService _session;
    private readonly AttachmentDraft _draft;

    public MyRequestsViewModel(FormRequestService forms, ChangeRequestService changes, ScheduleService schedules,
        SessionService session, AttachmentService files)
    {
        _forms = forms;
        _changes = changes;
        _schedules = schedules;
        _session = session;
        _draft = new AttachmentDraft(files);
    }

    public ObservableCollection<RequestRow> Rows { get; } = new();
    public ObservableCollection<ClassChoice> Classes { get; } = new();
    public ObservableCollection<AttachmentLink> DraftAttachments => _draft.Items;

    public IReadOnlyList<string> Kinds { get; } = Enum.GetValues<FormKind>().Select(FormRequestService.KindText).ToList();
    public IReadOnlyList<string> TimeChoices { get; } = ScheduleRules.Times.ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEarlyDismissal))]
    [NotifyPropertyChangedFor(nameof(IsMultiDay))]
    [NotifyPropertyChangedFor(nameof(FromCaption))]
    private string? _selectedKind = FormRequestService.KindText(FormKind.SickLeave);

    [ObservableProperty] private DateTime _fromDate = DateTime.Today;
    [ObservableProperty] private DateTime _toDate = DateTime.Today;
    [ObservableProperty] private string? _dismissTime = "15:00";
    [ObservableProperty] private string _reason = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoClasses))]
    private bool _hasClasses;

    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isFaculty;
    [ObservableProperty] private string _routeText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormClosed))]
    [NotifyPropertyChangedFor(nameof(FormArrow))]
    private bool _isFormOpen;

    public bool HasNoClasses => !HasClasses;
    public bool IsFormClosed => !IsFormOpen;
    public string FormArrow => IsFormOpen ? "▼" : "▶";
    public bool IsEarlyDismissal => FormRequestService.ParseKind(SelectedKind) == FormKind.EarlyDismissal;
    public bool IsMultiDay => !IsEarlyDismissal;
    public string FromCaption => IsEarlyDismissal ? "Date" : "First day";

    public async Task LoadAsync()
    {
        var me = _session.CurrentUser;
        IsFaculty = me?.Role is UserRole.Faculty or UserRole.Chairperson;   // the two roles that send classroom and schedule changes
        RouteText = me?.Role switch
        {
            UserRole.Dean => "Your requests go to IMS Personnel for approval.",
            UserRole.Chairperson => "Your requests go to your Dean for approval.",
            _ => "Your requests go to your Chairperson for approval (to your Dean when your department has no Chairperson)."
        };

        // Classes the request may affect.
        var mine = await _schedules.GetMineAsync();
        var ticked = Classes.Where(c => c.IsSelected).Select(c => c.Id).ToHashSet();
        Classes.Clear();
        foreach (var s in mine) Classes.Add(new ClassChoice(s.Id, ScheduleRules.ScheduleLabel(s)) { IsSelected = ticked.Contains(s.Id) });
        HasClasses = Classes.Count > 0;

        // Every request of the person, newest first.
        var items = new List<(DateTime Created, RequestRow Row)>();
        foreach (var r in await _forms.GetMineAsync()) items.Add((r.CreatedUtc, FormRequestService.RowForOwner(r)));
        foreach (var c in await _changes.GetMineAsync())
        {
            var status = c.Status switch
            {
                ChangeStatus.Pending => c.ApproverRole == UserRole.Chairperson ? "Waiting for your Chairperson" : "Waiting for the Dean",
                ChangeStatus.Approved => $"Approved by {c.DecidedByName}. IMS Personnel will check it and apply it.",
                ChangeStatus.Applied => $"Approved and applied by IMS Personnel ({c.AppliedByName}).",
                _ => $"Declined by {(c.DecidedByName.Length > 0 ? c.DecidedByName : "IMS Personnel")}"
            };
            if (c.DecisionRemarks.Length > 0) status += $"\nRemarks: {c.DecisionRemarks}";
            if (c.DeclineReason.Length > 0) status += $"\nIMS Personnel: {c.DeclineReason}";
            var kind = c.Kind == ChangeKind.Room ? "Change of classroom" : "Change of schedule";
            var when = c.AffectedDate.Length > 0 ? $" on {RemarkService.DateText(c.AffectedDate)}" : "";
            items.Add((c.CreatedUtc, new RequestRow(c.Id, $"{kind}: {c.ScheduleLabel}{when}", $"{c.Summary}\nReason: {c.Reason}", status,
                AttachmentService.Links(c.Attachments))));
        }
        Rows.Clear();
        foreach (var item in items.OrderByDescending(i => i.Created)) Rows.Add(item.Row);
        IsEmpty = Rows.Count == 0;
    }

    [RelayCommand]
    private void ToggleForm()
    {
        ClearMessages();
        IsFormOpen = !IsFormOpen;
    }

    [RelayCommand]
    private async Task AttachFileAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        var error = await _draft.AddAsync();
        if (error is not null) ErrorMessage = error;
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentLink? link) => _draft.Remove(link);

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        var kind = FormRequestService.ParseKind(SelectedKind);
        if (kind is null) { ErrorMessage = "Choose the type of request."; return; }
        try
        {
            IsBusy = true;
            var ids = Classes.Where(c => c.IsSelected).Select(c => c.Id).ToList();
            var result = await _forms.SubmitAsync(kind.Value, FromDate, ToDate, DismissTime, ids, Reason, _draft.Names);
            Show(result);
            if (!result.Success) return;
            _draft.Clear(false);
            Reason = "";
            foreach (var c in Classes) c.IsSelected = false;
            IsFormOpen = false;
            await LoadAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task WithdrawAsync(RequestRow? row)
    {
        if (row is null || IsBusy) return;
        var yes = await Shell.Current.DisplayAlertAsync("Withdraw request", $"Withdraw this request?\n\n{row.Title}", "Withdraw", "Cancel");
        if (!yes) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            Show(await _forms.WithdrawAsync(row.Id));
            await LoadAsync();
        }
        finally { IsBusy = false; }
    }
}
