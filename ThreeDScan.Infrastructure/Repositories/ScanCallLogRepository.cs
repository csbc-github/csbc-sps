using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>掃描 API 呼叫紀錄資料庫存取（Dapper）。只 INSERT。</summary>
public sealed class ScanCallLogRepository : IScanCallLogRepository
{
    private const string InsertSql = """
            INSERT INTO scancalllog (
                timestamp, traceid, action, scannerid, jobid, taskid,
                seq, success, errorcode, errormessage, requestjson, responsejson,
                pointcloudpath, pointcloudsha256, zippath, zipsha256)
            VALUES (
                @Timestamp, @TraceId, @Action, @ScannerId, @JobId, @TaskId,
                @Seq, @Success, @ErrorCode, @ErrorMessage, @RequestJson, @ResponseJson,
                @PointCloudPath, @PointCloudSha256, @ZipPath, @ZipSha256)
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public ScanCallLogRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    /// <remarks>不更新既有列。</remarks>
    public async Task AppendAsync(ScanCallLogRecord record, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(InsertSql, record, cancellationToken: ct)).ConfigureAwait(false);
    }
}
