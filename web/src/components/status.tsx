import { AlertTriangle, CheckCircle2, CircleDashed, CircleDot, Clock, FlaskConical, HelpCircle } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import type { Certainty, Settlement } from "@/lib/types";
import { cn } from "@/lib/utils";

const certainty: Record<Certainty, { label: string; icon: typeof CircleDot; className: string }> = {
  Contracted: { label: "Contratado", icon: CircleDot, className: "border-border text-foreground" },
  Estimated: { label: "Previsto", icon: CircleDashed, className: "border-dashed border-forecast/60 text-forecast" },
  Hypothetical: { label: "Hipotético", icon: FlaskConical, className: "border-dashed text-muted-foreground" },
};

/** Consistent text+icon for contracted, forecast and hypothetical values. */
export function CertaintyBadge({ value, className }: { value: Certainty; className?: string }) {
  const c = certainty[value];
  return (
    <Badge variant="outline" className={cn("gap-1 font-normal", c.className, className)}>
      <c.icon className="size-3" aria-hidden />
      {c.label}
    </Badge>
  );
}

const settlement: Record<Settlement, { label: string; icon: typeof CheckCircle2; className: string }> = {
  NothingDue: { label: "Sem valor", icon: CircleDashed, className: "text-muted-foreground" },
  Unpaid: { label: "Em aberto", icon: Clock, className: "text-foreground" },
  PartiallyPaid: { label: "Pago parcial", icon: HelpCircle, className: "text-warning border-warning/50" },
  Paid: { label: "Paga", icon: CheckCircle2, className: "text-positive border-positive/40" },
  Credit: { label: "Crédito", icon: CheckCircle2, className: "text-positive border-positive/40" },
};

export function SettlementBadge({ value, overdue }: { value: Settlement; overdue?: boolean }) {
  if (overdue)
    return (
      <Badge variant="outline" className="gap-1 border-danger/50 font-normal text-danger">
        <AlertTriangle className="size-3" aria-hidden />
        Vencida
      </Badge>
    );
  const s = settlement[value];
  return (
    <Badge variant="outline" className={cn("gap-1 font-normal", s.className)}>
      <s.icon className="size-3" aria-hidden />
      {s.label}
    </Badge>
  );
}

export function CycleBadge({ state }: { state: "Open" | "Closed" }) {
  return (
    <Badge variant="secondary" className="font-normal">
      {state === "Open" ? "Aberta" : "Fechada"}
    </Badge>
  );
}
