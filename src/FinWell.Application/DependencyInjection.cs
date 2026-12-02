using FinWell.Application.Accounts;
using FinWell.Application.Audit;
using FinWell.Application.Calendar;
using FinWell.Application.Cards;
using FinWell.Application.Ledger;
using FinWell.Application.Reports;
using FinWell.Application.Transactions;
using FinWell.Application.Workspaces;
using Microsoft.Extensions.DependencyInjection;

namespace FinWell.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddFinWellApplication(this IServiceCollection services)
    {
        services.AddScoped<LedgerService>();
        services.AddScoped<AuditService>();
        services.AddScoped<WorkspaceProvisioner>();
        services.AddScoped<AccountService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<TransactionService>();
        services.AddScoped<ReportService>();
        services.AddScoped<CalendarService>();
        services.AddScoped<StatementService>();
        services.AddScoped<CardService>();
        return services;
    }
}
