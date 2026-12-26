# FinancialControl

Sistema web de finanças pessoais, feito para aprender e praticar testes. Use apenas dados fictícios.

## Stack

- **Back:** C#, .NET 10, ASP.NET Core, Entity Framework Core, ASP.NET Core Identity
- **Front:** React com TypeScript (Vite), pasta `frontend/`
- **Banco:** PostgreSQL 18, via `docker-compose.yml`
- **Testes:** xUnit, testes de API com Testcontainers, E2E com Playwright (C#)
- **CI:** GitHub Actions (`.github/workflows/ci.yml`)

## Estrutura

- `src/FinancialControl.Domain`: entidades e regras de negócio, sem dependências externas
- `src/FinancialControl.Application`: casos de uso
- `src/FinancialControl.Infrastructure`: EF Core, `AppDbContext`, migrations
- `src/FinancialControl.Web`: API (Program.cs)
- `tests/FinancialControl.Tests`: testes unitários e de API
- `tests/FinancialControl.E2E`: testes E2E, **fora da solução de propósito**

Regras financeiras ficam em Domain/Application, nunca na interface ou no banco.

## Comandos

- Testes unitários e de API (precisam do Docker aberto): `dotnet test FinancialControl.slnx`
- Banco: `docker compose up -d db` e `docker compose stop db`
- API: `dotnet run --project src/FinancialControl.Web` (porta 5000, ambiente Development)
- Front: `cd frontend && npm run dev` (porta 5173; o proxy do Vite repassa as rotas da API, listadas em `frontend/vite.config.ts`: ao criar uma rota nova na API, inclua-a lá)
- E2E (exige banco, API e front no ar): `dotnet test tests/FinancialControl.E2E`
  - Os testes criam os próprios usuários pelo admin (`/admin/usuarios`), então precisam das credenciais dele. **Sem elas, todos os E2E que cadastram usuário falham** com "Configure o admin dos testes E2E".
  - Configure o mesmo admin para a API e para os testes, de um destes jeitos:
    - user-secrets da API (os testes leem o mesmo `UserSecretsId`): `dotnet user-secrets set "Admin:Email" "<email>" --project src/FinancialControl.Web` e `dotnet user-secrets set "Admin:Senha" "<senha>" --project src/FinancialControl.Web`;
    - ou variáveis de ambiente `Admin__Email` e `Admin__Senha`, definidas tanto no terminal da API quanto no dos testes (é o que o CI faz).
  - A API cria o admin ao subir. Se o e-mail já existir no banco, ela só garante o papel Admin e **não troca a senha**: com senha diferente da gravada, o login do admin falha (401). Nesse caso use outro e-mail ou a senha original.
- Migration: `dotnet ef migrations add <Nome> --project src/FinancialControl.Infrastructure --startup-project src/FinancialControl.Web`

## Ao iniciar uma tarefa

1. Confira se o `git status` está limpo. Se não estiver, pare e avise.
2. Rode `git switch master` e `git pull`.
3. Suba o banco: `docker compose up -d db`.
4. Aplique as migrations pendentes no banco local de desenvolvimento: `dotnet ef database update --project src/FinancialControl.Infrastructure --startup-project src/FinancialControl.Web`.
5. Pare o banco (`docker compose stop db`) antes de criar a branch da tarefa.

## Regras de trabalho

- **Nunca abra, leia nem mostre o arquivo `.env`.** A string de conexão local fica em user-secrets.
- Nunca commite segredos, `.env`, `bin/`, `obj/` ou `node_modules/`.
- Trabalhe sempre numa branch (`feature/...` ou `fix/...`) criada a partir da `master` atualizada. Nunca commite direto na `master`.
- **Peça confirmação antes de `git push`, de abrir Pull Request e de qualquer merge.**
- Rode os testes antes de commitar e só commite se passarem. Se algo falhar, mostre a saída completa.
- Alterações só em documentação (como o CLAUDE.md) não precisam rodar a suíte de testes.
- Ao terminar, pare tudo o que você subiu (API, Vite, containers) e diga o resultado dos testes.
- No Windows, o Vite pode continuar rodando ao parar a tarefa. Confirme a porta 5173 e encerre pelo PID.
- Antes do commit, confira `git status`: só devem entrar os arquivos da tarefa.
- Não altere arquivos fora do escopo pedido. Se achar um problema em outro ponto, avise em vez de corrigir.
- Não mexa nos jobs existentes do CI sem pedido explícito.

## Testes

- Cada regra de negócio e cada critério de aceite precisa de ao menos um teste.
- Inclua casos de borda: vazio, repetido, limites, valores inválidos e isolamento entre usuários.
- Testes de API usam Testcontainers (banco descartável) e e-mails únicos por teste.
- Testes E2E cobrem o fluxo pela interface e cadastram os próprios dados.
- Nomes de testes descrevem o comportamento, em português, no formato `Situacao_resultado_esperado`.
- O `SaldoDoMes` e as demais regras de cálculo devem ter testes com valores esperados escritos à mão, nunca recalculados no próprio teste.

## Convenções

- Interface e mensagens de erro em português.
- Valores monetários em `decimal`, arredondados em 2 casas.
- Cada usuário só acessa os próprios dados. Acessar dado de outro usuário pelo ID retorna 404.
- A autenticação usa cookie HttpOnly do Identity.

## Regras de negócio fechadas

- **Receitas:** Receitas entram pelo mês de referência, que por padrão é o mês da data (campo opcional, formato AAAA-MM; ex.: salário de fevereiro recebido em 31/01 tem referência 2027-02). Vale para o saldo (projetado e realizado) e para o filtro `?mes=` da lista. Receita prevista = receita com status Prevista. Total de receitas do mês = previstas + recebidas. O comprometimento da renda usa o total de receitas do mês.
- **Saldo projetado** = total de receitas do mês (previstas + recebidas) − despesas de consumo − aportes.
- **Saldo realizado** considera só o que foi recebido, pago ou aportado.
- **Investimento** é cadastrado uma única vez, como aporte recorrente ligado a um objetivo. Aparece nos compromissos do mês, mas não nos gráficos de consumo. Ao marcar como feito, soma ao valor acumulado do objetivo.
- **Fatura do cartão:** compra antes do fechamento entra na fatura aberta; compra no dia do fechamento ou depois vai para a próxima. O mês da fatura é o do vencimento. A primeira fatura é calculada automaticamente, com ajuste manual permitido.
- **Parcelas:** a diferença de arredondamento vai para a 1ª parcela (R$ 100 em 3x = 33,34 + 33,33 + 33,33). A soma das parcelas é sempre igual ao total. Ao ajustar uma parcela, a diferença é redistribuída só entre as parcelas posteriores não travadas (resto em centavos na primeira delas); a última parcela e a compra à vista não podem ser ajustadas diretamente. Parcelas de faturas pagas ficam bloqueadas.
- **Recorrência:** se o dia não existe no mês, usa o último dia do mês (dia 31 em fevereiro cai em 28 ou 29).
- **Estorno:** vira crédito na fatura aberta, sem alterar faturas pagas. Parcelas ainda não faturadas são removidas. A compra permanece no histórico como estornada.
- **Comprometimento da renda:** consumo = (despesas + faturas do mês) ÷ total de receitas do mês (previstas + recebidas); investimentos = aportes ÷ total de receitas do mês (previstas + recebidas), mostrado à parte. Sem receita no mês, mostra "sem receita cadastrada".
- **Pagamento parcial de fatura:** fica para a fase 3.

## Fases

1. **MVP:** login, categorias, receitas, despesas, saldo do mês.
2. **Cartões:** cartões, compras, parcelas, faturas, estorno, recorrências, dashboard.
3. **Evolução:** objetivos e aportes, relatórios, exportação, importação de planilha, alertas, pagamento parcial, MFA.
4. **Avançado:** PWA, notificações, Open Finance.
