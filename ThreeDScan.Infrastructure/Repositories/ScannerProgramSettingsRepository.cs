using System.Security.Cryptography;
using Dapper;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>掃描器拍攝參數 Blob 與歷程資料庫存取（Dapper）。</summary>
public sealed class ScannerProgramSettingsRepository : IScannerProgramSettingsRepository
{
    private const string InsertHistorySql = """
            INSERT INTO scannerprogramsettingshistory (
                scannerid, programno, settingsblob, settingshash, savedat, updatedby,
                traceid, source)
            VALUES (
                @ScannerId, @ProgramNo, @SettingsBlob, @SettingsHash, @UpdatedAt, @UpdatedBy,
                @TraceId, @Source)
            """;

    private const string UpsertSql = """
            INSERT INTO scannerprogramsettings (
                scannerid, programno, settingsblob, settingshash, updatedat, updatedby,
                traceid, source)
            VALUES (
                @ScannerId, @ProgramNo, @SettingsBlob, @SettingsHash, @UpdatedAt, @UpdatedBy,
                @TraceId, @Source)
            ON CONFLICT (scannerid, programno) DO UPDATE SET
                settingsblob = EXCLUDED.settingsblob,
                settingshash = EXCLUDED.settingshash,
                updatedat = EXCLUDED.updatedat,
                updatedby = EXCLUDED.updatedby,
                traceid = EXCLUDED.traceid,
                source = EXCLUDED.source
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public ScannerProgramSettingsRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<byte[]?> GetBlobAsync(string scannerId, byte programNo, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<byte[]>(new CommandDefinition(
            "SELECT settingsblob FROM scannerprogramsettings WHERE scannerid = @scannerId AND programno = @programNo",
            new { scannerId, programNo },
            cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>歷程與目前值在同一個交易寫入。</remarks>
    public async Task UpsertWithHistoryAsync(
        string scannerId,
        byte programNo,
        byte[] settingsBlob,
        string source,
        string? updatedBy,
        string traceId,
        CancellationToken ct = default)
    {
        var row = new
        {
            ScannerId = scannerId,
            ProgramNo = programNo,
            SettingsBlob = settingsBlob,
            SettingsHash = SHA256.HashData(settingsBlob),
            UpdatedAt = DateTimeOffset.Now,
            UpdatedBy = updatedBy,
            TraceId = traceId,
            Source = source,
        };

        await using var conn = _connectionFactory.CreateConnection();
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(InsertHistorySql, row, tx, cancellationToken: ct)).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(UpsertSql, row, tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
