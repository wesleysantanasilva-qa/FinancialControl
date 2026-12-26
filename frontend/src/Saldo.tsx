import { useEffect, useState } from 'react'
import Icone from './Icones'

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
    <section aria-labelledby="titulo-saldo" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-saldo">Saldo do mês</h2>

        <nav aria-label="Navegação entre meses" className="seletor-mes">
          <button type="button" className="botao-icone" title="Mês anterior" onClick={() => setMes((m) => somarMeses(m, -1))}>
            <Icone nome="anterior" /><span className="sr-only">Mês anterior</span>
          </button>
          <strong aria-live="polite" data-testid="mes-do-saldo">{nomeDoMes(mes)}</strong>
          <button type="button" className="botao-icone" title="Próximo mês" onClick={() => setMes((m) => somarMeses(m, 1))}>
            <Icone nome="proximo" /><span className="sr-only">Próximo mês</span>
          </button>
        </nav>
      </header>

      {erro && <p role="alert">{erro}</p>}

      {saldo && saldo.mes === mes && (
        <>
          <div className="card-saldo">
            <div className="saldo-valores">
              <p className="saldo-linha projetado">
                <span className="saldo-rotulo">Saldo projetado:</span> <Valor valor={saldo.saldoProjetado} testId="saldo-projetado" />
              </p>
              <p className="saldo-linha realizado">
                <span className="saldo-rotulo">Saldo realizado:</span> <Valor valor={saldo.saldoRealizado} testId="saldo-realizado" />
              </p>
            </div>
            <Composicao saldo={saldo} />
          </div>

          <div className="resumo" aria-label="Composição do saldo" role="group">
            <article className="card">
              <h3>Receitas</h3>
              <dl>
                <div><dt>Receitas previstas</dt><dd data-testid="receitas-previstas">{moeda.format(saldo.receitasPrevistas)}</dd></div>
                <div><dt>Receitas recebidas</dt><dd data-testid="receitas-recebidas">{moeda.format(saldo.receitasRecebidas)}</dd></div>
                <div className="total"><dt>Total de receitas</dt><dd data-testid="total-receitas">{moeda.format(saldo.totalReceitas)}</dd></div>
              </dl>
            </article>
            <article className="card">
              <h3>Despesas</h3>
              <dl>
                <div><dt>Despesas pendentes</dt><dd data-testid="despesas-pendentes">{moeda.format(saldo.despesasPendentes)}</dd></div>
                <div><dt>Despesas atrasadas</dt><dd data-testid="despesas-atrasadas">{moeda.format(saldo.despesasAtrasadas)}</dd></div>
                <div><dt>Despesas pagas</dt><dd data-testid="despesas-pagas">{moeda.format(saldo.despesasPagas)}</dd></div>
                <div className="total"><dt>Total de despesas</dt><dd data-testid="total-despesas">{moeda.format(saldo.totalDespesas)}</dd></div>
              </dl>
            </article>
            <article className="card">
              <h3>Faturas de cartão</h3>
              <p className="resumo-destaque" data-testid="faturas-cartao">{moeda.format(saldo.faturasCartao)}</p>
            </article>
          </div>

          <p className="nota"><small>
            Projetado = total de receitas − total de despesas (inclusive atrasadas) − faturas de cartão do mês.
            Realizado = receitas recebidas − despesas pagas (faturas ainda não entram: não há pagamento de fatura).
          </small></p>
        </>
      )}
    </section>
  )
}

/**
 * Barra que mostra, em proporção, os valores que a API já devolveu (despesas, faturas e saldo projetado).
 * É só desenho: nenhuma regra de cálculo do saldo fica aqui.
 */
function Composicao({ saldo }: { saldo: SaldoDoMes }) {
  const partes = [
    { rotulo: 'Total de despesas', valor: saldo.totalDespesas, cor: 'cor-despesas' },
    { rotulo: 'Faturas de cartão', valor: saldo.faturasCartao, cor: 'cor-faturas' },
    { rotulo: 'Saldo projetado', valor: saldo.saldoProjetado, cor: 'cor-sobra' },
  ]
  const tamanho = (valor: number) => Math.max(valor, 0)
  const base = partes.reduce((soma, p) => soma + tamanho(p.valor), 0)
  const descricao = partes.map((p) => `${p.rotulo} ${moeda.format(p.valor)}`).join(', ')

  return (
    <div className="composicao">
      <div className="composicao-barra" role="img" aria-label={`Composição do saldo: ${descricao}`}>
        {base > 0 && partes.map((p) => (
          <span key={p.cor} className={p.cor} style={{ width: `${(tamanho(p.valor) / base) * 100}%` }} />
        ))}
      </div>
      <ul className="composicao-legenda" aria-hidden="true">
        {partes.map((p) => (
          <li key={p.cor}><span className={`ponto ${p.cor}`} />{p.rotulo} <strong>{moeda.format(p.valor)}</strong></li>
        ))}
      </ul>
    </div>
  )
}
