using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Domain.Enums;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace UavPms.OperationsService.API.Swagger;

public class ConfigureSwaggerOptions : IConfigureOptions<SwaggerGenOptions>
{
    private readonly IApiVersionDescriptionProvider _provider;

    public ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider)
    {
        _provider = provider;
    }

    public void Configure(SwaggerGenOptions options)
    {
        foreach (var description in _provider.ApiVersionDescriptions)
        {
            if (!options.SwaggerGeneratorOptions.SwaggerDocs.ContainsKey(description.GroupName))
            {
                options.SwaggerDoc(description.GroupName, CreateInfoForApiVersion(description));
            }
        }
        
        options.SchemaFilter<TargetProgressRequestSchema>();

        // Định nghĩa Schema bảo mật Bearer Token cho Swagger
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Nhập JWT Token của bạn"
        });
        
        // Yêu cầu áp dụng cấu hình bảo mật JWT cho tất cả API trên Swagger UI
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                },
                System.Array.Empty<string>()
            }
        });
    }

    public sealed class TargetProgressRequestSchema : ISchemaFilter
    {
        public void Apply(OpenApiSchema schema, SchemaFilterContext context)
        {
            if (context.Type != typeof(RecordTargetProgressRequest))
                return;

            var status = schema.Properties["status"];
            status.Enum = [new OpenApiString(nameof(MissionTargetInspectionStatus.Inspected))];
            status.Description = "Compatibility write before the mission-progress cutover. After cutover, tower writes return 409 INVALID_TARGET_STATUS. Skipped always returns 409.";
            schema.Properties["skipReason"].Description = "Legacy field, ignored.";
        }
    }

    private static OpenApiInfo CreateInfoForApiVersion(ApiVersionDescription description)
    {
        var info = new OpenApiInfo()
        {
            Title = "UavPms Web API",
            Version = description.ApiVersion.ToString(),
            Description = "Tài liệu API cho Hệ thống Giám sát Đường dây truyền tải điện UAV-PMS."
        };

        if (description.IsDeprecated)
        {
            info.Description += " [Phiên bản này đã ngưng hỗ trợ]";
        }

        return info;
    }
}
