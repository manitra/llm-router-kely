using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Npgsql;
using static Harness;

/// <summary>
/// End-to-end phase against a PostgreSQL-backed configuration: it proves that a database for the
/// configuration, the identities and the usage adds nothing to the request path. The same
/// direct-versus-routed interleave as the file-backed phase runs here, and the two overhead
/// figures are printed together so a regression shows up as a difference, not an opinion.
/// </summary>
/// <remarks>
/// Skipped when <c>ROUTERKELY_PERF_DATABASE</c> is not set: the phase needs a reachable server and
/// never invents a default one.
/// </remarks>
internal static class DatabaseConfiguration
{
    private const string ApiKey = "sk-rk-performance-database";

    internal static async Task<int> RunAsync(string routerExecutable, string temporaryDirectory, int warmup, int samples)
    {
        string? connectionString = Environment.GetEnvironmentVariable("ROUTERKELY_PERF_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.WriteLine();
            Console.WriteLine("  database:   skipped (ROUTERKELY_PERF_DATABASE is not set)");
            return 0;
        }

        await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
        await using (NpgsqlConnection connection = await dataSource.OpenConnectionAsync())
        {
            await using var schema = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS router_kely", connection);
            await schema.ExecuteNonQueryAsync();
            await using var reset = new NpgsqlCommand(
                "DROP TABLE IF EXISTS router_kely.version, router_kely.upstreams, router_kely.settings, " +
                "router_kely.models, router_kely.users, router_kely.keys, router_kely.usage_daily, " +
                "public.schemaversions", connection);
            await reset.ExecuteNonQueryAsync();
        }

        int mockPort = ReserveLoopbackPort();
        int routerPort;
        do
        {
            routerPort = ReserveLoopbackPort();
        }
        while (routerPort == mockPort);
        string mockUrl = $"http://127.0.0.1:{mockPort}";
        string routerUrl = $"http://127.0.0.1:{routerPort}";

        WebApplication? mock = null;
        Process? router = null;
        try
        {
            mock = await MockUpstream.StartAsync(mockUrl, new ConcurrencyGate(), delayMilliseconds: 0);
            string configurationPath = WriteConfiguration(
                temporaryDirectory,
                "router-kely.database.json",
                routerUrl,
                mockUrl,
                ApiKey,
                maxConcurrentRequests: 2,
                maxConcurrentRequestsPerUser: 1);
            router = StartRouter(
                routerExecutable,
                configurationPath,
                environment: new Dictionary<string, string>
                {
                    ["ROUTERKELY_DATABASE"] = connectionString
                });

            using var directClient = CreateClient();
            using var routerClient = CreateClient();
            var directEndpoint = new Uri($"{mockUrl}/v1/chat/completions");
            var routerEndpoint = new Uri($"{routerUrl}/v1/chat/completions");
            byte[] directRequest = "{\"model\":\"deepseek-chat\",\"messages\":[{\"role\":\"user\",\"content\":\"ping\"}]}"u8.ToArray();
            byte[] routerRequest = "{\"model\":\"perf\",\"messages\":[{\"role\":\"user\",\"content\":\"ping\"}]}"u8.ToArray();

            await WaitUntilReadyAsync(routerClient, new Uri($"{routerUrl}/health/ready"), router);
            long seededModels = await ScalarAsync(dataSource, "SELECT count(*) FROM router_kely.models");
            bool identitySeeded = await ScalarAsync(dataSource, "SELECT count(*) FROM router_kely.version") == 1;

            for (int index = 0; index < warmup; index++)
            {
                await MeasureAsync(directClient, directEndpoint, directRequest, false, ApiKey, MockUpstream.ResponseBytes);
                await MeasureAsync(routerClient, routerEndpoint, routerRequest, true, ApiKey, MockUpstream.ResponseBytes);
            }

            var directMilliseconds = new double[samples];
            var routerMilliseconds = new double[samples];
            for (int index = 0; index < samples; index++)
            {
                if ((index & 1) == 0)
                {
                    directMilliseconds[index] = await MeasureAsync(directClient, directEndpoint, directRequest, false, ApiKey, MockUpstream.ResponseBytes);
                    routerMilliseconds[index] = await MeasureAsync(routerClient, routerEndpoint, routerRequest, true, ApiKey, MockUpstream.ResponseBytes);
                }
                else
                {
                    routerMilliseconds[index] = await MeasureAsync(routerClient, routerEndpoint, routerRequest, true, ApiKey, MockUpstream.ResponseBytes);
                    directMilliseconds[index] = await MeasureAsync(directClient, directEndpoint, directRequest, false, ApiKey, MockUpstream.ResponseBytes);
                }
            }

            Metrics direct = Metrics.Calculate(directMilliseconds);
            Metrics routed = Metrics.Calculate(routerMilliseconds);
            // One flush interval is 1 s by default; give the pump time to persist the samples
            // above so the phase also proves the usage path writes through the same database.
            await Task.Delay(TimeSpan.FromMilliseconds(2_500));
            long usageRows = await ScalarAsync(dataSource, "SELECT count(*) FROM router_kely.usage_daily");

            Console.WriteLine();
            Console.WriteLine("Router Kely database-backed configuration");
            Console.WriteLine($"  scenario:   {samples:N0} interleaved samples, {warmup:N0} warm-up, configuration read once at startup");
            Console.WriteLine($"  direct:     p50 {direct.P50:F3} ms | p95 {direct.P95:F3} ms | p99 {direct.P99:F3} ms");
            Console.WriteLine($"  router:     p50 {routed.P50:F3} ms | p95 {routed.P95:F3} ms | p99 {routed.P99:F3} ms");
            Console.WriteLine($"  overhead:   p50 {Math.Max(0, routed.P50 - direct.P50):F3} ms | p95 {Math.Max(0, routed.P95 - direct.P95):F3} ms | p99 {Math.Max(0, routed.P99 - direct.P99):F3} ms");
            bool usagePersisted = usageRows > 0;
            Console.WriteLine($"  seeded:     {seededModels} model row(s), version row {(identitySeeded ? "present" : "MISSING")}");
            Console.WriteLine($"  usage:      {usageRows} daily row(s) written by the pump => {(usagePersisted ? "PASS" : "MISS")} (enforced)");
            return seededModels >= 1 && identitySeeded && usagePersisted ? 0 : 1;
        }
        finally
        {
            if (router is { HasExited: false })
            {
                router.Kill(entireProcessTree: true);
                router.WaitForExit();
            }

            if (mock is not null)
                await mock.StopAsync();
        }
    }

    private static async Task<long> ScalarAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync() ?? -1L);
    }
}
