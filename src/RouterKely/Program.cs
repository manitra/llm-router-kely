using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RouterKely.Compatibility;
using RouterKely.Configuration;
using RouterKely.Core.Authentication;
using RouterKely.Core.Identity;
using RouterKely.Core.Statistics;
using RouterKely.Core.Storage;
using RouterKely.Identity;
using RouterKely.Proxy;
using RouterKely.Runtime;
using RouterKely.Postgres;
using RouterKely.Statistics;
using RouterKely.Ui;

// An empty value counts as unset: a platform that materializes every declared variable
// (Coolify does) can hand over an empty string for a row the operator left alone, and an
// empty path would otherwise resolve to the working directory instead of the volume.
string? configuredPath = Environment.GetEnvironmentVariable("ROUTERKELY_CONFIG");
string configPath = string.IsNullOrWhiteSpace(configuredPath)
    ? FindLocalConfiguration()
    : configuredPath;
string? databaseUrl = Environment.GetEnvironmentVariable("ROUTERKELY_DATABASE");
bool usesDatabase = !string.IsNullOrWhiteSpace(databaseUrl);

RouterConfiguration configuration;
IConfigurationStore? store = null;
try
{
    if (usesDatabase)
    {
        // The database holds the configuration, the identities and the usage; the file is read
        // once, only to seed an empty instance, so a deployment needs no writable volume.
        NpgsqlDataSource dataSource = NpgsqlDataSource.Create(databaseUrl!);
        // The migrator needs the string as it was configured: Npgsql echoes a connection string
        // back with its password masked, which is right for a log and wrong for connecting.
        SchemaMigrator.Apply(databaseUrl!, NullLogger.Instance);
        var postgres = new PostgresConfigurationStore(dataSource, NullLogger.Instance);
        configuration = (await postgres.LoadAsync(configPath, CancellationToken.None)).Configuration;
        postgres.Current = configuration;
        store = postgres;
    }
    else
    {
        configuration = LocalConfigurationFile.Load(configPath).RouterKely;
    }
}
catch (Exception exception) when (exception is InvalidOperationException or NpgsqlException)
{
    // Startup failures are read by an operator in the platform's log view, so report the
    // message without a stack trace.
    Console.Error.WriteLine($"router-kely: {exception.Message}");
    return 1;
}

var builder = WebApplication.CreateSlimBuilder(args);
// The listener is bound explicitly. In a container running on the full ASP.NET runtime, a URL
// string handed to UseUrls was observed to be ignored in favour of the platform's port and a
// loopback address; an explicit listener leaves nothing to resolve.
System.Uri listenUrl = new(configuration.ListenUrl);
builder.WebHost.ConfigureKestrel(options => options.Listen(
    listenUrl.IsLoopback ? System.Net.IPAddress.Loopback : System.Net.IPAddress.Any,
    listenUrl.Port));

var handler = new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.None,
    UseCookies = false,
    ActivityHeadersPropagator = null,
    PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer = configuration.EffectiveMaxConcurrentRequests,
    ConnectTimeout = TimeSpan.FromSeconds(5)
};

var client = new HttpMessageInvoker(handler);

IIdentityProvider identityProvider = store?.Identities ?? new FileIdentityProvider(
    configuration.Identity.FilePath,
    configuration.Identity.MaxUsers,
    configuration.Identity.MaxKeys,
    configuration.Identity.EnvironmentAdminUserId,
    configuration.Identity.EnvironmentAdminKeyId);
IdentitySnapshot fileIdentities = await identityProvider.LoadAsync(CancellationToken.None);
var authenticator = new ApiKeyAuthenticator(
    configuration.ClientApiKey,
    RouterRuntime.CreateEnvironmentAdministrator(configuration),
    configuration.Identity.EnvironmentAdminKeyId,
    "Environment administrator",
    fileIdentities);
var inMemoryStatistics = new InMemoryStatisticsProvider(
    configuration.Statistics.HourlyRetentionHours,
    configuration.Statistics.DailyRetentionDays);
var usage = new UsageAccumulator(
    RouterRuntime.CreateRoutes(configuration),
    authenticator.Snapshot,
    configuration.EffectiveMaxConcurrentRequestsPerUser);
var runtime = new RouterRuntime(
    store,
    store is null ? configPath : null,
    identityProvider,
    authenticator,
    usage,
    configuration);
// Reads always hit the in-memory provider, which holds the live counters plus whatever startup
// restored. The durable decorator is installed on the write path only.
var compatibility = new CompatibilityService(
    authenticator,
    runtime,
    usage,
    inMemoryStatistics);

// The hosted-service factory runs when the host starts, so reassigning this variable after the
// application is built still hands the pump the durable provider - and only then, so a corrupt
// usage store fails startup before any request is served.
IStatisticsProvider pumpStatistics = inMemoryStatistics;
builder.Services.AddSingleton<IHostedService>(_ => new StatisticsPump(
    usage,
    pumpStatistics,
    TimeSpan.FromMilliseconds(configuration.Statistics.FlushIntervalMilliseconds)));

WebApplication app = builder.Build();

if (configuration.Statistics.EffectivePersistenceDirectoryPath is { } usageDirectory)
{
    var fileStatistics = new FileStatisticsProvider(
        inMemoryStatistics,
        usageDirectory,
        configuration.Statistics.DailyRetentionDays,
        app.Logger);
    IReadOnlyDictionary<long, long> restoredCostByUser;
    try
    {
        restoredCostByUser = await fileStatistics.LoadAsync(CancellationToken.None);
    }
    catch (InvalidOperationException exception)
    {
        // A damaged usage store is the operator's to repair or delete; failing fast says so plainly.
        Console.Error.WriteLine($"router-kely: {exception.Message}");
        return 1;
    }

    // Seed the current day's consumed quota so a restart cannot hand a user back a spent budget.
    usage.RestoreDailyCost(restoredCostByUser);
    pumpStatistics = fileStatistics;
}
else if (store?.Usage is PostgresStatisticsProvider postgresUsage)
{
    postgresUsage.Inner = inMemoryStatistics;
    try
    {
        usage.RestoreDailyCost(await postgresUsage.LoadAsync(
            configuration.Statistics.DailyRetentionDays,
            CancellationToken.None));
    }
    catch (NpgsqlException exception)
    {
        Console.Error.WriteLine($"router-kely: the usage store is not usable: {exception.Message}");
        return 1;
    }

    pumpStatistics = postgresUsage;
}
// The logger comes from the host, so upstream failures land in the platform's log view.
var proxy = new ProxyService(
    authenticator,
    client,
    runtime,
    usage,
    configuration.EffectiveMaxConcurrentRequests,
    app.Logger);
var identityAdmin = new IdentityAdminService(
    identityProvider,
    fileIdentities,
    runtime,
    app.Logger);

// One indexed read every few seconds per replica and nothing on a request: a save made by any
// administrator reaches every pod without a rollout that would cut a streaming response. It is
// constructed here and started below, because the service collection is already sealed by now.
ConfigurationWatcher? configurationWatcher = null;
if (store is not null)
{
    var observed = new ConfigurationVersionSource(await store.GetVersionAsync(CancellationToken.None));
    configurationWatcher = new ConfigurationWatcher(
        store,
        observed,
        async cancellationToken =>
        {
            ConfigurationEnvelope envelope = await store.LoadAsync(null, cancellationToken);
            IdentitySnapshot identities = await identityProvider.LoadAsync(cancellationToken);
            runtime.ApplyExternal(envelope, identities);
            identityAdmin.Reload(identities);
        },
        TimeSpan.FromSeconds(5),
        app.Logger);
}
var sessions = new UiSessionStore(authenticator);
var configurations = new ConfigurationAdminService(configPath);
var ui = new AdminUiService(
    authenticator,
    identityAdmin,
    configurations,
    sessions,
    runtime,
    inMemoryStatistics,
    configuration.Statistics.EffectivePersistenceDirectoryPath is not null || store?.Usage is not null,
    app.Logger);

app.MapGet("/", static () => Results.Text("Router Kely is running. Use /v1 as the OpenAI-compatible base path.\n"));
app.MapGet("/health/live", static () => Results.Text("{\"status\":\"ok\"}", "application/json"));
app.MapGet("/health/ready", static () => Results.Text("{\"status\":\"ready\"}", "application/json"));
if (string.Equals(
        Environment.GetEnvironmentVariable("ROUTERKELY_BENCHMARK_METRICS"),
        "true",
        StringComparison.OrdinalIgnoreCase))
{
    app.MapGet(
        "/internal/benchmark/allocated-bytes",
        static () => GC.GetTotalAllocatedBytes(true).ToString(CultureInfo.InvariantCulture));
}
app.MapGet("/v1/models", proxy.WriteModelsAsync);
app.MapGet("/models", proxy.WriteModelsAsync);
app.MapGet("/v1/model/info", compatibility.WriteModelInfoAsync);
app.MapGet("/model/info", compatibility.WriteModelInfoAsync);
app.MapGet("/key/info", compatibility.WriteKeyInfoAsync);
app.MapGet("/user/daily/activity", compatibility.WriteDailyActivityAsync);
app.MapPost("/v1/chat/completions", proxy.ProxyChatCompletionsAsync);
app.MapPost("/chat/completions", proxy.ProxyChatCompletionsAsync);
app.MapGet("/ui", ui.RootAsync);
app.MapGet(AdminUiService.StylesheetPath, AdminUiService.StylesheetAsync);
app.MapGet("/ui/login", ui.LoginPageAsync);
app.MapPost("/ui/login", ui.LoginAsync);
app.MapPost("/ui/logout", ui.LogoutAsync);
app.MapGet("/ui/admin/users", ui.UsersAsync);
app.MapGet("/ui/admin/users/new", ui.NewUserAsync);
app.MapGet("/ui/admin/users/{id:long}", ui.UserAsync);
app.MapPost("/ui/actions/users", ui.SaveUserAsync);
app.MapPost("/ui/actions/users/{id:long}/keys/create", ui.CreateKeyAsync);
app.MapGet("/ui/admin/config", ui.ConfigPageAsync);
app.MapGet("/ui/admin/usage", ui.UsageAsync);
app.MapPost("/ui/actions/config", ui.SaveConfigAsync);
app.MapPost(AdminUiService.ModelsActionPath, ui.EditModelsAsync);
app.MapPost("/ui/actions/keys/{id:long}/revoke", ui.RevokeKeyAsync);

if (configurationWatcher is not null)
    _ = configurationWatcher.StartAsync(app.Lifetime.ApplicationStopping);

await app.RunAsync();
return 0;

static string FindLocalConfiguration()
{
    for (DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
         directory is not null;
         directory = directory.Parent)
    {
        string candidate = Path.Combine(directory.FullName, "config", "router-kely.local.json");
        if (File.Exists(candidate))
            return candidate;
    }

    return Path.Combine(Directory.GetCurrentDirectory(), "config", "router-kely.local.json");
}
