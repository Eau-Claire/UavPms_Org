using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UavPms.OperationsService.Domain.Models.Monitor
{
    public class RecentDefectModel
    {
        /// <summary>
        /// ID defect (DetectedAnomaly). Giữ tên cũ vì Dashboard mở /ai-review/{inspectionId}; trước đây trường này
        /// chứa ID media nên trang chi tiết sự cố trả 404.
        /// </summary>
        public Guid InspectionId { get; set; }
        /// <summary>ID media chứa defect (ảnh / video đã upload).</summary>
        public Guid MediaId { get; set; }
        public Guid MissionId { get; set; }
        public string MissionTitle { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        public string DefectType { get; set; } = string.Empty;
        public DateTime DetectedAt { get; set; }
    }
}
