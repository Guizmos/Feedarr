using System.Net;
using System.Net.Sockets;
using Feedarr.Api.Options;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using IPNetwork = System.Net.IPNetwork;

namespace Feedarr.Api.Services.Security;

internal static class ForwardedHeaderTrust
{
    internal static void Configure(ForwardedHeadersOptions options, BasicAuthTransportSecurityOptions settings)
    {
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in settings.KnownProxies ?? [])
        {
            if (!IPAddress.TryParse(proxy, out var address))
                throw new InvalidOperationException($"Invalid Security:KnownProxies entry '{proxy}'.");

            options.KnownProxies.Add(address);
        }

        foreach (var network in settings.KnownNetworks ?? [])
        {
            var cidr = network.AsSpan();
            var slash = cidr.IndexOf('/');
            if (slash < 0 || !IPAddress.TryParse(cidr[..slash], out var address)
                || !int.TryParse(cidr[(slash + 1)..], out var prefix)
                || (uint)prefix > (address.AddressFamily == AddressFamily.InterNetwork ? 32u : 128u))
                throw new InvalidOperationException($"Invalid Security:KnownNetworks entry '{network}'.");

            // Preserve legacy prefix syntax and let IPNetwork mask the host bits.
            options.KnownIPNetworks.Add(new IPNetwork(address, prefix));
        }

        // Empty framework allowlists trust every peer. Preserve the explicit disable.
        options.ForwardedHeaders = options.KnownProxies.Count == 0 && options.KnownIPNetworks.Count == 0
            ? ForwardedHeaders.None
            : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    }

    internal static void Use(IApplicationBuilder app)
    {
        app.Use(next =>
        {
            var configured = app.ApplicationServices.GetRequiredService<IOptions<ForwardedHeadersOptions>>();
            var options = configured.Value;
            var loggerFactory = app.ApplicationServices.GetRequiredService<ILoggerFactory>();
            var standard = new ForwardedHeadersMiddleware(next, loggerFactory, configured);
            if (!options.KnownIPNetworks.Any(network => network.BaseAddress.AddressFamily == AddressFamily.InterNetworkV6))
                return standard.Invoke;

            // .NET 10 IPNetwork.Contains can evaluate a mapped peer using a 32-bit mask even
            // against an IPv6 network. Check that peer ourselves before forwarding one hop.
            var mappedOptions = new ForwardedHeadersOptions { ForwardedHeaders = options.ForwardedHeaders, ForwardLimit = 1 };
            mappedOptions.KnownProxies.Clear();
            mappedOptions.KnownIPNetworks.Clear();
            var trustedMapped = new ForwardedHeadersMiddleware(next, loggerFactory, Microsoft.Extensions.Options.Options.Create(mappedOptions));
            return context =>
            {
                if (context.Connection.RemoteIpAddress is not { IsIPv4MappedToIPv6: true } peer)
                    return standard.Invoke(context);

                return IsKnownMappedPeer(options, peer) ? trustedMapped.Invoke(context) : next(context);
            };
        });
    }

    private static bool IsKnownMappedPeer(ForwardedHeadersOptions options, IPAddress peer)
    {
        var ipv4 = peer.MapToIPv4();
        if (options.KnownProxies.Contains(peer) || options.KnownProxies.Contains(ipv4))
            return true;

        foreach (var network in options.KnownIPNetworks)
        {
            if (network.BaseAddress.AddressFamily == AddressFamily.InterNetwork
                ? network.Contains(ipv4)
                : MatchesMappedIPv6Prefix(peer, network))
                return true;
        }

        return false;
    }

    private static bool MatchesMappedIPv6Prefix(IPAddress peer, IPNetwork network)
    {
        Span<byte> address = stackalloc byte[16];
        Span<byte> prefix = stackalloc byte[16];
        peer.TryWriteBytes(address, out _);
        network.BaseAddress.TryWriteBytes(prefix, out _);
        var fullBytes = network.PrefixLength / 8;
        var remainingBits = network.PrefixLength % 8;
        return address[..fullBytes].SequenceEqual(prefix[..fullBytes])
            && (remainingBits == 0 || ((address[fullBytes] ^ prefix[fullBytes]) >> (8 - remainingBits)) == 0);
    }
}
