using System.ComponentModel;
using System.Text.Json;
using FinWell.Application.Audit;
using FinWell.Application.Cards;
using FinWell.Application.Imports;
using FinWell.Application.Model;
using FinWell.Application.PendingActions;
using FinWell.Application.Reservations;
using FinWell.Application.Schedules;
using FinWell.Application.Transactions;
using FinWell.Domain.Calendar;
using FinWell.Domain.Schedules;
using ModelContextProtocol.Server;

namespace FinWell.Host.Mcp;

/// <summary>
/// Write tools only create proposals (pending actions). The owner approves or rejects them in the UI;
/// no MCP tool can approve, run SQL, call arbitrary URLs or execute commands.
/// </summary>
[McpServerToolType]
public sealed class ProposalTools
{
    private const string Pending = " Cria apenas uma proposta pendente; nada muda até a aprovação humana na interface (Configurações › Aprovações).";

    [McpServerTool(Name = "propose_transaction", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe uma receita ou despesa em conta de caixa." + Pending)]
    public static Task<PendingActionDto> ProposeTransaction(PendingActionService actions,
        [Description("Income ou Expense")] TransactionKind kind,
        [Description("Conta de caixa")] Guid accountId,
        [Description("Valor positivo em centavos")] long amountCents,
        [Description("Data yyyy-MM-dd")] DateOnly occurredOn,
        [Description("Descrição")] string description,
        [Description("Categoria")] Guid? categoryId = null,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.Transaction, new CreateTransactionRequest(kind, accountId, amountCents, occurredOn, description, CategoryId: categoryId), ct);

    [McpServerTool(Name = "propose_transfer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe transferência entre contas próprias (não gera receita/despesa)." + Pending)]
    public static Task<PendingActionDto> ProposeTransfer(PendingActionService actions,
        [Description("Conta de origem")] Guid fromAccountId,
        [Description("Conta de destino")] Guid toAccountId,
        [Description("Valor positivo em centavos")] long amountCents,
        [Description("Data yyyy-MM-dd")] DateOnly date,
        [Description("Descrição")] string? description = null,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.Transfer, new TransferRequest(fromAccountId, toAccountId, amountCents, date, description), ct);

    [McpServerTool(Name = "propose_card_purchase", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe compra no cartão (à vista ou parcelada); a dívida integral só é reconhecida após aprovação." + Pending)]
    public static Task<PendingActionDto> ProposeCardPurchase(PendingActionService actions,
        [Description("Id do cartão")] Guid cardId,
        [Description("Data da compra yyyy-MM-dd")] DateOnly purchasedOn,
        [Description("Valor total em centavos")] long totalCents,
        [Description("Quantidade de parcelas")] int installmentCount,
        [Description("Descrição")] string description,
        [Description("Categoria de despesa")] Guid categoryId,
        [Description("Fatura inicial yyyy-MM (opcional)")] string? firstStatementMonth = null,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.CardPurchase,
            new CardPurchaseProposal(cardId, new PurchaseRequest(purchasedOn, totalCents, installmentCount, description, categoryId, FirstStatementMonth: firstStatementMonth)), ct);

    [McpServerTool(Name = "propose_statement_payment", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe pagamento (total, parcial ou antecipado) de fatura a partir de uma conta de caixa." + Pending)]
    public static Task<PendingActionDto> ProposeStatementPayment(PendingActionService actions,
        [Description("Id da fatura")] Guid statementId,
        [Description("Conta de origem")] Guid fromAccountId,
        [Description("Valor em centavos")] long amountCents,
        [Description("Data do pagamento yyyy-MM-dd")] DateOnly paidOn,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.StatementPayment, new StatementPaymentProposal(statementId, new PayStatementRequest(fromAccountId, amountCents, paidOn)), ct);

    [McpServerTool(Name = "propose_budget_allocation", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe reservar dinheiro real para categoria, meta ou fatura." + Pending)]
    public static Task<PendingActionDto> ProposeBudgetAllocation(PendingActionService actions,
        [Description("Category, Goal ou Statement")] BucketKind kind,
        [Description("Id do destino")] Guid targetId,
        [Description("Valor em centavos")] long amountCents,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.BudgetAllocation, new AllocateRequest(kind, targetId, amountCents), ct);

    [McpServerTool(Name = "propose_schedule", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe uma recorrência mensal (salário, conta fixa, assinatura). Gera apenas previsões." + Pending)]
    public static Task<PendingActionDto> ProposeSchedule(PendingActionService actions,
        [Description("Nome")] string name,
        [Description("Income ou Expense")] ScheduleKind kind,
        [Description("Valor em centavos")] long amountCents,
        [Description("Conta de caixa ou conta do cartão")] Guid accountId,
        [Description("Início yyyy-MM-dd")] DateOnly startDate,
        [Description("Dia do mês (1–31)")] int? dayOfMonth = null,
        [Description("N-ésimo dia útil (ex.: 5 para 5º dia útil)")] int? nthBusinessDay = null,
        [Description("Categoria")] Guid? categoryId = null,
        [Description("Valor estimado (varia)")] bool isEstimate = false,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.Schedule, new ScheduleRequest(name, kind, amountCents, accountId, Frequency.Monthly, startDate,
            DayOfMonth: dayOfMonth, NthBusinessDay: nthBusinessDay, Shift: ShiftPolicy.Next,
            Calendar: kind == ScheduleKind.Income ? CalendarKind.Labor : CalendarKind.Banking, IsEstimate: isEstimate, CategoryId: categoryId), ct);

    [McpServerTool(Name = "propose_reconciliation", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Propõe vincular, criar ou ignorar registros importados pendentes." + Pending)]
    public static Task<PendingActionDto> ProposeReconciliation(PendingActionService actions,
        [Description("Itens: recordId, action (Link|Create|Ignore), targetType, targetId, categoryId")] IReadOnlyList<ReviewItem> items,
        CancellationToken ct = default) =>
        Propose(actions, ActionKinds.Reconciliation, new ApproveRequest(items), ct);

    private static Task<PendingActionDto> Propose<T>(PendingActionService actions, string kind, T payload, CancellationToken ct) =>
        actions.ProposeAsync(new ProposeRequest(kind, JsonSerializer.SerializeToElement(payload, JsonDefaults.Options)), ct);
}
