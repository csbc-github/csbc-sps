using Dapper;
using ThreeDScan.Domain.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

namespace ThreeDScan.Infrastructure.Repositories;

/// <summary>系統鍵值設定資料庫存取（Dapper）。</summary>
public sealed class SystemConfigRepository : ISystemConfigRepository
{
    private const string InsertSql = """
            INSERT INTO systemconfig (
                configkey, configvalue, updatedat)
            VALUES (
                @ConfigKey, @ConfigValue, @UpdatedAt)
            """;

    private readonly IDbConnectionFactory _connectionFactory;

    /// <summary>建立倉儲。</summary>
    /// <param name="connectionFactory">資料庫連線工廠。</param>
    public SystemConfigRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            "SELECT configvalue FROM systemconfig WHERE configkey = @key",
            new { key },
            cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task SetAsync(string key, string value, CancellationToken ct = default)
    {
        return InsertAsync(
            key,
            value,
            " ON CONFLICT (configkey) DO UPDATE SET configvalue = EXCLUDED.configvalue, updatedat = EXCLUDED.updatedat",
            ct);
    }

    /// <inheritdoc />
    public Task EnsureMissingAsync(string key, string defaultValue, CancellationToken ct = default)
    {
        return InsertAsync(key, defaultValue, " ON CONFLICT (configkey) DO NOTHING", ct);
    }

    /// <summary>新增設定，鍵已存在時依 <paramref name="onConflict"/> 處理。</summary>
    private async Task InsertAsync(string key, string value, string onConflict, CancellationToken ct)
    {
        await using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            InsertSql + onConflict,
            new { ConfigKey = key, ConfigValue = value, UpdatedAt = DateTimeOffset.Now },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
