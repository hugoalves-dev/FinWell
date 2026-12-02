using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Imports;
using FinWell.Application.Model;
using FinWell.Host.Http;
using FinWell.Infrastructure.Integrations.Pluggy;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace FinWell.Host.Endpoints;

public static class ImportEndpoints
{
    private const long MaxImportBytes = 5 * 1024 * 1024;
    private const long MaxWebhookBytes = 64 * 1024;

    public static RouteGroupBuilder MapImportEndpoints(this RouteGroupBuilder api)
    {
        var imports = api.MapGroup("/imports").WithTags("Importação");
        imports.MapPost("/preview", (PreviewImportRequest req, CsvImportService s, CancellationToken ct) => s.PreviewAsync(req, ct))
            .WithMetadata(new RequestSizeLimitAttribute(MaxImportBytes));
        imports.MapPost("/{id:guid}/confirm", (Guid id, CsvImportService s, CancellationToken ct) => s.ConfirmAsync(id, ct));

        var reconciliation = api.MapGroup("/reconciliation").WithTags("Conciliação");
        reconciliation.MapGet("/", (ReconciliationService s, Guid? accountId, CancellationToken ct) => s.ListAsync(accountId, ct));
        reconciliation.MapPost("/approve", async (ApproveRequest req, ReconciliationService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ApproveAsync(req, ct))).Idempotent();
        reconciliation.MapPost("/balance", (BalanceReconciliationRequest req, ReconciliationService s, CancellationToken ct) => s.ReconcileBalanceAsync(req, ct));

        var integrations = api.MapGroup("/integrations").WithTags("Integrações");
        integrations.MapGet("/", (IntegrationService s, CancellationToken ct) => s.ListAsync(ct));
        integrations.MapPost("/pluggy/connect-token", async (ConnectTokenRequest? req, IntegrationService s, CancellationToken ct) =>
            TypedResults.Ok(new { accessToken = await s.ConnectTokenAsync(req?.ItemId, ct) }));
        integrations.MapPost("/pluggy/connections", async (CreateConnectionRequest req, IntegrationService s, CancellationToken ct) =>
            TypedResults.Created("/api/v1/integrations", await s.CreateAsync(req, ct)));
        integrations.MapPost("/pluggy/connections/{id:guid}/sync", async (Guid id, IntegrationService s, CancellationToken ct) =>
        {
            await s.EnqueueSyncAsync(id, ct);
            return TypedResults.Accepted("/api/v1/integrations");
        });
        integrations.MapDelete("/pluggy/connections/{id:guid}", async (Guid id, IntegrationService s, CancellationToken ct) =>
        {
            await s.RevokeAsync(id, ct);
            return TypedResults.NoContent();
        });
        return api;
    }

    /// <summary>
    /// Public webhook route (outside /api and outside Access when exposed): authenticates a shared secret,
    /// stores the event idempotently and answers fast. Data is fetched later through the authenticated API.
    /// </summary>
    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/pluggy", async (HttpContext ctx, PluggyOptions options, IFinWellDb db, IClock clock, CancellationToken ct) =>
        {
            if (!Authenticated(ctx.Request, options)) return Results.Unauthorized();
            ctx.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize = MaxWebhookBytes;
            JsonDocument payload;
            try
            {
                payload = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }
            using (payload)
            {
                var root = payload.RootElement;
                var eventId = root.TryGetProperty("eventId", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                if (string.IsNullOrWhiteSpace(eventId) || eventId.Length > 200) return Results.BadRequest();
                db.InboxMessages.Add(new InboxMessage { Provider = PluggyInboxProcessor.Provider, EventId = eventId, PayloadJson = root.GetRawText(), ReceivedAt = clock.UtcNow });
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (Exception ex) when (db.IsUniqueViolation(ex))
                {
                    // Duplicate delivery: already stored.
                }
            }
            return Results.Accepted();
        }).AllowAnonymous().RequireRateLimiting("webhooks").WithTags("Webhooks");
        return app;
    }

    private static bool Authenticated(HttpRequest request, PluggyOptions options)
    {
        if (string.IsNullOrEmpty(options.WebhookSecret)) return false;
        var provided = request.Headers[options.WebhookHeader].ToString();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(options.WebhookSecret));
    }
}

public sealed record ConnectTokenRequest(string? ItemId);
