using System.ComponentModel;
using FinWell.Application.Abstractions;
using FinWell.Application.Cards;
using FinWell.Application.Forecast;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using ModelContextProtocol.Server;

namespace FinWell.Host.Mcp;

public sealed record AllocationPreviewDto(DateOnly AsOf, long FreeCashBeforeCents, long FreeCashAfterCents, long ReservedBeforeCents, long ReservedAfterCents, bool ReservationAboveCash, string Note);

/// <summary>Simulations without side effects.</summary>
[McpServerToolType]
public sealed class SimulationTools
{
    [McpServerTool(Name = "preview_card_purchase", Title = "Simular compra no cartão", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Simula uma compra no cartão: parcelas por fatura, vencimentos, dívida e limite antes/depois. Não grava nada.")]
    public static Task<PurchasePreviewDto> PreviewCardPurchase(CardService cards,
        [Description("Id do cartão")] Guid cardId,
        [Description("Data da compra yyyy-MM-dd")] DateOnly purchasedOn,
        [Description("Valor total em centavos")] long totalCents,
        [Description("Quantidade de parcelas")] int installmentCount,
        [Description("Descrição")] string description,
        [Description("Categoria de despesa")] Guid categoryId,
        [Description("Fatura inicial yyyy-MM (opcional)")] string? firstStatementMonth = null,
        CancellationToken ct = default) =>
        cards.PreviewAsync(cardId, new PurchaseRequest(purchasedOn, totalCents, installmentCount, description, categoryId, FirstStatementMonth: firstStatementMonth), ct);

    [McpServerTool(Name = "simulate_cashflow", Title = "Simular fluxo de caixa", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cenário hipotético isolado: adiciona/remove eventos e compara com o cenário base. Não altera dados reais.")]
    public static Task<ScenarioPreviewDto> SimulateCashflow(ForecastService forecast,
        [Description("Início yyyy-MM-dd")] DateOnly from,
        [Description("Fim yyyy-MM-dd")] DateOnly to,
        [Description("Eventos hipotéticos (valor negativo = saída)")] IReadOnlyList<ScenarioEventRequest>? addEvents = null,
        [Description("SourceIds do cenário base a remover")] IReadOnlyList<string>? removeSourceIds = null,
        [Description("Exclui entradas incertas")] bool conservative = false,
        CancellationToken ct = default) =>
        forecast.PreviewScenarioAsync(new ScenarioPreviewRequest(from, to, addEvents, removeSourceIds, conservative), ct);

    [McpServerTool(Name = "preview_budget_allocation", Title = "Simular reserva no orçamento", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Mostra o efeito de reservar dinheiro para uma categoria, meta ou fatura no caixa livre. Não grava nada.")]
    public static async Task<AllocationPreviewDto> PreviewBudgetAllocation(ReservationService reservations, IClock clock,
        [Description("Category, Goal ou Statement")] BucketKind kind,
        [Description("Id do destino")] Guid targetId,
        [Description("Valor em centavos")] long amountCents,
        CancellationToken ct = default)
    {
        var free = await reservations.FreeCashAsync(clock.Today, ct);
        var after = free.FreeCashAfterReservationsCents - amountCents;
        return new AllocationPreviewDto(clock.Today, free.FreeCashAfterReservationsCents, after, free.ReservedCents, free.ReservedCents + amountCents,
            after < 0, after < 0 ? "Reserva acima do caixa real" : "Reservar não altera o saldo bancário.");
    }
}
