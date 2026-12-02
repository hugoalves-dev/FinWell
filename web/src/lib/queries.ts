import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useRef } from "react";
import { toast } from "sonner";
import { api, ApiError, qs } from "./api";
import type {
  Account, BudgetMonth, Bucket, Card, CashPosition, Category, Dashboard, ExternalRecord, Forecast, FreeCash, Goal, Holiday,
  Integrations, Loan, Occurrence, Page, PendingAction, Schedule, StatementDetail, StatementSummary, Transaction, Purchase,
} from "./types";

/** Financial data stays in memory only (no persistence) and is refetched on focus. */
export const keys = {
  all: ["finwell"] as const,
  dashboard: () => [...keys.all, "dashboard"] as const,
  accounts: () => [...keys.all, "accounts"] as const,
  cash: () => [...keys.all, "cash"] as const,
  categories: () => [...keys.all, "categories"] as const,
  transactions: (params: Record<string, unknown>) => [...keys.all, "transactions", params] as const,
  cards: () => [...keys.all, "cards"] as const,
  card: (id: string) => [...keys.all, "card", id] as const,
  statements: (cardId: string) => [...keys.all, "statements", cardId] as const,
  statement: (id: string) => [...keys.all, "statement", id] as const,
  purchases: (cardId: string) => [...keys.all, "purchases", cardId] as const,
  budget: (month: string) => [...keys.all, "budget", month] as const,
  reservations: () => [...keys.all, "reservations"] as const,
  freeCash: () => [...keys.all, "free-cash"] as const,
  forecast: (from: string, to: string, conservative: boolean) => [...keys.all, "forecast", from, to, conservative] as const,
  schedules: () => [...keys.all, "schedules"] as const,
  occurrences: (from: string, to: string) => [...keys.all, "occurrences", from, to] as const,
  goals: () => [...keys.all, "goals"] as const,
  loans: () => [...keys.all, "loans"] as const,
  reconciliation: () => [...keys.all, "reconciliation"] as const,
  pendingActions: (status?: string) => [...keys.all, "pending-actions", status ?? "all"] as const,
  holidays: (year: number) => [...keys.all, "holidays", year] as const,
  integrations: () => [...keys.all, "integrations"] as const,
};

export const useDashboard = () => useQuery({ queryKey: keys.dashboard(), queryFn: () => api.get<Dashboard>("/dashboard") });
export const useAccounts = () => useQuery({ queryKey: keys.accounts(), queryFn: () => api.get<Account[]>("/accounts") });
export const useCash = () => useQuery({ queryKey: keys.cash(), queryFn: () => api.get<CashPosition>("/accounts/cash") });
export const useCategories = () => useQuery({ queryKey: keys.categories(), queryFn: () => api.get<Category[]>("/categories"), staleTime: 60_000 });
export const useTransactions = (params: Record<string, string | number | undefined>) =>
  useQuery({ queryKey: keys.transactions(params), queryFn: () => api.get<Page<Transaction>>(`/transactions${qs(params)}`), placeholderData: (prev) => prev });
export const useCards = () => useQuery({ queryKey: keys.cards(), queryFn: () => api.get<Card[]>("/cards") });
export const useCard = (id: string) => useQuery({ queryKey: keys.card(id), queryFn: () => api.get<Card>(`/cards/${id}`) });
export const useStatements = (cardId: string) =>
  useQuery({ queryKey: keys.statements(cardId), queryFn: () => api.get<StatementSummary[]>(`/cards/${cardId}/statements`) });
export const useStatement = (id: string) => useQuery({ queryKey: keys.statement(id), queryFn: () => api.get<StatementDetail>(`/statements/${id}`) });
export const usePurchases = (cardId: string) => useQuery({ queryKey: keys.purchases(cardId), queryFn: () => api.get<Purchase[]>(`/cards/${cardId}/purchases`) });
export const useBudget = (month: string) =>
  useQuery({ queryKey: keys.budget(month), queryFn: () => api.get<BudgetMonth>(`/budgets/${month}`), placeholderData: (prev) => prev });
export const useReservations = () =>
  useQuery({ queryKey: keys.reservations(), queryFn: () => api.get<{ buckets: Bucket[]; totalReservedCents: number }>("/reservations") });
export const useFreeCash = () => useQuery({ queryKey: keys.freeCash(), queryFn: () => api.get<FreeCash>("/reservations/free-cash") });
export const useForecast = (from: string, to: string, conservative = false) =>
  useQuery({ queryKey: keys.forecast(from, to, conservative), queryFn: () => api.get<Forecast>(`/forecast${qs({ from, to, conservative })}`), placeholderData: (prev) => prev });
export const useSchedules = () => useQuery({ queryKey: keys.schedules(), queryFn: () => api.get<Schedule[]>("/schedules") });
export const useOccurrences = (from: string, to: string) =>
  useQuery({ queryKey: keys.occurrences(from, to), queryFn: () => api.get<Occurrence[]>(`/occurrences${qs({ from, to })}`) });
export const useGoals = () => useQuery({ queryKey: keys.goals(), queryFn: () => api.get<Goal[]>("/goals") });
export const useLoans = () => useQuery({ queryKey: keys.loans(), queryFn: () => api.get<Loan[]>("/loans") });
export const useReconciliation = () =>
  useQuery({ queryKey: keys.reconciliation(), queryFn: () => api.get<{ items: ExternalRecord[]; pendingCount: number }>("/reconciliation") });
export const usePendingActions = (status?: string) =>
  useQuery({ queryKey: keys.pendingActions(status), queryFn: () => api.get<PendingAction[]>(`/pending-actions${qs({ status })}`), refetchInterval: 30_000 });
export const useHolidays = (year: number) => useQuery({ queryKey: keys.holidays(year), queryFn: () => api.get<Holiday[]>(`/holidays${qs({ year })}`) });
export const useIntegrations = () => useQuery({ queryKey: keys.integrations(), queryFn: () => api.get<Integrations>("/integrations") });

/**
 * Financial mutation: one idempotency key per submission, kept across manual retries after failures so a
 * request that reached the server is never applied twice. Every success refreshes all financial views.
 */
export function useFinanceMutation<TVars, TResult>(
  fn: (vars: TVars, idempotencyKey: string) => Promise<TResult>,
  options: { success?: string | ((result: TResult) => string); onSuccess?: (result: TResult) => void } = {},
) {
  const client = useQueryClient();
  const keyRef = useRef<string | null>(null);
  return useMutation({
    mutationFn: (vars: TVars) => {
      keyRef.current ??= crypto.randomUUID();
      return fn(vars, keyRef.current);
    },
    onSuccess: async (result) => {
      keyRef.current = null;
      await client.invalidateQueries({ queryKey: keys.all });
      const message = typeof options.success === "function" ? options.success(result) : options.success;
      if (message) toast.success(message);
      options.onSuccess?.(result);
    },
    onError: (error) => {
      // A different payload needs a fresh key; validation errors also start over.
      if (error instanceof ApiError && error.status !== 0 && error.status < 500) keyRef.current = null;
      toast.error(error instanceof ApiError ? error.message : "Não foi possível concluir a operação.");
    },
  });
}
