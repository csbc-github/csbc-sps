using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>ScannerConfig 資料庫存取（Dapper）。</summary>
public sealed class ScannerConfigRepository : IScannerConfigRepository
{
    // 量測參數（expectedballdiameter 以下）傳入 null 時保留原值。
    private const string UpsertSql = """
            INSERT INTO scannerconfig (
                scannerid, refpatternx, refpatterny, refspherex, refspherey, contentsfolder,
                updatedat, updatedby, traceid, expectedballdiameter, diametertolerance, maxdiametererror,
                ballcount, datumplaneenabled, datumplanecenterx, datumplanecentery, datumplanewidth, datumplaneheight,
                datumplaneangle)
            VALUES (
                @ScannerId, @RefPatternX, @RefPatternY, @RefSphereX, @RefSphereY, @ContentsFolder,
                @UpdatedAt, @UpdatedBy, @TraceId, @ExpectedBallDiameter, @DiameterTolerance, @MaxDiameterError,
                @BallCount, @DatumPlaneEnabled, @DatumPlaneCenterX, @DatumPlaneCenterY, @DatumPlaneWidth, @DatumPlaneHeight,
                @DatumPlaneAngle)
            ON CONFLICT (scannerid) DO UPDATE SET
                refpatternx = EXCLUDED.refpatternx,
                refpatterny = EXCLUDED.refpatterny,
                refspherex = EXCLUDED.refspherex,
                refspherey = EXCLUDED.refspherey,
                contentsfolder = EXCLUDED.contentsfolder,
                updatedat = EXCLUDED.updatedat,
                updatedby = EXCLUDED.updatedby,
                traceid = EXCLUDED.traceid,
                expectedballdiameter = COALESCE(EXCLUDED.expectedballdiameter, scannerconfig.expectedballdiameter),
                diametertolerance = COALESCE(EXCLUDED.diametertolerance, scannerconfig.diametertolerance),
                maxdiametererror = COALESCE(EXCLUDED.maxdiametererror, scannerconfig.maxdiametererror),
                ballcount = COALESCE(EXCLUDED.ballcount, scannerconfig.ballcount),
                datumplaneenabled = COALESCE(EXCLUDED.datumplaneenabled, scannerconfig.datumplaneenabled),
                datumplanecenterx = COALESCE(EXCLUDED.datumplanecenterx, scannerconfig.datumplanecenterx),
                datumplanecentery = COALESCE(EXCLUDED.datumplanecentery, scannerconfig.datumplanecentery),
                datumplanewidth = COALESCE(EXCLUDED.datumplanewidth, scannerconfig.datumplanewidth),
                datumplaneheight = COALESCE(EXCLUDED.datumplaneheight, scannerconfig.datumplaneheight),
                datumplaneangle = COALESCE(EXCLUDED.datumplaneangle, scannerconfig.datumplaneangle)
            """;

    private const string SelectSql = """
            SELECT scannerid, refpatternx, refpatterny, refspherex, refspherey, contentsfolder,
                   updatedat, updatedby, traceid, expectedballdiameter, diametertolerance, maxdiametererror,
                   ballcount, datumplaneenabled, datumplanecenterx, datumplanecentery, datumplanewidth, datumplaneheight,
                   datumplaneangle
            FROM scannerconfig
            WHERE scannerid = @scannerId
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public ScannerConfigRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<ScannerConfigRecord?> GetAsync(string scannerId, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<ScannerConfigRecord>(
            new CommandDefinition(SelectSql, new { scannerId }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpsertAsync(ScannerConfigRecord record, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(UpsertSql, record, cancellationToken: ct)).ConfigureAwait(false);
    }
}
