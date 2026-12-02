import { usePreferences } from "@/app/providers";
import { formatBRL } from "@/lib/money";
import { cn } from "@/lib/utils";

interface MoneyProps {
  cents: number;
  /** "signed" colors positives green and negatives red (with a +/− sign so color is not the only cue). */
  tone?: "plain" | "signed" | "debt";
  className?: string;
  hideSymbol?: boolean;
}

/** Monetary value with tabular figures; respects privacy mode and never relies on color alone. */
export function Money({ cents, tone = "plain", className, hideSymbol }: MoneyProps) {
  const { privacy } = usePreferences();
  const text = formatBRL(cents, { masked: privacy, symbol: !hideSymbol, signDisplay: tone === "signed" ? "exceptZero" : "auto" });
  const color =
    tone === "signed" ? (cents > 0 ? "text-positive" : cents < 0 ? "text-danger" : undefined) : tone === "debt" && cents > 0 ? "text-foreground" : undefined;
  return (
    <span className={cn("tabular whitespace-nowrap", color, className)} aria-label={privacy ? "valor oculto" : formatBRL(cents)}>
      {text}
    </span>
  );
}
