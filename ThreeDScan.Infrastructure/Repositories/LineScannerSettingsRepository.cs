using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>線掃描器兩點與 ROI 資料庫存取（Dapper）。</summary>
public sealed class LineScannerSettingsRepository : ILineScannerSettingsRepository
{
    private const string UpsertSql = """
            INSERT INTO linescannersettings (
                scannerid, calibrationfirstx, calibrationfirsty, calibrationsecondx, calibrationsecondy, roixmin,
                roixmax, roiymin, roiymax, updatedat, traceid)
            VALUES (
                @ScannerId, @CalibrationFirstX, @CalibrationFirstY, @CalibrationSecondX, @CalibrationSecondY, @RoiXMin,
                @RoiXMax, @RoiYMin, @RoiYMax, @UpdatedAt, @TraceId)
            ON CONFLICT (scannerid) DO UPDATE SET
                calibrationfirstx = EXCLUDED.calibrationfirstx,
                calibrationfirsty = EXCLUDED.calibrationfirsty,
                calibrationsecondx = EXCLUDED.calibrationsecondx,
                calibrationsecondy = EXCLUDED.calibrationsecondy,
                roixmin = EXCLUDED.roixmin,
                roixmax = EXCLUDED.roixmax,
                roiymin = EXCLUDED.roiymin,
                roiymax = EXCLUDED.roiymax,
                updatedat = EXCLUDED.updatedat,
                traceid = EXCLUDED.traceid
            """;

    private const string SelectSql = """
            SELECT scannerid, calibrationfirstx, calibrationfirsty, calibrationsecondx, calibrationsecondy, roixmin,
                   roixmax, roiymin, roiymax, updatedat, traceid
            FROM linescannersettings
            WHERE scannerid = @scannerId
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public LineScannerSettingsRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<LineScannerSettingsRecord?> GetAsync(string scannerId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<LineScannerSettingsRecord>(
            new CommandDefinition(SelectSql, new { scannerId = scannerId.Trim() }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveAsync(LineScannerSettingsRecord record, CancellationToken ct = default)
    {
        var row = new
        {
            ScannerId = record.ScannerId.Trim(),
            record.CalibrationFirstX,
            record.CalibrationFirstY,
            record.CalibrationSecondX,
            record.CalibrationSecondY,
            record.RoiXMin,
            record.RoiXMax,
            record.RoiYMin,
            record.RoiYMax,
            record.UpdatedAt,
            record.TraceId,
        };
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(UpsertSql, row, cancellationToken: ct)).ConfigureAwait(false);
    }
}
