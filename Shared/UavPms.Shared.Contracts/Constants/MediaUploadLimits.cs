namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Trần dung lượng upload (#201). Gateway Ocelot giới hạn thân request 52 MB (UavPms.ApiGateway/Program.cs),
/// trừ 2 MB phần đầu multipart còn 50 MB cho mỗi tệp. Media:MaxUploadSizeMb trong SystemSettings chỉ chỉnh trong 1..50.
/// </summary>
public static class MediaUploadLimits
{
    public const int MaxUploadSizeMb = 50;
    public const int MultipartOverheadMb = 2;
    public const long BytesPerMb = 1024L * 1024L;
    public const long MaxUploadSizeBytes = MaxUploadSizeMb * BytesPerMb;

    /// <summary>Kestrel của service phía sau Gateway phải nhận đủ request mà Gateway cho qua (mặc định chỉ ~28,6 MB).</summary>
    public const long MaxRequestBodyBytes = (MaxUploadSizeMb + MultipartOverheadMb) * BytesPerMb;
}
