import { useEffect, useRef, useState } from 'react'

type Tipo = 'Despesa' | 'CompraCartao' | 'Receita'
type RegraDoDia = 'DiaFixo' | 'UltimoDiaUtil'
type MesDeReferencia = 'MesmoMes' | 'MesSeguinte'
type Categoria = { id: string; nome: string; tipo: 'Receita' | 'Despesa' }
type Cartao = { id: string; nome: string; ativo: boolean }
type Recorrencia = {
  id: string
  tipo: Tipo
  descricao: string
  categoriaId: string
  valor: number
  regraDoDia: RegraDoDia
  /** Dia fixo: 1 a 31; último dia útil: null. */
  diaDoMes: number | null
  /** Só na receita fixa; null nos outros tipos. */
  mesDeReferencia: MesDeReferencia | null
  inicio: string
  fim: string | null
  cartaoId: string | null
  proximaOcorrencia: string | null
  /** Só na compra recorrente: vencimento da fatura da próxima ocorrência. */
  proximaFaturaVencimento: string | null
}
type RecorrenciaSalva = Recorrencia & { mesesPulados: string[]; aviso: string | null }

const NOME_DO_TIPO: Record<Tipo, string> = { Despesa: 'Despesa', CompraCartao: 'Compra no cartão', Receita: 'Receita' }

const NOME_DA_REFERENCIA: Record<MesDeReferencia, string> = { MesmoMes: 'mesmo mês', MesSeguinte: 'mês seguinte' }

/** Categoria aceita pelo tipo: de receita na receita fixa, de despesa nos outros. */
const tipoDaCategoria = (tipo: Tipo): Categoria['tipo'] => (tipo === 'Receita' ? 'Receita' : 'Despesa')

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para saber o "hoje" do usuário (início, próximas ocorrências, futuras x passadas). */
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

function api(url: string, method = 'GET', corpo?: unknown) {
  const headers: Record<string, string> = { 'X-Fuso-Horario': FUSO }
  if (corpo !== undefined) headers['Content-Type'] = 'application/json'
  return fetch(url, { method, headers, body: corpo === undefined ? undefined : JSON.stringify(corpo) })
}

async function buscarRecorrencias(): Promise<Recorrencia[]> {
  const resposta = await api('/recorrencias')
  return resposta.ok ? resposta.json() : []
}

/** Aceita vírgula ou ponto como separador decimal. Vazio vira null; texto não numérico, NaN. */
function lerValor(texto: string): number | null {
  const limpo = texto.trim().replace(',', '.')
  return limpo === '' ? null : Number(limpo)
}

/** Número inteiro digitado. Vazio vira null; qualquer outra coisa, NaN. */
function lerInteiro(texto: string): number | null {
  const limpo = texto.trim()
  if (limpo === '') return null
  return /^-?\d+$/.test(limpo) ? Number(limpo) : NaN
}

const FORM_VAZIO = {
  tipo: 'Despesa' as Tipo, descricao: '', categoriaId: '', valor: '', regra: 'DiaFixo' as RegraDoDia, dia: '',
  mesDeReferencia: 'MesmoMes' as MesDeReferencia, cartaoId: '', inicio: hoje(), fim: '',
}

/** <paramref name="destaque"/>: recorrência aberta por "Gerenciar recorrência" (destacada e trazida para a vista). */
export default function Recorrencias({ destaque = null }: { destaque?: string | null }) {
  const [categorias, setCategorias] = useState<Categoria[]>([])
  const [cartoes, setCartoes] = useState<Cartao[]>([])
  const [recorrencias, setRecorrencias] = useState<Recorrencia[]>([])
  const [form, setForm] = useState(FORM_VAZIO)
  const [editando, setEditando] = useState<Recorrencia | null>(null)
  const [excluindo, setExcluindo] = useState<string | null>(null)
  const [erro, setErro] = useState('')
  const [aviso, setAviso] = useState('')

  async function carregar() {
    setRecorrencias(await buscarRecorrencias())
  }

  useEffect(() => {
    fetch('/categorias')
      .then((r) => (r.ok ? r.json() : []))
      .then(setCategorias)
    // Todos os cartões, para mostrar o nome; o seletor usa só os ativos.
    fetch('/cartoes')
      .then((r) => (r.ok ? r.json() : []))
      .then(setCartoes)
    buscarRecorrencias().then(setRecorrencias)
  }, [])

  // Vindo de "Gerenciar recorrência": leva o foco (e a rolagem) ao item destacado assim que a lista chega.
  const focouDestaque = useRef(false)
  useEffect(() => {
    if (!destaque || focouDestaque.current) return
    const item = document.querySelector<HTMLElement>(`[data-recorrencia="${destaque}"]`)
    if (!item) return
    focouDestaque.current = true
    item.scrollIntoView({ block: 'center' })
    item.focus()
  }, [destaque, recorrencias])

  function alterar<K extends keyof typeof FORM_VAZIO>(campo: K, valor: (typeof FORM_VAZIO)[K]) {
    setForm((f) => ({ ...f, [campo]: valor }))
  }

  /** Trocar o tipo limpa a categoria se ela não servir para o novo tipo (receita x despesa). */
  function alterarTipo(tipo: Tipo) {
    setForm((f) => {
      const atual = categorias.find((c) => c.id === f.categoriaId)
      const serve = atual?.tipo === tipoDaCategoria(tipo)
      return { ...f, tipo, categoriaId: serve ? f.categoriaId : '' }
    })
  }

  function limpar() {
    setForm({ ...FORM_VAZIO, inicio: hoje() })
    setEditando(null)
  }

  async function salvar() {
    setErro('')
    setAviso('')
    const valor = lerValor(form.valor)
    if (Number.isNaN(valor)) return setErro('Informe um valor numérico.')
    // No último dia útil o dia do mês não se aplica: não é enviado.
    const diaDoMes = form.regra === 'DiaFixo' ? lerInteiro(form.dia) : null
    if (Number.isNaN(diaDoMes)) return setErro('Informe o dia do mês com um número inteiro.')

    const corpo = {
      tipo: form.tipo,
      descricao: form.descricao,
      categoriaId: form.categoriaId || null,
      valor,
      regraDoDia: form.regra,
      diaDoMes,
      mesDeReferencia: form.tipo === 'Receita' ? form.mesDeReferencia : null,
      inicio: form.inicio || null,
      fim: form.fim || null,
      cartaoId: form.tipo === 'CompraCartao' ? form.cartaoId || null : null,
    }
    const resposta = editando
      ? await api(`/recorrencias/${editando.id}`, 'PUT', corpo)
      : await api('/recorrencias', 'POST', corpo)
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    const salva: RecorrenciaSalva = await resposta.json()
    if (salva.aviso) setAviso(salva.aviso)
    limpar()
    await carregar()
  }

  async function excluir(id: string) {
    setErro('')
    setAviso('')
    const resposta = await api(`/recorrencias/${id}`, 'DELETE')
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    // Fecha só a confirmação desta recorrência: se outra foi aberta enquanto o DELETE respondia, ela continua.
    setExcluindo((atual) => (atual === id ? null : atual))
    if (editando?.id === id) limpar()
    await carregar()
  }

  function comecarEdicao(r: Recorrencia) {
    setErro('')
    setAviso('')
    setExcluindo(null)
    setEditando(r)
    setForm({
      tipo: r.tipo,
      descricao: r.descricao,
      categoriaId: r.categoriaId,
      valor: String(r.valor).replace('.', ','),
      regra: r.regraDoDia,
      dia: r.diaDoMes === null ? '' : String(r.diaDoMes),
      mesDeReferencia: r.mesDeReferencia ?? 'MesmoMes',
      cartaoId: r.cartaoId ?? '',
      inicio: r.inicio,
      fim: r.fim ?? '',
    })
  }

  const nomeCategoria = (id: string) => categorias.find((c) => c.id === id)?.nome ?? '—'
  const nomeCartao = (id: string | null) => (id ? cartoes.find((c) => c.id === id)?.nome ?? '—' : '')
  const categoriasDoSeletor = categorias.filter((c) => c.tipo === tipoDaCategoria(form.tipo))

  // Cartão inativo não recebe novas compras (a API recusa); o da recorrência em edição continua visível.
  const cartoesDoSeletor = cartoes.filter((c) => c.ativo || c.id === editando?.cartaoId)

  return (
    <section aria-labelledby="titulo-recorrencias" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-recorrencias">Recorrências</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}
      {aviso && <p role="status">{aviso}</p>}

      <div className="grade">
        <div className="card card-lista">
          {recorrencias.length === 0 ? (
            <p className="vazio">Nenhuma recorrência cadastrada.</p>
          ) : (
            <div className="tabela">
              <ul aria-label="Lista de recorrências" className="lista">
                {recorrencias.map((r) => (
                  <li key={r.id} data-recorrencia={r.id} className={r.id === destaque ? 'destacado' : undefined}
                    tabIndex={r.id === destaque ? -1 : undefined} aria-current={r.id === destaque ? true : undefined}>
                    <span className="item-info">
                      <span className="item-titulo">{r.descricao}</span>
                      <span className="sep">{' · '}</span>
                      <span className="badge" data-testid="tipo-recorrencia">{NOME_DO_TIPO[r.tipo]}</span>
                      {' · '}{nomeCategoria(r.categoriaId)}
                      {' · '}<span className="item-valor">{moeda.format(r.valor)}</span>
                      {' · '}
                      <span data-testid="regra-do-dia">
                        {r.regraDoDia === 'UltimoDiaUtil' ? 'último dia útil' : `dia ${r.diaDoMes}`}
                      </span>
                      {r.mesDeReferencia && (
                        <>{' · '}<span data-testid="mes-de-referencia">referência: {NOME_DA_REFERENCIA[r.mesDeReferencia]}</span></>
                      )}
                      {r.cartaoId && <>{' · '}<span data-testid="cartao-recorrencia">{nomeCartao(r.cartaoId)}</span></>}
                      {r.tipo === 'CompraCartao' && r.proximaFaturaVencimento && (
                        <>{' · '}<span data-testid="proxima-fatura">próxima fatura vence em {formatarData(r.proximaFaturaVencimento)}</span></>
                      )}
                      {' · próxima '}
                      <strong data-testid="proxima-ocorrencia">
                        {r.proximaOcorrencia ? formatarData(r.proximaOcorrencia) : 'nenhuma'}
                      </strong>
                      {' · '}{r.fim ? <>termina em {formatarData(r.fim)}</> : 'sem fim'}
                    </span>{' '}
                    <span className="item-acoes">
                      {excluindo === r.id ? (
                        <span role="group" aria-label={`Exclusão de ${r.descricao}`}>
                          <small>
                            As ocorrências de hoje e do passado ficam no histórico como lançamentos normais;
                            as futuras são removidas.
                          </small>{' '}
                          <button type="button" className="botao-primario" onClick={() => excluir(r.id)}>Confirmar exclusão</button>{' '}
                          <button type="button" onClick={() => setExcluindo(null)}>Cancelar exclusão</button>
                        </span>
                      ) : (
                        <>
                          <button type="button" aria-label={`Editar ${r.descricao}`} onClick={() => comecarEdicao(r)}>Editar</button>{' '}
                          <button type="button" aria-label={`Excluir ${r.descricao}`} onClick={() => { setErro(''); setExcluindo(r.id) }}>Excluir</button>
                        </>
                      )}
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>

        <div className="card card-form">
      <form noValidate onSubmit={(e) => { e.preventDefault(); salvar() }} aria-label={editando ? 'Editar recorrência' : 'Nova recorrência'}>
        <p>
          <label>Tipo{' '}
            <select value={form.tipo} disabled={editando !== null} onChange={(e) => alterarTipo(e.target.value as Tipo)}>
              <option value="Despesa">Despesa</option>
              <option value="CompraCartao">Compra no cartão</option>
              <option value="Receita">Receita</option>
            </select>
          </label>
        </p>
        <p><label>Descrição <input value={form.descricao} onChange={(e) => alterar('descricao', e.target.value)} maxLength={200} /></label></p>
        <p>
          <label>Categoria{' '}
            <select value={form.categoriaId} onChange={(e) => alterar('categoriaId', e.target.value)}>
              <option value="">Selecione…</option>
              {categoriasDoSeletor.map((c) => <option key={c.id} value={c.id}>{c.nome}</option>)}
            </select>
          </label>
        </p>
        <p><label>Valor (R$) <input inputMode="decimal" value={form.valor} onChange={(e) => alterar('valor', e.target.value)} /></label></p>
        <p>
          <label>Quando cai{' '}
            <select value={form.regra} onChange={(e) => alterar('regra', e.target.value as RegraDoDia)}>
              <option value="DiaFixo">Dia fixo</option>
              <option value="UltimoDiaUtil">Último dia útil</option>
            </select>
          </label>{' '}
          {form.regra === 'UltimoDiaUtil' && <small>Último dia do mês que não cai em sábado nem domingo (feriados não são considerados).</small>}
        </p>
        {form.regra === 'DiaFixo' && (
          <p>
            <label>Dia do mês <input type="number" inputMode="numeric" min={1} max={31} step={1} value={form.dia} onChange={(e) => alterar('dia', e.target.value)} /></label>{' '}
            <small>Se o dia não existir no mês (ex.: 31 em fevereiro), vale o último dia do mês.</small>
          </p>
        )}
        {form.tipo === 'Receita' && (
          <p>
            <label>Mês de referência{' '}
              <select value={form.mesDeReferencia} onChange={(e) => alterar('mesDeReferencia', e.target.value as MesDeReferencia)}>
                <option value="MesmoMes">Mesmo mês</option>
                <option value="MesSeguinte">Mês seguinte</option>
              </select>
            </label>{' '}
            <small>Mês em que cada receita conta no saldo, a partir da data de recebimento.</small>
          </p>
        )}
        {form.tipo === 'CompraCartao' && (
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
        )}
        <p><label>Início <input type="date" value={form.inicio} disabled={editando !== null} onChange={(e) => alterar('inicio', e.target.value)} /></label></p>
        <p><label>Fim (opcional) <input type="date" value={form.fim} onChange={(e) => alterar('fim', e.target.value)} /></label></p>
        {editando && (
          <p><small>
            As alterações valem só para as ocorrências futuras. As de hoje e do passado, e as que você ajustou
            à mão, continuam como estão. Tipo e início não podem ser alterados.
          </small></p>
        )}
        <button type="submit">{editando ? 'Salvar alterações' : 'Adicionar recorrência'}</button>
        {editando && <>{' '}<button type="button" onClick={() => { setErro(''); limpar() }}>Cancelar</button></>}
      </form>
        </div>
      </div>
    </section>
  )
}
