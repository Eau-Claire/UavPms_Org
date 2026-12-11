using System;
using System.Threading;
using System.Threading.Tasks;

namespace UavPms.OperationsService.Application.Common.Interfaces;

/// <summary>
/// Khóa hàng nhiệm vụ trong transaction khi ghi media gốc để tuần tự hóa với luồng Complete (BE-REQ-218 FR-002).
/// </summary>
public interface IOriginalMediaWriteGate
{
    Task ExecuteAsync(Guid missionId, Func<CancellationToken, Task> persistAsync, CancellationToken cancellationToken = default);
}
