import { ArrowLeftRight, Bot, FileDown, Loader2, Search, Undo2, X } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Textarea } from "@/components/ui/textarea";
import { api } from "@/lib/api";
import { formatDate, todayIso } from "@/lib/dates";
import { useAccounts, useCategories, useFinanceMutation, useTransactions } from "@/lib/queries";
import type { Transaction, TransactionKind } from "@/lib/types";
import { cn } from "@/lib/utils";

const kindLabels: Record<TransactionKind, string> = {
  Income: "Receita",
  Expense: "Despesa",
  Transfer: "Transferência",
  Adjustment: "Ajuste",
  OpeningBalance: "Saldo inicial",
  CardPurchase: "Compra no cartão",
  StatementPayment: "Pagamento de fatura",
  LoanPayment: "Parcela de financiamento",
};

const ALL = "all";

export default function TransactionsPage() {
  const [params, setParams] = useSearchParams();
  const [search, setSearch] = useState(params.get("busca") ?? "");
  const [debounced, setDebounced] = useState(search);
  const [pageSize, setPageSize] = useState(50);
  const [selected, setSelected] = useState<Transaction | null>(null);
  const accountId = params.get("conta") ?? undefined;
  const categoryId = params.get("categoria") ?? undefined;
  const kind = params.get("tipo") ?? undefined;
  const from = params.get("de") ?? undefined;
  const to = params.get("ate") ?? undefined;

  useEffect(() => {
    const h = setTimeout(() => setDebounced(search), 300);
    return () => clearTimeout(h);
  }, [search]);

  const query = useTransactions({ search: debounced || undefined, accountId, categoryId, kind, from, to, pageSize });
  const accounts = useAccounts();
  const categories = useCategories();

  const setFilter = (key: string, value: string | undefined) => {
    const next = new URLSearchParams(params);
    if (!value || value === ALL) next.delete(key);
    else next.set(key, value);
    setParams(next, { replace: true });
  };

  const groups = useMemo(() => {
    const map = new Map<string, Transaction[]>();
    for (const t of query.data?.items ?? []) map.set(t.postedOn, [...(map.get(t.postedOn) ?? []), t]);
    return [...map.entries()];
  }, [query.data]);

  const hasFilters = Boolean(accountId || categoryId || kind || from || to || debounced);

  return (
    <>
      <PageHeader
        title="Transações"
        description="Movimentações reais, contabilizadas. Correções são feitas por estorno rastreável."
        actions={
          <Button variant="outline" size="sm" asChild>
            <a href="/api/v1/export/transactions.csv" download>
              <FileDown aria-hidden /> Exportar CSV
            </a>
          </Button>
        }
      />

      <div className="mb-4 grid gap-2 md:grid-cols-[1fr_repeat(3,minmax(0,180px))]">
        <div className="relative">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
          <Input className="pl-9" placeholder="Buscar descrição ou valor (ex.: 45,90)" value={search} onChange={(e) => setSearch(e.target.value)} aria-label="Buscar transações" />
        </div>
        <Select value={accountId ?? ALL} onValueChange={(v) => setFilter("conta", v)}>
          <SelectTrigger className="w-full" aria-label="Conta">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL}>Todas as contas</SelectItem>
            {accounts.data?.map((a) => (
              <SelectItem key={a.id} value={a.id}>
                {a.name}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Select value={categoryId ?? ALL} onValueChange={(v) => setFilter("categoria", v)}>
          <SelectTrigger className="w-full" aria-label="Categoria">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL}>Todas as categorias</SelectItem>
            {categories.data?.map((c) => (
              <SelectItem key={c.id} value={c.id}>
                {c.name}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Select value={kind ?? ALL} onValueChange={(v) => setFilter("tipo", v)}>
          <SelectTrigger className="w-full" aria-label="Tipo">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL}>Todos os tipos</SelectItem>
            {Object.entries(kindLabels).map(([k, label]) => (
              <SelectItem key={k} value={k}>
                {label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
      <div className="mb-4 flex flex-wrap items-center gap-2 text-sm">
        <label className="flex items-center gap-2">
          De <Input type="date" className="h-8 w-40" value={from ?? ""} onChange={(e) => setFilter("de", e.target.value || undefined)} />
        </label>
        <label className="flex items-center gap-2">
          até <Input type="date" className="h-8 w-40" value={to ?? ""} onChange={(e) => setFilter("ate", e.target.value || undefined)} />
        </label>
        {hasFilters && (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              setSearch("");
              setParams(new URLSearchParams(), { replace: true });
            }}
          >
            <X aria-hidden /> Limpar filtros
          </Button>
        )}
        {query.data && <span className="ml-auto text-muted-foreground">{query.data.total} movimentações</span>}
      </div>

      {query.isPending ? (
        <LoadingBlock rows={6} />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : groups.length === 0 ? (
        <EmptyState
          icon={ArrowLeftRight}
          title={hasFilters ? "Nenhuma movimentação com esses filtros" : "Nenhuma movimentação ainda"}
          description={hasFilters ? "Ajuste a busca ou limpe os filtros." : "Use “Nova movimentação” ou importe um extrato em Conciliação."}
        />
      ) : (
        <div className={cn("space-y-5 transition-opacity", query.isFetching && "opacity-70")}>
          {groups.map(([date, items]) => (
            <section key={date} aria-label={formatDate(date, "long")}>
              <h2 className="mb-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">{formatDate(date, "long")}</h2>
              <Card className="divide-y gap-0 p-0">
                {items.map((t) => (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => setSelected(t)}
                    className="flex min-h-14 w-full items-center gap-3 px-4 py-3 text-left transition-colors hover:bg-muted/50 focus-visible:bg-muted/50"
                  >
                    <div className="min-w-0 flex-1">
                      <p className={cn("truncate text-sm font-medium", t.status === "Reversed" && "text-muted-foreground line-through")}>{t.description}</p>
                      <p className="truncate text-xs text-muted-foreground">
                        {t.accountName}
                        {t.counterAccountName && ` → ${t.counterAccountName}`}
                        {t.splits.length > 0 && ` · ${t.splits.map((s) => s.categoryName).join(", ")}`}
                      </p>
                    </div>
                    <div className="flex shrink-0 flex-col items-end gap-1">
                      <Money cents={t.amountCents} tone="signed" className="text-sm font-medium" />
                      <div className="flex gap-1">
                        {t.status === "Reversed" && <Badge variant="outline" className="text-[10px]">Estornada</Badge>}
                        {t.reversalOfTransactionId && <Badge variant="outline" className="text-[10px]">Estorno</Badge>}
                        {t.source === "Mcp" && (
                          <Badge variant="outline" className="gap-1 text-[10px]">
                            <Bot className="size-3" aria-hidden /> Agente
                          </Badge>
                        )}
                        {t.source === "Import" && <Badge variant="outline" className="text-[10px]">Importada</Badge>}
                      </div>
                    </div>
                  </button>
                ))}
              </Card>
            </section>
          ))}
          {query.data && query.data.total > query.data.items.length && (
            <Button variant="outline" className="w-full" onClick={() => setPageSize((s) => s + 50)} disabled={query.isFetching}>
              {query.isFetching && <Loader2 className="animate-spin" aria-hidden />} Carregar mais
            </Button>
          )}
        </div>
      )}

      <TransactionDetail transaction={selected} onClose={() => setSelected(null)} />
    </>
  );
}

function TransactionDetail({ transaction: t, onClose }: { transaction: Transaction | null; onClose: () => void }) {
  const [reason, setReason] = useState("");
  const [confirming, setConfirming] = useState(false);
  const reverse = useFinanceMutation(
    (_: void, key) => api.post(`/transactions/${t?.id}/reverse`, { reason, date: todayIso() }, { idempotencyKey: key }),
    {
      success: "Estorno registrado. O lançamento original foi mantido no histórico.",
      onSuccess: () => {
        setConfirming(false);
        setReason("");
        onClose();
      },
    },
  );
  const canReverse = t && t.status === "Posted" && !t.reversalOfTransactionId && t.kind !== "CardPurchase" && t.kind !== "OpeningBalance";
  return (
    <ResponsiveDialog open={t !== null} onOpenChange={(o) => !o && onClose()} title={t?.description ?? ""} description={t ? kindLabels[t.kind] : undefined}>
      {t && (
        <div className="space-y-4">
          <div className="text-3xl font-semibold">
            <Money cents={t.amountCents} tone="signed" />
          </div>
          <dl className="grid grid-cols-2 gap-3 text-sm">
            <Item label="Conta" value={t.accountName} />
            {t.counterAccountName && <Item label="Contrapartida" value={t.counterAccountName} />}
            <Item label="Ocorrência" value={formatDate(t.occurredOn, "medium")} />
            <Item label="Contabilização" value={formatDate(t.postedOn, "medium")} />
            <Item label="Competência" value={t.competenceMonth} />
            <Item label="Origem" value={{ Manual: "Manual", Import: "Importação", Mcp: "Agente (aprovado)", Schedule: "Recorrência", System: "Sistema" }[t.source]} />
          </dl>
          {t.splits.length > 0 && (
            <div>
              <p className="mb-1 text-xs font-medium text-muted-foreground">Categorias</p>
              <ul className="divide-y rounded-lg border text-sm">
                {t.splits.map((s, i) => (
                  <li key={i} className="flex justify-between px-3 py-2">
                    {s.categoryName}
                    <Money cents={s.amountCents} />
                  </li>
                ))}
              </ul>
            </div>
          )}
          {t.notes && <p className="rounded-lg bg-muted p-3 text-sm">{t.notes}</p>}
          {t.kind === "CardPurchase" && <p className="text-xs text-muted-foreground">Para desfazer uma compra no cartão, cancele-a na tela do cartão: as parcelas e faturas são revisadas.</p>}
          {canReverse &&
            (confirming ? (
              <div className="space-y-2 rounded-lg border border-warning/40 bg-warning-soft p-3">
                <p className="text-sm font-medium">Estornar esta movimentação?</p>
                <p className="text-xs text-muted-foreground">Um lançamento inverso será criado hoje. Nada é apagado.</p>
                <Textarea placeholder="Motivo (obrigatório)" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={200} />
                <div className="flex gap-2">
                  <Button variant="ghost" onClick={() => setConfirming(false)}>
                    Cancelar
                  </Button>
                  <Button variant="destructive" disabled={!reason.trim() || reverse.isPending} onClick={() => reverse.mutate()}>
                    {reverse.isPending && <Loader2 className="animate-spin" aria-hidden />} Confirmar estorno
                  </Button>
                </div>
              </div>
            ) : (
              <Button variant="outline" onClick={() => setConfirming(true)}>
                <Undo2 aria-hidden /> Estornar
              </Button>
            ))}
        </div>
      )}
    </ResponsiveDialog>
  );
}

function Item({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd>{value}</dd>
    </div>
  );
}
