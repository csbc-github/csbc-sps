using Dapper;
using ThreeDScan.Domain.Models;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>掃描器拍攝群組顯示名稱資料庫存取（Dapper）。</summary>
public sealed class ScannerProgramGroupRepository : IScannerProgramGroupRepository
{
    private const string InsertSql = """
            INSERT INTO scannerprogramgroupname (
                scannerid, programno, displayname, updatedat, updatedby)
            VALUES (
                @ScannerId, @ProgramNo, @DisplayName, @UpdatedAt, @UpdatedBy)
            """;

    private const string SelectSql = """
            SELECT programno, displayname
            FROM scannerprogramgroupname
            WHERE scannerid = @scannerId
            ORDER BY programno
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public ScannerProgramGroupRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScannerProgramGroup>> GetOrCreateAsync(
        string scannerId,
        CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.OpenAsync(ct).ConfigureAwait(false);
        var select = new CommandDefinition(SelectSql, new { scannerId }, cancellationToken: ct);
        var existing = (await conn.QueryAsync<ScannerProgramGroup>(select).ConfigureAwait(false)).AsList();
        if (existing.Count >= ScannerProgramGroupDefaults.GroupCount)
        {
            return existing;
        }

        var now = DateTimeOffset.Now;
        var missing = Enumerable.Range(0, ScannerProgramGroupDefaults.GroupCount)
            .Select(i => (byte)i)
            .Where(no => existing.All(x => x.ProgramNo != no))
            .Select(no => new
            {
                ScannerId = scannerId,
                ProgramNo = no,
                DisplayName = ScannerProgramGroupDefaults.DisplayNameFor(no),
                UpdatedAt = now,
                UpdatedBy = "system",
            })
            .ToList();

        await using (var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false))
        {
            // 其他行程可能同時補建，已存在的略過。
            await conn.ExecuteAsync(new CommandDefinition(
                InsertSql + " ON CONFLICT (scannerid, programno) DO NOTHING",
                missing,
                tx,
                cancellationToken: ct)).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        return (await conn.QueryAsync<ScannerProgramGroup>(select).ConfigureAwait(false)).AsList();
    }

    /// <inheritdoc />
    public async Task UpdateDisplayNameAsync(
        string scannerId,
        byte programNo,
        string displayName,
        string? updatedBy,
        CancellationToken ct = default)
    {
        var trimmed = displayName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("群組名稱不可為空白。", nameof(displayName));

        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            InsertSql + """
                 ON CONFLICT (scannerid, programno) DO UPDATE SET
                    displayname = EXCLUDED.displayname,
                    updatedat = EXCLUDED.updatedat,
                    updatedby = EXCLUDED.updatedby
                """,
            new
            {
                ScannerId = scannerId,
                ProgramNo = programNo,
                DisplayName = trimmed,
                UpdatedAt = DateTimeOffset.Now,
                UpdatedBy = updatedBy,
            },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
