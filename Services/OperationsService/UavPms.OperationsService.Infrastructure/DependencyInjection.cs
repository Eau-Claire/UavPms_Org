using UavPms.Shared.Contracts.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Messaging;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.OperationsService.Application.Common.Options;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Missions;
using UavPms.OperationsService.Application.Features.Projects;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Maintenance;
using UavPms.OperationsService.Application.Features.FlightControllers;
using UavPms.OperationsService.Application.Features.Drones;
using UavPms.OperationsService.Application.Features.Telemetry.DTOs;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.OperationsService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddInfrastructureServices(configuration);
    }

    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Truyền Connection String vào cấu hình UseNpgsql
        services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseNpgsql(
                configuration.GetConnectionString("DefaultConnection"),
                o => {
                    o.UseNetTopologySuite();
                    o.EnableRetryOnFailure(
                        maxRetryCount: 5,
                        maxRetryDelay: TimeSpan.FromSeconds(30),
                        errorCodesToAdd: null);
                });
            
            options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });

        // Đang ký Strongly-Typed Options với Validation & ValidateOnStart
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<FileStorageOptions>()
            .Bind(configuration.GetSection(FileStorageOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<MinioOptions>()
            .Bind(configuration.GetSection(MinioOptions.SectionName));
        services.AddOptions<RabbitMQOptions>()
            .Bind(configuration.GetSection(RabbitMQOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<MqttOptions>()
            .Bind(configuration.GetSection(MqttOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Đăng ký RabbitMQ Connection (conditional - fallback to NoOp)
        var rabbitHost = configuration["RabbitMQ:HostName"];
        if (!string.IsNullOrEmpty(rabbitHost))
        {
            services.AddSingleton<RabbitMqConnection>();
            services.AddScoped<IEventPublisher, RabbitMqEventPublisher>();
            services.AddHostedService<OutboxDispatcher>();
            services.AddHostedService<AiDetectionCompletedConsumer>();
        }
        else
        {
            services.AddScoped<IEventPublisher, NoOpEventPublisher>();
        }

        // Đăng ký Unit of Work và Generic Repository
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<GeographicAccessFilter>();
        services.AddScoped<IRegionScopeAuthorizer, RegionScopeAuthorizer>();
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<IUserRepository, UserRepository>();
        
        // Đăng ký các Repositories quản lý phân cấp lưới điện & tài sản
        services.AddScoped<IRegionRepository, RegionRepository>();
        services.AddScoped<ITransmissionLineRepository, TransmissionLineRepository>();
        services.AddScoped<ISpanRepository, SpanRepository>();
        
        // Đăng ký các Repositories đặc thù 
        services.AddScoped<ITowerRepository, TowerRepository>();

        services.AddScoped<IGisRepository, GisRepository>();
        services.AddScoped<IAnomalyRepository, AnomalyRepository>();
        services.AddScoped<IMaintenanceTicketRepository, MaintenanceTicketRepository>();
        services.AddScoped<IMaintenanceTicketService, MaintenanceTicketService>();
        services.AddScoped<IMissionRepository, MissionRepository>();
        services.AddScoped<IMissionLifecycleService, MissionLifecycleService>();
        services.AddScoped<IMissionRealtimeNotifier, MissionRealtimeNotifier>();
        services.AddHttpClient();
        services.AddHttpClient<AssessmentWeatherForecast>(client => client.Timeout = TimeSpan.FromSeconds(5));
        services.AddScoped<PreMissionAssessmentService>();
        services.AddScoped<IPreMissionAssessmentService, PreMissionAssessmentService>();
        services.AddScoped<IInspectionProjectService, InspectionProjectService>();
        services.AddScoped<IDroneTechnicalInspectionService, DroneTechnicalInspectionService>();
        services.AddScoped<IFlightControllerService, FlightControllerService>();
        services.AddScoped<IUavManagementService, UavManagementService>();
        services.AddScoped<IUavRepository, UavRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<IReportExportService, ReportExportService>();

        // Đăng ký Notification Repository
        services.AddScoped<INotificationRepository, NotificationRepository>();

        // Đăng ký Monitor Repository
        services.AddScoped<IMonitorRepository, MonitorRepository>();

        // Đăng ký Audit Log Repository
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();

        // Đăng ký Inspection Media Repository
        services.AddScoped<IInspectionMediaRepository, InspectionMediaRepository>();
        services.AddSingleton<InMemoryDroneLiveStateService>();
        services.AddSingleton<IDroneLiveStateService>(sp => sp.GetRequiredService<InMemoryDroneLiveStateService>());
        // Telemetry RAM-only: gói mới nhất mỗi Drone + tích lũy flight log mỗi nhiệm vụ (không ghi DB).
        services.AddSingleton<TelemetryRamStore>();
        services.AddScoped<IDroneTelemetryService, DroneTelemetryService>();
        services.AddHostedService<MqttDroneConsumer>();
        services.AddHostedService<DroneTelemetryMaintenanceJob>();

        services.AddHostedService<PreMissionAssessmentExpiryJob>();
        services.AddHostedService<SystemSettingDefaultsSeeder>();
        services.AddHostedService<DeadlineReminderJob>();

        // Đăng ký HttpContextAccessor và CurrentUserServices
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserServices, CurrentUserServices>();

        // Media lives in MinIO; URL columns store bucket/object keys rebuilt from the public base on read (plan item 2.8).
        var minio = configuration.GetSection(MinioOptions.SectionName).Get<MinioOptions>() ?? new MinioOptions();
        StorageKeys.Configure(minio.IsConfigured || !string.IsNullOrWhiteSpace(minio.PublicBaseUrl) ? minio.ResolvedPublicBaseUrl : null);

        // Đăng ký File Storage Service (MinIO khi đã cấu hình Minio:Endpoint/AccessKey/SecretKey, ngược lại dùng Local)
        if (minio.IsConfigured)
        {
            services.AddSingleton(_ => MinioFileStorageService.CreateClient(minio));
            services.AddScoped<IFileStorageService, MinioFileStorageService>();
        }
        else
        {
            services.AddScoped<IFileStorageService, LocalFileStorageService>();
        }

        services.AddScoped<ISystemSettingService, SystemSettingService>();

        return services;
    }
}
