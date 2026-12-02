using RouterKely.Core.Storage;

namespace RouterKely.Runtime;

/// <summary>
/// What a replica observed most recently. Every replica keeps its own copy; there is no leader.
/// </summary>
public sealed class ConfigurationVersionSource
{
    private long _version;

    public ConfigurationVersionSource(long version)
    {
        _version = version;
    }

    public long Version => Interlocked.Read(ref _version);

    public void Advance(long version) => Interlocked.Exchange(ref _version, version);
}

/// <summary>
/// Detects a configuration or identity saved by another replica. Such a save is rare, so one
/// indexed <c>SELECT</c> every few seconds is the cheapest way to fan it out without a second
/// credential, a pub/sub channel or a rollout that would drop streaming responses.
/// </summary>
public sealed class ConfigurationWatcher : BackgroundService
{
    private readonly IConfigurationStore _store;
    private readonly ConfigurationVersionSource _observed;
    private readonly Func<CancellationToken, ValueTask> _onChange;
    private readonly TimeSpan _interval;
    private readonly ILogger _logger;

    public ConfigurationWatcher(
        IConfigurationStore store,
        ConfigurationVersionSource observed,
        Func<CancellationToken, ValueTask> onChange,
        TimeSpan interval,
        ILogger logger)
    {
        _store = store;
        _observed = observed;
        _onChange = onChange;
        _interval = interval;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        TimeSpan backoff = _interval;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    long version = await _store.GetVersionAsync(stoppingToken);
                    if (version != _observed.Version)
                    {
                        _logger.LogInformation("Configuration changed at {Version}; reloading.", version);
                        await _onChange(stoppingToken);
                        _observed.Advance(version);
                    }

                    backoff = _interval;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A datastore that is briefly unreachable must not stop the replicas from
                    // serving, nor turn a poll loop into a storm: back off, keep the running config.
                    _logger.LogWarning(exception, "Configuration poll failed; keeping the running configuration.");
                    await Task.Delay(backoff, stoppingToken);
                    backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, TimeSpan.FromMinutes(1).Ticks));
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
