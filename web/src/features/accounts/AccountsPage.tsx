import { Archive, ArchiveRestore, CheckCircle2, Ellipsis, Loader2, Plus, Scale, Wallet } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader, Section } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { api } from "@/lib/api";
import { formatDate, todayIso } from "@/lib/dates";
import { keys, useFinanceMutation } from "@/lib/queries";
import type { Account, AccountKind } from "@/lib/types";
import { useQuery } from "@tanstack/react-query";

const kindLabel: Partial<Record<AccountKind, string>> = {
  Checking: "Conta corrente",
  Savings: "Poupança",
  Wallet: "Carteira",
  Benefit: "Benefício (VR/VA)",
  OtherAsset: "Outro ativo",
  OtherLiability: "Outro passivo",
  CreditCard: "Cartão",
  Loan: "Financiamento",
};

export default function AccountsPage() {
  const [showArchived, setShowArchived] = useState(false);
  const accounts = useQuery({ queryKey: [...keys.accounts(), showArchived], queryFn: () => api.get<Account[]>(`/accounts?includeArchived=${showArchived}`) });
  const [creating, setCreating] = useState(false);
  const [adjusting, setAdjusting] = useState<Account | null>(null);
  const [reconciling, setReconciling] = useState<Account | null>(null);
  const archive = useFinanceMutation((a: Account) => api.post(`/accounts/${a.id}/archive`, { archived: !a.archived }), { success: "Conta atualizada." });

  if (accounts.isPending) return <LoadingBlock rows={5} />;
  if (accounts.isError) return <ErrorState error={accounts.error} onRetry={() => void accounts.refetch()} />;

  const cash = accounts.data.filter((a) => ["Checking", "Savings", "Wallet", "OtherAsset"].includes(a.kind));
  const benefits = accounts.data.filter((a) => a.kind === "Benefit");
  const liabilities = accounts.data.filter((a) => ["CreditCard", "Loan", "OtherLiability"].includes(a.kind));

  const list = (items: Account[]) => (
    <Card className="divide-y gap-0 p-0">
      {items.map((a) => (
        <div key={a.id} className="flex items-center gap-3 px-4 py-3">
          <div className="min-w-0 flex-1">
            <p className="truncate font-medium">{a.name}</p>
            <p className="text-xs text-muted-foreground">
              {kindLabel[a.kind]}
              {a.institution && ` · ${a.institution}`}
              {a.liquidity === "Restricted" && " · fora do caixa livre"}
            </p>
          </div>
          {a.archived && <Badge variant="outline">Arquivada</Badge>}
          <Money cents={a.balanceCents} className="font-medium" tone={a.balanceCents < 0 ? "signed" : "plain"} />
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="ghost" size="icon" aria-label={`Ações de ${a.name}`}>
                <Ellipsis aria-hidden />
              </Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem asChild>
                <Link to={`/transacoes?conta=${a.id}`}>Ver extrato</Link>
              </DropdownMenuItem>
              {!["CreditCard", "Loan"].includes(a.kind) && (
                <>
                  <DropdownMenuItem onSelect={() => setReconciling(a)}>
                    <CheckCircle2 aria-hidden /> Conciliar com extrato
                  </DropdownMenuItem>
                  <DropdownMenuItem onSelect={() => setAdjusting(a)}>
                    <Scale aria-hidden /> Ajustar saldo
                  </DropdownMenuItem>
                </>
              )}
              <DropdownMenuItem onSelect={() => archive.mutate(a)}>
                {a.archived ? <ArchiveRestore aria-hidden /> : <Archive aria-hidden />} {a.archived ? "Reativar" : "Arquivar"}
              </DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
      ))}
    </Card>
  );

  return (
    <>
      <PageHeader
        title="Contas"
        description="Saldos reais contabilizados. Saldo não é editável: use ajuste rastreável."
        actions={
          <>
            <label className="flex items-center gap-2 text-sm">
              <Switch checked={showArchived} onCheckedChange={setShowArchived} /> Arquivadas
            </label>
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden /> Nova conta
            </Button>
          </>
        }
      />
      {accounts.data.length === 0 ? (
        <EmptyState icon={Wallet} title="Cadastre sua primeira conta" description="Conta corrente, poupança, carteira ou vale-benefício, com o saldo de hoje." action={<Button onClick={() => setCreating(true)}>Nova conta</Button>} />
      ) : (
        <div className="space-y-6">
          {cash.length > 0 && <Section title="Caixa">{list(cash)}</Section>}
          {benefits.length > 0 && (
            <Section title="Benefícios" description="Gasto restrito: não entram no caixa livre por padrão.">
              {list(benefits)}
            </Section>
          )}
          {liabilities.length > 0 && (
            <Section title="Dívidas" description="Saldos negativos são valores devidos.">
              {list(liabilities)}
            </Section>
          )}
        </div>
      )}
      <CreateAccountDialog open={creating} onOpenChange={setCreating} />
      <AdjustDialog account={adjusting} onClose={() => setAdjusting(null)} />
      <ReconcileDialog account={reconciling} onClose={() => setReconciling(null)} />
    </>
  );
}

function CreateAccountDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const [name, setName] = useState("");
  const [kind, setKind] = useState<AccountKind>("Checking");
  const [institution, setInstitution] = useState("");
  const [opening, setOpening] = useState<number | null>(0);
  const [date, setDate] = useState(todayIso());
  const save = useFinanceMutation(
    (_: void, key) => api.post("/accounts", { name, kind, institution: institution || undefined, openingBalanceCents: opening ?? 0, openingDate: date }, { idempotencyKey: key }),
    {
      success: "Conta criada.",
      onSuccess: () => {
        onOpenChange(false);
        setName("");
        setOpening(0);
      },
    },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Nova conta" description="Cartões e financiamentos têm telas próprias.">
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault();
          if (name.trim()) save.mutate();
        }}
      >
        <Field label="Nome" htmlFor="ac-name">
          <Input id="ac-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} autoFocus />
        </Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Tipo" htmlFor="ac-kind">
            <Select value={kind} onValueChange={(v) => setKind(v as AccountKind)}>
              <SelectTrigger id="ac-kind" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {(["Checking", "Savings", "Wallet", "Benefit", "OtherAsset"] as const).map((k) => (
                  <SelectItem key={k} value={k}>
                    {kindLabel[k]}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
          <Field label="Instituição" htmlFor="ac-inst">
            <Input id="ac-inst" value={institution} onChange={(e) => setInstitution(e.target.value)} maxLength={120} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Saldo inicial" htmlFor="ac-open">
            <MoneyInput id="ac-open" value={opening} onChange={setOpening} allowNegative />
          </Field>
          <Field label="Na data" htmlFor="ac-date">
            <Input id="ac-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </Field>
        </div>
        <Button type="submit" className="w-full" disabled={!name.trim() || save.isPending}>
          {save.isPending && <Loader2 className="animate-spin" aria-hidden />} Criar conta
        </Button>
      </form>
    </ResponsiveDialog>
  );
}

function AdjustDialog({ account, onClose }: { account: Account | null; onClose: () => void }) {
  const [target, setTarget] = useState<number | null>(null);
  const [reason, setReason] = useState("");
  const save = useFinanceMutation(
    (_: void, key) => api.post("/adjustments", { accountId: account?.id, targetBalanceCents: target, date: todayIso(), reason }, { idempotencyKey: key }),
    { success: "Ajuste registrado.", onSuccess: onClose },
  );
  return (
    <ResponsiveDialog open={account !== null} onOpenChange={(o) => !o && onClose()} title={`Ajustar saldo — ${account?.name ?? ""}`} description="Cria um lançamento de ajuste rastreável (não é receita nem despesa).">
      {account && (
        <form
          className="space-y-4"
          onSubmit={(e) => {
            e.preventDefault();
            if (target !== null && reason.trim()) save.mutate();
          }}
        >
          <p className="text-sm">
            Saldo atual: <Money cents={account.balanceCents} className="font-medium" />
          </p>
          <Field label="Saldo correto hoje" htmlFor="adj-target">
            <MoneyInput id="adj-target" value={target} onChange={setTarget} allowNegative autoFocus />
          </Field>
          {target !== null && (
            <p className="text-sm text-muted-foreground">
              Diferença: <Money cents={target - account.balanceCents} tone="signed" />
            </p>
          )}
          <Field label="Motivo" htmlFor="adj-reason">
            <Input id="adj-reason" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={200} placeholder="Ex.: contagem da carteira" />
          </Field>
          <Button type="submit" className="w-full" disabled={target === null || target === account.balanceCents || !reason.trim() || save.isPending}>
            Registrar ajuste
          </Button>
        </form>
      )}
    </ResponsiveDialog>
  );
}

interface ReconcileResult {
  ledgerBalanceCents: number;
  statementBalanceCents: number;
  differenceCents: number;
  pendingImportCount: number;
  pendingImportSumCents: number;
  matches: boolean;
}

function ReconcileDialog({ account, onClose }: { account: Account | null; onClose: () => void }) {
  const [date, setDate] = useState(todayIso());
  const [balance, setBalance] = useState<number | null>(null);
  const [result, setResult] = useState<ReconcileResult | null>(null);
  const [busy, setBusy] = useState(false);
  const check = async () => {
    setBusy(true);
    try {
      setResult(await api.post<ReconcileResult>("/reconciliation/balance", { accountId: account?.id, statementDate: date, statementBalanceCents: balance }));
    } finally {
      setBusy(false);
    }
  };
  return (
    <ResponsiveDialog
      open={account !== null}
      onOpenChange={(o) => {
        if (!o) {
          setResult(null);
          onClose();
        }
      }}
      title={`Conciliar — ${account?.name ?? ""}`}
      description="Compare o saldo do extrato do banco com o saldo contabilizado na mesma data."
    >
      <div className="space-y-4">
        <div className="grid grid-cols-2 gap-3">
          <Field label="Data do extrato" htmlFor="rc-date">
            <Input id="rc-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </Field>
          <Field label="Saldo no extrato" htmlFor="rc-bal">
            <MoneyInput id="rc-bal" value={balance} onChange={setBalance} allowNegative />
          </Field>
        </div>
        <Button className="w-full" disabled={balance === null || busy} onClick={() => void check()}>
          {busy && <Loader2 className="animate-spin" aria-hidden />} Comparar
        </Button>
        {result && (
          <div className={result.matches ? "rounded-lg bg-positive-soft p-3 text-sm" : "rounded-lg bg-warning-soft p-3 text-sm"} role="status">
            {result.matches ? (
              <p className="flex items-center gap-2 font-medium">
                <CheckCircle2 className="size-4 text-positive" aria-hidden /> Saldo confere em {formatDate(date, "medium")}.
              </p>
            ) : (
              <>
                <p className="font-medium">
                  Divergência de <Money cents={result.differenceCents} tone="signed" />
                </p>
                <p className="mt-1 text-xs">
                  FinWell: <Money cents={result.ledgerBalanceCents} /> · Extrato: <Money cents={result.statementBalanceCents} />
                </p>
                {result.pendingImportCount > 0 && (
                  <p className="mt-1 text-xs">
                    {result.pendingImportCount} lançamento(s) importado(s) ainda pendente(s), somando <Money cents={result.pendingImportSumCents} />.{" "}
                    <Link to="/conciliacao" className="underline">
                      Revisar
                    </Link>
                  </p>
                )}
                <p className="mt-2 text-xs text-muted-foreground">Se a diferença for legítima, use “Ajustar saldo”.</p>
              </>
            )}
          </div>
        )}
      </div>
    </ResponsiveDialog>
  );
}
