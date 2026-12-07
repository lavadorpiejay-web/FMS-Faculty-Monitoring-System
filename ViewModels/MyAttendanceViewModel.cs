using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>
/// Faculty (and Chairperson or Dean, for their own classes): own attendance records week by week with the weekly summary,
/// and a remark (with supporting documents) about a record that looks wrong. IMS Personnel review the remark.
/// </summary>
public partial class MyAttendanceViewModel : WeekViewModelBase
{
    private readonly AttendanceReportService _reports;
    private readonly RemarkService _remarks;
    private readonly AttachmentDraft _draft;
    private string _remarkLogId = "";

    public MyAttendanceViewModel(AttendanceReportService reports, RemarkService remarks, AttachmentService files)
    {
        _reports = reports;
        _remarks = remarks;
        _draft = new AttachmentDraft(files);
    }

    public ObservableCollection<AttendanceRow> Rows { get; } = new();
    public ObservableCollection<AttachmentLink> DraftAttachments => _draft.Items;

    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isRemarkOpen;
    [ObservableProperty] private string _remarkTarget = "";
    [ObservableProperty] private string _remarkText = "";

    public override async Task LoadAsync()
    {
        var report = await _reports.GetMyWeekAsync(WeekStart);
        ApplyHeader(report);
        Rows.Clear();
        foreach (var row in report.Rows) Rows.Add(row);
        IsEmpty = Rows.Count == 0;
    }

    [RelayCommand]
    private void StartRemark(AttendanceRow? row)
    {
        if (row is null) return;
        ClearMessages();
        _draft.Clear(true);
        _remarkLogId = row.LogId;
        RemarkTarget = $"{row.Title}\n{row.Detail}\nRecorded as: {row.StatusText}";
        RemarkText = "";
        IsRemarkOpen = true;
    }

    [RelayCommand]
    private void CancelRemark()
    {
        _draft.Clear(true);
        RemarkText = "";
        IsRemarkOpen = false;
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
    private async Task SendRemarkAsync()
    {
        if (IsBusy) return;
        try
        {
            IsBusy = true;
            ClearMessages();
            var result = await _remarks.SubmitAsync(_remarkLogId, RemarkText, _draft.Names);
            Show(result);
            if (!result.Success) return;
            _draft.Clear(false);
            RemarkText = "";
            IsRemarkOpen = false;
            await LoadAsync();
        }
        finally { IsBusy = false; }
    }
}
