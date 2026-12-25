using FacultyMonitoring.Models;

namespace FacultyMonitoring.Services;

/// <summary>IMS Personnel: add, rename and remove core classroom records. Every change is written to the audit log.</summary>
public sealed class ClassroomService
{
    private readonly JsonStorageService _storage;
    private readonly SessionService _session;
    private readonly AuditService _audit;

    public ClassroomService(JsonStorageService storage, SessionService session, AuditService audit)
    {
        _storage = storage;
        _session = session;
        _audit = audit;
    }

    private bool IsIms => _session.Role == UserRole.ImsPersonnel;

    public async Task<List<Classroom>> ListAsync(string building, string floor) =>
        (await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile))
        .Where(r => r.Building == building && r.Floor == floor).OrderBy(r => r.RoomNo, StringComparer.OrdinalIgnoreCase).ToList();

    public async Task<OperationResult> AddAsync(string building, string floor, string roomNo)
    {
        if (!IsIms) return new(false, "Only IMS Personnel can manage classrooms.");
        roomNo = roomNo.Trim();
        if (roomNo.Length == 0) return new(false, "Enter a room name or number.");
        var plan = CampusLayout.MainCampus.FirstOrDefault(b => b.Code == building);
        if (plan is null || !plan.Floors.Any(f => f.Floor == floor)) return new(false, "Pick a building and floor that exist on campus.");
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        if (rooms.Any(r => r.Building == building && r.Floor == floor && string.Equals(r.RoomNo, roomNo, StringComparison.OrdinalIgnoreCase)))
            return new(false, $"{roomNo} already exists on {building} floor {floor}.");
        var next = rooms.Select(r => int.TryParse(r.Id.Replace("R-", ""), out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        rooms.Add(new Classroom { Id = $"R-{next:000}", Campus = AcademicCatalog.DefaultCampus, Building = building, Floor = floor, RoomNo = roomNo });
        await _storage.SaveAsync(JsonStorageService.ClassroomsFile, rooms);
        await _audit.LogAsync("Classroom added", $"{building} floor {floor}, room {roomNo}");
        return new(true, $"Added {roomNo}.");
    }

    public async Task<OperationResult> RenameAsync(string id, string roomNo)
    {
        if (!IsIms) return new(false, "Only IMS Personnel can manage classrooms.");
        roomNo = roomNo.Trim();
        if (roomNo.Length == 0) return new(false, "Enter a room name or number.");
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var i = rooms.FindIndex(r => r.Id == id);
        if (i < 0) return new(false, "That classroom no longer exists.");
        var old = rooms[i];
        if (rooms.Any(r => r.Id != id && r.Building == old.Building && r.Floor == old.Floor && string.Equals(r.RoomNo, roomNo, StringComparison.OrdinalIgnoreCase)))
            return new(false, $"{roomNo} already exists on this floor.");
        rooms[i] = old with { RoomNo = roomNo };
        await _storage.SaveAsync(JsonStorageService.ClassroomsFile, rooms);
        await _audit.LogAsync("Classroom renamed", $"{old.Building} floor {old.Floor}: {old.RoomNo} is now {roomNo}");
        return new(true, $"Renamed to {roomNo}.");
    }

    public async Task<OperationResult> RemoveAsync(string id)
    {
        if (!IsIms) return new(false, "Only IMS Personnel can manage classrooms.");
        var rooms = await _storage.LoadAsync<Classroom>(JsonStorageService.ClassroomsFile);
        var room = rooms.FirstOrDefault(r => r.Id == id);
        if (room is null) return new(false, "That classroom no longer exists.");
        var used = (await _storage.LoadAsync<ClassSchedule>(JsonStorageService.SchedulesFile)).Count(s => s.ClassroomId == id);
        var requested = (await _storage.LoadAsync<ChangeRequest>(JsonStorageService.RequestsFile)).Count(r => r.ProposedClassroomId == id);
        if (used > 0) return new(false, $"{room.RoomNo} is used by {used} class schedule(s). Move those classes to another room first.");
        if (requested > 0) return new(false, $"{room.RoomNo} is named in {requested} change request(s), so it can't be removed.");
        rooms.Remove(room);
        await _storage.SaveAsync(JsonStorageService.ClassroomsFile, rooms);
        await _audit.LogAsync("Classroom removed", $"{room.Building} floor {room.Floor}, room {room.RoomNo}");
        return new(true, $"Removed {room.RoomNo}.");
    }
}
