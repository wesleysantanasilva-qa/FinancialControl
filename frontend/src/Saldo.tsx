import { useEffect, useState } from 'react'

type SaldoDoMes = {
  mes: string
  receitasPrevistas: number
  receitasRecebidas: number
  totalReceitas: number
  despesasPendentes: number
  despesasAtrasadas: number
  despesasPagas: number
  totalDespesas: number
  faturasCartao: number
  saldoProjetado: number
  saldoRealizado: number
}

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para separar despesas pendentes de atrasadas. */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

const pad = (n: number) => String(n).padStart(2, '0')

function mesAtual() {
  const d = new Date()
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}`
}

/** Soma (ou subtrai) meses a "AAAA-MM" sem passar por Date, para não depender de fuso. */
function somarMeses(mes: string, quantidade: number) {
  const [ano, numero] = mes.split('-').map(Number)
  const total = ano * 12 + (numero - 1) + quantidade
  return `${Math.floor(total / 12)}-${pad((total % 12) + 1)}`
}

const NOMES_DOS_MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto',
  'setembro', 'outubro', 'novembro', 'dezembro']

function nomeDoMes(mes: string) {
  const [ano, numero] = mes.split('-').map(Number)
  return `${NOMES_DOS_MESES[numero - 1]} de ${ano}`
}

function Valor({ valor, testId }: { valor: number; testId: string }) {
  const negativo = valor < 0
  return (
    <strong data-testid={testId} className={negativo ? 'valor-negativo' : undefined}>
      {moeda.format(valor)}
      {negativo && <small> (negativo)</small>}
    </strong>
  )
}

export default function Saldo() {
  const [mes, setMes] = useState(mesAtual())
  const [saldo, setSaldo] = useState<SaldoDoMes | null>(null)
  /** Mês cuja carga falhou; o erro só aparece enquanto esse mês estiver na tela. */
  const [mesComErro, setMesComErro] = useState<string | null>(null)

  useEffect(() => {
    let ativo = true
    fetch(`/saldo?mes=${mes}`, { headers: { 'X-Fuso-Horario': FUSO } })
      .then(async (r) => {
        if (!ativo) return
        if (r.ok) setSaldo(await r.json())
        else setMesComErro(mes)
      })
      .catch(() => { if (ativo) setMesComErro(mes) })
    return () => { ativo = false }
  }, [mes])

  const erro = mesComErro === mes ? 'Não foi possível carregar o saldo' : ''

  return (
    <section aria-labelledby="titulo-saldo">
      <h2 id="titulo-saldo">Saldo do mês</h2>

      <nav aria-label="Navegação entre meses">
        <button type="button" onClick={() => setMes((m) => somarMeses(m, -1))}>Mês anterior</button>{' '}
        <strong aria-live="polite" data-testid="mes-do-saldo">{nomeDoMes(mes)}</strong>{' '}
        <button type="button" onClick={() => setMes((m) => somarMeses(m, 1))}>Próximo mês</button>
      </nav>

      {erro && <p role="alert">{erro}</p>}

      {saldo && saldo.mes === mes && (
        <>
          <p>Saldo projetado: <Valor valor={saldo.saldoProjetado} testId="saldo-projetado" /></p>
          <p>Saldo realizado: <Valor valor={saldo.saldoRealizado} testId="saldo-realizado" /></p>

          <table aria-label="Composição do saldo">
            <tbody>
              <tr><th scope="row">Receitas previstas</th><td data-testid="receitas-previstas">{moeda.format(saldo.receitasPrevistas)}</td></tr>
              <tr><th scope="row">Receitas recebidas</th><td data-testid="receitas-recebidas">{moeda.format(saldo.receitasRecebidas)}</td></tr>
              <tr><th scope="row">Total de receitas</th><td data-testid="total-receitas">{moeda.format(saldo.totalReceitas)}</td></tr>
              <tr><th scope="row">Despesas pendentes</th><td data-testid="despesas-pendentes">{moeda.format(saldo.despesasPendentes)}</td></tr>
              <tr><th scope="row">Despesas atrasadas</th><td data-testid="despesas-atrasadas">{moeda.format(saldo.despesasAtrasadas)}</td></tr>
              <tr><th scope="row">Despesas pagas</th><td data-testid="despesas-pagas">{moeda.format(saldo.despesasPagas)}</td></tr>
              <tr><th scope="row">Total de despesas</th><td data-testid="total-despesas">{moeda.format(saldo.totalDespesas)}</td></tr>
              <tr><th scope="row">Faturas de cartão</th><td data-testid="faturas-cartao">{moeda.format(saldo.faturasCartao)}</td></tr>
            </tbody>
          </table>
          <p><small>
            Projetado = total de receitas − total de despesas (inclusive atrasadas) − faturas de cartão do mês.
            Realizado = receitas recebidas − despesas pagas (faturas ainda não entram: não há pagamento de fatura).
          </small></p>
        </>
      )}
    </section>
  )
}
