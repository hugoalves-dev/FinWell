using System.ComponentModel;
using FinWell.Application.Accounts;
using FinWell.Application.Cards;
using FinWell.Application.Imports;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Application.Schedules;
using FinWell.Application.Transactions;
using FinWell.Domain.Calendar;
using FinWell.Domain.Schedules;
using ModelContextProtocol.Server;

namespace FinWell.Host.Mcp;

/// <summary>
/// Write tools apply immediately, through the same services (and ledger invariants) as the REST API,
/// recorded with source "Mcp" and audited as "mcp:&lt;owner&gt;". The assistant must confirm with the user in the
/// conversation before calling them. No tool runs SQL, calls arbitrary URLs, executes commands or deletes data.
/// </summary>
[McpServerToolType]
public sealed class WriteTools
{
    private const string Confirm =
        " Grava imediatamente. Antes de chamar, mostre ao usuário exatamente o que será gravado (valores em reais, datas, contas, parcelas) e só chame depois que ele confirmar explicitamente nesta conversa.";

    [McpServerTool(Name = "create_account", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria uma conta de caixa (corrente, poupança, carteira, benefício) com saldo inicial opcional. Cartões usam create_card." + Confirm)]
    public static Task<AccountDto> CreateAccount(AccountService accounts,
        [Description("Nome da conta")] string name,
        [Description("Checking, Savings, Wallet, Benefit ou OtherAsset")] AccountKind kind,
        [Description("Instituição (opcional)")] string? institution = null,
        [Description("Saldo inicial em centavos (pode ser negativo)")] long openingBalanceCents = 0,
        [Description("Data do saldo inicial yyyy-MM-dd")] DateOnly? openingDate = null,
        CancellationToken ct = default) =>
        accounts.CreateAsync(new CreateAccountRequest(name, kind, institution, null, openingBalanceCents, openingDate), ct);

    [McpServerTool(Name = "create_card", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cadastra um cartão de crédito (sem número completo nem CVV): emissor, limite, dia de fechamento e de vencimento." + Confirm)]
    public static Task<CardDto> CreateCard(CardService cards,
        [Description("Apelido do cartão")] string name,
        [Description("Emissor (ex.: Nubank)")] string issuer,
        [Description("Limite em centavos")] long limitCents,
        [Description("Dia de fechamento (1–31)")] int closingDay,
        [Description("Dia de vencimento (1–31)")] int dueDay,
        [Description("4 últimos dígitos (opcional)")] string? lastDigits = null,
        CancellationToken ct = default) =>
        cards.CreateAsync(new CreateCardRequest(name, issuer, limitCents, closingDay, dueDay, lastDigits), ct);

    [McpServerTool(Name = "create_transaction", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra uma receita ou despesa em conta de caixa. Compras no cartão usam create_card_purchase." + Confirm)]
    public static Task<TransactionDto> CreateTransaction(TransactionService transactions,
        [Description("Income ou Expense")] TransactionKind kind,
        [Description("Conta de caixa")] Guid accountId,
        [Description("Valor positivo em centavos")] long amountCents,
        [Description("Data yyyy-MM-dd")] DateOnly occurredOn,
        [Description("Descrição")] string description,
        [Description("Categoria (list_categories)")] Guid? categoryId = null,
        CancellationToken ct = default) =>
        transactions.CreateAsync(new CreateTransactionRequest(kind, accountId, amountCents, occurredOn, description, CategoryId: categoryId), EntrySource.Mcp, ct);

    [McpServerTool(Name = "create_transfer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Transfere entre contas próprias (não gera receita/despesa). Pagamento de fatura usa pay_statement." + Confirm)]
    public static Task<TransactionDto> CreateTransfer(TransactionService transactions,
        [Description("Conta de origem")] Guid fromAccountId,
        [Description("Conta de destino")] Guid toAccountId,
        [Description("Valor positivo em centavos")] long amountCents,
        [Description("Data yyyy-MM-dd")] DateOnly date,
        [Description("Descrição")] string? description = null,
        CancellationToken ct = default) =>
        transactions.TransferAsync(new TransferRequest(fromAccountId, toAccountId, amountCents, date, description), EntrySource.Mcp, ct);

    [McpServerTool(Name = "create_card_purchase", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra compra no cartão, à vista ou parcelada: a dívida total é reconhecida na hora e cada parcela vai para sua fatura. Use preview_card_purchase para mostrar as faturas antes." + Confirm)]
    public static Task<PurchaseDto> CreateCardPurchase(CardService cards,
        [Description("Id do cartão")] Guid cardId,
        [Description("Data da compra yyyy-MM-dd")] DateOnly purchasedOn,
        [Description("Valor total em centavos")] long totalCents,
        [Description("Quantidade de parcelas")] int installmentCount,
        [Description("Descrição")] string description,
        [Description("Categoria de despesa")] Guid categoryId,
        [Description("Fatura inicial yyyy-MM (opcional; padrão: regra do cartão)")] string? firstStatementMonth = null,
        [Description("true = compra ainda não feita (não entra na dívida)")] bool planned = false,
        CancellationToken ct = default) =>
        cards.PurchaseAsync(cardId, new PurchaseRequest(purchasedOn, totalCents, installmentCount, description, categoryId,
            FirstStatementMonth: firstStatementMonth, Planned: planned), EntrySource.Mcp, ct);

    [McpServerTool(Name = "pay_statement", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Paga uma fatura (total, parcial ou antecipado) a partir de uma conta de caixa: reduz caixa e dívida, sem nova despesa." + Confirm)]
    public static Task<StatementPaymentDto> PayStatement(StatementService statements,
        [Description("Id da fatura")] Guid statementId,
        [Description("Conta de origem")] Guid fromAccountId,
        [Description("Valor em centavos")] long amountCents,
        [Description("Data do pagamento yyyy-MM-dd")] DateOnly paidOn,
        CancellationToken ct = default) =>
        statements.PayAsync(statementId, new PayStatementRequest(fromAccountId, amountCents, paidOn), EntrySource.Mcp, ct);

    [McpServerTool(Name = "allocate_reservation", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reserva dinheiro real para categoria, meta ou fatura (não altera saldo bancário)." + Confirm)]
    public static Task<BucketDto> AllocateReservation(ReservationService reservations,
        [Description("Category, Goal ou Statement")] BucketKind kind,
        [Description("Id do destino")] Guid targetId,
        [Description("Valor em centavos")] long amountCents,
        CancellationToken ct = default) =>
        reservations.AllocateAsync(new AllocateRequest(kind, targetId, amountCents), ct);

    [McpServerTool(Name = "create_schedule", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria recorrência mensal (salário, conta fixa, assinatura). Gera só previsões; nada é lançado até confirmar cada ocorrência." + Confirm)]
    public static Task<ScheduleDto> CreateSchedule(ScheduleService schedules,
        [Description("Nome")] string name,
        [Description("Income ou Expense")] ScheduleKind kind,
        [Description("Valor em centavos")] long amountCents,
        [Description("Conta de caixa ou conta do cartão")] Guid accountId,
        [Description("Início yyyy-MM-dd")] DateOnly startDate,
        [Description("Dia do mês (1–31)")] int? dayOfMonth = null,
        [Description("N-ésimo dia útil (ex.: 5)")] int? nthBusinessDay = null,
        [Description("Categoria")] Guid? categoryId = null,
        [Description("Valor varia (estimado)")] bool isEstimate = false,
        CancellationToken ct = default) =>
        schedules.CreateAsync(new ScheduleRequest(name, kind, amountCents, accountId, Frequency.Monthly, startDate,
            DayOfMonth: dayOfMonth, NthBusinessDay: nthBusinessDay, Shift: ShiftPolicy.Next,
            Calendar: kind == ScheduleKind.Income ? CalendarKind.Labor : CalendarKind.Banking, IsEstimate: isEstimate, CategoryId: categoryId), ct);

    [McpServerTool(Name = "preview_statement_import", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lê um extrato ou fatura (CSV ou OFX, detectado automaticamente) e mostra as linhas novas, repetidas e com erro. Não lança nada no razão. " +
        "Presets CSV: nubank (extrato da conta), nubank-card (fatura do cartão), actual. Para fatura de cartão informe statementMonth (yyyy-MM, mês de vencimento da fatura). " +
        "Mostre o resumo ao usuário antes de confirm_statement_import.")]
    public static Task<ImportPreviewDto> PreviewStatementImport(CsvImportService imports,
        [Description("Conta de caixa ou conta do cartão (accountId do cartão em get_card_overview)")] Guid accountId,
        [Description("Conteúdo do arquivo (texto CSV ou OFX)")] string content,
        [Description("Preset CSV: nubank, nubank-card ou actual (ignorado para OFX)")] string? preset = null,
        [Description("Mês da fatura yyyy-MM (obrigatório para cartão)")] string? statementMonth = null,
        [Description("Nome do arquivo")] string? fileName = null,
        CancellationToken ct = default) =>
        imports.PreviewAsync(new PreviewImportRequest(accountId, Preset: OfxReader.LooksLikeOfx(content) ? null : preset, FileName: fileName,
            StatementMonth: statementMonth, Content: content), ct);

    [McpServerTool(Name = "confirm_statement_import", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Envia as linhas novas de uma prévia para revisão (list_pending_imports). Linhas já importadas nunca são duplicadas." + Confirm)]
    public static Task<ImportResultDto> ConfirmStatementImport(CsvImportService imports,
        [Description("Id retornado por preview_statement_import")] Guid batchId,
        CancellationToken ct = default) =>
        imports.ConfirmAsync(batchId, ct);

    [McpServerTool(Name = "review_imported_records", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Revisa registros importados: Link (vincula a lançamento/parcela/previsão existente — use as sugestões), Create (cria; em cartão exige categoryId e parcelas k/m viram compra parcelada das parcelas restantes; " +
        "em conta, informe statementId para registrar pagamento de fatura em vez de despesa) ou Ignore. Prefira Link quando houver sugestão para não duplicar." + Confirm)]
    public static Task<ApproveResultDto> ReviewImportedRecords(ReconciliationService reconciliation,
        [Description("Itens: recordId, action (Link|Create|Ignore), targetType, targetId, categoryId, statementId, description")] IReadOnlyList<ReviewItem> items,
        CancellationToken ct = default) =>
        reconciliation.ApproveAsync(new ApproveRequest(items), ct);
}
