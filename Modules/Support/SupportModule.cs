using PoliceBackend.Config;
using PoliceBackend.Controllers;
using PoliceBackend.Utils;

namespace PoliceBackend.Modules.Support;

public static class SupportModule
{
    public static IEndpointRouteBuilder MapSupportModule(this IEndpointRouteBuilder app, bool demoOpenAccess)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/support/reviews", IncidentReviewController.ListAsync).RequireAuthorization(AuthorizationPolicies.SupportOnly);
        api.MapPost("/support/reviews/{id:guid}/decision", IncidentReviewController.DecideAsync).RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/incidents", SupportController.GetIncidentsAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/incidents/{id:guid}/dispatch-context", SupportDispatchController.GetDispatchContextAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapPost("/support/incidents/{id:guid}/dispatch-orders", SupportDispatchController.CreateDispatchOrderAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapPost("/support/incidents/{id:guid}/dispatch-orders/{orderId:guid}/cancel", SupportDispatchController.CancelDispatchOrderAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapPut("/support/incidents/{id:guid}/verification", SupportDispatchController.UpdateVerificationAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/dispatch", SupportController.GetDispatchBoardAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/dispatch-board", SupportController.GetDispatchBoardAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/call-intake", SupportController.GetCallIntakeAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/center-overview", SupportController.GetCenterOverviewAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapDelete("/support/incidents/{id:guid}", SupportController.DeleteIncidentAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/support/news", SupportNewsController.GetNewsAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        api.MapPost("/support/news", SupportNewsController.CreateNewsAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        api.MapPut("/support/news/{id:guid}", SupportNewsController.UpdateNewsAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        api.MapDelete("/support/news/{id:guid}", SupportNewsController.DeleteNewsAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        api.MapPatch("/support/news/{id:guid}/status", SupportNewsController.UpdateNewsStatusAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        api.MapPatch("/support/news/{id:guid}/featured", SupportNewsController.UpdateNewsFeaturedAsync)
            .RequireAuthorization(AuthorizationPolicies.CanManageNews);

        return app;
    }
}
