using PoliceBackend.Config;
using PoliceBackend.Controllers;

namespace PoliceBackend.Modules.Noise;

public static class NoiseModule
{
    public static IEndpointRouteBuilder MapNoiseModule(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // Nguoi dan gui doan ghi am + so do tieng on (multipart/form-data, field "audio").
        api.MapPost("/noise-reports", NoiseController.CreateAsync)
            .DisableAntiforgery()
            .RequireAuthorization(AuthorizationPolicies.UserOnly);

        // Nguoi gui, canh sat, ho tro, admin xem so do va nghe lai.
        api.MapGet("/noise-reports/{id:guid}", NoiseController.GetAsync)
            .RequireAuthorization(AuthorizationPolicies.CanTrackIncident);
        api.MapGet("/noise-reports/{id:guid}/audio", NoiseController.GetAudioAsync)
            .RequireAuthorization(AuthorizationPolicies.CanTrackIncident);

        return app;
    }
}
