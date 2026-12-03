namespace UavPms.AIInspectionService.Application.Interfaces;

/// <summary>Đọc tọa độ in trên ảnh frame (lớp chữ của camera) bằng OCR; null khi không đọc được.</summary>
public interface IFrameGpsReader
{
    Task<FrameGps?> ReadAsync(string imageUrl, CancellationToken cancellationToken);
}

public sealed record FrameGps(double Latitude, double Longitude);
