using DnsServerCore;

namespace TrustForge.Api;

internal sealed class DnsServerHostedService(IConfiguration configuration, ILogger<DnsServerHostedService> logger) : IHostedService, IAsyncDisposable
{
    private DnsWebService? _dnsServer;
    internal DnsServerCore.Dns.DnsServer? Engine => _dnsServer?.DnsServer;

    public IResult Overview()
    {
        var engine = _dnsServer?.DnsServer;
        if (engine is null) return Results.NoContent();
        var stats = engine.StatsManager.GetLastHourMinuteWiseStats(true).Stats;
        if (stats is null) return Results.NoContent();
        return Results.Ok(new {
            stats.TotalQueries, stats.TotalNoError, stats.TotalCached, stats.TotalClients,
            stats.TotalBlocked, stats.TotalNxDomain, stats.TotalServerFailure,
            cachedEntries = engine.CacheZoneManager.TotalEntries
        });
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("DnsServer:Enabled"))
        {
            logger.LogInformation("Embedded DNS server is disabled.");
            return;
        }

        string configDirectory = configuration["DnsServer:ConfigDirectory"]
            ?? Path.Combine(AppContext.BaseDirectory, "dns-config");
        // This deployment is designed to operate on an isolated intranet. Passing no update URL
        // keeps the embedded DNS console from making version-check requests to the public internet.
        _dnsServer = new DnsWebService(isPortableApp: false, configDirectory, updateCheckUri: null);

        try
        {
            await _dnsServer.StartAsync(throwIfBindFails: true);
            logger.LogInformation("Embedded DNS server started with config directory {ConfigDirectory}.", configDirectory);
        }
        catch
        {
            await _dnsServer.DisposeAsync();
            _dnsServer = null;
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_dnsServer is not null)
        {
            await _dnsServer.DisposeAsync();
            _dnsServer = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_dnsServer is not null)
        {
            await _dnsServer.DisposeAsync();
            _dnsServer = null;
        }
    }
}
