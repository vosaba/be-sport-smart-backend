using System.Net;
using System.Net.Sockets;

namespace Bss.Infrastructure.RateLimiting;

/// <summary>
/// The rate-limit partition of a client address: an IPv4 address as is; an IPv6 address by its /64 prefix (one home
/// or phone gets many addresses within one /64); an IPv4-mapped IPv6 address as IPv4.
/// Behind App Service the client address comes from <c>X-Forwarded-For</c>, which ASP.NET Core applies only with
/// <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED=true</c>; without it every client shares the front end's address.
/// </summary>
public static class ClientAddress
{
    public const string Unknown = "unknown";

    public static string PartitionKey(IPAddress? address)
    {
        if (address == null)
        {
            return Unknown;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
