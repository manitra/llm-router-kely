using RouterKely.Configuration;
using RouterKely.Core.Identity;
using RouterKely.Core.Statistics;

namespace RouterKely.Core.Storage;

/// <summary>
/// The running configuration, kept flat so a durable store can persist it one scalar column per
/// value. The nested shape the rest of the application already reads - routes, limits, the
/// environment administrator - is computed once per reload by <see cref="ToRuntime"/> and never on
/// the request path.
/// </summary>
/// <remarks>
/// The runtime bindings live here because they cannot be replaced while the process runs: the
/// listener, the upstream connection pool and the process concurrency limit are sized at startup,
/// and the statistics flush timer and retention are fixed once the pump is composed.
/// </remarks>
public sealed class StoredConfiguration
{
    public const int MaxModelRoutes = 64;

    public string ListenUrl { get; set; } = "http://127.0.0.1:8080";

    public string ClientApiKey { get; set; } = string.Empty;

    public string UpstreamBaseUrl { get; set; } = "https://api.deepseek.com/v1/";

    public string UpstreamApiKey { get; set; } = string.Empty;

    public bool UpstreamAllowInsecureLoopback { get; set; }

    public long? DailyQuotaNanoUsd { get; set; }

    public int MaxRequestBodyBytes { get; set; } = 33_554_432;

    public int MaxModelPrefixBytes { get; set; } = 65_536;

    public int? MaxConcurrentRequests { get; set; }

    public int? MaxConcurrentRequestsPerUser { get; set; }

    public int IdentityMaxUsers { get; set; } = 256;

    public int IdentityMaxKeys { get; set; } = 1_024;

    public long EnvironmentAdminUserId { get; set; } = 1;

    public long EnvironmentAdminKeyId { get; set; } = 1;

    public string EnvironmentAdminName { get; set; } = "Local Administrator";

    public string EnvironmentAdminEmail { get; set; } = "admin@localhost";

    public StoredModelRoute[] Models { get; set; } = [];

    public int FlushIntervalMilliseconds { get; set; } = 1_000;

    public int HourlyRetentionHours { get; set; } = 72;

    public int DailyRetentionDays { get; set; } = 7;

    public int EffectiveMaxConcurrentRequests => MaxConcurrentRequests ?? 256;

    public int EffectiveMaxConcurrentRequestsPerUser => MaxConcurrentRequestsPerUser ?? 32;

    /// <summary>The nested configuration the runtime composes its immutable snapshot from.</summary>
    public RouterConfiguration ToRuntime()
    {
        var models = new List<ModelConfiguration>(Models.Length);
        foreach (StoredModelRoute route in Models)
        {
            models.Add(new ModelConfiguration
            {
                Alias = route.Alias,
                UpstreamModel = route.UpstreamModel,
                InputNanoUsdPerMillion = route.InputNanoUsdPerMillion,
                CachedInputNanoUsdPerMillion = route.CachedInputNanoUsdPerMillion,
                OutputNanoUsdPerMillion = route.OutputNanoUsdPerMillion,
                MaxContextTokens = route.MaxContextTokens,
                MaxInputTokens = route.MaxInputTokens,
                MaxOutputTokens = route.MaxOutputTokens,
                SupportsReasoning = route.SupportsReasoning,
                SupportsVision = route.SupportsVision,
                ReasoningEffortLevels = route.ReasoningEffortLevels()
            });
        }

        return new RouterConfiguration
        {
            ListenUrl = ListenUrl,
            ClientApiKey = ClientApiKey,
            Upstream = new UpstreamConfiguration
            {
                BaseUrl = UpstreamBaseUrl,
                ApiKey = UpstreamApiKey,
                AllowInsecureLoopback = UpstreamAllowInsecureLoopback
            },
            Identity = new IdentityConfiguration
            {
                FilePath = string.Empty,
                MaxUsers = IdentityMaxUsers,
                MaxKeys = IdentityMaxKeys,
                EnvironmentAdminUserId = EnvironmentAdminUserId,
                EnvironmentAdminKeyId = EnvironmentAdminKeyId,
                EnvironmentAdminName = EnvironmentAdminName,
                EnvironmentAdminEmail = EnvironmentAdminEmail
            },
            Models = [.. models],
            DailyQuotaNanoUsd = DailyQuotaNanoUsd,
            Statistics = new StatisticsConfiguration
            {
                FlushIntervalMilliseconds = FlushIntervalMilliseconds,
                HourlyRetentionHours = HourlyRetentionHours,
                DailyRetentionDays = DailyRetentionDays,
                PersistenceDirectoryPath = null
            },
            MaxRequestBodyBytes = MaxRequestBodyBytes,
            MaxModelPrefixBytes = MaxModelPrefixBytes,
            MaxConcurrentRequests = MaxConcurrentRequests,
            MaxConcurrentRequestsPerUser = MaxConcurrentRequestsPerUser
        };
    }

    /// <summary>
    /// Validates every value with the rules the runtime already enforces on a composition, so a row
    /// an administrator writes by hand cannot make the next replica fail to start.
    /// </summary>
    public void Validate()
    {
        // ToRuntime always names an identity file, so the runtime validation that refuses a blank
        // one cannot fail here; every other rule - including the identity limits - is the
        // runtime's own.
        RouterConfiguration runtime = ToRuntime();
        IdentityConfiguration identity = runtime.Identity;
        runtime.Identity = identity with { FilePath = "identity" };
        runtime.Validate();
    }

    /// <summary>The settings a running process cannot pick up without a restart, with their labels.</summary>
    public static IReadOnlyList<string> RestartRequired(StoredConfiguration running, StoredConfiguration next)
    {
        List<string> fields = [];
        if (!string.Equals(running.ListenUrl, next.ListenUrl, StringComparison.Ordinal))
            fields.Add("Listen URL");
        if (running.EffectiveMaxConcurrentRequests != next.EffectiveMaxConcurrentRequests)
            fields.Add("Max concurrent requests");
        if (running.EffectiveMaxConcurrentRequestsPerUser != next.EffectiveMaxConcurrentRequestsPerUser)
            fields.Add("Max concurrent requests per user");
        if (running.FlushIntervalMilliseconds != next.FlushIntervalMilliseconds ||
            running.HourlyRetentionHours != next.HourlyRetentionHours ||
            running.DailyRetentionDays != next.DailyRetentionDays)
            fields.Add("Statistics retention, flush interval and persistence directory");
        return fields;
    }

}

/// <summary>One model route, already priced, validated and ordered.</summary>
public sealed class StoredModelRoute
{
    public int StatisticsIndex { get; set; }

    public string Alias { get; set; } = string.Empty;

    public string UpstreamModel { get; set; } = string.Empty;

    public long InputNanoUsdPerMillion { get; set; }

    public long CachedInputNanoUsdPerMillion { get; set; }

    public long OutputNanoUsdPerMillion { get; set; }

    public int? MaxContextTokens { get; set; }

    public int? MaxInputTokens { get; set; }

    public int? MaxOutputTokens { get; set; }

    public bool SupportsReasoning { get; set; }

    public bool SupportsVision { get; set; }

    /// <summary>Comma list, so the value stays a scalar a human can edit in SQL.</summary>
    public string? ReasoningEffortLevelsText { get; set; }

    public string[]? ReasoningEffortLevels()
    {
        if (ReasoningEffortLevelsText is null)
            return null;
        string[] levels = ReasoningEffortLevelsText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return levels.Length == 0 ? null : levels;
    }

    public static string? JoinLevels(string[]? levels) =>
        levels is null ? null : string.Join(", ", levels);
}
