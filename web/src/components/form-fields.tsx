import { useEffect, useId, useState, type ReactNode } from "react";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectGroup, SelectItem, SelectLabel, SelectTrigger, SelectValue } from "@/components/ui/select";
import { centsToInput, parseBRL } from "@/lib/money";
import type { Account, Category } from "@/lib/types";
import { cn } from "@/lib/utils";

export function Field({ label, error, hint, children, htmlFor }: { label: string; error?: string; hint?: ReactNode; children: ReactNode; htmlFor?: string }) {
  return (
    <div className="space-y-1.5">
      <Label htmlFor={htmlFor}>{label}</Label>
      {children}
      {error ? (
        <p className="text-xs text-danger" role="alert">
          {error}
        </p>
      ) : (
        hint && <p className="text-xs text-muted-foreground">{hint}</p>
      )}
    </div>
  );
}

/** pt-BR currency input with numeric keyboard; emits integer cents (or null while invalid). */
export function MoneyInput({ value, onChange, id, allowNegative, invalid, ...rest }: {
  value: number | null | undefined;
  onChange: (cents: number | null) => void;
  id?: string;
  allowNegative?: boolean;
  invalid?: boolean;
  placeholder?: string;
  autoFocus?: boolean;
}) {
  const [text, setText] = useState(value ? centsToInput(value) : "");
  useEffect(() => {
    if (value != null && parseBRL(text) !== value) setText(centsToInput(value));
    if (value == null && text && parseBRL(text) !== null) setText("");
    // eslint-disable-next-line react-hooks/exhaustive-deps -- sync only when the external value changes
  }, [value]);
  return (
    <div className="relative">
      <span className="pointer-events-none absolute inset-y-0 left-3 flex items-center text-sm text-muted-foreground">R$</span>
      <Input
        id={id}
        inputMode={allowNegative ? "text" : "decimal"}
        autoComplete="off"
        className={cn("tabular pl-10 text-right", invalid && "border-danger")}
        value={text}
        aria-invalid={invalid}
        onChange={(e) => {
          setText(e.target.value);
          const cents = parseBRL(e.target.value);
          onChange(cents !== null && (allowNegative || cents >= 0) ? cents : null);
        }}
        onBlur={() => {
          const cents = parseBRL(text);
          if (cents !== null) setText(centsToInput(cents));
        }}
        {...rest}
      />
    </div>
  );
}

export function AccountSelect({ accounts, value, onChange, id, placeholder = "Escolha a conta", filter }: {
  accounts: Account[] | undefined;
  value: string | undefined;
  onChange: (id: string) => void;
  id?: string;
  placeholder?: string;
  filter?: (a: Account) => boolean;
}) {
  const visible = (accounts ?? []).filter((a) => !a.archived && (filter ? filter(a) : true));
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger id={id} className="w-full">
        <SelectValue placeholder={placeholder} />
      </SelectTrigger>
      <SelectContent>
        {visible.map((a) => (
          <SelectItem key={a.id} value={a.id}>
            {a.name}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  );
}

export function CategorySelect({ categories, value, onChange, kind, id }: {
  categories: Category[] | undefined;
  value: string | undefined;
  onChange: (id: string) => void;
  kind?: "Income" | "Expense";
  id?: string;
}) {
  const fallbackId = useId();
  const visible = (categories ?? []).filter((c) => !c.archived && (!kind || c.kind === kind));
  const groups = kind ? [[kind, visible] as const] : ([["Expense", visible.filter((c) => c.kind === "Expense")], ["Income", visible.filter((c) => c.kind === "Income")]] as const);
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger id={id ?? fallbackId} className="w-full">
        <SelectValue placeholder="Categoria" />
      </SelectTrigger>
      <SelectContent>
        {groups.map(([groupKind, items]) => (
          <SelectGroup key={groupKind}>
            {!kind && <SelectLabel>{groupKind === "Expense" ? "Despesas" : "Receitas"}</SelectLabel>}
            {items.map((c) => (
              <SelectItem key={c.id} value={c.id}>
                {c.name}
              </SelectItem>
            ))}
          </SelectGroup>
        ))}
      </SelectContent>
    </Select>
  );
}
