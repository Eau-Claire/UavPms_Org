using Microsoft.Extensions.Http.Resilience;
using Polly;
using UavPms.Shared.Contracts.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Messaging;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.AIInspectionService.Application.Common.Options;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddInfrastructureServices(configuration);
    }

    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ModalOptions>().Configure(options =>
        {
            // Process environment only: never bind checked-in Modal credentials.
            options.Url = Environment.GetEnvironmentVariable("Modal__Url");
            options.Key = Environment.GetEnvironmentVariable("Modal__Key");
            options.Secret = Environment.GetEnvironmentVariable("Modal__Secret");
        });
        services.AddHttpClient<IDefectDetector, ModalDefectDetector>(client =>
        {
            // Also bound response buffering after the inner pipeline returns headers.
            client.Timeout = TimeSpan.FromSeconds(135);
            client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10)
            })
            .RemoveAllLoggers()
            .AddResilienceHandler("modal", pipeline =>
            {
                // Retry remains in the persisted job: one budget across every frame.
                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.75,
                    MinimumThroughput = 6,
                    SamplingDuration = TimeSpan.FromMinutes(5),
                    BreakDuration = TimeSpan.FromSeconds(30)
                });
                pipeline.AddTimeout(TimeSpan.FromSeconds(130));
            });
        services.AddScoped<IDirectAiMediaStore, DirectAiMediaStore>();
        services.AddScoped<IDirectAiAnalysis, DirectAiAnalysis>();

        // Truyền Connection String vào cấu hình UseNpgsql
        services.AddScoped<DirectAiWorkerSession>();
        services.AddDbContext<ApplicationDbContext>((provider, options) =>
        {
            var workerConnection = provider.GetRequiredService<DirectAiWorkerSession>().Connection;
            if (workerConnection != null)
            {
                options.UseNpgsql(workerConnection, o => o.UseNetTopologySuite());
                options.AddInterceptors(RejectWorkerReconnect.Instance);
                return;
            }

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
        
        // Đăng ký RabbitMQ Connection (conditional - fallback to NoOp)
        var rabbitHost = configuration["RabbitMQ:HostName"];
        if (!string.IsNullOrEmpty(rabbitHost))
        {
            services.AddSingleton<RabbitMqConnection>();
            services.AddScoped<IEventPublisher, RabbitMqEventPublisher>();
        }
        else
        {
            services.AddScoped<IEventPublisher, NoOpEventPublisher>();
        }

        services.AddOptions<EvaluationThresholdOptions>()
            .Bind(configuration.GetSection(EvaluationThresholdOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<IInspectionEvaluationClient, LocalInspectionEvaluationClient>();
        services.AddScoped<IMissionTowerLocator, MissionTowerLocator>();
        services.AddScoped<IOriginalMediaWriteGate, OriginalMediaWriteGate>();
        services.AddScoped<ISystemSettingService, SystemSettingService>();

        // Đăng ký Unit of Work và Generic Repository
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IAnomalyRepository, AnomalyRepository>();
        services.AddScoped<IMissionRepository, MissionRepository>();
        services.AddScoped<IUavRepository, UavRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IInspectionMediaRepository, InspectionMediaRepository>();

        // Đăng ký HttpContextAccessor và CurrentUserServices
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserServices, CurrentUserServices>();

        // Bộ nhớ đệm trong RAM
        services.AddMemoryCache();


        // Media lives in MinIO; URL columns store bucket/object keys rebuilt from the public base on read (plan item 2.8).
        services.AddOptions<MinioOptions>().Bind(configuration.GetSection(MinioOptions.SectionName));
        var minio = configuration.GetSection(MinioOptions.SectionName).Get<MinioOptions>() ?? new MinioOptions();
        StorageKeys.Configure(minio.IsConfigured || !string.IsNullOrWhiteSpace(minio.PublicBaseUrl) ? minio.ResolvedPublicBaseUrl : null);

        // Đăng ký File Storage Service (MinIO khi đã cấu hình Minio:Endpoint/AccessKey/SecretKey, ngược lại dùng Local)
        if (minio.IsConfigured)
        {
            services.AddSingleton(_ => MinioFileStorageService.CreateClient(minio));
            services.AddScoped<IFileStorageService, MinioFileStorageService>();
            services.AddScoped<IFrameGpsReader, MinioFrameGpsReader>();
        }
        else
        {
            services.AddScoped<IFileStorageService, LocalFileStorageService>();
        }
        services.AddSingleton<IMediaUrlSigner>(
            minio.IsConfigured ? new MinioMediaUrlSigner(minio) : NoOpMediaUrlSigner.Instance);
      
        return services;
    }
}
