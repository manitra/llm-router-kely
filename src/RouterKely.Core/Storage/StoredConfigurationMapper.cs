using RouterKely.Configuration;

namespace RouterKely.Core.Storage;

/// <summary>
/// Translates between the running configuration and the flat rows a durable store keeps, so the
/// conversion is tested once instead of once per backing store.
/// </summary>
public static class StoredConfigurationMapper
{
    public static StoredConfiguration FromRuntime(RouterConfiguration runtime) => new()
    {
        ListenUrl = runtime.ListenUrl,
        ClientApiKey = runtime.ClientApiKey,
        UpstreamBaseUrl = runtime.Upstream.BaseUrl,
        UpstreamApiKey = runtime.Upstream.ApiKey,
        UpstreamAllowInsecureLoopback = runtime.Upstream.AllowInsecureLoopback,
        DailyQuotaNanoUsd = runtime.DailyQuotaNanoUsd,
        MaxRequestBodyBytes = runtime.MaxRequestBodyBytes,
        MaxModelPrefixBytes = runtime.MaxModelPrefixBytes,
        MaxConcurrentRequests = runtime.MaxConcurrentRequests,
        MaxConcurrentRequestsPerUser = runtime.MaxConcurrentRequestsPerUser,
        IdentityMaxUsers = runtime.Identity.MaxUsers,
        IdentityMaxKeys = runtime.Identity.MaxKeys,
        EnvironmentAdminUserId = runtime.Identity.EnvironmentAdminUserId,
        EnvironmentAdminKeyId = runtime.Identity.EnvironmentAdminKeyId,
        EnvironmentAdminName = runtime.Identity.EnvironmentAdminName,
        EnvironmentAdminEmail = runtime.Identity.EnvironmentAdminEmail,
        Models = runtime.Models
            .Select((model, index) => new StoredModelRoute
            {
                StatisticsIndex = index,
                Alias = model.Alias,
                UpstreamModel = model.UpstreamModel,
                InputNanoUsdPerMillion = model.InputNanoUsdPerMillion,
                CachedInputNanoUsdPerMillion = model.CachedInputNanoUsdPerMillion,
                OutputNanoUsdPerMillion = model.OutputNanoUsdPerMillion,
                MaxContextTokens = model.MaxContextTokens,
                MaxInputTokens = model.MaxInputTokens,
                MaxOutputTokens = model.MaxOutputTokens,
                SupportsReasoning = model.SupportsReasoning,
                SupportsVision = model.SupportsVision,
                ReasoningEffortLevelsText = StoredModelRoute.JoinLevels(model.ReasoningEffortLevels)
            })
            .ToArray(),
        FlushIntervalMilliseconds = runtime.Statistics.FlushIntervalMilliseconds,
        HourlyRetentionHours = runtime.Statistics.HourlyRetentionHours,
        DailyRetentionDays = runtime.Statistics.DailyRetentionDays
    };
}
