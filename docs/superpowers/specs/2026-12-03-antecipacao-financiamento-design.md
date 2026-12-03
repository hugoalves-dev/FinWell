# Antecipação de parcelas de financiamento

## Objetivo

Registrar a quitação antecipada de uma ou várias parcelas de um financiamento pelo valor efetivamente pago ao banco. A operação deve mostrar a economia obtida, retirar as parcelas quitadas da projeção e aparecer como uma única movimentação de caixa.

## Abordagens

- **Seleção por quantidade.** Seleciona automaticamente as últimas parcelas em aberto. Exige menos passos e cobre seleções consecutivas.
- **Seleção manual.** Permite reproduzir exatamente as parcelas incluídas pelo banco, inclusive quando seus números não são consecutivos. Esta foi a abordagem escolhida. Ordenar as parcelas em aberto da última para a primeira facilita a quitação de trás para frente.

## Fluxo de pagamento

Em **Configurações → Financiamentos**, o diálogo de pagamento mantém a opção de pagar a próxima parcela e oferece **Antecipar parcelas**. Na antecipação, o usuário seleciona manualmente uma ou mais parcelas do mesmo financiamento, escolhe a conta de origem, informa a data e digita um único valor total pago. Cada parcela elegível mostra número, vencimento e valor original. São elegíveis as parcelas em aberto cujo vencimento seja posterior à data de pagamento.

Antes da confirmação, o diálogo mostra a soma dos valores originais, o valor total pago e a economia calculada pela diferença. O valor pago deve ser positivo e pode ser igual ao total original, caso em que a economia é zero. O fluxo registra valores fornecidos pelo usuário e quitação integral das parcelas selecionadas.

## Movimentação e projeção

- Registrar uma única movimentação do tipo **Parcela de financiamento**, com título como **Antecipação de financiamento — Carro**. Exibir nos detalhes os números das parcelas, o mês e ano de cada vencimento, o total original, o valor pago e o desconto total.
- Debitar a conta de origem na data do pagamento pelo valor informado. Manter o detalhamento dos vencimentos associados à movimentação mesmo quando a seleção abrange vários meses.
- Retirar da projeção cada parcela quitada no seu vencimento original. As parcelas em aberto continuam na projeção pelo valor contratado. O orçamento por categoria segue as regras atuais.
- Registrar a movimentação e quitar todas as parcelas na mesma operação. Validar novamente a elegibilidade na confirmação, impedir duplicidade em reenvios ou concorrência e preservar o fluxo de pagamento individual existente.
- Ao estornar a movimentação, reabrir todas as parcelas associadas e devolvê-las à projeção conforme as regras atuais.

## Pontos para implementação

Preservar os valores e vencimentos contratados. O plano deve definir como persistir a associação entre a movimentação e as parcelas e como contabilizar principal, juros e encargos com um desconto informado apenas para o total, respeitando os dados disponíveis e mantendo o lançamento contábil equilibrado. A interface exibe o desconto total, pois o usuário informa somente o valor pago pelo conjunto.

## Critério de aceite

Duas parcelas de R$ 1.000, com vencimentos em outubro e novembro de 2027, podem ser selecionadas e quitadas por R$ 1.650. O diálogo mostra R$ 350 de economia. Transações mostra um único débito de R$ 1.650 na data informada, com as duas parcelas discriminadas. A projeção deixa de considerar os dois vencimentos e volta a incluí-los se o usuário estornar a movimentação.
