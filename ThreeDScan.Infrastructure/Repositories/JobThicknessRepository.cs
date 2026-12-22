using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>工單兩翼厚度資料庫存取（Dapper）。對應表 <c>jobthickness</c>。</summary>
public sealed class JobThicknessRepository : IJobThicknessRepository
{
    private const string UpsertSql = """
            INSERT INTO jobthickness (
                jobid, thicknessa, thicknessb, thicknessaonlowflange, scannerid, measuredat,
                traceid)
            VALUES (
                @JobId, @ThicknessA, @ThicknessB, @ThicknessAOnLowFlange, @ScannerId, @MeasuredAt,
                @TraceId)
            ON CONFLICT (jobid) DO UPDATE SET
                thicknessa = EXCLUDED.thicknessa,
                thicknessb = EXCLUDED.thicknessb,
                thicknessaonlowflange = EXCLUDED.thicknessaonlowflange,
                scannerid = EXCLUDED.scannerid,
                measuredat = EXCLUDED.measuredat,
                traceid = EXCLUDED.traceid
            """;

    private const string SelectSql = """
            SELECT jobid, thicknessa, thicknessb, thicknessaonlowflange, scannerid, measuredat,
                   traceid
            FROM jobthickness
            WHERE jobid = @jobId
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public JobThicknessRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    /// <remarks>以主鍵 <c>JobId</c> 比對（先 Trim，區分大小寫）。找不到或空白工單號時回 <c>null</c>。</remarks>
    public async Task<JobThicknessRecord?> GetByJobIdAsync(string jobId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(jobId))
        {
            return null;
        }

        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<JobThicknessRecord>(
            new CommandDefinition(SelectSql, new { jobId = jobId.Trim() }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>無列則 INSERT；已有同一 <c>JobId</c> 則更新厚度與相關欄位。</remarks>
    public async Task UpsertAsync(JobThicknessRecord record, CancellationToken ct = default)
    {
        var row = new
        {
            JobId = record.JobId.Trim(),
            record.ThicknessA,
            record.ThicknessB,
            record.ThicknessAOnLowFlange,
            record.ScannerId,
            record.MeasuredAt,
            record.TraceId,
        };
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(UpsertSql, row, cancellationToken: ct)).ConfigureAwait(false);
    }
}
