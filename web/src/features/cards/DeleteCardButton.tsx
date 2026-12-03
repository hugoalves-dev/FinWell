import { useNavigate } from "react-router";
import { DeleteButton } from "@/components/delete-button";

/** For cards created by mistake. The server refuses cards with history; those can only be closed. */
export function DeleteCardButton({ cardId, cardName }: { cardId: string; cardName: string }) {
  const navigate = useNavigate();
  return (
    <DeleteButton
      path={`/cards/${cardId}`}
      label="Excluir cartão"
      title={`Excluir ${cardName}?`}
      description="Use para um cartão criado por engano. Só é possível excluir um cartão sem compras, faturas pagas, importações ou recorrências; um cartão com histórico deve ser encerrado. A exclusão não pode ser desfeita."
      success="Cartão excluído."
      onDeleted={() => void navigate("/cartoes")}
      className="w-full"
    />
  );
}
