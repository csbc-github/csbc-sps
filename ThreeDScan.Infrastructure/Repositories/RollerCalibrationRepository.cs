using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>滾輪校正基準資料庫存取（Dapper）。對應表 <c>rollercalibration</c>。</summary>
public sealed class RollerCalibrationRepository : IRollerCalibrationRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public RollerCalibrationRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<RollerBaselineRecord?> GetAsync(string scannerId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<RollerBaselineRecord>(new CommandDefinition(
            "SELECT scannerid, zdistance, calibratedat, traceid FROM rollercalibration WHERE scannerid = @scannerId",
            new { scannerId = scannerId.Trim() },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
