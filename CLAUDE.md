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
  - A API cria o admin ao subir. Se o e-mail já existir no banco, ela só garante o papel Admin e **não troca a senha**: com senha diferente da gravada, o login do admin falha (401). Nesse caso use outro e-mail, a senha original ou o comando abaixo.
- Redefinir a senha do admin (**só banco LOCAL de desenvolvimento**): com o banco no ar e a API parada, `dotnet run --project src/FinancialControl.Web -- redefinir-senha-admin`.
  - Usa as mesmas chaves `Admin:Email` e `Admin:Senha` (user-secrets ou `Admin__Email`/`Admin__Senha`). Troca a senha da conta pela de `Admin:Senha` (validada na regra do Identity), limpa o bloqueio e as tentativas erradas e garante o papel Admin. Se a conta não existir, cria como admin. Não sobe a API: termina com código 0 (sucesso) ou 1 (erro).
  - Senha recusada: nada muda. A senha nunca aparece no log.
  - Fora do ambiente Development, recusa e sai com erro sem tocar no banco. Nunca use contra banco de produção ou compartilhado.
- Migration: `dotnet ef migrations add <Nome> --project src/FinancialControl.Infrastructure --startup-project src/FinancialControl.Web`

## Subir e parar o ambiente local

Só para desenvolvimento local. Na raiz do projeto, no PowerShell (com o Docker Desktop aberto):

- `.\scripts\dev-iniciar.ps1`: checa Docker, dotnet, node e as portas 5000/5173; sobe o banco e espera o `pg_isready`; aplica as migrations pendentes (`dotnet ef database update`, ambiente Development); abre API e Vite em janelas minimizadas do PowerShell; espera `GET /health` da API (200) e o Vite responderem; mostra os endereços e abre o navegador.
  - `-Rede`: Vite com `--host` (`npm run dev:rede`), para o celular (veja a seção abaixo). `-SemNavegador`: não abre o navegador.
  - Idempotente: o que já estiver no ar não é duplicado. Porta ocupada por outro programa: o script avisa qual é e para, sem encerrar nada.
  - PIDs e logs (`api.log`, `vite.log`) ficam na pasta temporária do usuário, em `FinancialControl-dev`.
- `.\scripts\dev-parar.ps1`: encerra as janelas registradas e qualquer processo do projeto que ainda escute em 5000/5173 (só avisa se for outro programa) e roda `docker compose stop db`. `-ManterBanco` deixa o banco no ar. Nunca apaga dados nem volumes.
- No VS Code: tarefas "Ambiente: iniciar/parar" (`.vscode/tasks.json`).

## Usar pelo celular na rede local

Só para desenvolvimento, nunca em produção. Use apenas em redes de confiança (a sua casa), **nunca em Wi-Fi público**. O computador precisa estar ligado, com banco, API e Vite no ar.

1. Descubra o IP do computador: `ipconfig`, linha "Endereço IPv4" do adaptador Wi-Fi ou Ethernet (ex.: `192.168.x.x`; ignore os `vEthernet`, do WSL/Hyper-V).
2. Rode `.\scripts\dev-iniciar.ps1 -Rede` (já mostra o endereço de rede). Ou, à mão, suba banco e API como de costume e o front com `cd frontend && npm run dev:rede` (Vite com `--host`; o terminal também mostra os endereços "Network").
3. No celular, na mesma rede, abra `http://<ip-do-computador>:5173`.
- Só o Vite fica exposto na rede. A API continua escutando apenas em localhost: o proxy do Vite repassa as chamadas para ela.
- A porta 5173 precisa estar liberada no Firewall do Windows **só para a rede Privada** (e a rede Wi-Fi marcada como Privada). Isso é feito à mão pelo dono da máquina; não altere o firewall.
- Funciona em HTTP porque, em Development, o cookie de sessão segue a requisição (sem `Secure`). Fora de Development ele é sempre `Secure` e `HttpOnly`.

### Backup local do banco de desenvolvimento

O arquivo de backup contém **dados financeiros**: nunca versione (o `.gitignore` já ignora `*.dump`) e nunca envie a ninguém. Guarde **fora do repositório e fora da pasta do projeto**, ex.: `$HOME\Backups\FinancialControl`. Com o banco no ar (`docker compose up -d db`), no PowerShell, na raiz do projeto:

```powershell
# Backup
$pasta = "$HOME\Backups\FinancialControl"; New-Item -ItemType Directory -Force $pasta | Out-Null
docker compose exec db pg_dump -U financial -d financialcontrol -Fc -f /tmp/financialcontrol.dump
docker compose cp db:/tmp/financialcontrol.dump "$pasta\financialcontrol-$(Get-Date -Format yyyy-MM-dd).dump"
docker compose exec db rm /tmp/financialcontrol.dump

# Restauração (substitui o conteúdo atual do banco pelo do arquivo)
docker compose cp "$HOME\Backups\FinancialControl\<arquivo>.dump" db:/tmp/restaurar.dump
docker compose exec db pg_restore -U financial -d financialcontrol --clean --if-exists --no-owner /tmp/restaurar.dump
docker compose exec db rm /tmp/restaurar.dump
```

- O dump é gerado dentro do container e copiado com `docker compose cp` para não passar pelo redirecionamento `>` do PowerShell, que pode corromper arquivos binários.
- Para testar a restauração sem arriscar os dados em uso, use um banco descartável: pare o banco (`docker compose stop db`), rode os mesmos comandos com `docker compose -p fcbackupteste ...` (outro container e outro volume) e, no fim, `docker compose -p fcbackupteste down -v`.

## Ao iniciar uma tarefa

1. Confira se o `git status` está limpo. Se não estiver, pare e avise.
2. Rode `git switch master` e `git pull`.
3. Suba o banco: `docker compose up -d db`.
4. Aplique as migrations pendentes no banco local de desenvolvimento: `dotnet ef database update --project src/FinancialControl.Infrastructure --startup-project src/FinancialControl.Web`.
5. Pare o banco (`docker compose stop db`) antes de criar a branch da tarefa.

Os passos 3 a 5 podem ser trocados por `.\scripts\dev-iniciar.ps1 -SemNavegador` (sobe banco, aplica migrations, sobe API e Vite) seguido de `.\scripts\dev-parar.ps1`, quando a tarefa também for usar API e Vite.

## Regras de trabalho

- **Nunca abra, leia nem mostre o arquivo `.env`.** A string de conexão local fica em user-secrets.
- Nunca commite segredos, `.env`, `bin/`, `obj/` ou `node_modules/`.
- Trabalhe sempre numa branch (`feature/...` ou `fix/...`) criada a partir da `master` atualizada. Nunca commite direto na `master`.
- **Peça confirmação antes de `git push`, de abrir Pull Request e de qualquer merge.**
- Rode os testes antes de commitar e só commite se passarem. Se algo falhar, mostre a saída completa.
- Alterações só em documentação (como o CLAUDE.md) não precisam rodar a suíte de testes.
- Ao terminar, pare tudo o que você subiu (API, Vite, containers) e diga o resultado dos testes. Se subiu com `dev-iniciar.ps1`, pare com `.\scripts\dev-parar.ps1`.
- No Windows, o Vite pode continuar rodando ao parar a tarefa. Confirme a porta 5173 e encerre pelo PID (o `dev-parar.ps1` já faz isso para processos do projeto).
- Antes do commit, confira `git status`: só devem entrar os arquivos da tarefa.
- Não altere arquivos fora do escopo pedido. Se achar um problema em outro ponto, avise em vez de corrigir.
- Não mexa nos jobs existentes do CI sem pedido explícito.

## Testes

- Cada regra de negócio e cada critério de aceite precisa de ao menos um teste.
- Inclua casos de borda: vazio, repetido, limites, valores inválidos e isolamento entre usuários.
- Testes de API usam Testcontainers (banco descartável) e e-mails únicos por teste.
- **Testes de migration usam SQL direto, nunca o modelo atual.** Use o `BancoDeMigracao` (`tests/FinancialControl.Tests/BancoDeMigracao.cs`): `MigrarParaAsync("<migration>")` leva o banco até a migration alvo (Up ou Down), e os dados são gravados e lidos por SQL literal (`ExecutarAsync`, `ConsultarAsync`, `Linhas(...)` para o esperado), só com as colunas que o teste precisa. Fatos de esquema: `TabelaExisteAsync`, `ColunaAsync` (tipo e se aceita NULL), `RestricaoExisteAsync`, `IndiceUnicoExisteAsync`; erro do banco: `ErroAoExecutarAsync` (SQLSTATE). Nunca leia nem grave pelo `AppDbContext` ou pelas entidades nesses testes, nem migre até a última versão para isso: coluna nova de uma migration posterior não pode quebrá-los. Leitura pelo modelo é papel dos testes de API.
- **Testes de atualização completa sempre migram até a ÚLTIMA versão** (`AtualizacaoCompletaTests`): gravam dados legados por SQL literal na migration mais antiga que tem as tabelas principais, chamam `MigrarAteAUltimaAsync()` e só então leem pela aplicação (`NovoContexto()` ou os serviços), com valores esperados escritos à mão. Nunca leia pelo modelo com o banco numa migration intermediária.
- Testes E2E cobrem o fluxo pela interface e cadastram os próprios dados.
- Nomes de testes descrevem o comportamento, em português, no formato `Situacao_resultado_esperado`.
- O `SaldoDoMes` e as demais regras de cálculo devem ter testes com valores esperados escritos à mão, nunca recalculados no próprio teste.

## Convenções

- Interface e mensagens de erro em português.
- Valores monetários em `decimal`, arredondados em 2 casas.
- Cada usuário só acessa os próprios dados. Acessar dado de outro usuário pelo ID retorna 404.
- A autenticação usa cookie HttpOnly do Identity.
- **Carregamento por filtro ignora respostas antigas.** Lista que depende de filtro (mês, cartão...) e recarrega depois de salvar usa o hook `useCargaPorFiltro` (`frontend/src/useCargaPorFiltro.ts`), sem biblioteca nova: cada carga cancela a anterior (AbortController), só a resposta mais recente muda os dados, o "carregando" (`aria-busy` no card da lista) e o erro, e a requisição cancelada não mostra erro nem gera mensagem no console. `recarregar()` usa o filtro ATUAL no momento da carga, não o do clique. A função de busca fica fora do componente, recebe `(filtro, sinal)`, repassa o sinal ao `fetch` e lança erro em resposta não OK. Já usam: Despesas, Compras no cartão e Receitas. Faturas e Saldo, sem salvar-e-recarregar com filtro, usam a flag `ativo` no cleanup do efeito e recarregam por estado; telas novas por filtro usam o hook.
  - Teste E2E: atrase a resposta antiga com `RotaSegurada` (`tests/FinancialControl.E2E/RotaSegurada.cs`), que segura a rota até `LiberarAsync()` sem espera fixa; exemplos em `RespostasAntigasTests.cs`.

## Regras de negócio fechadas

- **Receitas:** Receitas entram pelo mês de referência, que por padrão é o mês da data (campo opcional, formato AAAA-MM; ex.: salário de fevereiro recebido em 31/01 tem referência 2027-02). Vale para o saldo (projetado e realizado) e para o filtro `?mes=` da lista. Receita prevista = receita com status Prevista. Total de receitas do mês = previstas + recebidas. O comprometimento da renda usa o total de receitas do mês.
- **Saldo projetado** = total de receitas do mês (previstas + recebidas) − despesas de consumo − aportes.
- **Saldo realizado** considera só o que foi recebido, pago ou aportado.
- **Investimento** é cadastrado uma única vez, como aporte recorrente ligado a um objetivo. Aparece nos compromissos do mês, mas não nos gráficos de consumo. Ao marcar como feito, soma ao valor acumulado do objetivo.
- **Fatura do cartão:** compra antes do fechamento entra na fatura aberta; compra no dia do fechamento ou depois vai para a próxima. O mês da fatura é o do vencimento. A primeira fatura é calculada automaticamente, com ajuste manual permitido. Limitação conhecida e aceita: mudar o dia de fechamento/vencimento do cartão não move compras já lançadas, mas a situação (Aberta/Fechada/Atrasada) das faturas já existentes é calculada com a configuração ATUAL do cartão.
- **Parcelas:** a diferença de arredondamento vai para a 1ª parcela (R$ 100 em 3x = 33,34 + 33,33 + 33,33). A soma das parcelas é sempre igual ao total. Ao ajustar uma parcela, a diferença é redistribuída só entre as parcelas posteriores não travadas (resto em centavos na primeira delas); a última parcela e a compra à vista não podem ser ajustadas diretamente. Parcelas de faturas pagas ficam bloqueadas.
- **Recorrência:** se o dia não existe no mês, usa o último dia do mês (dia 31 em fevereiro cai em 28 ou 29), sempre a partir do dia original da recorrência.
  - Tipos: despesa fixa, compra recorrente no cartão e receita fixa. Cada ocorrência é um lançamento real (despesa pendente, compra de 1 parcela ou receita prevista) ligado à recorrência, uma por mês; a recorrência em si nunca entra no saldo nem nas faturas.
  - Regra do dia (todos os tipos): "Dia fixo" (dia 1 a 31, regra acima) ou "Último dia útil" (último dia do mês que não é sábado nem domingo; **feriados não são considerados**). No "Último dia útil" o dia do mês não se aplica: enviá-lo dá 400, e ele fica nulo. Sem a regra, vale "Dia fixo".
  - Mês de referência (só receita fixa): "Mesmo mês" (padrão) ou "Mês seguinte", calculado a partir da data de cada ocorrência e gravado no mês de referência da própria receita (o mesmo campo do saldo e do filtro). Não confundir com o mês da ocorrência, chave do índice único (um por mês do calendário). Enviar mês de referência em despesa fixa ou compra recorrente: 400. Receita fixa exige categoria de receita.
  - Cada ocorrência de receita pode ser marcada como Recebida de forma independente; mudar só o status não a marca como ajustada. Nas regras de edição e exclusão abaixo, receita recebida é preservada como despesa paga.
  - Início não anterior ao 1º dia do mês atual (fuso do usuário); fim opcional, não anterior ao início. Ocorrência antes do início ou depois do fim não existe.
  - As ocorrências existem até o mês atual + 24 meses: geradas ao criar e garantidas sob demanda (idempotente) nas consultas de despesas, compras, saldo, faturas e recorrências. Na criação, gera desde o início; na edição e na garantia sob demanda, só gera ocorrência com data depois de hoje (nunca hoje ou antes). Cartão inativo não gera; ocorrência que cairia em fatura paga é pulada (com aviso na criação/edição).
  - Ocorrência de compra pode ter data futura (exceção controlada à regra da compra futura) e mantém o vencimento gravado.
  - Editar a recorrência (tipo e início fixos) regera só as ocorrências futuras (data depois de hoje), menos as ajustadas à mão, as de fatura paga, as despesas já pagas e as receitas já recebidas (a regra do dia e o mês de referência novos também só valem para essas futuras regeradas). Se o novo dia já passou (ou é hoje) no mês atual, a futura removida não é substituída neste mês: a próxima é a do mês seguinte (hoje 20/03/2027, dia 25 vira dia 5: a de março some e a próxima é 05/04/2027). Excluir a recorrência remove as futuras (inclusive as ajustadas, menos as de fatura paga, as despesas pagas e as receitas recebidas) e desvincula as de hoje e do passado, que ficam como lançamentos normais.
  - Ocorrência editada à mão fica "ajustada manualmente". Excluir uma ocorrência sozinha: 409 "Exclua ou edite a recorrência." (pular um mês é melhoria futura).
  - "Repetir todo mês" nos formulários de receita, despesa e compra no cartão (campos opcionais `repetirTodoMes`, `regraDoDia`, `repetirAte` só no POST; no PUT ou sem `repetirTodoMes` verdadeiro: 400): o lançamento criado é a **1ª ocorrência** (ligado à recorrência, com o mês da ocorrência, não ajustado) e a recorrência é criada **na mesma transação**, com tipo, categoria, descrição e valor do lançamento, dia = dia da data, início = mês da data e fim = "Repetir até" (não anterior à data). As seguintes vão do mês seguinte até o mês atual + 24. Qualquer erro: 400 e nada é gravado.
    - Receita e despesa: data a partir do mês atual. Receita: o mês de referência do formulário define a regra (vazio ou mesmo mês → "Mesmo mês"; mês seguinte → "Mês seguinte"; outro → 400). A 1ª mantém o status escolhido; as seguintes são Prevista (receita) ou Pendente (despesa).
    - Compra: só "Dia fixo", só à vista (1 parcela) e data no mês atual (compra futura continua recusada). Se a própria compra do formulário (1ª ocorrência) cair numa fatura já paga: 409, como em qualquer compra (com ou sem repetir), com o vencimento da próxima fatura em aberto na mensagem, e nada é gravado. Só as ocorrências geradas depois são puladas em silêncio.
    - "Último dia útil" (receita e despesa) exige que a data já seja o último dia útil do mês; senão 400 com a data correta na mensagem.
  - Na tela de Recorrências, a compra no cartão mostra o cartão e "próxima fatura vence em dd/MM/aaaa" (vencimento gravado na próxima ocorrência; sem ocorrência gravada, calculado pela regra da fatura).
- **Estorno:** vira crédito na fatura aberta, sem alterar faturas pagas. Parcelas ainda não faturadas são removidas. A compra permanece no histórico como estornada.
  1. Só estorno total, com data = hoje no fuso do usuário (`X-Fuso-Horario`); não há como desfazer.
  2. Só compra com data até hoje: ocorrência futura de recorrência dá 409 "Só compras já realizadas podem ser estornadas."; já estornada, 409 "Compra já estornada." (dois POSTs ao mesmo tempo: um 200, outro 409, um único crédito; índice único por compra); de outro usuário, 404.
  3. Parcela em fatura Aberta é REMOVIDA (sem crédito); em fatura Fechada, Atrasada ou Paga (inclusive parcela travada) é JÁ COBRADA. Faturas Fechada/Atrasada/Paga nunca têm parcelas alteradas.
  4. Crédito = soma exata das parcelas já cobradas; crédito zero não gera registro (e a prévia não tem fatura de destino).
  5. Destino: a fatura do mesmo cartão em que uma compra feita HOJE cairia; o crédito guarda esse vencimento como "a partir de".
  6. Aplicação determinística, por cartão: faturas em ordem de vencimento; créditos elegíveis ("a partir de" ≤ vencimento) por ordem de criação (data do estorno, depois id UUID v7). O valor líquido nunca fica negativo; a sobra passa para a próxima fatura com parcelas e a sobra final é o "crédito de estorno a utilizar" (`GET /faturas/creditos-a-utilizar`). Fatura paga recebe no máximo o bruto − valor pago (o abatimento do momento do pagamento não muda; faturas pagas antes da US10 não recebem crédito). Só cartões com crédito fazem esse cálculo (`CalculoDeFaturas`).
  7. Fatura só existe se tiver parcelas: crédito sem fatura espera a próxima.
  8. Fatura Fechada (ou vencida) com líquido 0 e bruto > 0 é Paga, "quitada por crédito", calculada (sem registro de pagamento): parcelas bloqueadas como em fatura paga, nova compra que cairia nela é recusada como em fatura paga, e pagar dá 409 "Fatura sem valor a pagar.". Aberta com líquido 0 continua Aberta; Atrasada exige líquido > 0.
  9. Pagar grava o valor LÍQUIDO (> 0); desfazer funciona como antes.
  10. Compra estornada não pode ser editada, ter parcela ajustada nem ser excluída: 409 "Compra estornada não pode ser alterada." (o cartão com compra estornada também não pode ser excluído). Ocorrência de recorrência estornada não é recriada.
  11. Todo uso do valor da fatura usa o LÍQUIDO, pela mesma função: lista e detalhe de faturas, /saldo (faturas e realizado; fatura paga entra pelo valor pago), vencimentos, /planejamento e comparação.
  12. Painel: categorias e fixo × variável sobre o BRUTO, com os estornos à parte (`categorias.totalBruto`, `categorias.estornos`); os percentuais dessas duas partes usam o total bruto. Consumo, percentual, nível, vencimentos e comparação usam o LÍQUIDO. Invariantes: soma das categorias = total bruto; fixo + variável = total bruto; total bruto − estornos = consumo.
  - Limitações conhecidas: compra totalmente estornada não tem parcelas, então some da lista de compras filtrada por mês (aparece sem filtro) e fica sem vencimento de fatura. A situação das faturas (Aberta/Fechada/Atrasada, e com ela o que o estorno remove ou credita) usa a configuração ATUAL do cartão, como no resto das faturas. O Down da migration `EstornoDeCompras` apaga o histórico de estornos.
- **Comprometimento da renda:** consumo = (despesas + faturas do mês) ÷ total de receitas do mês (previstas + recebidas); investimentos = aportes ÷ total de receitas do mês (previstas + recebidas), mostrado à parte. Sem receita no mês, mostra "sem receita cadastrada".
- **Planejamento mensal (painel do Início, `GET /planejamento?mes=AAAA-MM`):** regras no Domain (`Domain/Planejamento`), resumo calculado por uma só função (`PlanejamentoService.ResumirAsync`) para o mês e o anterior.
  1. Total de receitas = previstas + recebidas, pelo mês de referência (como o /saldo).
  2. Consumo = despesas do mês (qualquer situação, avulsas e de recorrência, pelo vencimento) + valor total das faturas que vencem no mês (qualquer situação). Compra no cartão só entra pela fatura. Mesma fonte do /saldo (`SaldoDoMes`).
  3. Percentuais em `decimal`, 2 casas, `MidpointRounding.AwayFromZero`.
  4. % de consumo = consumo ÷ receitas × 100 (pode passar de 100). Sem receita: percentual e nível nulos, `semReceita` verdadeiro, tela "sem receita cadastrada" com o consumo em reais. Receita > 0 e consumo 0: 0,00.
  5. Investimentos à parte: aportes ÷ receitas × 100 (nulo sem receita); aportes não entram no consumo. Até a fase 3, `IFonteDeAportes` = `SemAportes` (0,00).
  6. Nível pelo percentual JÁ arredondado: Normal ≤ 70,00; Atencao > 70,00 e ≤ 100,00; Acima > 100,00; nulo sem receita.
  7. Vencimentos = despesas não pagas (Pendente/Atrasada) e faturas não pagas (Aberta/Fechada/Atrasada) com vencimento no mês; pagos e fatura de valor zero ficam fora. Ordem: vencimento, Despesa antes de Fatura, descrição. Total a pagar = soma. Limitação conhecida: atrasado de mês anterior só aparece no mês do próprio vencimento.
  8. Ocorrências de recorrência que faltam são garantidas sob demanda (idempotente) antes do cálculo.
  9. Resumo do mês: receitas, consumo, aportes e saldo projetado = receitas − consumo − aportes (igual ao /saldo do mês).
  10. Comparação com o mês do calendário anterior (receitas, consumo, saldo projetado): diferença = atual − anterior; variação = diferença ÷ |anterior| × 100; anterior 0: variação nula ("sem base de comparação").
  11. Gastos por categoria de despesa: despesas pela própria categoria; faturas pela categoria de cada compra/parcela. % = valor ÷ consumo × 100. Ordem: valor decrescente, nome. Sem valor não aparece. Até 7 categorias, todas; mais de 7, as 6 maiores + "Outras categorias" (id nulo, % sobre a soma agrupada). Soma = consumo. Consumo zero: lista vazia ("Sem gastos neste mês").
  12. Fixo × variável: fixo = despesas e parcelas de compras que vieram de recorrência (`VeioDeRecorrencia`, que sobrevive à exclusão da recorrência); variável = o resto. % fixo = fixo ÷ consumo × 100; % variável = 100,00 − % fixo. Consumo zero: ambos nulos.
  - Tela: percentual com até 1 casa, sem zero à direita ("60%", "33,3%"); 0,01 a 0,04 vira "<0,1%"; variação com sinal ("+25%", "-16,7%").
- **Pagamento parcial de fatura:** fica para a fase 3.

## Fases

1. **MVP:** login, categorias, receitas, despesas, saldo do mês.
2. **Cartões:** cartões, compras, parcelas, faturas, estorno, recorrências, dashboard.
3. **Evolução:** objetivos e aportes, relatórios, exportação, importação de planilha, alertas, pagamento parcial, MFA.
4. **Avançado:** PWA, notificações, Open Finance.
