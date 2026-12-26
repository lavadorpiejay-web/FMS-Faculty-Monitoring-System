using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>Faculty and Chairperson: see your own schedule and request a schedule change or a room change.</summary>
public partial class FacultyScheduleViewModel : PageViewModelBase
{
    private const string ScheduleKind = "Schedule change (day, time or subject)";
    private const string RoomKind = "Room change (classroom)";

    private readonly ScheduleService _schedules;
    private readonly ChangeRequestService _requests;
    private List<ClassSchedule> _mine = new();
    private List<Subject> _subjects = new();
    private Dictionary<string, Classroom> _rooms = new();
    private List<Classroom> _allRooms = new();

    private readonly AttachmentDraft _draft;

    public FacultyScheduleViewModel(ScheduleService schedules, ChangeRequestService requests, AttachmentService files)
    {
        _schedules = schedules;
        _requests = requests;
        _draft = new AttachmentDraft(files);
    }

    public ObservableCollection<AttachmentLink> DraftAttachments => _draft.Items;

    /// <summary>The date the change is needed for.</summary>
    [ObservableProperty] private string _newDays = "";
    /// <summary>The meeting days the change is needed for (comma separated day names).</summary>
    [ObservableProperty] private string _affectedDays = "";
    /// <summary>The days to offer: the Tuesday/Thursday, Monday/Wednesday/Friday or Saturday pattern the person has classes in.</summary>
    [ObservableProperty] private string _classDays = "";
    [ObservableProperty] private string _conflictText = "";

    private const string WholeText = "Whole schedule (all days of this class)";
    private const string OneDayText = "Only one day of this class";
    public IReadOnlyList<string> ScopeChoices { get; } = new[] { WholeText, OneDayText };
    [ObservableProperty] private string _scope = WholeText;
    public bool HasManyDays => ClassDays.Contains(',');
    public string NewDaysCaption => Scope == WholeText
        ? "New days (Tue and Thu, or Mon, Wed and Fri, or Sat)"
        : "New day (any day, one for each day you are changing)";
    partial void OnScopeChanged(string value) => ApplyScope();
    partial void OnClassDaysChanged(string value) => OnPropertyChanged(nameof(HasManyDays));

    private void ChooseClassDays()
    {
        var c = Chosen();
        ClassDays = c is null ? "" : string.Join(",", _mine.Where(x => x.SubjectCode == c.SubjectCode && x.Start == c.Start && x.End == c.End)
            .Select(x => x.Day).Append(c.Day).Distinct().OrderBy(d => (int)d));
        Scope = WholeText;
        ApplyScope();
    }

    // Whole schedule = every day the class meets; one day = just the day of the class that was tapped.
    private void ApplyScope()
    {
        var c = Chosen();
        AffectedDays = c is null ? "" : Scope == WholeText ? ClassDays : c.Day.ToString();
        OnPropertyChanged(nameof(NewDaysCaption));
    }
    public bool HasConflicts => ConflictText.Length > 0;

    private ClassSchedule? Chosen() => _mine.FirstOrDefault(s => ScheduleRules.ScheduleLabel(s) == SelectedClass);

    partial void OnConflictTextChanged(string value) => OnPropertyChanged(nameof(HasConflicts));
    partial void OnNewDaysChanged(string value) => _ = RefreshConflictsAsync();
    partial void OnAffectedDaysChanged(string value) => _ = RefreshConflictsAsync();
    partial void OnNewStartChanged(string? value) => _ = RefreshConflictsAsync();
    partial void OnNewEndChanged(string? value) => _ = RefreshConflictsAsync();
    partial void OnNewRoomChanged(string? value) => _ = RefreshConflictsAsync();

    private async Task RefreshConflictsAsync()
    {
        try
        {
            var c = Chosen();
            if (c is null || AffectedDays.Length == 0) { ConflictText = ""; return; }
            string? roomId = IsRoomChange && NewRoom is not null && _rooms.TryGetValue(NewRoom, out var r) ? r.Id : null;
            var list = await _requests.PreviewConflictsAsync(c.Id, AffectedDays, IsRoomChange ? "" : NewDays,
                IsRoomChange ? null : Raw(NewStart), IsRoomChange ? null : Raw(NewEnd), roomId);
            ConflictText = list.Count == 0 ? "" : "Conflicting schedules on those days:\n" + string.Join("\n", list);
        }
        catch (Exception) { ConflictText = ""; }
    }

    // The 12-hour labels shown in the pickers; the stored times stay 24-hour.
    public IReadOnlyList<string> TimeChoices12 { get; } = new[] { ScheduleRules.NoChange }.Concat(ScheduleRules.Times.Select(ScheduleRules.Pretty)).ToList();
    private static string Raw(string? shown) =>
        string.IsNullOrEmpty(shown) || shown == ScheduleRules.NoChange ? ScheduleRules.NoChange
            : ScheduleRules.Times.FirstOrDefault(t => ScheduleRules.Pretty(t) == shown) ?? ScheduleRules.NoChange;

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

    public ObservableCollection<ListRow> ScheduleRows { get; } = new();
    public ObservableCollection<ListRow> RequestRows { get; } = new();

    public IReadOnlyList<string> Kinds { get; } = new[] { ScheduleKind, RoomKind };
    public IReadOnlyList<string> DayChoices { get; } = ScheduleRules.DayChoicesWithNoChange;
    public IReadOnlyList<string> TimeChoices { get; } = ScheduleRules.TimesWithNoChange;

    [ObservableProperty] private IReadOnlyList<string> _classLabels = Array.Empty<string>();
    [ObservableProperty] private IReadOnlyList<string> _subjectChoices = new[] { ScheduleRules.NoChange };
    [ObservableProperty] private IReadOnlyList<string> _roomLabels = Array.Empty<string>();

    [ObservableProperty] private string? _selectedClass;
    [ObservableProperty] private string _selectedKind = ScheduleKind;
    [ObservableProperty] private string? _newDay = ScheduleRules.NoChange;
    [ObservableProperty] private string? _newStart = ScheduleRules.NoChange;
    [ObservableProperty] private string? _newEnd = ScheduleRules.NoChange;
    [ObservableProperty] private string? _newSubject = ScheduleRules.NoChange;
    [ObservableProperty] private string? _newRoom;
    [ObservableProperty] private string _reason = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoClasses))]
    private bool _hasClasses;

    public bool HasNoClasses => !HasClasses;

    /// <summary>The weekly timetable of the Faculty member's classes.</summary>
    [ObservableProperty] private IReadOnlyList<TimetableBlock> _timetable = Array.Empty<TimetableBlock>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoomChange))]
    private bool _isScheduleChange = true;

    public bool IsRoomChange => !IsScheduleChange;

    // The "Request a change" form stays hidden until the Faculty member taps its heading.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestArrow))]
    [NotifyPropertyChangedFor(nameof(IsRequestClosed))]
    private bool _isRequestOpen;

    public bool IsRequestClosed => !IsRequestOpen;

    public string RequestArrow => IsRequestOpen ? "▼" : "▶";

    [RelayCommand]
    private void ToggleRequest()
    {
        ClearMessages();
        IsRequestOpen = !IsRequestOpen;
    }

    partial void OnSelectedClassChanged(string? value)
    {
        OnPropertyChanged(nameof(SelectedClassText));
        ChooseClassDays();
        RebuildRoomChoices();
    }

    /// <summary>What the form shows as the chosen class. The class is chosen by tapping it under My classes.</summary>
    public string SelectedClassText => string.IsNullOrEmpty(SelectedClass)
        ? "No class chosen yet. Tap a class in the timetable above."
        : SelectedClass!;

    /// <summary>Raised after a class was chosen in the timetable, so the page can scroll to the request form.</summary>
    public event Action? ClassPicked;

    /// <summary>Tap a class block in the timetable: it becomes the class of the request and the form opens.</summary>
    [RelayCommand]
    private void PickClass(TimetableBlock? block)
    {
        var schedule = block is null ? null : _mine.FirstOrDefault(s => s.Id == block.Id);
        if (schedule is null) return;
        ClearMessages();
        SelectedClass = ScheduleRules.ScheduleLabel(schedule);
        IsRequestOpen = true;
        ClassPicked?.Invoke();
    }

    /// <summary>
    /// New-room choices: every room except the one the class already uses. A room on a floor owned by ANOTHER school is marked
    /// "(owned by SBM, needs the Dean's permission)": the request then goes to that school's Dean.
    /// </summary>
    private void RebuildRoomChoices()
    {
        var chosen = _mine.FirstOrDefault(s => ScheduleRules.ScheduleLabel(s) == SelectedClass);
        var school = chosen?.School ?? _mine.FirstOrDefault()?.School;
        var allowed = _allRooms
            .Where(r => r.Id != chosen?.ClassroomId)
            .OrderBy(r => r.Building).ThenBy(r => r.Floor).ThenBy(r => r.RoomNo)
            .ToList();
        _rooms = allowed.ToDictionary(r => CampusLayout.NeedsPermission(school, r)
            ? $"{ScheduleRules.RoomLabel(r)} ({CampusLayout.OwnerNote(r)}, needs the Dean's permission)"
            : ScheduleRules.RoomLabel(r));
        var labels = _rooms.Keys.ToList();
        if (!RoomLabels.SequenceEqual(labels)) RoomLabels = labels;
        if (NewRoom is not null && !_rooms.ContainsKey(NewRoom)) NewRoom = null;
    }

    partial void OnSelectedKindChanged(string value) => IsScheduleChange = value == ScheduleKind;

    public async Task LoadAsync()
    {
        _subjects = await _schedules.GetSubjectsAsync();
        var rooms = await _schedules.GetRoomsAsync();
        _allRooms = rooms.ToList();
        var byId = rooms.ToDictionary(r => r.Id);

        _mine = await _schedules.GetMineAsync();   // only the person's own classes, also for a Chairperson or Dean
        ScheduleRows.Clear();
        foreach (var s in _mine)
        {
            byId.TryGetValue(s.ClassroomId, out var room);
            ScheduleRows.Add(new ListRow(s.Id, $"{s.SubjectCode} - {s.SubjectTitle}",
                $"{s.Day} {ScheduleRules.Range(s.Start, s.End)} | {ScheduleRules.RoomLabel(room)}"));
        }
        HasClasses = ScheduleRows.Count > 0;
        Timetable = _mine.Select(s =>
        {
            byId.TryGetValue(s.ClassroomId, out var room);
            return new TimetableBlock(s.Id, s.Day, s.Start, s.End, $"{s.SubjectCode} {s.SubjectTitle}",
                TimeFormat.Range(s.Start, s.End), room is null ? "" : $"Room {room.Building} {room.RoomNo}", s.SubjectCode);
        }).ToList();
        var labels = _mine.Select(ScheduleRules.ScheduleLabel).ToList();
        if (!ClassLabels.SequenceEqual(labels)) ClassLabels = labels;
        RebuildRoomChoices();

        // Subjects of the Faculty member's own department can be requested.
        var dept = _mine.FirstOrDefault()?.Department ?? "";
        var subjectChoices = new[] { ScheduleRules.NoChange }.Concat(_subjects.Where(s => s.Department == dept).Select(s => s.Code)).ToList();
        if (!SubjectChoices.SequenceEqual(subjectChoices)) SubjectChoices = subjectChoices;

        RequestRows.Clear();
        foreach (var r in await _requests.GetMineAsync())
        {
            var decided = r.Status switch
            {
                ChangeStatus.Pending => r.ApproverRole == UserRole.Chairperson ? "waiting for your Chairperson"
                    : r.ApproverSchool != _mine.FirstOrDefault()?.School ? $"waiting for the Dean of the {r.ApproverSchool}" : "waiting for the Dean",
                ChangeStatus.Approved => "approved, waiting for IMS Personnel to apply it",
                ChangeStatus.Withdrawn => "withdrawn",
                _ => r.Status.ToString().ToLowerInvariant()
            };
            RequestRows.Add(new ListRow(r.Id, $"{r.ScheduleLabel} - {decided}",
                $"{(r.Kind == ChangeKind.Room ? "Room" : "Schedule")} change: {r.Summary}\nReason: {r.Reason}" + (r.DecisionRemarks.Length > 0 ? $"\nRemarks: {r.DecisionRemarks}" : "") + (r.DeclineReason.Length > 0 ? $"\nDeclined because: {r.DeclineReason}" : ""),
                r.DecidedByName.Length > 0 ? $"Decided by {r.DecidedByName}" : ""));
        }
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        var chosen = _mine.FirstOrDefault(s => ScheduleRules.ScheduleLabel(s) == SelectedClass);
        if (chosen is null) { ErrorMessage = "Choose the class you want to change."; return; }

        string? roomId = null;
        if (IsRoomChange)
        {
            if (NewRoom is null || !_rooms.TryGetValue(NewRoom, out var room)) { ErrorMessage = "Choose the new classroom."; return; }
            roomId = room.Id;
        }

        try
        {
            IsBusy = true;
            var result = await _requests.SubmitAsync(IsRoomChange ? ChangeKind.Room : ChangeKind.Schedule, chosen.Id,
                ScheduleRules.NoChange, Raw(NewStart), Raw(NewEnd), NewSubject, roomId, Reason, AffectedDays, _draft.Names, NewDays);
            Show(result);
            if (!result.Success) return;
            Reason = "";
            _draft.Clear(false);
            AffectedDays = "";
            NewDays = "";
            NewDay = NewStart = NewEnd = NewSubject = ScheduleRules.NoChange;
            NewRoom = null;
            IsRequestOpen = false;   // fold the form away; the success message and "My requests" stay visible
            await LoadAsync();
        }
        finally { IsBusy = false; }
    }
}
