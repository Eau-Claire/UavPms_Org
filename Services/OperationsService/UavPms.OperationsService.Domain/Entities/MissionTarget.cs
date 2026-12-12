using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

public class MissionTarget : BaseEntity
{
    public Guid MissionId { get; set; }
    public Guid TowerId { get; set; }
    public int Sequence { get; set; }

    public virtual Mission? Mission { get; set; }
    public virtual Tower? Tower { get; set; }
}
