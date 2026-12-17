using System.Text.Json;
using System.Text.Json.Serialization;
using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>Local JSON storage for users, faculty, subjects and classrooms (app-private directory).</summary>
public sealed class JsonStorageService
{
    public const string UsersFile = "users.json";
    public const string FacultyFile = "faculty.json";
    public const string SubjectsFile = "subjects.json";
    public const string ClassroomsFile = "classrooms.json";
    public const string VerificationsFile = "verifications.json";
    public const string SchedulesFile = "schedules.json";
    public const string DutiesFile = "duties.json";
    public const string VacanciesFile = "vacancies.json";
    public const string CheckAssignmentsFile = "checkassignments.json";
    public const string RequestsFile = "requests.json";
    public const string AttendanceFile = "attendance.json";
    public const string IrregularitiesFile = "irregularities.json";
    public const string AuditFile = "audit.json";
    public const string NotificationsFile = "notifications.json";
    public const string ResignationsFile = "resignations.json";
    public const string PhotosFile = "photos.json";
    public const string FormRequestsFile = "formrequests.json";
    public const string RemarksFile = "remarks.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly byte[] Magic = "FMS1"u8.ToArray();
    private byte[]? _key;

    // The key lives in the phone's secure storage (Android Keystore), not beside the data.
    private async Task<byte[]> KeyAsync()
    {
        if (_key is not null) return _key;
        var saved = await SecureStorage.Default.GetAsync("fms.datakey");
        if (saved is null)
        {
            saved = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            await SecureStorage.Default.SetAsync("fms.datakey", saved);
        }
        return _key = Convert.FromBase64String(saved);
    }

    private async Task<byte[]> EncryptAsync(byte[] plain)
    {
        var result = new byte[32 + plain.Length];
        Magic.CopyTo(result, 0);
        System.Security.Cryptography.RandomNumberGenerator.Fill(result.AsSpan(4, 12));
        using var aes = new System.Security.Cryptography.AesGcm(await KeyAsync(), 16);
        aes.Encrypt(result.AsSpan(4, 12), plain, result.AsSpan(32), result.AsSpan(16, 16));
        return result;
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;

    public string DataDirectory => Path.Combine(FileSystem.AppDataDirectory, "data");
    public string PathOf(string file) => Path.Combine(DataDirectory, file);
    public bool Exists(string file) => File.Exists(PathOf(file));

    /// <summary>Creates the data folder and seeds any missing file. Safe to call repeatedly.</summary>
    public async Task InitializeAsync()
    {
        if (_initialized) return;
        await _gate.WaitAsync();
        try
        {
            if (_initialized) return;
            Directory.CreateDirectory(DataDirectory);

            if (!Exists(UsersFile))      await WriteAsync(UsersFile, await Task.Run(SeedData.Users));
            if (!Exists(FacultyFile))    await WriteAsync(FacultyFile, SeedData.Faculty());
            if (!Exists(SubjectsFile))   await WriteAsync(SubjectsFile, SeedData.Subjects());
            if (!Exists(ClassroomsFile)) await WriteAsync(ClassroomsFile, SeedData.Classrooms());
            if (!Exists(VerificationsFile)) await WriteAsync(VerificationsFile, new List<VerificationCode>());
            if (!Exists(SchedulesFile))  await WriteAsync(SchedulesFile, SeedData.Schedules());
            if (!Exists(DutiesFile))     await WriteAsync(DutiesFile, SeedData.Duties());
            if (!Exists(VacanciesFile))  await WriteAsync(VacanciesFile, SeedData.Vacancies());
            if (!Exists(CheckAssignmentsFile)) await WriteAsync(CheckAssignmentsFile, SeedData.CheckAssignments());
            if (!Exists(RequestsFile))   await WriteAsync(RequestsFile, new List<ChangeRequest>());
            if (!Exists(AttendanceFile)) await WriteAsync(AttendanceFile, new List<AttendanceLog>());
            if (!Exists(IrregularitiesFile)) await WriteAsync(IrregularitiesFile, new List<IrregularityReport>());
            if (!Exists(AuditFile))      await WriteAsync(AuditFile, new List<AuditEntry>());
            if (!Exists(NotificationsFile)) await WriteAsync(NotificationsFile, new List<AppNotification>());
            if (!Exists(ResignationsFile)) await WriteAsync(ResignationsFile, new List<ResignationRequest>());
            if (!Exists(PhotosFile)) await WriteAsync(PhotosFile, new List<ProfilePhoto>());
            if (!Exists(FormRequestsFile)) await WriteAsync(FormRequestsFile, new List<FormRequest>());
            if (!Exists(RemarksFile)) await WriteAsync(RemarksFile, new List<AttendanceRemark>());

            _initialized = true;
        }
        finally { _gate.Release(); }
    }

    public async Task<List<T>> LoadAsync<T>(string file)
    {
        var data = await File.ReadAllBytesAsync(PathOf(file));
        if (data.AsSpan().StartsWith(Magic))
        {
            // layout: magic, 12-byte nonce, 16-byte tag, cipher text
            var plain = new byte[data.Length - 32];
            using var aes = new System.Security.Cryptography.AesGcm(await KeyAsync(), 16);
            aes.Decrypt(data.AsSpan(4, 12), data.AsSpan(32), data.AsSpan(16, 16), plain);
            data = plain;
        }
        return JsonSerializer.Deserialize<List<T>>(data.AsSpan(), Options) ?? new List<T>();
    }

    public async Task SaveAsync<T>(string file, List<T> items)
    {
        await _gate.WaitAsync();
        try { await WriteAsync(file, items); }
        finally { _gate.Release(); }
    }

    // Write to a temp file then replace, so a crash never leaves a half-written JSON file.
    private async Task WriteAsync<T>(string file, List<T> items)
    {
        var path = PathOf(file);
        var temp = path + ".tmp";
        var data = JsonSerializer.SerializeToUtf8Bytes(items, Options);
        if (file is AttendanceFile or IrregularitiesFile or RemarksFile) data = await EncryptAsync(data);
        await File.WriteAllBytesAsync(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}
