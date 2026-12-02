import type { LucideIcon } from "lucide-react";
import { ChevronRight, Info } from "lucide-react";
import type { ReactNode } from "react";
import { Money } from "@/components/money";
import { Card } from "@/components/ui/card";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/utils";

interface MetricCardProps {
  label: string;
  cents: number;
  icon: LucideIcon;
  /** How the number is computed (shown in a tooltip). */
  formula: string;
  footnote?: ReactNode;
  tone?: "default" | "positive" | "warning" | "danger";
  onDrillDown?: () => void;
}

/** A key number with its formula one hover/focus away, and a drill-down to the records behind it. */
export function MetricCard({ label, cents, icon: Icon, formula, footnote, tone = "default", onDrillDown }: MetricCardProps) {
  const accent = { default: "text-accent-foreground bg-accent", positive: "text-positive bg-positive-soft", warning: "text-warning bg-warning-soft", danger: "text-danger bg-danger-soft" }[tone];
  return (
    <Card className="group relative gap-0 overflow-hidden p-4 transition-shadow duration-150 hover:shadow-md">
      <div className="flex items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <span className={cn("rounded-lg p-1.5", accent)}>
            <Icon className="size-4" aria-hidden />
          </span>
          <span className="truncate text-sm text-muted-foreground">{label}</span>
        </div>
        <Tooltip>
          <TooltipTrigger asChild>
            <button type="button" className="rounded-md p-1 text-muted-foreground hover:text-foreground" aria-label={`Como calculamos: ${label}`}>
              <Info className="size-4" aria-hidden />
            </button>
          </TooltipTrigger>
          <TooltipContent className="max-w-64 text-pretty">{formula}</TooltipContent>
        </Tooltip>
      </div>
      <div className="mt-3 text-2xl font-semibold tracking-tight">
        <Money cents={cents} />
      </div>
      {footnote && <div className="mt-1 min-h-5 text-xs text-muted-foreground">{footnote}</div>}
      {onDrillDown && (
        <button
          type="button"
          onClick={onDrillDown}
          className="mt-3 inline-flex items-center gap-1 self-start text-xs font-medium text-primary after:absolute after:inset-0 hover:underline"
        >
          Ver origem <ChevronRight className="size-3" aria-hidden />
        </button>
      )}
    </Card>
  );
}
