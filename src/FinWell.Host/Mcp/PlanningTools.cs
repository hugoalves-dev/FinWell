using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using FinWell.Application.Abstractions;
using FinWell.Application.Accounts;
using FinWell.Application.Budget;
using FinWell.Application.Cards;
using FinWell.Application.Common;
using FinWell.Application.Goals;
using FinWell.Application.Loans;
using FinWell.Application.Model;
using FinWell.Application.Reservations;
using FinWell.Application.Schedules;
using FinWell.Domain.Budget;
using FinWell.Host.Endpoints;
using ModelContextProtocol.Server;
using static FinWell.Host.Mcp.WriteTools;

namespace FinWell.Host.Mcp;

/// <summary>
/// Planning and routine: occurrences, schedules, planned purchases, reservations, budget, goals, categories, cards, accounts and loans.
/// Update tools take only the fields to change; omitted fields keep their current value.
/// </summary>
[McpServerToolType]
public sealed class PlanningTools
{
    private const string Partial = " Campos omitidos mantêm o valor atual.";

    [McpServerTool(Name = "confirm_occurrence", Title = "Confirmar previsão", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Confirma que uma previsão de recorrência aconteceu (ex.: salário caiu) e lança o valor real: receita/despesa na conta, ou compra à vista se a recorrência for no cartão. " +
        "Informe o valor e a data reais quando diferirem do previsto. Não use para previsões que não aconteceram (skip_occurrence) nem para só remarcar (update_occurrence)." + Confirm)]
    public static Task<OccurrenceDto> ConfirmOccurrence(OccurrenceService occurrences,
        [Description("Id da ocorrência (list_occurrences)")] Guid occurrenceId,
        [Description("Valor real em centavos (padrão: o previsto)")][Range(1L, long.MaxValue)] long? amountCents = null,
        [Description("Data real yyyy-MM-dd (padrão: a prevista)")] DateOnly? postedOn = null,
        [Description("Conta onde caiu/saiu (padrão: a da recorrência)")] Guid? accountId = null,
        CancellationToken ct = default) =>
        occurrences.ConfirmAsync(occurrenceId, new ConfirmOccurrenceRequest(amountCents, postedOn, accountId), EntrySource.Mcp, ct);

    [McpServerTool(Name = "skip_occurrence", Title = "Pular previsão", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Marca uma previsão como pulada (não vai acontecer neste mês); ela sai da projeção. A recorrência continua valendo para os meses seguintes." + Confirm)]
    public static Task<OccurrenceDto> SkipOccurrence(OccurrenceService occurrences,
        [Description("Id da ocorrência (list_occurrences)")] Guid occurrenceId, CancellationToken ct = default) =>
        occurrences.SkipAsync(occurrenceId, ct);

    [McpServerTool(Name = "update_occurrence", Title = "Ajustar previsão", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Ajusta valor e data de uma única previsão ainda não confirmada; a recorrência não muda. Para mudar todos os meses use update_schedule." + Confirm)]
    public static Task<OccurrenceDto> UpdateOccurrence(OccurrenceService occurrences,
        [Description("Id da ocorrência (list_occurrences)")] Guid occurrenceId,
        [Description("Novo valor previsto em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Nova data prevista yyyy-MM-dd")] DateOnly expectedOn,
        CancellationToken ct = default) =>
        occurrences.UpdateAsync(occurrenceId, new UpdateOccurrenceRequest(amountCents, expectedOn), ct);

    [McpServerTool(Name = "update_schedule", Title = "Alterar recorrência", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Altera uma recorrência (valor, conta, dia, categoria, fim). scope=All reescreve a regra inteira; scope=Following encerra a regra antes de effectiveFrom e cria uma nova a partir dessa data, " +
        "preservando o histórico (use para reajuste de salário ou aluguel). Previsões futuras são regeneradas; confirmadas não mudam. " +
        "Informe dayOfMonth ou nthBusinessDay para trocar o dia." + Partial + Confirm)]
    public static async Task<ScheduleDto> UpdateSchedule(ScheduleService schedules,
        [Description("Id da recorrência (list_schedules)")] Guid scheduleId,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string? name = null,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long? amountCents = null,
        [Description("Conta de caixa ou conta do cartão")] Guid? accountId = null,
        [Description("Dia fixo do mês (1–31); substitui nthBusinessDay")][Range(1, 31)] int? dayOfMonth = null,
        [Description("N-ésimo dia útil (1–23); substitui dayOfMonth")][Range(1, 23)] int? nthBusinessDay = null,
        [Description("Categoria (list_categories)")] Guid? categoryId = null,
        [Description("true = valor estimado")] bool? isEstimate = null,
        [Description("Última data possível yyyy-MM-dd (encerra a recorrência)")] DateOnly? endDate = null,
        [Description("All (regra inteira) ou Following (a partir de effectiveFrom)")] EditScope scope = EditScope.All,
        [Description("Com scope=Following: data a partir da qual vale yyyy-MM-dd (padrão: hoje)")] DateOnly? effectiveFrom = null,
        CancellationToken ct = default)
    {
        var s = await schedules.GetAsync(scheduleId, ct);
        var (day, nth) = nthBusinessDay is not null ? ((int?)null, nthBusinessDay) : dayOfMonth is not null ? (dayOfMonth, (int?)null) : (s.DayOfMonth, s.NthBusinessDay);
        var rule = new ScheduleRequest(name ?? s.Name, s.Kind, amountCents ?? s.AmountCents, accountId ?? s.AccountId, s.Frequency, s.StartDate, s.Interval,
            endDate ?? s.EndDate, day, nth, s.Shift, s.Calendar, s.SaturdayIsBusinessDay, isEstimate ?? s.IsEstimate, categoryId ?? s.CategoryId, s.IncomeType);
        return await schedules.UpdateAsync(scheduleId, new UpdateScheduleRequest(rule, scope, effectiveFrom), ct);
    }

    [McpServerTool(Name = "pause_schedule", Title = "Pausar ou retomar recorrência", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Pausa uma recorrência (remove as previsões futuras ainda não confirmadas) ou retoma (paused=false, regenera as previsões). Lançamentos já confirmados não mudam." + Confirm)]
    public static Task<ScheduleDto> PauseSchedule(ScheduleService schedules,
        [Description("Id da recorrência (list_schedules)")] Guid scheduleId,
        [Description("true = pausar, false = retomar")] bool paused = true,
        CancellationToken ct = default) =>
        schedules.PauseAsync(scheduleId, paused, ct);

    [McpServerTool(Name = "confirm_planned_purchase", Title = "Confirmar compra planejada", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Transforma uma compra planejada no cartão (planned=true) em compra feita, sem duplicar: a dívida total passa a ser reconhecida. " +
        "Se a data real for outra, informe purchasedOn (as faturas são recalculadas). Não use para registrar compra nova (create_card_purchase)." + Confirm)]
    public static Task<PurchaseDto> ConfirmPlannedPurchase(CardService cards,
        [Description("Id da compra planejada (list_card_purchases com status=Planned)")] Guid purchaseId,
        [Description("Data real da compra yyyy-MM-dd (padrão: a planejada)")] DateOnly? purchasedOn = null,
        CancellationToken ct = default) =>
        cards.ConfirmPlannedAsync(purchaseId, purchasedOn, ct);

    [McpServerTool(Name = "release_reservation", Title = "Liberar reserva", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Devolve ao caixa livre parte do dinheiro reservado para uma categoria, meta ou fatura. É marcação interna: não altera saldo bancário. " +
        "Para meta prefira withdraw_from_goal; para trocar de destino use move_reservation." + Confirm)]
    public static Task<BucketDto> ReleaseReservation(ReservationService reservations,
        [Description("Category, Goal ou Statement")] BucketKind kind,
        [Description("Id do destino (list_reservations)")] Guid targetId,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Motivo (opcional)")][StringLength(200)] string? reason = null,
        CancellationToken ct = default) =>
        reservations.ReleaseAsync(new AllocateRequest(kind, targetId, amountCents, null, reason), ct);

    [McpServerTool(Name = "move_reservation", Title = "Mover reserva", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Move dinheiro reservado de um destino para outro numa só operação (ex.: da categoria Mercado para a cobertura da fatura). Não altera saldo bancário." + Confirm)]
    public static Task<ReservationsDto> MoveReservation(ReservationService reservations,
        [Description("Origem: Category, Goal ou Statement")] BucketKind fromKind,
        [Description("Id da origem")] Guid fromTargetId,
        [Description("Destino: Category, Goal ou Statement")] BucketKind toKind,
        [Description("Id do destino")] Guid toTargetId,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long amountCents,
        [Description("Motivo (opcional)")][StringLength(200)] string? reason = null,
        CancellationToken ct = default) =>
        reservations.MoveAsync(new MoveReservationRequest(new BucketTarget(fromKind, fromTargetId), new BucketTarget(toKind, toTargetId), amountCents, null, reason), ct);

    [McpServerTool(Name = "set_budget_line", Title = "Definir valor planejado no orçamento", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Define quanto está planejado para uma categoria num mês (substitui o valor anterior; 0 zera). Planejar não reserva dinheiro: para isso use allocate_reservation." + Confirm)]
    public static Task<BudgetLineDto> SetBudgetLine(BudgetService budget,
        [Description("Mês yyyy-MM")][RegularExpression(MonthPattern)] string month,
        [Description("Categoria (list_categories)")] Guid categoryId,
        [Description("Valor planejado em centavos (0 ou mais)")][Range(0L, long.MaxValue)] long plannedCents,
        CancellationToken ct = default) =>
        budget.SetLineAsync(BudgetEndpoints.Month(month), categoryId, new SetLineRequest(plannedCents), ct);

    [McpServerTool(Name = "set_budget_mode", Title = "Definir modo do orçamento", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Define o modo do orçamento do mês: Simple (acompanhamento), Envelope (envelopes) ou StrictZbb (base zero: todo real precisa ter destino)." + Confirm)]
    public static Task<BudgetMonthDto> SetBudgetMode(BudgetService budget,
        [Description("Mês yyyy-MM")][RegularExpression(MonthPattern)] string month,
        [Description("Simple, Envelope ou StrictZbb")] BudgetMode mode,
        CancellationToken ct = default) =>
        budget.SetModeAsync(BudgetEndpoints.Month(month), new SetModeRequest(mode), ct);

    [McpServerTool(Name = "copy_previous_budget", Title = "Copiar orçamento do mês anterior", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Copia os valores planejados (e o modo) do mês anterior para o mês informado. Linhas que já existem no mês não são sobrescritas." + Confirm)]
    public static Task<BudgetMonthDto> CopyPreviousBudget(BudgetService budget,
        [Description("Mês de destino yyyy-MM")][RegularExpression(MonthPattern)] string month,
        CancellationToken ct = default) =>
        budget.CopyPreviousAsync(BudgetEndpoints.Month(month), ct);

    [McpServerTool(Name = "create_goal", Title = "Criar meta", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria uma meta (reserva de emergência, manutenção, compra) com valor alvo e prazo opcionais. Criar não reserva dinheiro: use contribute_to_goal. " +
        "Confira com list_goals se a meta já existe." + Confirm)]
    public static Task<GoalDto> CreateGoal(GoalService goals,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Emergency, Maintenance, Purchase ou Other")] GoalKind kind,
        [Description("Valor alvo em centavos")][Range(1L, long.MaxValue)] long targetCents,
        [Description("Prazo yyyy-MM-dd (opcional)")] DateOnly? targetDate = null,
        [Description("Aporte mensal planejado em centavos (opcional)")][Range(0L, long.MaxValue)] long? plannedMonthlyCents = null,
        CancellationToken ct = default) =>
        goals.CreateAsync(new GoalRequest(name, kind, targetCents, targetDate, plannedMonthlyCents), ct);

    [McpServerTool(Name = "update_goal", Title = "Alterar meta", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Altera nome, tipo, valor alvo, prazo ou aporte planejado de uma meta, ou a arquiva (archived=true). Não move dinheiro reservado." + Partial + Confirm)]
    public static async Task<GoalDto> UpdateGoal(GoalService goals,
        [Description("Id da meta (list_goals)")] Guid goalId,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string? name = null,
        [Description("Emergency, Maintenance, Purchase ou Other")] GoalKind? kind = null,
        [Description("Valor alvo em centavos")][Range(1L, long.MaxValue)] long? targetCents = null,
        [Description("Prazo yyyy-MM-dd")] DateOnly? targetDate = null,
        [Description("Aporte mensal planejado em centavos")][Range(0L, long.MaxValue)] long? plannedMonthlyCents = null,
        [Description("true = arquivar, false = reativar")] bool? archived = null,
        CancellationToken ct = default)
    {
        var g = await goals.GetAsync(goalId, ct);
        return await goals.UpdateAsync(goalId, new GoalRequest(name ?? g.Name, kind ?? g.Kind, targetCents ?? g.TargetCents, targetDate ?? g.TargetDate,
            plannedMonthlyCents ?? g.PlannedMonthlyCents, archived ?? g.Archived), ct);
    }

    [McpServerTool(Name = "contribute_to_goal", Title = "Aportar em meta", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reserva dinheiro real já existente para uma meta. É marcação interna: não altera saldo bancário nem cria despesa. " +
        "Se o dinheiro foi de fato aplicado em outra conta (ex.: caixinha), registre também create_transfer." + Confirm)]
    public static Task<GoalDto> ContributeToGoal(GoalService goals,
        [Description("Id da meta (list_goals)")] Guid goalId,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long amountCents,
        CancellationToken ct = default) =>
        goals.ContributeAsync(goalId, new GoalAmountRequest(amountCents), ct);

    [McpServerTool(Name = "withdraw_from_goal", Title = "Resgatar de meta", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Devolve ao caixa livre dinheiro reservado numa meta. Não altera saldo bancário." + Confirm)]
    public static Task<GoalDto> WithdrawFromGoal(GoalService goals,
        [Description("Id da meta (list_goals)")] Guid goalId,
        [Description("Valor em centavos")][Range(1L, long.MaxValue)] long amountCents,
        CancellationToken ct = default) =>
        goals.WithdrawAsync(goalId, new GoalAmountRequest(amountCents), ct);

    [McpServerTool(Name = "create_category", Title = "Criar categoria", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cria uma categoria de receita ou despesa. Confira antes com list_categories se já existe uma equivalente para não duplicar. " +
        "Política de orçamento: Tracking (só acompanha), MonthlyCap (teto mensal), Envelope, SinkingFund (fundo para gasto futuro) ou BillCoverage (cobertura de fatura)." + Confirm)]
    public static Task<CategoryDto> CreateCategory(CategoryService categories,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Income (receita) ou Expense (despesa); não pode ser trocado depois")] CategoryKind kind,
        [Description("Tracking, MonthlyCap, Envelope, SinkingFund ou BillCoverage")] CategoryPolicy policy = CategoryPolicy.Tracking,
        [Description("true = saldo não gasto passa para o mês seguinte")] bool rollover = false,
        [Description("true = estouro também passa (negativo) para o mês seguinte")] bool allowNegativeRollover = false,
        [Description("true = gastos no cartão movem a reserva para a cobertura da fatura")] bool moveToBillCoverage = false,
        [Description("Categoria pai (opcional)")] Guid? parentId = null,
        CancellationToken ct = default) =>
        categories.CreateAsync(new CategoryRequest(name, kind, policy, rollover, allowNegativeRollover, moveToBillCoverage, parentId), ct);

    [McpServerTool(Name = "update_category", Title = "Alterar categoria", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Altera nome, política de orçamento, rollover ou categoria pai, ou arquiva (archived=true). O tipo (receita/despesa) não muda. " +
        "Arquivar só esconde a categoria de novos lançamentos; o histórico continua." + Partial + Confirm)]
    public static async Task<CategoryDto> UpdateCategory(CategoryService categories,
        [Description("Id da categoria (list_categories)")] Guid categoryId,
        [Description("Nome")][StringLength(80, MinimumLength = 1)] string? name = null,
        [Description("Tracking, MonthlyCap, Envelope, SinkingFund ou BillCoverage")] CategoryPolicy? policy = null,
        [Description("true = saldo não gasto passa para o mês seguinte")] bool? rollover = null,
        [Description("true = estouro também passa (negativo) para o mês seguinte")] bool? allowNegativeRollover = null,
        [Description("true = gastos no cartão movem a reserva para a cobertura da fatura")] bool? moveToBillCoverage = null,
        [Description("Categoria pai")] Guid? parentId = null,
        [Description("true = arquivar, false = reativar")] bool? archived = null,
        CancellationToken ct = default)
    {
        var c = (await categories.ListAsync(ct)).FirstOrDefault(x => x.Id == categoryId)
            ?? throw AppException.NotFound("Categoria");
        return await categories.UpdateAsync(categoryId, new CategoryRequest(name ?? c.Name, c.Kind, policy ?? c.Policy, rollover ?? c.Rollover,
            allowNegativeRollover ?? c.AllowNegativeRollover, moveToBillCoverage ?? c.MoveToBillCoverage, parentId ?? c.ParentId, c.Color, archived ?? c.Archived), ct);
    }

    [McpServerTool(Name = "update_card", Title = "Alterar cartão", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Altera apelido, emissor, limite, dia de fechamento ou de vencimento de um cartão, ou o status: Active, Blocked (bloqueado) ou Closed (encerrado). " +
        "Encerrar não apaga compras, faturas nem dívida. Mudar fechamento/vencimento vale para faturas ainda não geradas. Nunca peça nem grave o número completo ou o CVV." + Partial + Confirm)]
    public static async Task<CardDto> UpdateCard(CardService cards,
        [Description("Id do cartão (get_card_overview)")] Guid cardId,
        [Description("Apelido")][StringLength(80, MinimumLength = 1)] string? name = null,
        [Description("Emissor")][StringLength(80, MinimumLength = 1)] string? issuer = null,
        [Description("Limite total em centavos")][Range(1L, long.MaxValue)] long? limitCents = null,
        [Description("Dia de fechamento (1–31)")][Range(1, 31)] int? closingDay = null,
        [Description("Dia de vencimento (1–31)")][Range(1, 31)] int? dueDay = null,
        [Description("Active, Blocked ou Closed")] CardStatus? status = null,
        CancellationToken ct = default)
    {
        var c = await cards.GetAsync(cardId, ct);
        return await cards.UpdateAsync(cardId, new UpdateCardRequest(name ?? c.Name, issuer ?? c.Issuer, limitCents ?? c.LimitCents, closingDay ?? c.ClosingDay,
            dueDay ?? c.DueDay, c.LastDigits, c.DueShift, status ?? c.Status, c.Color), ct);
    }

    [McpServerTool(Name = "set_card_issuer_limit", Title = "Informar limite disponível do banco", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra o limite disponível que o banco/app do cartão mostra numa data, para comparar com o limite estimado pelo FinWell (get_card_overview mostra a divergência). " +
        "Não altera dívida nem faturas." + Confirm)]
    public static Task<CardDto> SetCardIssuerLimit(CardService cards, IClock clock,
        [Description("Id do cartão (get_card_overview)")] Guid cardId,
        [Description("Limite disponível informado pelo banco, em centavos")][Range(0L, long.MaxValue)] long availableCents,
        [Description("Data da consulta yyyy-MM-dd (padrão: hoje)")] DateOnly? on = null,
        CancellationToken ct = default) =>
        cards.SetIssuerLimitAsync(cardId, new IssuerLimitRequest(availableCents, on ?? clock.Today), ct);

    [McpServerTool(Name = "archive_account", Title = "Arquivar conta", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Arquiva uma conta que não é mais usada (some das listas e de novos lançamentos) ou a reativa (archived=false). " +
        "Nada é apagado: lançamentos e saldo histórico continuam no razão e na auditoria. Confira antes com get_account_balance se o saldo está zerado." + Confirm)]
    public static Task<AccountDto> ArchiveAccount(AccountService accounts,
        [Description("Id da conta (list_accounts)")] Guid accountId,
        [Description("true = arquivar, false = reativar")] bool archived = true,
        CancellationToken ct = default) =>
        accounts.ArchiveAsync(accountId, archived, ct);

    [McpServerTool(Name = "create_loan", Title = "Cadastrar financiamento", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cadastra um financiamento ou empréstimo com o cronograma de parcelas informado pelo contrato (número, vencimento, valor e, se souber, principal/juros/tarifas, que devem somar o valor). " +
        "Informe outstandingCents só se souber o saldo devedor real; omitido, a dívida fica como desconhecida (nunca estimada). Confira com list_loans se já existe." + Confirm)]
    public static Task<LoanDto> CreateLoan(LoanService loans,
        [Description("Nome (ex.: Financiamento do carro)")][StringLength(80, MinimumLength = 1)] string name,
        [Description("Data de início yyyy-MM-dd")] DateOnly startDate,
        [Description("Parcelas: number, dueDate (yyyy-MM-dd), amountCents e opcionais principalCents, interestCents, feesCents")][MinLength(1)][MaxLength(600)] IReadOnlyList<LoanInstallmentRequest> installments,
        [Description("Credor (opcional)")][StringLength(80)] string? lender = null,
        [Description("Valor financiado em centavos (opcional)")][Range(1L, long.MaxValue)] long? principalCents = null,
        [Description("Saldo devedor atual em centavos (opcional; só se souber)")][Range(1L, long.MaxValue)] long? outstandingCents = null,
        [Description("Taxa mensal decimal, ex.: 0.0149 = 1,49% a.m. (opcional)")][Range(0.0, 1.0)] decimal? monthlyRate = null,
        CancellationToken ct = default) =>
        loans.CreateAsync(new CreateLoanRequest(name, startDate, installments, lender, principalCents, outstandingCents, monthlyRate), ct);

    [McpServerTool(Name = "pay_loan_installment", Title = "Registrar pagamento de parcela de financiamento", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Registra no FinWell o pagamento de uma parcela que o usuário já fez: sai da conta de caixa e reduz a dívida (principal) e/ou lança juros. " +
        "Não movimenta dinheiro nem inicia pagamento bancário. Informe amountCents só se o valor pago diferiu da parcela." + Confirm)]
    public static Task<LoanDto> PayLoanInstallment(LoanService loans,
        [Description("Id do financiamento (list_loans)")] Guid loanId,
        [Description("Número da parcela (get_loan)")][Range(1, 1000)] int installmentNumber,
        [Description("Conta de caixa de onde o dinheiro saiu")] Guid fromAccountId,
        [Description("Data do pagamento yyyy-MM-dd")] DateOnly paidOn,
        [Description("Valor pago em centavos (padrão: o da parcela)")][Range(1L, long.MaxValue)] long? amountCents = null,
        CancellationToken ct = default) =>
        loans.PayInstallmentAsync(loanId, installmentNumber, new PayLoanInstallmentRequest(fromAccountId, paidOn, amountCents), EntrySource.Mcp, ct);
}
