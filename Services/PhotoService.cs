using FacultyMonitoring.Models;
using Microsoft.Maui.Media;

namespace FacultyMonitoring.Services;

/// <summary>
/// Profile photos. Everyone uploads their own; IMS Personnel compare it with the hard-copy records and verify or reject it.
/// READS Scholars only ever see VERIFIED photos (they use them to recognize who is in a room).
/// </summary>
public sealed class PhotoService
{
    private const long MaxBytes = 5 * 1024 * 1024;
    private static readonly string[] Allowed = { ".jpg", ".jpeg", ".png" };

    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly NotificationService _notifications;
    private readonly AuditService _audit;
    private Dictionary<string, string> _verified = new();

    public PhotoService(JsonStorageService storage, SessionService session, NotificationService notifications, AuditService audit)
    {
        _storage = storage;
        _session = session;
        _notifications = notifications;
        _audit = audit;
    }

    public string PhotoDirectory => Path.Combine(FileSystem.AppDataDirectory, "photos");
    private string FullPath(string fileName) => Path.Combine(PhotoDirectory, fileName);
    private static OperationResult Fail(string message) => new(false, message);
    private UserAccount? Ims => _session.CurrentUser is { Role: UserRole.ImsPersonnel } u ? u : null;

    /// <summary>Reloads which people have a verified photo. Call before showing photos, then use VerifiedPath.</summary>
    public async Task RefreshAsync()
    {
        await _storage.InitializeAsync();
        var all = await _storage.LoadAsync<ProfilePhoto>(JsonStorageService.PhotosFile);
        // IMS Personnel are the ones who verify photos, so their own photos need no verification.
        var ims = (await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile)).Where(u => u.Role == UserRole.ImsPersonnel).Select(u => u.Id).ToHashSet();
        _verified = all.Where(p => (p.Status == PhotoStatus.Verified || (p.Status == PhotoStatus.Pending && ims.Contains(p.UserId))) && File.Exists(FullPath(p.FileName)))
            .GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => FullPath(g.Last().FileName));
    }

    /// <summary>The verified photo file of a person, or null when they have none (or it is not verified).</summary>
    public string? VerifiedPath(string? userId) =>
        !string.IsNullOrEmpty(userId) && _verified.TryGetValue(userId, out var path) ? path : null;

    // ------------------------------------------------------------------ the person's own photo

    public async Task<MyPhoto> GetMineAsync()
    {
        var me = _session.CurrentUser;
        if (me is null) return new MyPhoto(null, "");
        await _storage.InitializeAsync();
        var all = await _storage.LoadAsync<ProfilePhoto>(JsonStorageService.PhotosFile);
        var mine = all.FirstOrDefault(p => p.UserId == me.Id);
        if (mine is null) return new MyPhoto(null, "");
        var path = FullPath(mine.FileName);
        return new MyPhoto(mine, File.Exists(path) ? path : "");
    }

    /// <summary>Opens the photo picker and saves the chosen picture as the person's photo, waiting for IMS Personnel to check it. Null = the person cancelled.</summary>
    public async Task<OperationResult?> ChooseMineAsync()
    {
        var me = _session.CurrentUser;
        if (me is null) return Fail("Sign in first.");

        FileResult? file;
        try { file = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "Choose your photo" }); }
        catch (Exception) { return Fail("The photo picker could not be opened on this device."); }
        if (file is null) return null;

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Allowed.Contains(ext)) return Fail("Choose a JPG or PNG photo.");

        byte[] bytes;
        using (var source = await file.OpenReadAsync())
        using (var buffer = new MemoryStream())
        {
            var chunk = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBytes) return Fail("That photo is larger than 5 MB. Choose a smaller one.");
            }
            bytes = buffer.ToArray();
        }
        if (bytes.Length == 0) return Fail("That photo is empty. Choose another one.");

        await _storage.InitializeAsync();
        Directory.CreateDirectory(PhotoDirectory);
        var name = $"{me.Id}-{Guid.NewGuid():N}{ext}";
        await File.WriteAllBytesAsync(FullPath(name), bytes);

        var all = await _storage.LoadAsync<ProfilePhoto>(JsonStorageService.PhotosFile);
        var old = all.FirstOrDefault(p => p.UserId == me.Id);
        if (old is not null)
        {
            all.Remove(old);
            try { File.Delete(FullPath(old.FileName)); } catch { /* an old file that cannot be deleted is harmless */ }
        }
        var exempt = me.Role == UserRole.ImsPersonnel;
        all.Add(new ProfilePhoto
        {
            UserId = me.Id, FileName = name, Status = exempt ? PhotoStatus.Verified : PhotoStatus.Pending, UploadedUtc = DateTime.UtcNow,
            ReviewedByName = exempt ? me.FullName : "", ReviewedUtc = exempt ? DateTime.UtcNow : null
        });
        await _storage.SaveAsync(JsonStorageService.PhotosFile, all);
        await RefreshAsync();
        await _audit.LogAsync("Photo uploaded", exempt ? $"{me.FullName} (IMS Personnel) uploaded a profile photo; no verification is needed."
            : $"{me.FullName} uploaded a profile photo for IMS Personnel to check.");
        if (exempt) return new OperationResult(true, "Photo saved. IMS accounts need no photo verification.");
        return new OperationResult(true, "Photo sent. IMS Personnel will compare it with your records before READS can see it.");
    }

    // ------------------------------------------------------------------ IMS Personnel: compare with the hard copy

    public async Task<List<PhotoReview>> GetPendingForImsAsync()
    {
        var me = Ims;
        if (me is null) return new();
        await _storage.InitializeAsync();
        var all = await _storage.LoadAsync<ProfilePhoto>(JsonStorageService.PhotosFile);
        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var list = new List<PhotoReview>();
        foreach (var p in all.Where(x => x.Status == PhotoStatus.Pending && x.UserId != me.Id && users.All(u => u.Id != x.UserId || u.Role != UserRole.ImsPersonnel)).OrderBy(x => x.UploadedUtc))
        {
            var u = users.FirstOrDefault(x => x.Id == p.UserId && x.IsUsable);
            var path = FullPath(p.FileName);
            if (u is null || !File.Exists(path)) continue;
            list.Add(new PhotoReview(u.Id, u.FullName, RolePolicy.Describe(u.Role).DisplayName, u.SisId,
                AcademicCatalog.UnitLine(u.School, u.Department), path));
        }
        return list;
    }

    public Task<OperationResult> VerifyAsync(string userId) => DecideAsync(userId, true, "");
    public Task<OperationResult> RejectAsync(string userId, string reason) => DecideAsync(userId, false, reason);

    private async Task<OperationResult> DecideAsync(string userId, bool verified, string reason)
    {
        var me = Ims;
        if (me is null) return Fail("Only IMS Personnel can check photos.");
        if (userId == me.Id) return Fail("Another IMS Personnel must check your own photo.");
        reason = reason.Trim();
        if (!verified && reason.Length == 0) return Fail("Write the reason, so the person knows what to fix.");

        await _storage.InitializeAsync();
        var all = await _storage.LoadAsync<ProfilePhoto>(JsonStorageService.PhotosFile);
        var photo = all.FirstOrDefault(p => p.UserId == userId && p.Status == PhotoStatus.Pending);
        if (photo is null) return Fail("That photo is no longer waiting for a check.");

        var users = await _storage.LoadAsync<UserAccount>(JsonStorageService.UsersFile);
        var owner = users.FirstOrDefault(u => u.Id == userId);

        all[all.IndexOf(photo)] = photo with
        {
            Status = verified ? PhotoStatus.Verified : PhotoStatus.Rejected,
            ReviewedByName = me.FullName, ReviewedUtc = DateTime.UtcNow, RejectReason = verified ? "" : reason
        };
        await _storage.SaveAsync(JsonStorageService.PhotosFile, all);
        await RefreshAsync();

        var who = owner?.FullName ?? "A user";
        await _audit.LogAsync(verified ? "Photo verified" : "Photo rejected",
            $"{who}'s photo was {(verified ? "verified against the hard-copy records" : $"rejected: {reason}")}.");
        await _notifications.NotifyAsync(new AppNotification
        {
            RecipientUserId = userId, Category = NotificationService.ForRequester, RequestId = $"photo-{userId}",
            Title = verified ? "Your photo was verified" : "Your photo was rejected",
            Message = verified ? "IMS Personnel verified your photo. READS can now see it." : $"IMS Personnel rejected your photo: {reason}. Upload another one on your Profile."
        });
        return new OperationResult(true, verified ? $"{who}'s photo is verified." : $"{who}'s photo was rejected.");
    }
}
