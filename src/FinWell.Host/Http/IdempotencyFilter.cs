using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinWell.Application.Abstractions;
using FinWell.Application.Common;
using FinWell.Application.Model;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FinWell.Host.Http;

/// <summary>
/// Makes financial mutations idempotent: the Idempotency-Key is reserved inside the same database
/// transaction as the operation, so concurrent duplicates block and then replay the stored response.
/// Same key with a different payload returns 409.
/// </summary>
public sealed class IdempotencyFilter : IEndpointFilter
{
    public const string Header = "Idempotency-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers[Header].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100)
            throw new AppException(StatusCodes.Status400BadRequest, "idempotency_key_required", "Cabeçalho Idempotency-Key é obrigatório (até 100 caracteres).");

        var db = http.RequestServices.GetRequiredService<IFinWellDb>();
        var operation = $"{http.Request.Method} {http.Request.Path}";
        var hash = await HashAsync(http.Request, operation);

        await using (var tx = await db.BeginTransactionIfNoneAsync(http.RequestAborted))
        {
            if (tx is null) throw new InvalidOperationException("Idempotent operations must own the transaction.");
            var record = new IdempotencyRecord { Key = key, Operation = operation, RequestHash = hash };
            db.IdempotencyRecords.Add(record);
            try
            {
                await db.SaveChangesAsync(http.RequestAborted);
            }
            catch (Exception e) when (db.IsUniqueViolation(e))
            {
                await tx.RollbackAsync(http.RequestAborted);
                db.ClearChanges();
                return await ReplayAsync(db, key, hash, http.RequestAborted);
            }

            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 400 })
            {
                await tx.RollbackAsync(http.RequestAborted);
                return result;
            }

            var json = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
            record.StatusCode = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
            record.ResponseBody = result is IValueHttpResult { Value: { } value } ? JsonSerializer.Serialize(value, value.GetType(), json) : null;
            await db.SaveChangesAsync(http.RequestAborted);
            await tx.CommitAsync(http.RequestAborted);
            return result;
        }
    }

    private static async Task<object?> ReplayAsync(IFinWellDb db, string key, string hash, CancellationToken ct)
    {
        var existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key, ct);
        if (existing is null || existing.StatusCode is null)
            throw AppException.Conflict("Operação com esta chave ainda está em andamento.");
        if (existing.RequestHash != hash)
            throw new AppException(StatusCodes.Status409Conflict, "idempotency_key_reused", "Esta Idempotency-Key já foi usada com outro conteúdo.");
        return Results.Content(existing.ResponseBody ?? "", "application/json", Encoding.UTF8, existing.StatusCode.Value);
    }

    private static async Task<string> HashAsync(HttpRequest request, string operation)
    {
        if (!request.Body.CanSeek)
            throw new InvalidOperationException("Request buffering must be enabled before model binding (UseRequestBuffering).");
        request.Body.Position = 0;
        using var sha = SHA256.Create();
        var prefix = Encoding.UTF8.GetBytes(operation + "\n");
        sha.TransformBlock(prefix, 0, prefix.Length, null, 0);
        var buffer = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(buffer)) > 0) sha.TransformBlock(buffer, 0, read, null, 0);
        sha.TransformFinalBlock([], 0, 0);
        request.Body.Position = 0;
        return Convert.ToHexString(sha.Hash!);
    }
}

public static class IdempotencyExtensions
{
    /// <summary>Buffers API request bodies so the idempotency filter can hash the exact payload after binding.</summary>
    public static IApplicationBuilder UseRequestBuffering(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Request.EnableBuffering();
        return next(ctx);
    });

    public static TBuilder Idempotent<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter<TBuilder, IdempotencyFilter>();
}
