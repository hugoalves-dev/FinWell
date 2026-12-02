using FinWell.Domain.Budget;
using FinWell.Domain.Calendar;
using FinWell.Domain.Schedules;

namespace FinWell.Application.Model;

public sealed class BudgetMonth : Entity
{
    public DateOnly Month { get; set; }
    public BudgetMode Mode { get; set; }
}

public sealed class BudgetLine : Entity
{
    public DateOnly Month { get; set; }
    public Guid CategoryId { get; set; }

    /// <summary>Planned amount / monthly limit for the category.</summary>
    public long PlannedCents { get; set; }
}

public enum BucketKind { Category, Goal, Statement }

/// <summary>A named reserve of real cash. Reserving never changes bank balances.</summary>
public sealed class ReservationBucket : Entity
{
    public BucketKind Kind { get; set; }
    public Guid TargetId { get; set; }
    public required string Name { get; set; }
    public uint Version { get; set; }
}

public enum MovementKind { Allocate, Release, Move, Consume }

public sealed class ReservationMovement : Entity
{
    public Guid? FromBucketId { get; set; }
    public Guid? ToBucketId { get; set; }
    public long AmountCents { get; set; }
    public MovementKind Kind { get; set; }
    public DateOnly On { get; set; }
    public string? Reason { get; set; }
    public Guid? RelatedId { get; set; }
}

public enum ScheduleKind { Income, Expense }

public enum IncomeType { Salary, Advance, Vacation, Thirteenth, Overtime, Benefit, Other }

public sealed class Schedule : Entity
{
    public required string Name { get; set; }
    public ScheduleKind Kind { get; set; }
    public IncomeType? IncomeType { get; set; }
    public long AmountCents { get; set; }
    public bool IsEstimate { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CategoryId { get; set; }
    public Frequency Frequency { get; set; }
    public int Interval { get; set; } = 1;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public int? DayOfMonth { get; set; }
    public int? NthBusinessDay { get; set; }
    public ShiftPolicy Shift { get; set; }
    public CalendarKind Calendar { get; set; }
    public bool SaturdayIsBusinessDay { get; set; }
    public bool Paused { get; set; }

    public RecurrenceRule ToRule() =>
        new(Frequency, Interval, StartDate, EndDate, DayOfMonth, NthBusinessDay, Shift, SaturdayIsBusinessDay);
}

public enum OccurrenceStatus { Expected, Confirmed, Skipped }

public sealed class Occurrence : Entity
{
    public Guid ScheduleId { get; set; }
    public DateOnly KeyDate { get; set; }
    public DateOnly ExpectedOn { get; set; }
    public long AmountCents { get; set; }
    public OccurrenceStatus Status { get; set; }
    public bool Overridden { get; set; }
    public Guid? TransactionId { get; set; }
    public Guid? PurchaseId { get; set; }
}

public sealed class Loan : Entity
{
    public required string Name { get; set; }
    public string? Lender { get; set; }
    public Guid AccountId { get; set; }
    public long? PrincipalCents { get; set; }

    /// <summary>Outstanding balance when known; null means unknown (never invented).</summary>
    public long? OutstandingCents { get; set; }

    public decimal? MonthlyRate { get; set; }
    public DateOnly StartDate { get; set; }
    public string? Notes { get; set; }
    public List<LoanInstallment> Installments { get; set; } = [];
}

public sealed class LoanInstallment : Entity
{
    public Guid LoanId { get; set; }
    public int Number { get; set; }
    public DateOnly DueDate { get; set; }
    public long AmountCents { get; set; }
    public long? PrincipalCents { get; set; }
    public long? InterestCents { get; set; }
    public long? FeesCents { get; set; }
    public Guid? PaidTransactionId { get; set; }
    public DateOnly? PaidOn { get; set; }
}

public enum GoalKind { Emergency, Maintenance, Purchase, Other }

public sealed class Goal : Entity
{
    public required string Name { get; set; }
    public GoalKind Kind { get; set; }
    public long TargetCents { get; set; }
    public DateOnly? TargetDate { get; set; }
    public long? PlannedMonthlyCents { get; set; }
    public Guid BucketId { get; set; }
    public bool Archived { get; set; }
}

public sealed class Scenario : Entity
{
    public required string Name { get; set; }
    public required string OverridesJson { get; set; }
}
