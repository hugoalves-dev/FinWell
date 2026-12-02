import type { LucideIcon } from "lucide-react";
import { ArrowLeftRight, Bell, CalendarDays, ChartNoAxesCombined, CreditCard, GitCompareArrows, LayoutDashboard, Settings, Target, Wallet } from "lucide-react";

export interface NavItem {
  to: string;
  label: string;
  icon: LucideIcon;
  /** Shown in the mobile bottom bar (max 4 + "Mais"). */
  mobile?: boolean;
}

export const navItems: NavItem[] = [
  { to: "/", label: "Visão geral", icon: LayoutDashboard, mobile: true },
  { to: "/transacoes", label: "Transações", icon: ArrowLeftRight, mobile: true },
  { to: "/planejamento", label: "Planejamento", icon: ChartNoAxesCombined, mobile: true },
  { to: "/cartoes", label: "Cartões", icon: CreditCard, mobile: true },
  { to: "/contas", label: "Contas", icon: Wallet },
  { to: "/calendario", label: "Calendário", icon: CalendarDays },
  { to: "/metas", label: "Metas", icon: Target },
  { to: "/conciliacao", label: "Conciliação", icon: GitCompareArrows },
  { to: "/aprovacoes", label: "Aprovações", icon: Bell },
  { to: "/configuracoes", label: "Configurações", icon: Settings },
];
