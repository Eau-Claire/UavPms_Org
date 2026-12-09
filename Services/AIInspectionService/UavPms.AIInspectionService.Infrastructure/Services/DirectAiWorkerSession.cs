using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class DirectAiWorkerSession
{
    public NpgsqlConnection? Connection { get; set; }
}

// A disconnected PostgreSQL session lost its advisory lock. Do not let EF reconnect it.
internal sealed class RejectWorkerReconnect : DbConnectionInterceptor
{
    public static readonly RejectWorkerReconnect Instance = new();

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        => throw new InvalidOperationException("AI processing lease was disconnected");

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("AI processing lease was disconnected");
}