import { Trash2 } from "lucide-react";
import type { ReactNode } from "react";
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
import { cn } from "@/lib/utils";

interface DeleteButtonProps {
  /** API path to DELETE, e.g. `/cards/{id}`. The server decides whether the item can still be deleted. */
  path: string;
  label: string;
  title: string;
  description: ReactNode;
  success: string;
  onDeleted?: () => void;
  className?: string;
  size?: "default" | "sm";
}

/** Delete with an explicit confirmation; used for items created by mistake. */
export function DeleteButton({ path, label, title, description, success, onDeleted, className, size = "default" }: DeleteButtonProps) {
  const remove = useFinanceMutation((_: void) => api.delete(path), { success, onSuccess: () => onDeleted?.() });

  return (
    <AlertDialog>
      <AlertDialogTrigger asChild>
        <Button variant="ghost" size={size} className={cn("text-destructive hover:text-destructive", className)}>
          <Trash2 aria-hidden /> {label}
        </Button>
      </AlertDialogTrigger>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>{title}</AlertDialogTitle>
          <AlertDialogDescription>{description}</AlertDialogDescription>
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
