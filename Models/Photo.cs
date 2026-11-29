namespace FacultyMonitoring.Models;

/// <summary>Pending = waiting for IMS Personnel. Verified = IMS compared it with the hard-copy records, so READS may see it. Rejected = it did not match.</summary>
public enum PhotoStatus { Pending, Verified, Rejected }

/// <summary>A person's profile photo (one per account). Saved in photos.json; the picture file is in the app's photos folder.</summary>
public sealed record ProfilePhoto
{
    public string UserId { get; init; } = "";
    public string FileName { get; init; } = "";
    public PhotoStatus Status { get; init; }
    public DateTime UploadedUtc { get; init; }
    public string ReviewedByName { get; init; } = "";
    public DateTime? ReviewedUtc { get; init; }
    public string RejectReason { get; init; } = "";
}

/// <summary>One photo waiting for IMS Personnel to compare with the person's hard-copy records.</summary>
public sealed record PhotoReview(string UserId, string Name, string RoleText, string SisId, string Unit, string PhotoPath);

/// <summary>The signed-in person's own photo: the record (null = none yet) and the picture file path ("" = none).</summary>
public sealed record MyPhoto(ProfilePhoto? Record, string Path);
