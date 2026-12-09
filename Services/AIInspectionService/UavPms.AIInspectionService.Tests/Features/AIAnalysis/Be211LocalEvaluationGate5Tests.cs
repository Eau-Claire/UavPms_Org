using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class Be211LocalEvaluationGate5Tests
{
    [Fact]
    public void InfrastructureRegistersInProcessEvaluationWithoutGrpc()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        services.AddInfrastructureServices(config);
        var evaluation = Assert.Single(services, item => item.ServiceType == typeof(IInspectionEvaluationClient));
        Assert.Equal("LocalInspectionEvaluationClient", evaluation.ImplementationType?.Name);
        Assert.DoesNotContain(services, item => item.ServiceType.FullName?.StartsWith("Grpc.", StringComparison.Ordinal) == true ||
            item.ServiceType.FullName?.StartsWith("UavPms.Grpc.", StringComparison.Ordinal) == true);
    }
}
