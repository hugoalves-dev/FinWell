using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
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

/// <summary>Kinds a cash transaction created through MCP can have (transfers, card purchases and bill payments have their own tools).</summary>
public enum CashTransactionKind { Income, Expense }

/// <summary>Account kinds create_account supports; cards use create_card and loans are not created through MCP.</summary>
public enum CashAccountKind { Checking, Savings, Wallet, Benefit, OtherAsset }

/// <summary>
/// Write tools apply immediately, through the same services (and ledger invariants) as the REST API,
/// recorded with source "Mcp" and audited as "mcp:&lt;owner&gt;". They only record facts in FinWell: none moves real
/// money, runs SQL, calls arbitrary URLs, executes commands or deletes data. The assistant must confirm with the user
/// in the conversation before calling them.
/// </summary>
[McpServerToolType]
public sealed class WriteTools
{
    internal const string Confirm =
        " Grava imediatamente no FinWell. Antes de chamar, mostre ao usuário exatamente o que será gravado (valores em reais, datas, contas, parcelas) e só chame depois que ele confirmar explicitamente nesta conversa.";

    internal const string MonthPattern = @"^\d{4}-(0[1-9]|1[0-2])$";

    [McpServerTool(Name = "create_account", Title = "Criar conta", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria uma conta de caixa (corrente, poupança, carteira, benefício ou outro ativo) com saldo inicial opcional. " +
        "Não use para cartão de crédito (use create_card) nem para empréstimos." + Confirm)]
    public static Task<AccountDto> CreateAccount(AccountService accounts,
        [Description("Nome da conta")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Tipo: Checking (corrente), Savings (poupança), Wallet (carteira), Benefit (VR/VA) ou OtherAsset")] CashAccountKind kind,
        [Description("Instituição (opcional)")][StringLength(80)] string? institution = null,
        [Description("Saldo inicial em centavos (pode ser negativo, ex.: cheque especial)")] long openingBalanceCents = 0,
        [Description("Data do saldo inicial yyyy-MM-dd (padrão: hoje)")] DateOnly? openingDate = null,
        CancellationToken ct = default) =>
        accounts.CreateAsync(new CreateAccountRequest(name, Enum.Parse<AccountKind>(kind.ToString()), institution, null, openingBalanceCents, openingDate), ct);

    [McpServerTool(Name = "create_card", Title = "Cadastrar cartão de crédito", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cadastra um cartão de crédito: emissor, limite, dia de fechamento e de vencimento. Nunca peça nem grave o número completo ou o CVV. " +
        "Antes, confira com get_card_overview se o cartão já existe para não duplicar." + Confirm)]
    public static Task<CardDto> CreateCard(CardService cards,
        [Description("Apelido do cartão")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Emissor (ex.: Nubank)")][StringLength(80, MinimumLength = 1)] string issuer,
        [Description("Limite total em centavos")][Range(1L, long.MaxValue)] long limitCents,
        [Description("Dia de fechamento (1–31)")][Range(1, 31)] int closingDay,
        [Description("Dia de vencimento (1–31)")][Range(1, 31)] int dueDay,
        [Description("4 últimos dígitos (opcional; omita se não souber)")][RegularExpression(@"^\d{4}$")] string? lastDigits = null,
        CancellationToken ct = default) =>
        cards.CreateAsync(new CreateCardRequest(name, issuer, limitCents, closingDay, dueDay, lastDigits), ct);

    [McpServerTool(Name = "create_transaction", Title = "Registrar receita ou despesa", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra uma receita ou despesa que já aconteceu em uma conta de caixa. " +
        "Não use para compra no cartão (create_card_purchase), transferência entre contas próprias (create_transfer), pagamento de fatura (pay_statement) " +
        "nem para valores futuros ou previstos (create_schedule)." + Confirm)]
    public static Task<TransactionDto> CreateTransaction(TransactionService transactions,
        [Description("Income (receita) ou Expense (despesa)")] CashTransactionKind kind,
        [Description("Conta de caixa (list_accounts)")] Guid accountId,
        [Description("Valor positivo em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Data em que aconteceu, yyyy-MM-dd")] DateOnly occurredOn,
        [Description("Descrição")][StringLength(200, MinimumLength = 1)] string description,
        [Description("Categoria (list_categories)")] Guid? categoryId = null,
        CancellationToken ct = default) =>
        transactions.CreateAsync(new CreateTransactionRequest(Enum.Parse<TransactionKind>(kind.ToString()), accountId, amountCents, occurredOn, description,
            CategoryId: categoryId), EntrySource.Mcp, ct);

    [McpServerTool(Name = "create_transfer", Title = "Registrar transferência entre contas", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra uma transferência que já aconteceu entre contas próprias (não gera receita nem despesa). Não move dinheiro no banco. " +
        "Pagamento de fatura usa pay_statement." + Confirm)]
    public static Task<TransactionDto> CreateTransfer(TransactionService transactions,
        [Description("Conta de origem")] Guid fromAccountId,
        [Description("Conta de destino")] Guid toAccountId,
        [Description("Valor positivo em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Data yyyy-MM-dd")] DateOnly date,
        [Description("Descrição")][StringLength(200)] string? description = null,
        CancellationToken ct = default) =>
        transactions.TransferAsync(new TransferRequest(fromAccountId, toAccountId, amountCents, date, description), EntrySource.Mcp, ct);

    [McpServerTool(Name = "create_card_purchase", Title = "Registrar compra no cartão", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra compra no cartão, à vista ou parcelada; cada parcela vai para sua fatura. Com planned=false (padrão) a compra já foi feita e a dívida total é reconhecida na hora. " +
        "Com planned=true é só um plano: aparece na projeção mas não entra na dívida. Use preview_card_purchase para mostrar as faturas antes." + Confirm)]
    public static Task<PurchaseDto> CreateCardPurchase(CardService cards,
        [Description("Id do cartão (get_card_overview)")] Guid cardId,
        [Description("Data da compra yyyy-MM-dd")] DateOnly purchasedOn,
        [Description("Valor total em centavos (todas as parcelas)")][Range(1L, long.MaxValue)] long totalCents,
        [Description("Quantidade de parcelas (1 = à vista)")][Range(1, 48)] int installmentCount,
        [Description("Descrição")][StringLength(200, MinimumLength = 1)] string description,
        [Description("Categoria de despesa (list_categories)")] Guid categoryId,
        [Description("Fatura da 1ª parcela yyyy-MM (opcional; padrão: regra de fechamento do cartão)")][RegularExpression(MonthPattern)] string? firstStatementMonth = null,
        [Description("true = compra ainda não feita (só planejamento, não entra na dívida)")] bool planned = false,
        CancellationToken ct = default) =>
        cards.PurchaseAsync(cardId, new PurchaseRequest(purchasedOn, totalCents, installmentCount, description, categoryId,
            FirstStatementMonth: firstStatementMonth, Planned: planned), EntrySource.Mcp, ct);

    [McpServerTool(Name = "pay_statement", Title = "Registrar pagamento de fatura", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra no FinWell o pagamento de uma fatura que o usuário já fez no banco (total, parcial ou antecipado): reduz o caixa da conta e a dívida do cartão, sem criar nova despesa; " +
        "não movimenta dinheiro nem inicia pagamento bancário. Não use para pagamentos planejados ou hipotéticos." + Confirm)]
    public static Task<StatementPaymentDto> PayStatement(StatementService statements,
        [Description("Id da fatura (list_statements)")] Guid statementId,
        [Description("Conta de caixa de onde o dinheiro saiu")] Guid fromAccountId,
        [Description("Valor pago em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Data do pagamento yyyy-MM-dd")] DateOnly paidOn,
        CancellationToken ct = default) =>
        statements.PayAsync(statementId, new PayStatementRequest(fromAccountId, amountCents, paidOn), EntrySource.Mcp, ct);

    [McpServerTool(Name = "allocate_reservation", Title = "Reservar dinheiro", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Separa dinheiro real já existente para uma categoria, meta ou fatura. É uma marcação interna: não altera saldo bancário nem move dinheiro. " +
        "Use preview_budget_allocation para mostrar o efeito antes." + Confirm)]
    public static Task<BucketDto> AllocateReservation(ReservationService reservations,
        [Description("Category, Goal ou Statement")] BucketKind kind,
        [Description("Id do destino (categoria, meta ou fatura)")] Guid targetId,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long amountCents,
        CancellationToken ct = default) =>
        reservations.AllocateAsync(new AllocateRequest(kind, targetId, amountCents), ct);

    [McpServerTool(Name = "create_schedule", Title = "Criar recorrência mensal", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria recorrência mensal (salário, conta fixa, assinatura). Gera só previsões; nada é lançado até cada ocorrência ser confirmada. " +
        "Informe dayOfMonth (dia fixo) ou nthBusinessDay (n-ésimo dia útil); se ambos vierem, nthBusinessDay prevalece. Sem nenhum, usa o dia de startDate. " +
        "Datas em fim de semana/feriado vão para o próximo dia útil." + Confirm)]
    public static Task<ScheduleDto> CreateSchedule(ScheduleService schedules,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Income (receita) ou Expense (despesa)")] ScheduleKind kind,
        [Description("Valor em centavos (estimado se isEstimate=true)")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Conta de caixa ou conta do cartão")] Guid accountId,
        [Description("Primeira ocorrência possível yyyy-MM-dd")] DateOnly startDate,
        [Description("Dia fixo do mês (1–31); ignorado se nthBusinessDay for informado")][Range(1, 31)] int? dayOfMonth = null,
        [Description("N-ésimo dia útil do mês (1–23, ex.: 5 = 5º dia útil); prevalece sobre dayOfMonth")][Range(1, 23)] int? nthBusinessDay = null,
        [Description("Categoria (list_categories)")] Guid? categoryId = null,
        [Description("true = valor varia de mês a mês (estimado)")] bool isEstimate = false,
        CancellationToken ct = default) =>
        schedules.CreateAsync(new ScheduleRequest(name, kind, amountCents, accountId, Frequency.Monthly, startDate,
            DayOfMonth: nthBusinessDay is null ? dayOfMonth : null, NthBusinessDay: nthBusinessDay, Shift: ShiftPolicy.Next,
            Calendar: kind == ScheduleKind.Income ? CalendarKind.Labor : CalendarKind.Banking, IsEstimate: isEstimate, CategoryId: categoryId), ct);

    [McpServerTool(Name = "preview_statement_import", Title = "Pré-visualizar importação de extrato", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lê um extrato ou fatura (CSV ou OFX, detectado automaticamente) e mostra as linhas novas, repetidas e com erro. " +
        "Salva o resultado como uma prévia (lote) que não altera saldos nem o razão; o id retornado é usado em confirm_statement_import. " +
        "A prévia não expira, e reenviar o mesmo arquivo gera nova prévia sem duplicar nada (linhas já importadas aparecem como repetidas). " +
        "Presets CSV: nubank (extrato da conta), nubank-card (fatura do cartão), actual. Para fatura de cartão informe statementMonth (yyyy-MM, mês de vencimento). " +
        "Mostre o resumo ao usuário antes de confirm_statement_import.")]
    public static Task<ImportPreviewDto> PreviewStatementImport(CsvImportService imports,
        [Description("Conta de caixa ou conta do cartão (accountId do cartão em get_card_overview)")] Guid accountId,
        [Description("Conteúdo do arquivo (texto CSV ou OFX)")][StringLength(4_000_000, MinimumLength = 1)] string content,
        [Description("Preset CSV: nubank, nubank-card ou actual (ignorado para OFX)")][RegularExpression("^(nubank|nubank-card|actual)$")] string? preset = null,
        [Description("Mês da fatura yyyy-MM (obrigatório para cartão)")][RegularExpression(MonthPattern)] string? statementMonth = null,
        [Description("Nome do arquivo")][StringLength(200)] string? fileName = null,
        CancellationToken ct = default) =>
        imports.PreviewAsync(new PreviewImportRequest(accountId, Preset: OfxReader.LooksLikeOfx(content) ? null : preset, FileName: fileName,
            StatementMonth: statementMonth, Content: content), ct);

    [McpServerTool(Name = "confirm_statement_import", Title = "Confirmar importação de extrato", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Envia as linhas novas de uma prévia para a fila de revisão (list_pending_imports). Ainda não lança nada no razão. " +
        "Repetir a chamada não duplica: linhas já importadas nunca entram de novo." + Confirm)]
    public static Task<ImportResultDto> ConfirmStatementImport(CsvImportService imports,
        [Description("Id retornado por preview_statement_import")] Guid batchId,
        CancellationToken ct = default) =>
        imports.ConfirmAsync(batchId, ct);

    [McpServerTool(Name = "review_imported_records", Title = "Revisar registros importados", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Decide cada registro importado (list_pending_imports): " +
        "Link vincula a um lançamento, parcela ou previsão que já existe; Create cria o lançamento (em cartão exige categoryId e parcelas k/m viram compra parcelada das parcelas restantes; " +
        "em conta, informe statementId para pagamento de fatura, ou transferAccountId para transferência entre contas próprias — Pix entre suas contas, aplicação/resgate de RDB ou caixinha — sem gerar receita ou despesa); Ignore descarta. " +
        "As sugestões de Link são heurísticas: confira se valor, data e descrição batem antes de usar e, na dúvida, pergunte ao usuário. " +
        "Use Link quando o lançamento já existe (evita duplicar) e Create quando não existe. " +
        "Create numa parcela que já foi gerada a partir de uma fatura anterior (mesma compra, valor e fatura) vira vínculo automaticamente, sem somar a dívida de novo. " +
        "Os valores das parcelas seguem o que o emissor cobrou: parcelas já importadas definem cada fatura e diferenças de centavos (até R$ 0,10) são acertadas sem mudar o total." + Confirm)]
    public static Task<ApproveResultDto> ReviewImportedRecords(ReconciliationService reconciliation,
        [Description("Itens: recordId, action (Link|Create|Ignore), targetType, targetId, categoryId, statementId, transferAccountId, description")][MinLength(1)] IReadOnlyList<ReviewItem> items,
        CancellationToken ct = default) =>
        reconciliation.ApproveAsync(new ApproveRequest(items), ct);
}
