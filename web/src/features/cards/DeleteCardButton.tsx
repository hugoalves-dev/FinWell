import { Trash2 } from "lucide-react";
import { useNavigate } from "react-router";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import { useFinanceMutation } from "@/lib/queries";

/** For cards created by mistake. The server refuses cards with history; those can only be closed. */
export function DeleteCardButton({ cardId, cardName }: { cardId: string; cardName: string }) {
  const navigate = useNavigate();
  const remove = useFinanceMutation((_: void) => api.delete(`/cards/${cardId}`), {
    success: "Cartão excluído.",
    onSuccess: () => void navigate("/cartoes"),
  });

  return (
    <AlertDialog>
      <AlertDialogTrigger asChild>
        <Button variant="ghost" className="w-full text-destructive hover:text-destructive">
          <Trash2 aria-hidden /> Excluir cartão
        </Button>
      </AlertDialogTrigger>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Excluir {cardName}?</AlertDialogTitle>
          <AlertDialogDescription>
            Use para um cartão criado por engano. Só é possível excluir um cartão sem compras, faturas pagas, importações ou recorrências; um
            cartão com histórico deve ser encerrado. A exclusão não pode ser desfeita.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancelar</AlertDialogCancel>
          <AlertDialogAction variant="destructive" onClick={() => remove.mutate()} disabled={remove.isPending}>
            Excluir
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
