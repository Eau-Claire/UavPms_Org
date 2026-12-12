using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace UavPms.OperationsService.API.Controllers;

internal sealed class MissionUpdateContractFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(MissionController)
            || context.MethodInfo.Name != nameof(MissionController.Update)
            || operation.RequestBody == null)
            return;

        var legacy = context.SchemaGenerator.GenerateSchema(typeof(UpdateMissionRequest), context.SchemaRepository);
        var schedule = new OpenApiSchema
        {
            Type = "object",
            AdditionalPropertiesAllowed = false,
            Required = new HashSet<string> { MissionScheduleUpdate.StartKey, MissionScheduleUpdate.EndKey },
            Properties = new Dictionary<string, OpenApiSchema>
            {
                [MissionScheduleUpdate.StartKey] = UtcTimestamp(),
                [MissionScheduleUpdate.EndKey] = UtcTimestamp()
            }
        };
        // Nhánh sửa thông tin giữ schema cũ; các khóa lịch chỉ được phép trong nhánh dời lịch.
        var information = new OpenApiSchema
        {
            AllOf = [legacy],
            Not = new OpenApiSchema
            {
                AnyOf = [
                    new OpenApiSchema { Required = new HashSet<string> { MissionScheduleUpdate.StartKey } },
                    new OpenApiSchema { Required = new HashSet<string> { MissionScheduleUpdate.EndKey } }
                ]
            }
        };
        operation.Description = "Without schedule fields, edits mission information as before. The schedule-only body reschedules a postponed mission that has not started, within its linked assessment window. On success, data contains id, preMissionAssessmentId, status, plannedStart, plannedEnd and confirmationDeadline.";
        var body = context.SchemaRepository.AddDefinition(
            "MissionUpdateRequestBody", new OpenApiSchema { OneOf = [information, schedule] });
        foreach (var media in operation.RequestBody.Content.Values)
            media.Schema = body;
    }

    private static OpenApiSchema UtcTimestamp() => new()
    {
        Type = "string",
        Format = "date-time",
        Pattern = "(Z|\\+00:00)$",
        Description = "UTC ISO 8601 timestamp with Z or +00:00."
    };
}
