using FacultyMonitoring.Models;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace FacultyMonitoring.Services;

/// <summary>The result of choosing a file: StoredName is null when it was refused (Message says why).</summary>
public sealed record PickedFile(string? StoredName, string Message);

/// <summary>
/// Supporting documents (letters, medical certificates, photos) attached to requests and attendance remarks.
/// The file is copied into the app's own attachments folder; only its stored name is kept in the JSON data.
/// Stored name = "&lt;id&gt;_&lt;original file name&gt;", so the screens can show the original name.
/// </summary>
public sealed class AttachmentService
{
    public const int MaxPerItem = 5;
    private const long MaxBytes = 10 * 1024 * 1024;
    private static readonly string[] Allowed = { ".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx" };

    public string AttachmentDirectory => Path.Combine(FileSystem.AppDataDirectory, "attachments");
    public string PathOf(string storedName) => Path.Combine(AttachmentDirectory, Path.GetFileName(storedName));

    public static string DisplayName(string storedName)
    {
        var name = Path.GetFileName(storedName);
        var i = name.IndexOf('_');
        return i > 0 && i < name.Length - 1 ? name[(i + 1)..] : name;
    }

    public static List<AttachmentLink> Links(IEnumerable<string>? storedNames) =>
        (storedNames ?? Enumerable.Empty<string>()).Select(n => new AttachmentLink(n, DisplayName(n))).ToList();

    /// <summary>Lets the person choose a file. Null = they cancelled.</summary>
    public async Task<PickedFile?> PickAsync()
    {
        FileResult? file;
        try { file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Choose a document or photo" }); }
        catch (Exception) { return new PickedFile(null, "The file picker could not be opened on this device."); }
        if (file is null) return null;

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Allowed.Contains(ext)) return new PickedFile(null, "Choose a PDF, Word document, JPG or PNG file.");

        byte[] bytes;
        try
        {
            using var source = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBytes) return new PickedFile(null, "That file is larger than 10 MB. Choose a smaller one.");
            }
            bytes = buffer.ToArray();
        }
        catch (Exception) { return new PickedFile(null, "That file could not be read. Choose another one."); }
        if (bytes.Length == 0) return new PickedFile(null, "That file is empty. Choose another one.");

        var safe = string.Concat(Path.GetFileName(file.FileName).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '_' ? '-' : c));
        var stored = $"{ScheduleRules.NewId("D")}_{safe}";
        Directory.CreateDirectory(AttachmentDirectory);
        await File.WriteAllBytesAsync(PathOf(stored), bytes);
        return new PickedFile(stored, "");
    }

    /// <summary>Deletes a file that was attached but never sent.</summary>
    public void Discard(string storedName)
    {
        try { File.Delete(PathOf(storedName)); } catch { /* a file that cannot be deleted is harmless */ }
    }

    /// <summary>Opens the document in the phone's own viewer.</summary>
    public async Task<OperationResult> OpenAsync(string storedName)
    {
        var path = PathOf(storedName);
        if (!File.Exists(path)) return new OperationResult(false, "That file is not on this device any more.");
        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest(DisplayName(storedName), new ReadOnlyFile(path)));
            return new OperationResult(true, "");
        }
        catch (Exception) { return new OperationResult(false, "This device has no app that can open that file."); }
    }
}
