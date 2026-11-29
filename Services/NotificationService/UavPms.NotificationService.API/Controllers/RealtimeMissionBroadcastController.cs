using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/notifications/realtime")]
[ApiExplorerSettings(IgnoreApi = true)]
[InternalServiceKeyAuth]
public class RealtimeMissionBroadcastController : ControllerBase
{
    private readonly IRealtimeNotificationService _realtimeNotifications;

    /// <summary>
    /// Đường HTTP dự phòng khi OperationsService không publish được RabbitMQ. Ủy quyền cho IRealtimeNotificationService
    /// (cùng service consumer RabbitMQ dùng) để hai đường phát sự kiện giống hệt nhau, không trùng.
    /// </summary>
    public RealtimeMissionBroadcastController(IRealtimeNotificationService realtimeNotifications)
    {
        _realtimeNotifications = realtimeNotifications;
    }

    [HttpPost("mission-event")]
    public async Task<IActionResult> BroadcastMissionEvent(
        [FromBody] MissionLifecycleEventDto evt,
        CancellationToken cancellationToken = default)
    {
        if (evt == null || string.IsNullOrWhiteSpace(evt.MissionId))
        {
            return BadRequest(new ApiResponse(false, "Invalid event payload or missing mission id.", ErrorCode: "INVALID_PAYLOAD"));
        }

        // Đường dự phòng khi RabbitMQ lỗi: dùng đúng logic của consumer để mỗi hành động chỉ phát 1 sự kiện
        // MissionLifecycleEvent tới các kết nối đã gộp (nhóm nhiệm vụ + nhóm cá nhân, Distinct). Thông báo cho từng người
        // đã được OperationsService lưu DB và PushNotificationsJob đẩy một lần, nên không dựng thêm payload ở đây (spec Luồng 5 mục 4).
        await _realtimeNotifications.SendMissionEventAsync(evt, cancellationToken);

        return Ok(new ApiResponse(true, "Realtime mission event broadcasted.", new { type = evt.Type }));
    }

    [HttpPost("assessment-event")]
    public async Task<IActionResult> BroadcastAssessmentEvent(
        [FromBody] AssessmentRealtimeEventDto evt,
        CancellationToken cancellationToken = default)
    {
        if (evt == null || string.IsNullOrWhiteSpace(evt.AssessmentId))
        {
            return BadRequest(new ApiResponse(false, "Invalid event payload or missing assessment id.", ErrorCode: "INVALID_PAYLOAD"));
        }

        // Cùng logic với consumer: 1 sự kiện AssessmentRealtimeEvent tới các kết nối đã gộp (Manager thuộc nhiều nhóm chỉ nhận 1 lần).
        await _realtimeNotifications.SendAssessmentEventAsync(evt, cancellationToken);

        return Ok(new ApiResponse(true, "Realtime assessment event broadcasted.", new { type = evt.Type }));
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class InternalServiceKeyAuthAttribute : Attribute, IAuthorizationFilter
{
    private const string SharedKeySetting = "InternalServices:SharedKey";
    private const string InternalKeyHeader = "X-Internal-Key";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var configuredKey = config[SharedKeySetting];
        var providedKeys = context.HttpContext.Request.Headers[InternalKeyHeader];
        if (!string.IsNullOrWhiteSpace(configuredKey) && providedKeys.Count == 1 &&
            !string.IsNullOrWhiteSpace(providedKeys[0]) && FixedTimeEquals(providedKeys[0]!, configuredKey))
        {
            return;
        }

        context.Result = new UnauthorizedObjectResult(new ApiResponse(
            false,
            "Internal service authentication required.",
            ErrorCode: "UNAUTHORIZED"));
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(a));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(b));
        return CryptographicOperations.FixedTimeEquals(providedHash, configuredHash);
    }
}
