using System;
using FluentAssertions;
using UavPms.NotificationService.Application.Common.Utilities;
using UavPms.NotificationService.Domain.Enums;
using Xunit;

namespace UavPms.NotificationService.Tests.Features.Notifications;

/// <summary>BE-REQ-228 FR-008: không còn loại thông báo "cảnh báo khẩn" do AI tự sinh.</summary>
[Trait("Spec", "BE-REQ-228")]
public class Be228NotificationTypeTests
{
    [Fact]
    [Trait("Req", "FR-008")]
    public void FR008_NotificationType_HasNoEmergencyAlert()
    {
        Enum.GetNames<NotificationType>().Should().NotContain("EmergencyAlert");
        typeof(NotificationFormatter).GetMethod("BuildEmergencyAlertTitle").Should().BeNull();
    }
}
