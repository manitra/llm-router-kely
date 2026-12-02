using RouterKely.Configuration;
using RouterKely.Core.Storage;
using Xunit;

namespace RouterKely.Unit.Storage;

public sealed class StoredConfigurationTests
{
    [Fact]
    public void RuntimeRoundTripKeepsEveryValueAndTheRouteOrder()
    {
        RouterConfiguration runtime = Runtime();

        StoredConfiguration stored = StoredConfigurationMapper.FromRuntime(runtime);
        RouterConfiguration back = stored.ToRuntime();

        Assert.Equal(runtime.ListenUrl, back.ListenUrl);
        Assert.Equal(runtime.ClientApiKey, back.ClientApiKey);
        Assert.Equal(runtime.Upstream.BaseUrl, back.Upstream.BaseUrl);
        Assert.Equal(runtime.DailyQuotaNanoUsd, back.DailyQuotaNanoUsd);
        Assert.Equal(runtime.MaxConcurrentRequestsPerUser, back.MaxConcurrentRequestsPerUser);
        Assert.Equal(["fast", "smart"], back.Models.Select(model => model.Alias));
        Assert.Equal(["none", "high"], back.Models[1].ReasoningEffortLevels!);
        Assert.Equal(runtime.Statistics.FlushIntervalMilliseconds, back.Statistics.FlushIntervalMilliseconds);
        Assert.Equal(runtime.Statistics.HourlyRetentionHours, back.Statistics.HourlyRetentionHours);
        Assert.Equal(runtime.Statistics.DailyRetentionDays, back.Statistics.DailyRetentionDays);
    }

    [Fact]
    public void ToRuntimeRejectsARowThatIsInvalidForTheRuntime()
    {
        StoredConfiguration stored = StoredConfigurationMapper.FromRuntime(Runtime());
        stored.Models =
        [
            new StoredModelRoute
            {
                Alias = "fast",
                UpstreamModel = "deepseek-chat",
                MaxContextTokens = 100,
                MaxOutputTokens = 200
            }
        ];

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(stored.Validate);

        Assert.Contains("MaxOutputTokens", exception.Message);
    }

    [Fact]
    public void RestartRequiredNamesOnlyTheSettingsTheProcessSizedAtStartup()
    {
        StoredConfiguration running = StoredConfigurationMapper.FromRuntime(Runtime());
        StoredConfiguration changed = StoredConfigurationMapper.FromRuntime(Runtime());
        changed.UpstreamBaseUrl = "https://api.example.com/v1";
        changed.MaxRequestBodyBytes = 2_048;
        changed.Models[0].InputNanoUsdPerMillion = 9;

        Assert.Empty(StoredConfiguration.RestartRequired(running, changed));

        changed.ListenUrl = "http://127.0.0.1:9000";
        changed.MaxConcurrentRequests = 512;
        changed.DailyRetentionDays = 30;
        IReadOnlyList<string> fields = StoredConfiguration.RestartRequired(running, changed);

        Assert.Equal(
            ["Listen URL", "Max concurrent requests", "Statistics retention, flush interval and persistence directory"],
            fields);
    }

    private static RouterConfiguration Runtime() => new()
    {
        ListenUrl = "http://127.0.0.1:18080",
        ClientApiKey = "sk-rk-admin",
        Upstream = new UpstreamConfiguration { BaseUrl = "https://api.deepseek.com/v1/", ApiKey = "sk-upstream" },
        Identity = new IdentityConfiguration { FilePath = "/tmp/identities.json" },
        Models =
        [
            new ModelConfiguration { Alias = "fast", UpstreamModel = "deepseek-chat" },
            new ModelConfiguration
            {
                Alias = "smart",
                UpstreamModel = "deepseek-reasoner",
                SupportsReasoning = true,
                ReasoningEffortLevels = ["none", "high"],
                MaxContextTokens = 1_000,
                MaxInputTokens = 800,
                MaxOutputTokens = 200
            }
        ],
        DailyQuotaNanoUsd = 5_000,
        Statistics = new StatisticsConfiguration
        {
            FlushIntervalMilliseconds = 2_000,
            HourlyRetentionHours = 24,
            DailyRetentionDays = 14
        },
        MaxRequestBodyBytes = 1_024,
        MaxModelPrefixBytes = 512,
        MaxConcurrentRequests = 256,
        MaxConcurrentRequestsPerUser = 32
    };
}
