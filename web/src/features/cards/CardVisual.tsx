import { Wifi } from "lucide-react";
import { Money } from "@/components/money";
import type { Card } from "@/lib/types";
import { cn } from "@/lib/utils";

const palettes = ["from-indigo-600 to-violet-700", "from-slate-700 to-slate-900", "from-emerald-600 to-teal-700", "from-rose-600 to-orange-600", "from-sky-600 to-indigo-700"];

export function paletteFor(card: Pick<Card, "id" | "color">): string {
  if (card.color && palettes.includes(card.color)) return card.color;
  let hash = 0;
  for (const ch of card.id) hash = (hash * 31 + ch.charCodeAt(0)) >>> 0;
  return palettes[hash % palettes.length] ?? palettes[0]!;
}

/** Visual card without sensitive data: only issuer, name and (optionally) the last 4 digits. */
export function CardVisual({ card, className }: { card: Card; className?: string }) {
  const used = card.limitCents > 0 ? Math.min(100, Math.max(0, (100 * card.debtCents) / card.limitCents)) : 0;
  return (
    <div className={cn("relative aspect-[1.6] w-full overflow-hidden rounded-2xl bg-gradient-to-br p-5 text-white shadow-lg", paletteFor(card), className)}>
      <div className="absolute -right-10 -top-10 size-40 rounded-full bg-white/10" aria-hidden />
      <div className="absolute -bottom-16 -left-6 size-44 rounded-full bg-black/10" aria-hidden />
      <div className="relative flex h-full flex-col justify-between">
        <div className="flex items-start justify-between">
          <div>
            <p className="text-xs uppercase tracking-wider text-white/75">{card.issuer}</p>
            <p className="text-lg font-semibold">{card.name}</p>
          </div>
          <Wifi className="size-5 rotate-90 text-white/80" aria-hidden />
        </div>
        <div>
          <p className="tabular text-sm tracking-widest text-white/85" aria-label={card.lastDigits ? `final ${card.lastDigits}` : "sem número cadastrado"}>
            •••• •••• •••• {card.lastDigits ?? "••••"}
          </p>
          <div className="mt-3 flex items-end justify-between text-xs text-white/80">
            <span>
              Dívida total
              <br />
              <Money cents={card.debtCents} className="text-base font-semibold text-white" />
            </span>
            <span className="text-right">
              Fecha dia {card.closingDay}
              <br />
              Vence dia {card.dueDay}
            </span>
          </div>
          <div className="mt-2 h-1.5 overflow-hidden rounded-full bg-white/25" role="progressbar" aria-label="Limite comprometido" aria-valuenow={Math.round(used)} aria-valuemin={0} aria-valuemax={100}>
            <div className="h-full rounded-full bg-white" style={{ width: `${used}%` }} />
          </div>
        </div>
      </div>
    </div>
  );
}
