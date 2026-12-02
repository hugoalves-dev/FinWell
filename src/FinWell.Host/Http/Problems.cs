using FinWell.Application.Common;
using FinWell.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Host.Http;

/// <summary>Maps expected failures to RFC 9457 ProblemDetails; unexpected ones become a sanitized 500.</summary>
public sealed class ProblemExceptionHandler(IProblemDetailsService problems, ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception exception, CancellationToken ct)
    {
        var (status, code, detail) = exception switch
        {
            AppException e => (e.Status, e.Code, e.Message),
            DomainException e => (StatusCodes.Status422UnprocessableEntity, "domain", e.Message),
            DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } } =>
                (StatusCodes.Status409Conflict, "duplicate", "Registro duplicado ou criado em paralelo. Tente novamente."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "concurrency", "Os dados foram alterados por outra operação. Recarregue e tente novamente."),
            BadHttpRequestException e => (e.StatusCode, "bad_request", "Requisição inválida."),
            OperationCanceledException when ctx.RequestAborted.IsCancellationRequested => (499, "cancelled", "Requisição cancelada."),
            _ => (StatusCodes.Status500InternalServerError, "internal", "Erro inesperado. Nenhuma alteração parcial foi gravada."),
        };
        if (status >= 500) logger.LogError(exception, "Unhandled exception on {Path}", ctx.Request.Path);

        ctx.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = ctx,
            Exception = exception,
            ProblemDetails = { Status = status, Title = Title(status), Detail = detail, Extensions = { ["code"] = code } },
        });
    }

    private static string Title(int status) => status switch
    {
        400 => "Requisição inválida",
        403 => "Acesso negado",
        404 => "Não encontrado",
        409 => "Conflito",
        422 => "Operação inválida",
        _ => "Erro",
    };
}
