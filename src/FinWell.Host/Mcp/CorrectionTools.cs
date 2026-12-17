using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Cards;
using FinWell.Application.Model;
using FinWell.Application.Transactions;
using ModelContextProtocol.Server;
using static FinWell.Host.Mcp.WriteTools;

namespace FinWell.Host.Mcp;

/// <summary>
/// Corrections: undo or fix what was recorded. Nothing is deleted: every correction is a new, audited entry
/// (reversal, cancellation, adjustment) that keeps the original visible.
/// </summary>
[McpServerToolType]
public sealed class CorrectionTools
{
    private const string Traceable = " Nada é apagado: o original continua visível e a correção fica registrada e auditada.";

    [McpServerTool(Name = "reverse_transaction", Title = "Estornar lançamento", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Estorna um lançamento errado (receita, despesa, transferência, pagamento de fatura, ajuste, pagamento de financiamento) com um contra-lançamento que desfaz o efeito no saldo. " +
        "Se o lançamento veio de uma recorrência, a ocorrência volta a ficar prevista. " +
        "Não use para compra no cartão (use cancel_card_purchase) nem para corrigir só o saldo (use adjust_account_balance). " +
        "Confira antes com get_transaction." + Traceable + Confirm)]
    public static Task<TransactionDto> ReverseTransaction(TransactionService transactions,
        [Description("Id do lançamento (list_transactions)")] Guid transactionId,
        [Description("Motivo do estorno")][StringLength(200, MinimumLength = 1)] string reason,
        [Description("Data do estorno yyyy-MM-dd (padrão: hoje)")] DateOnly? date = null,
        CancellationToken ct = default) =>
        transactions.ReverseAsync(transactionId, new ReverseRequest(reason, date), EntrySource.Mcp, ct);

    [McpServerTool(Name = "cancel_card_purchase", Title = "Cancelar compra no cartão", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cancela uma compra no cartão (devolução, compra lançada errado ou plano desistido). Parcelas em faturas abertas e futuras são removidas da dívida; " +
        "parcelas já cobradas em faturas fechadas continuam lá e são compensadas por um crédito na próxima fatura aberta. " +
        "Compra planejada é só descartada. Para crédito parcial ou estorno avulso na fatura, use add_statement_adjustment." + Traceable + Confirm)]
    public static Task<PurchaseDto> CancelCardPurchase(CardService cards,
        [Description("Id da compra (list_card_purchases)")] Guid purchaseId,
        [Description("Motivo do cancelamento")][StringLength(200, MinimumLength = 1)] string reason,
        [Description("Data do cancelamento yyyy-MM-dd (padrão: hoje)")] DateOnly? date = null,
        CancellationToken ct = default) =>
        cards.CancelAsync(purchaseId, new CancelPurchaseRequest(reason, date), EntrySource.Mcp, ct);

    [McpServerTool(Name = "adjust_account_balance", Title = "Ajustar saldo da conta", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lança um ajuste rastreável para que o saldo da conta na data fique igual ao valor informado (o FinWell calcula a diferença). " +
        "Último recurso: antes, use reconcile_account_balance e revise importações pendentes; não use para registrar receita ou despesa conhecida (use create_transaction)." + Traceable + Confirm)]
    public static Task<TransactionDto> AdjustAccountBalance(TransactionService transactions,
        [Description("Conta (list_accounts)")] Guid accountId,
        [Description("Saldo correto na data, em centavos (pode ser negativo)")] long targetBalanceCents,
        [Description("Data do saldo yyyy-MM-dd")] DateOnly date,
        [Description("Motivo do ajuste")][StringLength(200, MinimumLength = 1)] string reason,
        CancellationToken ct = default) =>
        transactions.AdjustAsync(new AdjustRequest(accountId, targetBalanceCents, date, reason), EntrySource.Mcp, ct);

    [McpServerTool(Name = "add_statement_adjustment", Title = "Lançar ajuste na fatura", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lança na fatura um valor cobrado ou creditado pelo banco que não é compra: Fee (tarifa/anuidade), Interest (juros), Fine (multa), RevolvingCredit (rotativo), " +
        "Other (outro débito, ex.: IOF) aumentam a fatura; Credit (crédito) e Refund (estorno) diminuem. Informe sempre o valor positivo. " +
        "Para desfazer uma compra inteira use cancel_card_purchase." + Confirm)]
    public static Task<StatementAdjustmentDto> AddStatementAdjustment(StatementService statements,
        [Description("Id da fatura (list_statements)")] Guid statementId,
        [Description("Fee, Interest, Fine, RevolvingCredit, Other, Credit ou Refund")] AdjustmentKind kind,
        [Description("Valor positivo em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Descrição (ex.: IOF compra internacional)")][StringLength(200, MinimumLength = 1)] string description,
        [Description("Data yyyy-MM-dd")] DateOnly date,
        [Description("Categoria (opcional; padrão: conta de sistema conforme o tipo)")] Guid? categoryId = null,
        CancellationToken ct = default) =>
        statements.AdjustAsync(statementId, new AdjustmentRequest(kind, amountCents, description, date, categoryId), EntrySource.Mcp, ct);
    [McpServerTool(Name = "correct_card_purchase_cycle", Title = "Corrigir ciclo de uma compra", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Move a compra confirmada para um ciclo posterior, incluindo suas parcelas. Não recria dívida ou pagamento. " +
        "Antes de confirmar, mostre os ciclos atual e novo e os efeitos nas faturas." + Confirm)]
    public static Task<PurchaseDto> CorrectCardPurchaseCycle(CardService cards,
        [Description("Id da compra")] Guid purchaseId,
        [Description("Mês inicial atual yyyy-MM")] string expectedFirstStatementMonth,
        [Description("Novo mês inicial yyyy-MM")] string firstStatementMonth,
        [Description("Motivo da correção")] string reason,
        CancellationToken ct = default) =>
        cards.CorrectCycleAsync(purchaseId, new CorrectPurchaseCycleRequest(expectedFirstStatementMonth, firstStatementMonth, reason),
            EntrySource.Mcp, ct);
}
