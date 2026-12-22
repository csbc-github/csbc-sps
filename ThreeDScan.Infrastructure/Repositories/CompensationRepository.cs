using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>儀器校正補償歷程資料庫存取（Dapper）。</summary>
public sealed class CompensationRepository : ICompensationRepository
{
    private const string InsertSql = """
            INSERT INTO compensationhistory (
                scannerid, offsetx, offsety, offsetz, rmse, machinearea,
                calibratedat, operator, traceid)
            VALUES (
                @ScannerId, @OffsetX, @OffsetY, @OffsetZ, @Rmse, @MachineArea,
                @CalibratedAt, @Operator, @TraceId)
            """;

    private const string SelectLatestSql = """
            SELECT scannerid, offsetx, offsety, offsetz, rmse, machinearea,
                   calibratedat, operator, traceid
            FROM compensationhistory
            WHERE scannerid = @scannerId
            ORDER BY calibratedat DESC, id DESC
            LIMIT 1
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public CompensationRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<CompensationOffset?> GetLatestAsync(string scannerId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<CompensationOffset>(
            new CommandDefinition(SelectLatestSql, new { scannerId }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task AppendAsync(CompensationOffset offset, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(InsertSql, offset, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> HasAsync(string scannerId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM compensationhistory WHERE scannerid = @scannerId)",
            new { scannerId },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
