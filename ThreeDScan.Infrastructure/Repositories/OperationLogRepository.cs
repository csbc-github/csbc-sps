using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>操作稽核日誌資料庫存取（Dapper）。只 INSERT。</summary>
public sealed class OperationLogRepository : IOperationLogRepository
{
    private const string InsertSql = """
            INSERT INTO operationlog (
                timestamp, traceid, clientid, operator, action, target,
                result, errorcode, detail)
            VALUES (
                @Timestamp, @TraceId, @ClientId, @Operator, @Action, @Target,
                @Result, @ErrorCode, @Detail)
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public OperationLogRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task AppendAsync(OperationLogEntry entry, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(InsertSql, entry, cancellationToken: ct)).ConfigureAwait(false);
    }
}
