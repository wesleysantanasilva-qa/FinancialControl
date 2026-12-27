import type { ReactNode } from 'react'
import { useCargaPorFiltro } from './useCargaPorFiltro'
import { nomeDoMes } from './meses'
import { formatarPercentual, formatarVariacao } from './percentuais'

/** Planejamento do mês (GET /planejamento). Toda regra de cálculo fica na API; aqui é só apresentação. */
type Planejamento = {
  mes: string
  totalReceitas: number
  consumo: { despesas: number; faturas: number; total: number }
  percentualConsumo: number | null
  nivel: 'Normal' | 'Atencao' | 'Acima' | null
  semReceita: boolean
  investimentos: { aportes: number; percentual: number | null }
  saldoProjetado: number
  vencimentos: { totalAPagar: number; itens: Vencimento[] }
  comparacao: {
    mesAnterior: string
    receitas: Variacao
    consumo: Variacao
    saldoProjetado: Variacao
  }
  categorias: {
    itens: { categoriaId: string | null; nome: string; valor: number; percentual: number }[]
    totalBruto: number
    estornos: number
  }
  fixoVariavel: { fixo: Parte; variavel: Parte }
}

type Vencimento = {
  tipo: 'Despesa' | 'Fatura'
  descricao: string
  vencimento: string
  valor: number
  status: 'Pendente' | 'Atrasada' | 'Aberta' | 'Fechada'
  cartaoId: string | null
  cartaoNome: string | null
}

type Variacao = { atual: number; anterior: number; diferenca: number; variacaoPercentual: number | null }
type Parte = { valor: number; percentual: number | null }

/** Telas para onde os links do painel levam. */
export type DestinoDoPainel = 'despesas' | 'faturas'

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para separar pendente de atrasado e definir a situação das faturas. */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

/** Quantos vencimentos aparecem antes do "+ N itens". */
const MAXIMO_DE_VENCIMENTOS = 8

const NIVEL: Record<NonNullable<Planejamento['nivel']>, { rotulo: string; badge: string }> = {
  Normal: { rotulo: 'Normal', badge: 'badge-pos' },
  Atencao: { rotulo: 'Atenção', badge: 'badge-warn' },
  Acima: { rotulo: 'Acima da receita', badge: 'badge-neg' },
}

const BADGE_DO_STATUS: Record<Vencimento['status'], string> = {
  Pendente: '',
  Aberta: '',
  Fechada: 'badge-warn',
  Atrasada: 'badge-neg',
}

async function buscarPlanejamento(mes: string, sinal: AbortSignal): Promise<Planejamento> {
  const resposta = await fetch(`/planejamento?mes=${mes}`, { headers: { 'X-Fuso-Horario': FUSO }, signal: sinal })
  if (!resposta.ok) throw new Error('falha ao carregar o planejamento')
  return resposta.json()
}

const SEM_PLANEJAMENTO: Planejamento | null = null

/** "2027-03-10" vira "10/03". */
function diaEMes(iso: string) {
  const [, mes, dia] = iso.split('-')
  return `${dia}/${mes}`
}

/** Largura de uma barra decorativa (0 a 100%). */
const largura = (percentual: number | null) => `${Math.min(Math.max(percentual ?? 0, 0), 100)}%`

/**
 * Os cinco cards do painel do mês, abaixo do saldo. Uma requisição só alimenta todos; só a resposta do mês mais
 * recente atualiza a tela (useCargaPorFiltro). Se ela falha, cada card mostra o aviso, sem afetar o saldo acima.
 */
export default function Painel({ mes, aoAbrir }: { mes: string; aoAbrir?: (destino: DestinoDoPainel) => void }) {
  const { dados, carregando, erro } = useCargaPorFiltro(mes, buscarPlanejamento, SEM_PLANEJAMENTO,
    'Não foi possível carregar o planejamento do mês')
  const p = dados && dados.mes === mes ? dados : null

  const card = (id: string, titulo: string, conteudo: (p: Planejamento) => ReactNode, classe = '') => (
    <article className={`card painel-card ${classe}`} aria-labelledby={`titulo-${id}`} aria-busy={carregando}
      data-testid={`card-${id}`}>
      <h3 id={`titulo-${id}`}>{titulo}</h3>
      {erro ? <p className="painel-aviso">{erro}</p> : p && conteudo(p)}
    </article>
  )

  return (
    <section className="painel" aria-label="Planejamento do mês">
      {/* Um único anúncio para leitores de tela; o aviso visível fica em cada card. */}
      {erro && <p role="alert" className="sr-only">{erro}</p>}
      {card('renda', 'Renda comprometida', (p) => <RendaComprometida p={p} />)}
      {card('vencimentos', 'Vencimentos do mês', (p) => <Vencimentos p={p} aoAbrir={aoAbrir} />, 'painel-largo')}
      {card('comparacao', 'Comparação com o mês anterior', (p) => <Comparacao p={p} />)}
      {card('categorias', 'Gastos por categoria', (p) => <Categorias p={p} />)}
      {card('fixo-variavel', 'Fixo × variável', (p) => <FixoVariavel p={p} />)}
    </section>
  )
}

function RendaComprometida({ p }: { p: Planejamento }) {
  const investimentos = p.investimentos.percentual === null
    ? `Investimentos: ${moeda.format(p.investimentos.aportes)}`
    : `Investimentos: ${moeda.format(p.investimentos.aportes)} (${formatarPercentual(p.investimentos.percentual)})`

  if (p.semReceita || p.percentualConsumo === null || p.nivel === null) {
    return (
      <>
        <p className="painel-destaque painel-sem-receita" data-testid="renda-percentual">sem receita cadastrada</p>
        <p data-testid="renda-texto">{moeda.format(p.consumo.total)} de consumo no mês</p>
        <p className="painel-secundario" data-testid="investimentos">{investimentos}</p>
      </>
    )
  }

  const nivel = NIVEL[p.nivel]
  const percentual = formatarPercentual(p.percentualConsumo)
  return (
    <>
      <p className="painel-linha-destaque">
        <strong className="painel-destaque" data-testid="renda-percentual">{percentual}</strong>
        <span className={`badge ${nivel.badge}`} data-testid="renda-nivel">{nivel.rotulo}</span>
      </p>
      <p data-testid="renda-texto">
        {moeda.format(p.consumo.total)} de {moeda.format(p.totalReceitas)} da renda do mês
      </p>
      <div
        className={`painel-barra nivel-${p.nivel.toLowerCase()}`}
        role="progressbar"
        aria-label="Renda comprometida"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.min(p.percentualConsumo, 100)}
        aria-valuetext={`${percentual} da renda, ${nivel.rotulo}`}
      >
        <span style={{ width: largura(p.percentualConsumo) }} />
      </div>
      <p className="painel-secundario" data-testid="investimentos">{investimentos}</p>
    </>
  )
}

function Vencimentos({ p, aoAbrir }: { p: Planejamento; aoAbrir?: (destino: DestinoDoPainel) => void }) {
  const { itens, totalAPagar } = p.vencimentos
  const visiveis = itens.slice(0, MAXIMO_DE_VENCIMENTOS)
  const restantes = itens.length - visiveis.length
  const link = (destino: DestinoDoPainel, rotulo: string) => (
    <a href={`#${destino}`} onClick={(e) => { e.preventDefault(); aoAbrir?.(destino) }}>{rotulo}</a>
  )

  return (
    <>
      {itens.length === 0
        ? <p className="vazio" data-testid="vencimentos-vazio">Nada a pagar neste mês</p>
        : (
          <ul className="lista painel-vencimentos" aria-label="Lista de vencimentos do mês">
            {visiveis.map((v, i) => (
              <li key={`${v.tipo}-${v.cartaoId ?? ''}-${v.vencimento}-${v.descricao}-${i}`} data-testid="vencimento-item">
                <span className="painel-data">{diaEMes(v.vencimento)}</span>
                <span className="item-info">
                  <span className="item-titulo">{v.descricao}</span>
                  <span className="painel-selos">
                    <span className="badge">{v.tipo === 'Fatura' ? `Fatura · ${v.cartaoNome}` : 'Despesa'}</span>
                    <span className={`badge ${BADGE_DO_STATUS[v.status]}`}>{v.status}</span>
                  </span>
                </span>
                <strong className="item-valor">{moeda.format(v.valor)}</strong>
              </li>
            ))}
          </ul>
        )}
      {restantes > 0 && <p className="painel-secundario" data-testid="vencimentos-mais">+ {restantes} itens</p>}
      <p className="painel-rodape">
        <span data-testid="vencimentos-total">Total a pagar: {moeda.format(totalAPagar)}</span>
        <span className="painel-links">{link('despesas', 'Ver despesas')} {link('faturas', 'Ver faturas')}</span>
      </p>
    </>
  )
}

/** "R$ X a mais (+P%)", "R$ X a menos (-P%)" ou "igual ao mês anterior". Sem base, sem o percentual. */
function textoDaVariacao(v: Variacao) {
  if (v.diferenca === 0) return 'igual ao mês anterior'
  const texto = `${moeda.format(Math.abs(v.diferenca))} ${v.diferenca > 0 ? 'a mais' : 'a menos'}`
  return v.variacaoPercentual === null ? texto : `${texto} (${formatarVariacao(v.variacaoPercentual)})`
}

function Comparacao({ p }: { p: Planejamento }) {
  const c = p.comparacao
  // A cor só reforça a palavra "a mais"/"a menos": receita e saldo maiores são bons; consumo maior pede atenção.
  const linhas = [
    { id: 'receitas', rotulo: 'Receitas', v: c.receitas, maiorEBom: true },
    { id: 'consumo', rotulo: 'Consumo', v: c.consumo, maiorEBom: false },
    { id: 'saldo', rotulo: 'Saldo projetado', v: c.saldoProjetado, maiorEBom: true },
  ]
  const tom = (v: Variacao, maiorEBom: boolean) =>
    v.diferenca === 0 ? '' : (v.diferenca > 0) === maiorEBom ? 'tom-pos' : maiorEBom ? 'tom-neg' : 'tom-warn'

  return (
    <>
      <p className="painel-secundario">Em relação a {nomeDoMes(c.mesAnterior)}</p>
      <dl className="painel-comparacao">
        {linhas.map(({ id, rotulo, v, maiorEBom }) => (
          <div key={id} data-testid={`comparacao-${id}`}>
            <dt>{rotulo}</dt>
            <dd>
              <strong>{moeda.format(v.atual)}</strong>
              <span className={tom(v, maiorEBom)}>{textoDaVariacao(v)}</span>
            </dd>
          </div>
        ))}
      </dl>
      {c.receitas.anterior === 0 && c.consumo.anterior === 0 && (
        <p className="painel-secundario" data-testid="comparacao-sem-lancamentos">Sem lançamentos no mês anterior.</p>
      )}
    </>
  )
}

function Categorias({ p }: { p: Planejamento }) {
  const itens = p.categorias.itens
  if (itens.length === 0) return <p className="vazio" data-testid="categorias-vazio">Sem gastos neste mês</p>
  return (
    <>
      <ul className="painel-categorias" aria-label="Lista de gastos por categoria">
      {itens.map((c) => (
        <li key={c.categoriaId ?? 'outras'} data-testid="categoria-item">
          <span className="painel-categoria-texto">
            <span className="painel-categoria-nome">{c.nome}</span>
            <span className="painel-categoria-valor">{moeda.format(c.valor)} ({formatarPercentual(c.percentual)})</span>
          </span>
          <span className="painel-barra painel-barra-fina" aria-hidden="true">
            <span style={{ width: largura(c.percentual) }} />
          </span>
        </li>
      ))}
      </ul>
      {p.categorias.estornos > 0 && (
        <p className="painel-estornos">
          <span data-testid="categorias-estornos">Estornos aplicados: -{moeda.format(p.categorias.estornos)}</span>
          <span data-testid="categorias-total">Total: {moeda.format(p.categorias.totalBruto)}</span>
        </p>
      )}
    </>
  )
}

function FixoVariavel({ p }: { p: Planejamento }) {
  const { fixo, variavel } = p.fixoVariavel
  if (fixo.percentual === null || variavel.percentual === null)
    return <p className="vazio" data-testid="fixo-variavel-vazio">Sem gastos neste mês</p>
  return (
    <>
      <div className="painel-barra painel-barra-dupla" aria-hidden="true">
        <span className="segmento-fixo" style={{ width: largura(fixo.percentual) }} />
        <span className="segmento-variavel" style={{ width: largura(variavel.percentual) }} />
      </div>
      <ul className="painel-partes">
        <li data-testid="fixo">
          <span className="ponto segmento-fixo" aria-hidden="true" />
          Fixo (recorrências): {moeda.format(fixo.valor)} ({formatarPercentual(fixo.percentual)})
        </li>
        <li data-testid="variavel">
          <span className="ponto segmento-variavel" aria-hidden="true" />
          Variável (avulsos e parcelados): {moeda.format(variavel.valor)} ({formatarPercentual(variavel.percentual)})
        </li>
      </ul>
      {p.categorias.estornos > 0 && (
        <p className="nota" data-testid="fixo-variavel-nota">antes dos estornos</p>
      )}
    </>
  )
}
