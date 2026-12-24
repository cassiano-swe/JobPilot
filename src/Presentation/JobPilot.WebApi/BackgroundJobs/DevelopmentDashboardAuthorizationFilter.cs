using System.Net;
using Hangfire.Dashboard;

namespace JobPilot.WebApi.BackgroundJobs;

public sealed class DevelopmentDashboardAuthorizationFilter(string? trustedPeer = null) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var address = context.GetHttpContext().Connection.RemoteIpAddress;
        if (address is null) return false;
        if (IPAddress.IsLoopback(address)) return true;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (!IPAddress.TryParse(trustedPeer, out var trusted)) return false;
        if (trusted.IsIPv4MappedToIPv6) trusted = trusted.MapToIPv4();
        return address.Equals(trusted);
    }
}
