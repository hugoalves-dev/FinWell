import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { PageHeader } from "@/components/page";
import { CategoriesSection } from "./CategoriesSection";
import { DataSection } from "./DataSection";
import { HolidaysSection } from "./HolidaysSection";
import { LoansSection } from "./LoansSection";
import { SchedulesSection } from "./SchedulesSection";

export default function SettingsPage() {
  return (
    <>
      <PageHeader title="Configurações" description="Categorias, recorrências, financiamentos, calendário, integrações, MCP, privacidade e dados." />
      <Tabs defaultValue="categories">
        <TabsList className="mb-4 h-auto flex-wrap">
          <TabsTrigger value="categories">Categorias</TabsTrigger>
          <TabsTrigger value="schedules">Recorrências</TabsTrigger>
          <TabsTrigger value="loans">Financiamentos</TabsTrigger>
          <TabsTrigger value="calendar">Calendário</TabsTrigger>
          <TabsTrigger value="data">Integrações e dados</TabsTrigger>
        </TabsList>
        <TabsContent value="categories">
          <CategoriesSection />
        </TabsContent>
        <TabsContent value="schedules">
          <SchedulesSection />
        </TabsContent>
        <TabsContent value="loans">
          <LoansSection />
        </TabsContent>
        <TabsContent value="calendar">
          <HolidaysSection />
        </TabsContent>
        <TabsContent value="data">
          <DataSection />
        </TabsContent>
      </Tabs>
    </>
  );
}
