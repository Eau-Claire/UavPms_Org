using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

public class InspectionMedia : BaseEntity
{
    public const string SourceUavFlight = "UavFlight";
    public const string SourceFieldReport = "FieldReport";
    public const string SourceManualFrame = "ManualFrame";

    public Guid? MissionId { get; set; }

    /// <summary>Nguồn media: UavFlight | FieldReport | ManualFrame (BE-REQ-203/205)</summary>
    public string Source { get; set; } = SourceUavFlight;

    /// <summary>NULL = corridor video spanning towers / tower unknown.</summary>
    public Guid? TowerId { get; set; }
    public Guid? UploadedBy { get; set; }
    public Geometry? CaptureLocation { get; set; }
    public string MediaType { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;

    /// <summary>SHA-256 hex (64 chars), unique when not null.</summary>
    public string? Checksum { get; set; }
    public long? FileSizeBytes { get; set; }
    public int? WidthPx { get; set; }
    public int? HeightPx { get; set; }

    /// <summary>Video only.</summary>
    public double? DurationSeconds { get; set; }

    /// <summary>Video only.</summary>
    public double? Fps { get; set; }
    /// <summary>Video only: lộ trình GPS đọc từ luồng phụ đề (JSON [{seconds, latitude, longitude}]), dùng gắn cột cho lỗi theo FrameTimeSeconds.</summary>
    public string? GpsTrackJson { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;

    /// <summary>Trạng thái pipeline AI: Queued | Processing | Completed | Failed | Skipped (BE-REQ-205).</summary>
    public string AiProcessingStatus { get; set; } = "Queued";

    /// <summary>Trạng thái thẩm định của Analyst: Pending | Clean | HasAnomalies (BE-REQ-205).</summary>
    public string ReviewStatus { get; set; } = "Pending";

    /// <summary>Frame cắt thủ công từ video gốc trỏ tới Id của Video cha.</summary>
    public Guid? ParentMediaId { get; set; }

    /// <summary>Mốc thời gian (giây) trên video cha nơi cắt frame.</summary>
    public double? TimestampSeconds { get; set; }

    /// <summary>Analyst/SystemAdmin gần nhất xác nhận sạch hoặc gắn lỗi thủ công.</summary>
    public Guid? ReviewedById { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public DateTime CapturedAt { get; set; } = DateTime.UtcNow;

    public virtual Mission? Mission { get; set; }
    public virtual Tower? Tower { get; set; }
    public virtual User? Uploader { get; set; }
    public virtual InspectionMedia? ParentMedia { get; set; }
    public virtual User? ReviewedBy { get; set; }
    public virtual ICollection<InspectionMedia> ChildFrames { get; set; } = new List<InspectionMedia>();

    public virtual ICollection<DetectedAnomaly> DetectedAnomalies { get; set; } = new List<DetectedAnomaly>();
    public virtual ICollection<AnomalyMedia> AnomalyMedia { get; set; } = new List<AnomalyMedia>();
    public virtual ICollection<AIAnalysisRun> AnalysisRuns { get; set; } = new List<AIAnalysisRun>();
}
