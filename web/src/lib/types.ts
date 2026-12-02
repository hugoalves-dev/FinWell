/** DTOs mirrored from the backend (camelCase JSON, integer cents, ISO dates). */
export type Iso = string;
export type Certainty = "Contracted" | "Estimated" | "Hypothetical";

export type AccountKind = "Checking" | "Savings" | "Wallet" | "Benefit" | "CreditCard" | "Loan" | "OtherAsset" | "OtherLiability";
export interface Account {
  id: string;
  name: string;
  kind: AccountKind;
  institution?: string | null;
  liquidity: "Free" | "Restricted";
  archived: boolean;
  balanceCents: number;
  asOf: Iso;
}
export interface CashPosition {
  asOf: Iso;
  realCashCents: number;
  freeCashCents: number;
  restrictedCashCents: number;
}

export type CategoryPolicy = "Tracking" | "MonthlyCap" | "Envelope" | "SinkingFund" | "BillCoverage";
export interface Category {
  id: string;
  name: string;
  kind: "Income" | "Expense";
  policy: CategoryPolicy;
  rollover: boolean;
  allowNegativeRollover: boolean;
  moveToBillCoverage: boolean;
  parentId?: string | null;
  color?: string | null;
  archived: boolean;
}

export type TransactionKind = "Income" | "Expense" | "Transfer" | "Adjustment" | "OpeningBalance" | "CardPurchase" | "StatementPayment" | "LoanPayment";
export interface Split {
  categoryId: string;
  categoryName: string;
  amountCents: number;
  memo?: string | null;
}
export interface Transaction {
  id: string;
  kind: TransactionKind;
  status: "Posted" | "Reversed";
  occurredOn: Iso;
  postedOn: Iso;
  competenceMonth: string;
  description: string;
  payee?: string | null;
  accountId: string;
  accountName: string;
  counterAccountId?: string | null;
  counterAccountName?: string | null;
  amountCents: number;
  source: "Manual" | "Import" | "Mcp" | "Schedule" | "System";
  notes?: string | null;
  tags: string[];
  splits: Split[];
  reversalOfTransactionId?: string | null;
  reversedByTransactionId?: string | null;
}
export interface Page<T> {
  items: T[];
  total: number;
  pageNumber: number;
  pageSize: number;
}

export type Settlement = "NothingDue" | "Unpaid" | "PartiallyPaid" | "Paid" | "Credit";
export interface StatementSummary {
  id: string;
  cardId: string;
  month: string;
  periodStart: Iso;
  closingDate: Iso;
  dueDate: Iso;
  totalCents: number;
  paidCents: number;
  openCents: number;
  cycleState: "Open" | "Closed";
  settlement: Settlement;
  overdue: boolean;
}
export interface Card {
  id: string;
  accountId: string;
  name: string;
  issuer: string;
  lastDigits?: string | null;
  closingDay: number;
  dueDay: number;
  dueShift: "None" | "Previous" | "Next";
  status: "Active" | "Blocked" | "Closed";
  color?: string | null;
  limitCents: number;
  debtCents: number;
  availableLimitEstimatedCents: number;
  issuerAvailableLimitCents?: number | null;
  issuerAvailableLimitOn?: Iso | null;
  limitDivergenceCents?: number | null;
  currentStatement?: StatementSummary | null;
  nextStatement?: StatementSummary | null;
  overdueCents: number;
}
export interface PreviewInstallment {
  number: number;
  amountCents: number;
  statementMonth: string;
  closingDate: Iso;
  dueDate: Iso;
}
export interface PurchasePreview {
  installments: PreviewInstallment[];
  firstStatementMonth: string;
  suggestedFirstStatementMonth: string;
  purchaseOnClosingDay: boolean;
  debtBeforeCents: number;
  debtAfterCents: number;
  availableLimitBeforeCents: number;
  availableLimitAfterCents: number;
  cashImpactCents: number;
  exceedsLimit: boolean;
}
export interface Purchase {
  id: string;
  cardId: string;
  status: "Planned" | "Confirmed" | "Cancelled";
  purchasedOn: Iso;
  totalCents: number;
  installmentCount: number;
  description: string;
  merchant?: string | null;
  categoryId: string;
  firstStatementMonth: string;
  installments: { id: string; number: number; amountCents: number; statementId: string; statementMonth: string; cancelled: boolean }[];
}
export interface StatementDetail extends Omit<StatementSummary, "cardId"> {
  cardId: string;
  cardName: string;
  coverageCents: number;
  uncoveredCents: number;
  items: { installmentId: string; purchaseId: string; description: string; merchant?: string | null; purchasedOn: Iso; number: number; count: number; amountCents: number }[];
  payments: { id: string; transactionId: string; amountCents: number; paidOn: Iso; reversed: boolean }[];
  adjustments: { id: string; kind: string; amountCents: number; description: string; on: Iso }[];
}

export interface Alert {
  code: "ReservationAboveCash" | "CategoryOverLimit" | "ProjectedDeficit" | "UncoveredStatement" | "ReconciliationPending";
  message: string;
  severity: "Info" | "Warning" | "Critical";
  detail: string;
  link?: string | null;
}
export interface Upcoming {
  date: Iso;
  description: string;
  amountCents: number;
  sourceType: string;
  certainty: Certainty;
  overdue: boolean;
}
export interface Dashboard {
  asOf: Iso;
  realCashCents: number;
  freeCashCents: number;
  restrictedCashCents: number;
  reservedCents: number;
  freeCashAfterReservationsCents: number;
  cardDebtCents: number;
  loanDebtCents: number;
  trackedNetWorthCents: number;
  netWorthCoverage: "full" | "limited";
  nextStatement?: { statementId: string; cardId: string; cardName: string; month: string; dueDate: Iso; openCents: number; coverageCents: number; uncoveredCents: number } | null;
  projectedEndOfMonthCents: number;
  projectedLeftoverCents: number;
  firstCriticalDate?: Iso | null;
  lowestProjectedCents: number;
  monthIncomeCents: number;
  monthExpenseCents: number;
  series: { date: Iso; balanceCents: number }[];
  alerts: Alert[];
  upcoming: Upcoming[];
}

export interface ForecastEvent {
  sourceId: string;
  sourceType: string;
  date: Iso;
  amountCents: number;
  certainty: Certainty;
  description: string;
  overdue: boolean;
}
export interface Forecast {
  from: Iso;
  to: Iso;
  asOf: Iso;
  startBalanceCents: number;
  endBalanceCents: number;
  lowestBalanceCents: number;
  lowestBalanceDate: Iso;
  firstNegativeDate?: Iso | null;
  days: { date: Iso; endBalanceCents: number; events: ForecastEvent[] }[];
  months: { month: string; inflowCents: number; outflowCents: number; endBalanceCents: number }[];
}
export interface ScenarioPreview {
  baseline: Forecast;
  scenario: Forecast;
  differenceCents: number;
}

export type BudgetMode = "Simple" | "Envelope" | "StrictZbb";
export interface BudgetLine {
  categoryId: string;
  categoryName: string;
  kind: "Income" | "Expense";
  policy: CategoryPolicy;
  rollover: boolean;
  plannedCents: number;
  spentCents: number;
  committedCents: number;
  reservedCents: number;
  rolloverInCents: number;
  availableCents: number;
  overLimit: boolean;
}
export interface BudgetMonth {
  month: string;
  mode: BudgetMode;
  toAllocateRealCents: number;
  expectedIncomeCents: number;
  receivedIncomeCents: number;
  plannedCents: number;
  spentCents: number;
  committedCents: number;
  reservedCents: number;
  lines: BudgetLine[];
  incomeLines: BudgetLine[];
}
export interface Bucket {
  id: string;
  kind: "Category" | "Goal" | "Statement";
  targetId: string;
  name: string;
  balanceCents: number;
}
export interface FreeCash {
  asOf: Iso;
  freeCashCents: number;
  reservedCents: number;
  freeCashAfterReservationsCents: number;
  reservationAboveCash: boolean;
}

export interface Schedule {
  id: string;
  name: string;
  kind: "Income" | "Expense";
  incomeType?: string | null;
  amountCents: number;
  isEstimate: boolean;
  accountId: string;
  categoryId?: string | null;
  frequency: "Daily" | "Weekly" | "Monthly" | "Yearly";
  interval: number;
  startDate: Iso;
  endDate?: Iso | null;
  dayOfMonth?: number | null;
  nthBusinessDay?: number | null;
  shift: "None" | "Previous" | "Next";
  calendar: "Banking" | "Labor";
  saturdayIsBusinessDay: boolean;
  paused: boolean;
  nextOccurrence?: Iso | null;
}
export interface Occurrence {
  id: string;
  scheduleId: string;
  name: string;
  kind: "Income" | "Expense";
  keyDate: Iso;
  expectedOn: Iso;
  amountCents: number;
  status: "Expected" | "Confirmed" | "Skipped";
  isEstimate: boolean;
  overdue: boolean;
  overridden: boolean;
  accountId: string;
}
export interface Goal {
  id: string;
  name: string;
  kind: "Emergency" | "Maintenance" | "Purchase" | "Other";
  targetCents: number;
  targetDate?: Iso | null;
  plannedMonthlyCents?: number | null;
  archived: boolean;
  reservedCents: number;
  progress: number;
  remainingCents: number;
  suggestedMonthlyCents?: number | null;
}
export interface Loan {
  id: string;
  name: string;
  lender?: string | null;
  accountId: string;
  outstandingCents?: number | null;
  remainingScheduledCents: number;
  paidCount: number;
  totalCount: number;
  installments: { number: number; dueDate: Iso; amountCents: number; paid: boolean; paidOn?: Iso | null; overdue: boolean }[];
}
export interface Suggestion {
  type: "Transaction" | "Occurrence" | "Installment";
  targetId: string;
  description: string;
  date: Iso;
  amountCents: number;
  score: number;
}
export interface ExternalRecord {
  id: string;
  source: string;
  accountId: string;
  accountName: string;
  postedOn: Iso;
  amountCents: number;
  description: string;
  suggestions: Suggestion[];
}
export interface ImportPreview {
  id: string;
  accountId: string;
  headers: string[];
  rows: { line: number; date?: Iso | null; description: string; amountCents: number; alreadyImported: boolean; error?: string | null }[];
  newCount: number;
  duplicateCount: number;
  errorCount: number;
}
export interface Impact {
  realCashCents: number;
  freeCashAfterReservationsCents: number;
  cardDebtCents: number;
  notes: string[];
}
export interface PendingAction {
  actionId: string;
  kind: string;
  summary: string;
  status: "Pending" | "Executed" | "Rejected" | "Expired" | "Stale" | "Failed";
  proposedBy: string;
  createdAt: Iso;
  expiresAt: Iso;
  impactBefore: Impact;
  impactAfter: Impact;
  decidedBy?: string | null;
}
export interface Holiday {
  id?: string | null;
  date: Iso;
  name: string;
  appliesToBanking: boolean;
  appliesToLabor: boolean;
  national: boolean;
}
export interface Integrations {
  pluggyConfigured: boolean;
  connections: { id: string; provider: string; externalItemId: string; status: string; lastSyncAt?: Iso | null; lastError?: string | null; pendingReview: number }[];
  inboxBacklog: number;
  deadLetters: number;
}
