import { ChevronRight } from "lucide-react";
import { Link } from "react-router";
import { navItems } from "@/app/navigation";
import { PageHeader } from "@/components/page";
import { Card } from "@/components/ui/card";
import { usePendingActions } from "@/lib/queries";

export default function MorePage() {
  const pending = usePendingActions("Pending");
  return (
    <>
      <PageHeader title="Mais" />
      <Card className="divide-y gap-0 p-0">
        {navItems
          .filter((i) => !i.mobile)
          .map((item) => (
            <Link key={item.to} to={item.to} className="flex min-h-14 items-center gap-3 px-4 py-3 hover:bg-muted/50">
              <item.icon className="size-5 text-muted-foreground" aria-hidden />
              <span className="flex-1">{item.label}</span>
              {item.to === "/aprovacoes" && (pending.data?.length ?? 0) > 0 && (
                <span className="rounded-full bg-primary px-2 text-xs text-primary-foreground">{pending.data!.length}</span>
              )}
              <ChevronRight className="size-4 text-muted-foreground" aria-hidden />
            </Link>
          ))}
      </Card>
    </>
  );
}
