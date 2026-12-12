using FluentAssertions;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Common;

/// <summary>Giờ hiển thị cho người dùng = UTC+7; DB vẫn lưu UTC.</summary>
public sealed class VietnamTimeTests
{
    [Fact]
    public void Format_ShiftsUtcBySevenHours_AcrossMidnight()
    {
        var utc = new DateTime(2026, 12, 12, 17, 30, 0, DateTimeKind.Utc);

        VietnamTime.Format(utc).Should().Be("13/12/2026 00:30");
        VietnamTime.Format(utc, "yyyyMMdd").Should().Be("20261213");
    }

    [Fact]
    public void Format_TreatsUnspecifiedAsUtc_AndNullStaysNull()
    {
        var fromDb = new DateTime(2026, 12, 12, 8, 55, 0, DateTimeKind.Unspecified);

        VietnamTime.Format(fromDb).Should().Be("12/12/2026 15:55");
        VietnamTime.Format((DateTime?)null).Should().BeNull();
    }
}
