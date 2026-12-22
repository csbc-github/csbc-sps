using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>UC-01 兩次拍攝任務資料庫存取（Dapper）。</summary>
public sealed class InstrumentCalibrationTaskRepository : IInstrumentCalibrationTaskRepository
{
    private const string InsertSql = """
            INSERT INTO instrumentcalibrationtask (
                taskid, scannerid, status, createdat, updatedat, expiresat,
                expectedx, expectedy, expectedz, ballcount, scannertofloorz, actualx,
                actualy, rmse, framejson, traceidseq1)
            VALUES (
                @TaskId, @ScannerId, @Status, @CreatedAt, @UpdatedAt, @ExpiresAt,
                @ExpectedX, @ExpectedY, @ExpectedZ, @BallCount, @ScannerToFloorZ, @ActualX,
                @ActualY, @Rmse, @FrameJson, @TraceIdSeq1)
            """;

    private const string SelectSql = """
            SELECT taskid, scannerid, status, createdat, updatedat, expiresat,
                   expectedx, expectedy, expectedz, ballcount, scannertofloorz, actualx,
                   actualy, rmse, framejson, traceidseq1
            FROM instrumentcalibrationtask
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public InstrumentCalibrationTaskRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task CreateAsync(InstrumentCalibrationTaskRecord task, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(InsertSql, task, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<InstrumentCalibrationTaskRecord?> GetAsync(string taskId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<InstrumentCalibrationTaskRecord>(new CommandDefinition(
            SelectSql + " WHERE taskid = @taskId",
            new { taskId },
            cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstrumentCalibrationTaskRecord>> ListPendingAsync(
        CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        var rows = await conn.QueryAsync<InstrumentCalibrationTaskRecord>(new CommandDefinition(
            SelectSql + " WHERE status = @status",
            new { status = InstrumentCalibrationTaskRecord.StatusPending },
            cancellationToken: ct)).ConfigureAwait(false);
        return rows.AsList();
    }

    /// <inheritdoc />
    public Task CompleteAsync(string taskId, CancellationToken ct = default)
    {
        return SetStatusAsync(taskId, InstrumentCalibrationTaskRecord.StatusCompleted, ct);
    }

    /// <inheritdoc />
    public Task ExpireAsync(string taskId, CancellationToken ct = default)
    {
        return SetStatusAsync(taskId, InstrumentCalibrationTaskRecord.StatusExpired, ct);
    }

    /// <summary>更新狀態；任務不存在時不動作。</summary>
    private async Task SetStatusAsync(string taskId, string status, CancellationToken ct)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE instrumentcalibrationtask SET status = @status, updatedat = @updatedAt WHERE taskid = @taskId",
            new { taskId, status, updatedAt = DateTimeOffset.Now },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
