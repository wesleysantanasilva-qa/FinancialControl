import { useEffect, useRef, useState } from 'react'
import { useCargaPorFiltro } from './useCargaPorFiltro'
import CamposRepeticao, { ErroDoCampo } from './Repeticao'
import DialogoEstorno from './DialogoEstorno'
import { camposDaRepeticao, lerErro, REPETICAO_VAZIA, type ErroDaApi } from './regrasDeRepeticao'

type Categoria = { id: string; nome: string; tipo: 'Receita' | 'Despesa' }
type Cartao = { id: string; nome: string; diaFechamento: number; diaVencimento: number; ativo: boolean }
type Parcela = { numero: number; valor: number; vencimento: string; mesFatura: string; travada: boolean; podeAjustar: boolean }
type Compra = {
  id: string
  descricao: string
  categoriaId: string
  valor: number
  dataCompra: string
  cartaoId: string
  /** Nulo numa compra estornada sem parcela cobrada (todas removidas). */
  vencimentoFatura: string | null
  mesFatura: string | null
  mesFaturaAjustado: string | null
  quantidadeParcelas: number
  parcelas: Parcela[]
  /** Recorrência que gerou a compra (ocorrência); nulo numa compra avulsa. */
  recorrenciaId: string | null
  estornada: boolean
  estornadaEm: string | null
  /** Crédito gerado pelo estorno (0 se nada tinha sido cobrado). */
  creditoGerado: number
  parcelasRemovidas: number
  /** Não estornada e já realizada: a API decide. */
  podeEstornar: boolean
}

/** Ajuste de parcela em andamento: qual compra, qual parcela e o valor digitado. */
type Ajuste = { compraId: string; numero: number; valor: string }

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para saber o "hoje" do usuário (data da compra no futuro é recusada). */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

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

function api(url: string, method = 'GET', corpo?: unknown, signal?: AbortSignal) {
  const headers: Record<string, string> = { 'X-Fuso-Horario': FUSO }
  if (corpo !== undefined) headers['Content-Type'] = 'application/json'
  return fetch(url, { method, headers, body: corpo === undefined ? undefined : JSON.stringify(corpo), signal })
}

type FiltroDeCompras = { mes: string; cartaoId: string }

async function buscarCompras({ mes, cartaoId }: FiltroDeCompras, sinal: AbortSignal): Promise<Compra[]> {
  const filtros = new URLSearchParams()
  if (mes) filtros.set('mes', mes)
  if (cartaoId) filtros.set('cartaoId', cartaoId)
  const consulta = filtros.toString()
  const resposta = await api(consulta ? `/compras?${consulta}` : '/compras', 'GET', undefined, sinal)
  if (!resposta.ok) throw new Error('falha ao listar compras')
  return resposta.json()
}

const NENHUMA_COMPRA: Compra[] = []

/** Aceita vírgula ou ponto como separador decimal. Vazio vira null; texto não numérico, NaN. */
function lerValor(texto: string): number | null {
  const limpo = texto.trim().replace(',', '.')
  return limpo === '' ? null : Number(limpo)
}

/** Número inteiro digitado. Vazio vira null (a API usa 1); qualquer outra coisa, NaN. */
function lerInteiro(texto: string): number | null {
  const limpo = texto.trim()
  if (limpo === '') return null
  return /^-?\d+$/.test(limpo) ? Number(limpo) : NaN
}

const FORM_VAZIO = { descricao: '', categoriaId: '', valor: '', dataCompra: hoje(), cartaoId: '', mesFatura: '', parcelas: '1' }

/** Erros da API mostrados junto do campo (os demais vão para o aviso do topo). */
const CAMPOS_COM_ERRO = ['dataCompra', 'quantidadeParcelas', 'repetirAte']

export default function Compras({ aoGerenciarRecorrencia }: { aoGerenciarRecorrencia?: (id: string) => void }) {
  const [categorias, setCategorias] = useState<Categoria[]>([])
  const [cartoes, setCartoes] = useState<Cartao[]>([])
  const [mes, setMes] = useState('')
  const [filtroCartao, setFiltroCartao] = useState('')
  // Só a resposta da busca mais recente vale (ex.: a carga sem filtro terminando depois da filtrada pelo mês);
  // carregar() usa o mês e o cartão escolhidos no momento da carga, não os de quando a operação começou.
  const { dados: compras, carregando, erro: erroDaCarga, recarregar: carregar } = useCargaPorFiltro(
    { mes, cartaoId: filtroCartao }, buscarCompras, NENHUMA_COMPRA, 'Não foi possível carregar as compras')
  const [form, setForm] = useState(FORM_VAZIO)
  const [repeticao, setRepeticao] = useState(REPETICAO_VAZIA)
  const [editando, setEditando] = useState<Compra | null>(null)
  const [abertas, setAbertas] = useState<Set<string>>(new Set())
  const [ajuste, setAjuste] = useState<Ajuste | null>(null)
  const [erro, setErro] = useState('')
  const [erroCampo, setErroCampo] = useState<ErroDaApi | null>(null)
  const [estornando, setEstornando] = useState<Compra | null>(null)
  const [avisoEstorno, setAvisoEstorno] = useState('')
  const lista = useRef<HTMLDivElement>(null)
  const erroDe = (campo: string) => (erroCampo?.campo === campo ? erroCampo.mensagem : undefined)

  // Só compra à vista repete todo mês: com mais de 1 parcela a caixa fica desabilitada; marcá-la trava em 1.
  const parcelasDigitadas = lerInteiro(form.parcelas)
  const formParcelado = parcelasDigitadas !== null && !Number.isNaN(parcelasDigitadas) && parcelasDigitadas > 1

  useEffect(() => {
    fetch('/categorias')
      .then((r) => (r.ok ? r.json() : []))
      .then((todas: Categoria[]) => setCategorias(todas.filter((c) => c.tipo === 'Despesa')))
    // Todos os cartões, para mostrar o nome nas compras antigas; o seletor da compra usa só os ativos.
    fetch('/cartoes')
      .then((r) => (r.ok ? r.json() : []))
      .then(setCartoes)
  }, [])

  function alterar<K extends keyof typeof FORM_VAZIO>(campo: K, valor: string) {
    setForm((f) => ({ ...f, [campo]: valor }))
  }

  function limpar() {
    setForm({ ...FORM_VAZIO, dataCompra: hoje() })
    setRepeticao(REPETICAO_VAZIA)
    setErroCampo(null)
    setEditando(null)
  }

  function alterarRepeticao(nova: typeof repeticao) {
    if (nova.repetir && !repeticao.repetir) alterar('parcelas', '1')
    setRepeticao(nova)
  }

  async function salvar() {
    setErro('')
    setErroCampo(null)
    const valor = lerValor(form.valor)
    if (Number.isNaN(valor)) return setErro('Informe um valor numérico.')
    const quantidadeParcelas = lerInteiro(form.parcelas)
    if (Number.isNaN(quantidadeParcelas)) return setErro('Informe o número de parcelas com um número inteiro.')

    const corpo = {
      descricao: form.descricao,
      categoriaId: form.categoriaId || null,
      valor,
      dataCompra: form.dataCompra || null,
      cartaoId: form.cartaoId || null,
      mesFatura: form.mesFatura || null,
      quantidadeParcelas,
    }
    // "Repetir todo mês" só existe ao criar; na compra, só no dia fixo (a regra do dia não é enviada).
    const resposta = editando
      ? await api(`/compras/${editando.id}`, 'PUT', corpo)
      : await api('/compras', 'POST', { ...corpo, ...camposDaRepeticao(repeticao, false) })
    if (!resposta.ok) {
      const falha = await lerErro(resposta)
      return falha.campo && CAMPOS_COM_ERRO.includes(falha.campo) ? setErroCampo(falha) : setErro(falha.mensagem)
    }
    limpar()
    await carregar()
  }

  async function excluir(id: string) {
    setErro('')
    const resposta = await api(`/compras/${id}`, 'DELETE')
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    if (editando?.id === id) limpar()
    await carregar()
  }

  function comecarEdicao(c: Compra) {
    setErro('')
    setErroCampo(null)
    setRepeticao(REPETICAO_VAZIA)
    setEditando(c)
    setForm({
      descricao: c.descricao,
      categoriaId: c.categoriaId,
      valor: String(c.valor).replace('.', ','),
      dataCompra: c.dataCompra,
      cartaoId: c.cartaoId,
      mesFatura: c.mesFaturaAjustado ?? '',
      parcelas: String(c.quantidadeParcelas),
    })
  }

  function alternarParcelas(id: string) {
    setAbertas((atual) => {
      const novas = new Set(atual)
      if (novas.has(id)) novas.delete(id)
      else novas.add(id)
      return novas
    })
    if (ajuste?.compraId === id) setAjuste(null)
  }

  async function confirmarAjuste() {
    if (!ajuste) return
    setErro('')
    const valor = lerValor(ajuste.valor)
    if (Number.isNaN(valor)) return setErro('Informe um valor numérico.')
    const resposta = await api(`/compras/${ajuste.compraId}/parcelas/${ajuste.numero}`, 'PUT', { valor })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setAjuste(null)
    await carregar()
  }

  function abrirEstorno(c: Compra) {
    setErro('')
    setAvisoEstorno('')
    setEstornando(c)
  }

  /** Fechou sem estornar: o foco volta ao botão "Estornar" da compra. */
  function fecharEstorno() {
    const id = estornando?.id
    setEstornando(null)
    if (id) requestAnimationFrame(() => document.querySelector<HTMLButtonElement>(`[data-estornar="${id}"]`)?.focus())
  }

  async function concluirEstorno() {
    const c = estornando
    setEstornando(null)
    if (c && editando?.id === c.id) limpar()
    if (c) setAvisoEstorno(`Compra "${c.descricao}" estornada.`)
    // O botão "Estornar" some: o foco vai para a lista, que recarrega pelo filtro atual.
    requestAnimationFrame(() => lista.current?.focus())
    await carregar()
  }

  const nomeCategoria = (id: string) => categorias.find((c) => c.id === id)?.nome ?? '—'
  const nomeCartao = (id: string) => cartoes.find((c) => c.id === id)?.nome ?? '—'

  // Cartão inativo não recebe novas compras; na edição, o cartão que a compra já tem continua na lista.
  const cartoesDoSeletor = cartoes.filter((c) => c.ativo || c.id === editando?.cartaoId)

  return (
    <section aria-labelledby="titulo-compras" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-compras">Compras no cartão</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}
      {erroDaCarga && <p role="alert">{erroDaCarga}</p>}
      <p role="status" className={avisoEstorno ? undefined : 'sr-only'}>{avisoEstorno}</p>

      <div className="grade">
        <div className="card card-lista" aria-busy={carregando} ref={lista} tabIndex={-1} aria-label="Compras">
          <p className="filtros">
            <label>Mês da fatura <input type="month" value={mes} onChange={(e) => setMes(e.target.value)} /></label>{' '}
            <label>Filtrar por cartão{' '}
              <select value={filtroCartao} onChange={(e) => setFiltroCartao(e.target.value)}>
                <option value="">Todos</option>
                {cartoes.map((c) => <option key={c.id} value={c.id}>{c.nome}</option>)}
              </select>
            </label>{' '}
            <button type="button" onClick={() => { setMes(''); setFiltroCartao('') }}>Ver todas</button>
          </p>

          {erroDaCarga ? null : compras.length === 0 ? (
            <p className="vazio">Nenhuma compra {mes || filtroCartao ? 'com estes filtros' : 'cadastrada'}.</p>
          ) : (
            <div className="tabela">
              <ul aria-label="Lista de compras" className="lista">
                {compras.map((c) => {
                  const parcelada = c.quantidadeParcelas > 1 && c.parcelas.length > 0
                  const aberta = parcelada && abertas.has(c.id)
                  return (
                  <li key={c.id}>
                    <span className="item-info">
                      <span className="item-titulo">{c.descricao}</span>
                      {c.recorrenciaId && <>{' '}<span className="badge" data-testid="selo-recorrente">Recorrente</span></>}
                      {c.estornada && <>{' '}<span className="badge badge-neg" data-testid="selo-estornada">Estornada</span></>}
                      <span className="sep">{' · '}</span>{nomeCategoria(c.categoriaId)}
                      {' · '}<span className="item-valor">{moeda.format(c.valor)}</span>
                      {parcelada && (
                        <>
                          {' · '}<span className="badge" data-testid="quantidade-parcelas">{c.quantidadeParcelas}x</span>
                          {' de '}<span className="item-valor" data-testid="valor-parcela-principal">{moeda.format(c.parcelas[0].valor)}</span>
                        </>
                      )}
                      {' · '}{nomeCartao(c.cartaoId)}
                      {' · comprada em '}{formatarData(c.dataCompra)}
                      {c.vencimentoFatura && <>{' · fatura vence '}<strong>{formatarData(c.vencimentoFatura)}</strong></>}
                      {c.mesFaturaAjustado && ' (ajuste manual)'}
                      {c.estornada && c.estornadaEm && (
                        <span data-testid="detalhe-estorno">
                          {' · estornada em '}{formatarData(c.estornadaEm)}
                          {c.creditoGerado > 0 ? <>{' · crédito gerado '}<span className="item-valor">{moeda.format(c.creditoGerado)}</span></> : ' · sem crédito'}
                        </span>
                      )}
                    </span>{' '}
                    <span className="item-acoes">
                      {parcelada && (
                        <>
                          <button type="button" aria-expanded={aberta} aria-controls={`parcelas-${c.id}`}
                            aria-label={`${aberta ? 'Ocultar' : 'Ver'} parcelas de ${c.descricao}`} onClick={() => alternarParcelas(c.id)}>
                            {aberta ? 'Ocultar parcelas' : 'Ver parcelas'}
                          </button>{' '}
                        </>
                      )}
                      {!c.estornada && (
                        <>
                          <button type="button" aria-label={`Editar ${c.descricao}`} onClick={() => comecarEdicao(c)}>Editar</button>{' '}
                          <button type="button" aria-label={`Excluir ${c.descricao}`} onClick={() => excluir(c.id)}>Excluir</button>
                        </>
                      )}
                      {c.podeEstornar && (
                        <>{' '}<button type="button" data-estornar={c.id} aria-haspopup="dialog"
                          aria-label={`Estornar ${c.descricao}`} onClick={() => abrirEstorno(c)}>Estornar</button></>
                      )}
                      {!c.estornada && c.recorrenciaId && aoGerenciarRecorrencia && (
                        <>{' '}<button type="button" aria-label={`Gerenciar recorrência de ${c.descricao}`}
                          onClick={() => aoGerenciarRecorrencia(c.recorrenciaId!)}>Gerenciar recorrência</button></>
                      )}
                    </span>
                    {aberta && (
                      <ul id={`parcelas-${c.id}`} aria-label={`Parcelas de ${c.descricao}`} className="parcelas">
                        {c.parcelas.map((p) => {
                          const ajustando = ajuste?.compraId === c.id && ajuste.numero === p.numero
                          return (
                            <li key={p.numero}>
                              <span className="item-info">
                                <span className="parcela-numero">Parcela {p.numero}/{c.quantidadeParcelas}</span>
                                {' · vence '}{formatarData(p.vencimento)}
                                {' · '}<span className="item-valor">{moeda.format(p.valor)}</span>
                                {p.travada && <>{' · '}<span className="badge badge-pos">Fatura paga</span></>}
                              </span>{' '}
                              <span className="item-acoes">
                                {ajustando ? (
                                  <span role="group" aria-label={`Ajuste da parcela ${p.numero} de ${c.descricao}`}>
                                    <label>Novo valor da parcela {p.numero} (R$){' '}
                                      <input inputMode="decimal" value={ajuste.valor} autoFocus
                                        onChange={(e) => setAjuste({ ...ajuste, valor: e.target.value })}
                                        onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); confirmarAjuste() } }} />
                                    </label>{' '}
                                    <button type="button" className="botao-primario" onClick={confirmarAjuste}>Confirmar ajuste</button>{' '}
                                    <button type="button" onClick={() => setAjuste(null)}>Cancelar ajuste</button>
                                  </span>
                                ) : (
                                  <>
                                    {/* Quem decide se a parcela aceita ajuste é a API (podeAjustar). */}
                                    <button type="button" disabled={!p.podeAjustar}
                                      aria-label={`Ajustar valor da parcela ${p.numero} de ${c.descricao}`}
                                      aria-describedby={p.podeAjustar ? undefined : `sem-ajuste-${c.id}-${p.numero}`}
                                      onClick={() => { setErro(''); setAjuste({ compraId: c.id, numero: p.numero, valor: String(p.valor).replace('.', ',') }) }}>
                                      Ajustar valor
                                    </button>
                                    {!p.podeAjustar && (
                                      <small id={`sem-ajuste-${c.id}-${p.numero}`}>
                                        {c.estornada
                                          ? 'Compra estornada: não pode ser ajustada.'
                                          : p.travada
                                          ? 'Fatura paga: não pode ser ajustada.'
                                          : 'Esta parcela recebe a diferença dos ajustes das anteriores.'}
                                      </small>
                                    )}
                                  </>
                                )}
                              </span>
                            </li>
                          )
                        })}
                      </ul>
                    )}
                  </li>
                  )
                })}
              </ul>
            </div>
          )}
        </div>

        <div className="card card-form">
      <form noValidate onSubmit={(e) => { e.preventDefault(); salvar() }} aria-label={editando ? 'Editar compra' : 'Nova compra'}>
        <p><label>Descrição <input value={form.descricao} onChange={(e) => alterar('descricao', e.target.value)} maxLength={200} /></label></p>
        <p>
          <label>Categoria{' '}
            <select value={form.categoriaId} onChange={(e) => alterar('categoriaId', e.target.value)}>
              <option value="">Selecione…</option>
              {categorias.map((c) => <option key={c.id} value={c.id}>{c.nome}</option>)}
            </select>
          </label>
        </p>
        <p><label>Valor (R$) <input inputMode="decimal" value={form.valor} onChange={(e) => alterar('valor', e.target.value)} /></label></p>
        <p>
          <label>Parcelas <input type="number" inputMode="numeric" min={1} max={48} step={1} value={form.parcelas} onChange={(e) => alterar('parcelas', e.target.value)}
            disabled={!editando && repeticao.repetir}
            aria-invalid={erroDe('quantidadeParcelas') ? true : undefined}
            aria-describedby={[!editando && repeticao.repetir ? 'dica-compra-parcelas-travadas' : '',
              erroDe('quantidadeParcelas') ? 'erro-compra-parcelas' : ''].join(' ').trim() || undefined} /></label>{' '}
          <small>1 = à vista; até 48.</small>
          {!editando && repeticao.repetir && (
            <small id="dica-compra-parcelas-travadas">Compra que repete todo mês é sempre à vista.</small>
          )}
          <ErroDoCampo id="erro-compra-parcelas" mensagem={erroDe('quantidadeParcelas')} />
        </p>
        <p>
          <label>Data da compra <input type="date" value={form.dataCompra} max={hoje()} onChange={(e) => alterar('dataCompra', e.target.value)}
            aria-invalid={erroDe('dataCompra') ? true : undefined}
            aria-describedby={erroDe('dataCompra') ? 'erro-compra-data' : undefined} /></label>
          {!editando && repeticao.repetir && <small>Para repetir todo mês, a data deve ser no mês atual.</small>}
          <ErroDoCampo id="erro-compra-data" mensagem={erroDe('dataCompra')} />
        </p>
        <p>
          <label>Cartão{' '}
            <select value={form.cartaoId} onChange={(e) => alterar('cartaoId', e.target.value)}>
              <option value="">Selecione…</option>
              {cartoesDoSeletor.map((c) => (
                <option key={c.id} value={c.id}>{c.nome}{c.ativo ? '' : ' (inativo)'}</option>
              ))}
            </select>
          </label>
        </p>
        <p>
          <label>Mês da fatura (opcional) <input type="month" value={form.mesFatura} onChange={(e) => alterar('mesFatura', e.target.value)} /></label>{' '}
          <small>Deixe vazio para calcular pelo fechamento do cartão.</small>
        </p>
        {!editando && (
          <CamposRepeticao id="repeticao-compra" valor={repeticao} aoMudar={alterarRepeticao} data={form.dataCompra}
            comRegra={false} desabilitadoPor={formParcelado && !repeticao.repetir ? 'Não disponível em compra parcelada' : undefined}
            erroAte={erroDe('repetirAte')} />
        )}
        <button type="submit">{editando ? 'Salvar alterações' : 'Adicionar compra'}</button>
        {editando && <>{' '}<button type="button" onClick={() => { setErro(''); limpar() }}>Cancelar</button></>}
      </form>
        </div>
      </div>
      {estornando && (
        <DialogoEstorno compraId={estornando.id} descricao={estornando.descricao} aoFechar={fecharEstorno}
          aoEstornar={concluirEstorno} />
      )}
    </section>
  )
}
