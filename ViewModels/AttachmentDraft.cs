using System.Collections.ObjectModel;
using FacultyMonitoring.Models;
using FacultyMonitoring.Services;

namespace FacultyMonitoring.ViewModels;

/// <summary>The documents attached to a form that has not been sent yet. Files that are removed or never sent are deleted again.</summary>
public sealed class AttachmentDraft
{
    private readonly AttachmentService _files;

    public AttachmentDraft(AttachmentService files) => _files = files;

    public ObservableCollection<AttachmentLink> Items { get; } = new();

    public IReadOnlyList<string> Names => Items.Select(i => i.FileName).ToList();

    /// <summary>Lets the person choose a file. Returns an error text, or null (added, or the person cancelled).</summary>
    public async Task<string?> AddAsync()
    {
        if (Items.Count >= AttachmentService.MaxPerItem) return $"You can attach at most {AttachmentService.MaxPerItem} documents.";
        var picked = await _files.PickAsync();
        if (picked is null) return null;
        if (picked.StoredName is null) return picked.Message;
        Items.Add(new AttachmentLink(picked.StoredName, AttachmentService.DisplayName(picked.StoredName)));
        return null;
    }

    public void Remove(AttachmentLink? link)
    {
        if (link is null) return;
        Items.Remove(link);
        _files.Discard(link.FileName);
    }

    /// <summary>Empties the list. deleteFiles = true when the form was cancelled; false once the files belong to a sent request.</summary>
    public void Clear(bool deleteFiles)
    {
        if (deleteFiles) foreach (var item in Items) _files.Discard(item.FileName);
        Items.Clear();
    }
}
