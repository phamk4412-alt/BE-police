using PoliceBackend.Config;
using PoliceBackend.Controllers;

namespace PoliceBackend.Routes;

public static class SharedRoutes
{
    public static IEndpointRouteBuilder MapSharedRoutes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", SystemController.GetRoot);
        app.MapGet("/api/public/incidents", IncidentReviewController.PublicAsync).RequireAuthorization();
        app.MapGet("/api/health", SystemController.GetHealth);

        app.MapPost("/api/auth/google", AuthController.LoginWithGoogleAsync);
        app.MapPost("/api/auth/apple", AuthController.LoginWithAppleAsync);
        app.MapPost("/api/auth/login", AuthController.LoginWithPasswordAsync);
        app.MapPost("/api/auth/register", AuthController.RegisterAsync);
        app.MapPost("/api/auth/logout", AuthController.LogoutAsync);
        app.MapPost("/api/auth/select-role", AuthController.SelectRoleAsync)
            .RequireAuthorization();
        app.MapGet("/api/auth/me", AuthController.GetCurrentUserAsync)
            .RequireAuthorization();
        app.MapDelete("/api/auth/me", AuthController.DeleteCurrentUserAsync)
            .RequireAuthorization();
        app.MapPost("/api/accounts/sync", AccountController.SyncAsync)
            .RequireAuthorization();
        app.MapGet("/api/accounts", AccountController.GetProfilesAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);
        app.MapGet("/api/identity/state", IdentityController.GetState);
        app.MapPost("/api/identity/cccd", IdentityController.SaveCccdState);
        app.MapPost("/api/identity/face", IdentityController.SaveFaceState);
        app.MapPost("/api/identity/reset", IdentityController.ResetState);
        app.MapPost("/api/identity/didit/session", IdentityController.CreateDiditSessionAsync);
        app.MapPost("/api/identity/didit/session/{sessionId}/complete", IdentityController.CompleteDiditSessionAsync);

        app.MapGet("/api/maps/hcm-boundary", SystemController.GetBoundaryGeoJson);
        app.MapGet("/api/maps/geojson/{fileName}", SystemController.GetGeoJson);
        app.MapGet("/data/maps/{fileName}", SystemController.GetGeoJson);
        app.MapGet("/hcm-boundary.geojson", SystemController.GetBoundaryGeoJson);
        return app;
    }
}
