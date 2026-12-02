using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.OperationsService.API.Controllers;

/// <summary>
/// Luật vận hành đọc được cho mọi role đã đăng nhập (FE hiển thị / kiểm tra theo DB). Chỉ trả các key trong
/// <see cref="SettingKeys.PublicKeys"/>; chỉnh sửa vẫn chỉ SystemAdmin qua <see cref="SystemSettingsController"/>.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/system-settings/public")]
[ApiVersion("1.0")]
public class PublicSystemSettingsController : ControllerBase
{
    private readonly ISystemSettingService _settingService;

    public PublicSystemSettingsController(ISystemSettingService settingService) => _settingService = settingService;

    [HttpGet]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetPublic(CancellationToken ct)
    {
        var settings = await _settingService.GetAllAsync(null, ct);
        var visible = settings.Where(s => SettingKeys.PublicKeys.Contains(s.Key)).ToList();
        return Ok(new ApiResponse(true, "Lấy cấu hình vận hành thành công", visible));
    }
}
