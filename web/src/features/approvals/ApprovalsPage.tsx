import { Bell, Bot, Check, Clock, X } from "lucide-react";
import { useState } from "react";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { api } from "@/lib/api";
import { useFinanceMutation, usePendingActions } from "@/lib/queries";
import type { Impact, PendingAction } from "@/lib/types";

const statusLabel: Record<PendingAction["status"], string> = {
  Pending: "Pendente",
  Executed: "Aprovada",
  Rejected: "Rejeitada",
  Expired: "Expirada",
  Stale: "Desatualizada",
  Failed: "Falhou",
};

/** Proposals made by agents (MCP). Only an authenticated person approves them here. */
export default function ApprovalsPage() {
  const [tab, setTab] = useState("Pending");
  const actions = usePendingActions(tab === "all" ? undefined : tab);
  const approve = useFinanceMutation((id: string) => api.post(`/pending-actions/${id}/approve`), { success: "Proposta aprovada e executada." });
  const reject = useFinanceMutation((id: string) => api.post(`/pending-actions/${id}/reject`), { success: "Proposta rejeitada." });

  return (
    <>
      <PageHeader title="Aprovações" description="Agentes conectados via MCP só propõem. Nada muda até você aprovar; se a situação mudar, a proposta precisa ser refeita." />
      <Tabs value={tab} onValueChange={setTab} className="mb-4">
        <TabsList>
          <TabsTrigger value="Pending">Pendentes</TabsTrigger>
          <TabsTrigger value="all">Histórico</TabsTrigger>
        </TabsList>
      </Tabs>
      {actions.isPending ? (
        <LoadingBlock rows={3} />
      ) : actions.isError ? (
        <ErrorState error={actions.error} onRetry={() => void actions.refetch()} />
      ) : actions.data.length === 0 ? (
        <EmptyState icon={Bell} title={tab === "Pending" ? "Nenhuma proposta pendente" : "Sem histórico"} description="Quando um agente propuser algo, aparece aqui com o impacto antes e depois." />
      ) : (
        <div className="space-y-3">
          {actions.data.map((a) => (
            <Card key={a.actionId} className="gap-3 p-4">
              <div className="flex flex-wrap items-start gap-2">
                <Bot className="mt-0.5 size-4 text-muted-foreground" aria-hidden />
                <div className="min-w-0 flex-1">
                  <p className="font-medium">{a.summary}</p>
                  <p className="text-xs text-muted-foreground">
                    Proposta por {a.proposedBy} · {new Date(a.createdAt).toLocaleString("pt-BR")}
                    {a.status === "Pending" && (
                      <>
                        {" · "}
                        <Clock className="inline size-3" aria-hidden /> expira {new Date(a.expiresAt).toLocaleString("pt-BR")}
                      </>
                    )}
                  </p>
                </div>
                <Badge variant={a.status === "Pending" ? "default" : "outline"}>{statusLabel[a.status]}</Badge>
              </div>
              <ImpactTable before={a.impactBefore} after={a.impactAfter} />
              {a.impactAfter.notes.length > 0 && (
                <ul className="list-inside list-disc text-xs text-muted-foreground">
                  {a.impactAfter.notes.map((n) => (
                    <li key={n}>{n}</li>
                  ))}
                </ul>
              )}
              {a.status === "Pending" && (
                <div className="flex gap-2">
                  <Button onClick={() => approve.mutate(a.actionId)} disabled={approve.isPending}>
                    <Check aria-hidden /> Aprovar
                  </Button>
                  <Button variant="outline" onClick={() => reject.mutate(a.actionId)} disabled={reject.isPending}>
                    <X aria-hidden /> Rejeitar
                  </Button>
                </div>
              )}
            </Card>
          ))}
        </div>
      )}
    </>
  );
}

function ImpactTable({ before, after }: { before: Impact; after: Impact }) {
  const rows: [string, number, number][] = [
    ["Caixa real", before.realCashCents, after.realCashCents],
    ["Caixa livre de reservas", before.freeCashAfterReservationsCents, after.freeCashAfterReservationsCents],
    ["Dívida de cartões", before.cardDebtCents, after.cardDebtCents],
  ];
  return (
    <table className="w-full text-sm">
      <caption className="sr-only">Impacto da proposta</caption>
      <thead>
        <tr className="text-xs text-muted-foreground">
          <th className="text-left font-normal">Métrica</th>
          <th className="text-right font-normal">Antes</th>
          <th className="text-right font-normal">Depois</th>
        </tr>
      </thead>
      <tbody>
        {rows.map(([label, b, a]) => (
          <tr key={label} className={a !== b ? "font-medium" : "text-muted-foreground"}>
            <td>{label}</td>
            <td className="text-right">
              <Money cents={b} />
            </td>
            <td className="text-right">
              <Money cents={a} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
