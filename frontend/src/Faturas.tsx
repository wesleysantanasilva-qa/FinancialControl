import { useEffect, useState } from 'react'
import Icone from './Icones'
import { mesAtual, nomeDoMes, somarMeses } from './meses'

type Situacao = 'Aberta' | 'Fechada' | 'Atrasada' | 'Paga'
type ParcelaDaFatura = {
  compraId: string
  descricao: string
  numero: number
  totalParcelas: number
  valor: number
  dataCompra: string
  /** Compra recorrente que gerou a compra (ocorrência); nulo numa compra avulsa. */
  recorrenciaId: string | null
}
type Fatura = {
  cartaoId: string
  cartaoNome: string
  cartaoAtivo: boolean
  mes: string
  fechamento: string
  vencimento: string
  valor: number
  situacao: Situacao
  dataPagamento: string | null
  podePagar: boolean
  podeDesfazerPagamento: boolean
  parcelas: ParcelaDaFatura[]
  /** Soma das parcelas, antes dos créditos de estorno. `valor` é o líquido (a pagar). */
  valorBruto: number
  creditoAplicado: number
  /** Paga sem pagamento: fechada com valor líquido zero (os créditos cobriram tudo). */
  quitadaPorCredito: boolean
  creditos: CreditoAplicado[]
}
/** Crédito de estorno abatido da fatura. */
type CreditoAplicado = {
  compraId: string
  descricao: string
  estornadaEm: string
  valor: number
  /** O crédito começou numa fatura de mês anterior (sobra que passou adiante). */
  deMesAnterior: boolean
}
/** Crédito de estorno que sobrou num cartão, para as próximas faturas. */
type CreditoAUtilizar = { cartaoId: string; cartaoNome: string; valor: number }

/** Pagamento em andamento: de qual cartão e a data digitada. */
type Pagamento = { cartaoId: string; data: string }

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para saber o "hoje" do usuário (situação da fatura, data do pagamento). */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

const CLASSE_DA_SITUACAO: Record<Situacao, string> = {
  Aberta: '',
  Fechada: 'badge-warn',
  Atrasada: 'badge-neg',
  Paga: 'badge-pos',
}

function hoje() {
  const d = new Date()
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}

function formatarData(iso: string) {
  const [ano, mes, dia] = iso.split('-')
  return `${dia}/${mes}/${ano}`
}

async function mensagemDeErro(resposta: Response) {
  const problema = await resposta.json().catch(() => undefined)
  return problema?.detail ?? 'Não foi possível concluir a operação'
}

function api(url: string, method = 'GET', corpo?: unknown) {
  const headers: Record<string, string> = { 'X-Fuso-Horario': FUSO }
  if (corpo !== undefined) headers['Content-Type'] = 'application/json'
  return fetch(url, { method, headers, body: corpo === undefined ? undefined : JSON.stringify(corpo) })
}

/**
 * Faturas do mês, uma por cartão com compras no mês. Tudo o que aparece (valor, datas, situação, se pode
 * pagar) vem da API: a tela não calcula nada.
 */
export default function Faturas() {
  const [mes, setMes] = useState(mesAtual())
  /** Faturas carregadas e o mês a que pertencem (evita mostrar as de outro mês durante a troca). */
  const [carregadas, setCarregadas] = useState<{ mes: string; faturas: Fatura[] } | null>(null)
  const [abertas, setAbertas] = useState<Set<string>>(new Set())
  const [pagando, setPagando] = useState<Pagamento | null>(null)
  const [erro, setErro] = useState('')
  const [versao, setVersao] = useState(0)
  const [creditos, setCreditos] = useState<CreditoAUtilizar[]>([])

  useEffect(() => {
    let ativo = true
    api(`/faturas?mes=${mes}`)
      .then(async (r) => {
        if (!ativo) return
        if (r.ok) setCarregadas({ mes, faturas: await r.json() })
        else setErro(await mensagemDeErro(r))
      })
      .catch(() => { if (ativo) setErro('Não foi possível carregar as faturas') })
    return () => { ativo = false }
  }, [mes, versao])

  // O crédito a utilizar é do cartão, não do mês: recarrega só depois de pagar ou desfazer.
  useEffect(() => {
    let ativo = true
    api('/faturas/creditos-a-utilizar')
      .then(async (r) => { if (ativo && r.ok) setCreditos(await r.json()) })
      .catch(() => undefined)
    return () => { ativo = false }
  }, [versao])

  function trocarMes(quantidade: number) {
    setErro('')
    setPagando(null)
    setAbertas(new Set())
    setMes((m) => somarMeses(m, quantidade))
  }

  function alternarParcelas(cartaoId: string) {
    setAbertas((atual) => {
      const novas = new Set(atual)
      if (novas.has(cartaoId)) novas.delete(cartaoId)
      else novas.add(cartaoId)
      return novas
    })
  }

  async function confirmarPagamento(f: Fatura) {
    if (!pagando) return
    setErro('')
    const resposta = await api(`/faturas/${f.cartaoId}/${f.mes}/pagamento`, 'POST', { dataPagamento: pagando.data || null })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setPagando(null)
    setVersao((v) => v + 1)
  }

  async function desfazerPagamento(f: Fatura) {
    setErro('')
    const resposta = await api(`/faturas/${f.cartaoId}/${f.mes}/pagamento`, 'DELETE')
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setVersao((v) => v + 1)
  }

  const faturas = carregadas?.mes === mes ? carregadas.faturas : null

  return (
    <section aria-labelledby="titulo-faturas" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-faturas">Faturas</h2>

        <nav aria-label="Navegação entre meses" className="seletor-mes">
          <button type="button" className="botao-icone" title="Mês anterior" onClick={() => trocarMes(-1)}>
            <Icone nome="anterior" /><span className="sr-only">Mês anterior</span>
          </button>
          <strong aria-live="polite" data-testid="mes-das-faturas">{nomeDoMes(mes)}</strong>
          <button type="button" className="botao-icone" title="Próximo mês" onClick={() => trocarMes(1)}>
            <Icone nome="proximo" /><span className="sr-only">Próximo mês</span>
          </button>
        </nav>
      </header>

      {erro && <p role="alert">{erro}</p>}

      {creditos.map((c) => (
        <div key={c.cartaoId} className="aviso-credito" role="note" aria-label={`Crédito a utilizar do ${c.cartaoNome}`}>
          <strong>{c.cartaoNome}</strong>
          <p data-testid="credito-a-utilizar">Crédito de estorno a utilizar nas próximas faturas: {moeda.format(c.valor)}</p>
        </div>
      ))}

      {faturas && faturas.length === 0 && (
        <p className="card vazio">Nenhuma fatura de cartão neste mês.</p>
      )}

      {faturas && faturas.length > 0 && (
        <div className="faturas">
          {faturas.map((f) => {
            const aberta = abertas.has(f.cartaoId)
            const pagandoEsta = pagando?.cartaoId === f.cartaoId
            const idExplicacao = `explicacao-pagar-${f.cartaoId}`
            const explicacao = f.situacao === 'Aberta'
              ? `Fatura aberta: ainda recebe compras. Ela pode ser paga a partir do fechamento, em ${formatarData(f.fechamento)}.`
              : f.situacao === 'Paga' && f.dataPagamento
                ? `Fatura paga em ${formatarData(f.dataPagamento)}.`
                : f.quitadaPorCredito
                  ? 'Fatura quitada por crédito de estorno: não há valor a pagar.'
                  : ''
            return (
              <article key={f.cartaoId} className="card fatura" aria-label={`Fatura ${f.cartaoNome}`}>
                <header className="fatura-cabecalho">
                  <h3>{f.cartaoNome}{!f.cartaoAtivo && <small> (inativo)</small>}</h3>
                  <span className="item-acoes">
                    <strong className={`badge ${CLASSE_DA_SITUACAO[f.situacao]}`} data-testid="situacao-fatura">{f.situacao}</strong>
                    {f.quitadaPorCredito && <span className="badge badge-pos" data-testid="quitada-por-credito">Quitada por crédito</span>}
                  </span>
                </header>

                <p className="resumo-destaque" data-testid="valor-fatura">{moeda.format(f.valor)}</p>

                {f.creditoAplicado > 0 && (
                  <section aria-label={`Estornos da fatura ${f.cartaoNome}`} className="fatura-estornos">
                    <dl className="fatura-datas">
                      <div><dt>Valor bruto</dt><dd data-testid="valor-bruto-fatura">{moeda.format(f.valorBruto)}</dd></div>
                      <div><dt>Valor a pagar</dt><dd data-testid="valor-a-pagar-fatura">{moeda.format(f.valor)}</dd></div>
                    </dl>
                    <h4>Estornos aplicados</h4>
                    <ul className="estornos" aria-label={`Estornos aplicados na fatura ${f.cartaoNome}`}>
                      {f.creditos.map((c) => (
                        <li key={c.compraId}>
                          <span>
                            {c.descricao}{' · estornada em '}{formatarData(c.estornadaEm)}
                            {c.deMesAnterior && <>{' '}<span className="badge">De mês anterior</span></>}
                          </span>
                          <span className="item-valor" data-testid="valor-estorno">-{moeda.format(c.valor)}</span>
                        </li>
                      ))}
                    </ul>
                  </section>
                )}

                <dl className="fatura-datas">
                  <div><dt>Fechamento</dt><dd data-testid="fechamento-fatura">{formatarData(f.fechamento)}</dd></div>
                  <div><dt>Vencimento</dt><dd data-testid="vencimento-fatura">{formatarData(f.vencimento)}</dd></div>
                  {f.dataPagamento && (
                    <div><dt>Pagamento</dt><dd data-testid="pagamento-fatura">{formatarData(f.dataPagamento)}</dd></div>
                  )}
                </dl>

                <div className="item-acoes">
                  <button type="button" aria-expanded={aberta} aria-controls={`parcelas-fatura-${f.cartaoId}`}
                    onClick={() => alternarParcelas(f.cartaoId)}>
                    {aberta ? 'Ocultar parcelas' : 'Ver parcelas'}
                  </button>
                  {!pagandoEsta && (
                    // Quem decide se a fatura pode ser paga é a API (podePagar).
                    <button type="button" className="botao-primario" disabled={!f.podePagar}
                      aria-describedby={explicacao ? idExplicacao : undefined}
                      onClick={() => { setErro(''); setPagando({ cartaoId: f.cartaoId, data: hoje() }) }}>
                      Pagar fatura
                    </button>
                  )}
                  {f.podeDesfazerPagamento && (
                    <button type="button" onClick={() => desfazerPagamento(f)}>Desfazer pagamento</button>
                  )}
                </div>
                {explicacao && <p className="nota" id={idExplicacao}><small>{explicacao}</small></p>}

                {pagandoEsta && (
                  <div role="group" aria-label={`Pagamento da fatura ${f.cartaoNome}`} className="form-linha">
                    <p>
                      <label>Data do pagamento{' '}
                        <input type="date" value={pagando.data} max={hoje()}
                          onChange={(e) => setPagando({ cartaoId: f.cartaoId, data: e.target.value })} />
                      </label>
                      <button type="button" className="botao-primario" onClick={() => confirmarPagamento(f)}>
                        Confirmar pagamento de {moeda.format(f.valor)}
                      </button>
                      <button type="button" onClick={() => setPagando(null)}>Cancelar pagamento</button>
                    </p>
                  </div>
                )}

                {aberta && (
                  <ul id={`parcelas-fatura-${f.cartaoId}`} aria-label={`Parcelas da fatura ${f.cartaoNome}`} className="parcelas">
                    {f.parcelas.map((p) => (
                      <li key={`${p.compraId}-${p.numero}`}>
                        <span className="item-info">
                          <span className="parcela-numero">{p.descricao}</span>
                          {p.recorrenciaId && <>{' '}<span className="badge" data-testid="selo-recorrente">Recorrente</span></>}
                          {p.totalParcelas > 1 && <>{' · parcela '}{p.numero}/{p.totalParcelas}</>}
                          {' · comprada em '}{formatarData(p.dataCompra)}
                          {' · '}<span className="item-valor">{moeda.format(p.valor)}</span>
                        </span>
                      </li>
                    ))}
                  </ul>
                )}
              </article>
            )
          })}
        </div>
      )}
    </section>
  )
}
