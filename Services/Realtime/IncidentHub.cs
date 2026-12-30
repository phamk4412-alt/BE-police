using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;
using PoliceBackend.Config;
using PoliceBackend.Models;
using PoliceBackend.Services;

namespace PoliceBackend.Services.Realtime;

public sealed class IncidentHub(
    AuthService authService,
    PolicePresenceService policePresenceService) : Hub
{
    public const string PoliceAllGroup = "police-all";
    public const string AdminSupportGroup = "incident-admin-support";
    public static string PoliceGroup(Guid accountId) => $"police:{accountId:D}";

    public override async Task OnConnectedAsync()
    {
        if (Context.User?.IsInRole(AppRoles.Support) == true)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, "support-reports");
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminSupportGroup);
        }
        if (Context.User?.IsInRole(AppRoles.Admin) == true)
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminSupportGroup);
        if (Context.User?.IsInRole(AppRoles.Police) == true)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, PoliceAllGroup);
            var accountId = authService.GetAccountId(Context.User);
            if (accountId.HasValue)
                await Groups.AddToGroupAsync(Context.ConnectionId, PoliceGroup(accountId.Value));
        }
        if (Context.User?.IsInRole(AppRoles.User) == true)
            await Groups.AddToGroupAsync(Context.ConnectionId, "incident-owner:" + authService.GetActorSnapshot(Context.User).Username);
        else if (Context.User?.Identity?.IsAuthenticated == true)
            await Groups.AddToGroupAsync(Context.ConnectionId, "incident-staff");
        await base.OnConnectedAsync();
    }

    public IReadOnlyCollection<PoliceLocationResponse> GetPoliceLocations()
    {
        return policePresenceService.GetActiveLocations();
    }

    [Authorize(Policy = AuthorizationPolicies.PoliceOnly)]
    public async Task UpdatePoliceLocation(PoliceLocationRequest request)
    {
        var actor = authService.GetActorSnapshot(Context.User ?? new ClaimsPrincipal());
        var (location, error) = policePresenceService.UpdateLocation(actor, request);

        if (location is null)
        {
            throw new HubException(error ?? "Khong the cap nhat vi tri.");
        }

        await Clients.All.SendAsync("PoliceLocationUpdated", location);
        await Clients.All.SendAsync("PoliceLocationsSnapshot", policePresenceService.GetActiveLocations());
    }

    [Authorize(Policy = AuthorizationPolicies.PoliceOnly)]
    public async Task EndPoliceShift()
    {
        var actor = authService.GetActorSnapshot(Context.User ?? new ClaimsPrincipal());
        var removed = policePresenceService.RemoveLocation(actor);

        if (removed is not null)
        {
            await Clients.All.SendAsync("PoliceLocationRemoved", removed);
            await Clients.All.SendAsync("PoliceLocationsSnapshot", policePresenceService.GetActiveLocations());
        }
    }
}
