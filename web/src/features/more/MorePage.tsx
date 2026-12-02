import { ChevronRight } from "lucide-react";
import { Link } from "react-router";
import { navItems } from "@/app/navigation";
import { PageHeader } from "@/components/page";
import { Card } from "@/components/ui/card";

export default function MorePage() {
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
              <ChevronRight className="size-4 text-muted-foreground" aria-hidden />
            </Link>
          ))}
      </Card>
    </>
  );
}
