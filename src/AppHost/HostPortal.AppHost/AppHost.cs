// Runs the whole portal locally: Redis, the identity server, the host shell and the three example systems,
// with the Aspire dashboard showing their logs, traces and metrics in one place.
var builder = DistributedApplication.CreateBuilder(args);

var src = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
var redis = builder.AddRedis("redis");

var identity = builder.AddDotnetProject("identity", Path.Combine(src, "Identity/HostPortal.Identity/HostPortal.Identity.csproj"));
var identityUrl = identity.GetEndpoint("https");

var host = builder.AddDotnetProject("host", Path.Combine(src, "Host/HostPortal.Host/HostPortal.Host.csproj"));
var hostUrl = host.GetEndpoint("https");

var systemA = builder.AddDotnetProject("system-a", Path.Combine(src, "Systems/SystemA.Api/SystemA.Api.csproj"));
var systemB = builder.AddDotnetProject("system-b", Path.Combine(src, "Systems/SystemB.Legacy/SystemB.Legacy.csproj"));
var systemC = builder.AddDotnetProject("system-c", Path.Combine(src, "Systems/SystemC.Api/SystemC.Api.csproj"));
var leaveRequests = builder.AddDotnetProject("leave-requests", Path.Combine(src, "Systems/LeaveRequests.Api/LeaveRequests.Api.csproj"));

// The identity server needs to know where the host signs in from (redirect URIs).
identity
    .WithEnvironment("Clients__HostPortal__BaseUrls__0", hostUrl)
    .WithEnvironment("Audit__CentralStoreUrl", hostUrl)
    .WithEnvironment("ServiceClient__Authority", identityUrl);

host
    .WithReference(redis).WaitFor(redis)
    .WithEnvironment("Identity__Authority", identityUrl)
    .WithEnvironment("ServiceClient__Authority", identityUrl)
    .WithEnvironment("Portal__Systems__system-a__Destination", systemA.GetEndpoint("https"))
    .WithEnvironment("Portal__Systems__system-b__Destination", systemB.GetEndpoint("https"))
    .WithEnvironment("Portal__Systems__system-c__Destination", systemC.GetEndpoint("https"))
    .WithEnvironment("Portal__Systems__leave-requests__Destination", leaveRequests.GetEndpoint("https"))
    .WaitFor(identity);

foreach (var system in new[] { systemA, systemB, systemC, leaveRequests })
{
    system
        .WithReference(redis).WaitFor(redis)
        .WithEnvironment("Identity__Authority", identityUrl)
        .WithEnvironment("ServiceClient__Authority", identityUrl)
        .WithEnvironment("Audit__CentralStoreUrl", hostUrl)
        .WithEnvironment("Notifications__HostUrl", hostUrl)
        .WaitFor(identity);
}

builder.Build().Run();
