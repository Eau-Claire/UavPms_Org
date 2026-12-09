using System.Reflection;
using UavPms.AIInspectionService.Infrastructure.Messaging;
using UavPms.Shared.Contracts.Events;

namespace UavPms.AIInspectionService.Tests.Infrastructure.Messaging;

public class RabbitMqEventPublisherTests
{
    [Fact]
    public void DirectInferencePreservesBusinessEventRoutes()
    {
        Assert.Equal(EventTopologyConstants.RoutingKeys.AiDetectionCompleted, Route(new AiDetectionCompletedEvent()));
        Assert.Equal(EventTopologyConstants.RoutingKeys.AiDetectionCompleted, Route(new DefectDetectedEvent()));
        Assert.Equal("identity.event.aianalysisstatuschangedevent", Route(new AIAnalysisStatusChangedEvent()));
    }

    private static string Route<T>(T item) where T : class
    {
        var method = typeof(RabbitMqEventPublisher).GetMethod("GetRoutingKey", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (string)method.MakeGenericMethod(typeof(T)).Invoke(null, [typeof(T).Name, item])!;
    }
}