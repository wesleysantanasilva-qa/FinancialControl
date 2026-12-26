import { useEffect, useRef, useState } from 'react'
import CamposRepeticao, { ErroDoCampo } from './Repeticao'
import { camposDaRepeticao, lerErro, REPETICAO_VAZIA, type ErroDaApi } from './regrasDeRepeticao'

type Status = 'Prevista' | 'Recebida'
type Categoria = { id: string; nome: string; tipo: 'Receita' | 'Despesa' }
type Receita = {
  id: string
  descricao: string
  categoriaId: string
  valor: number
  data: string
  status: Status
  /** Mês de referência informado (AAAA-MM) ou null. */
  mesReferencia: string | null
  /** Mês em que a receita conta: o de referência ou, sem ele, o da data. */
  mesEfetivo: string
  /** Receita fixa que gerou a receita (ocorrência); null numa receita avulsa. */
  recorrenciaId: string | null
  ajustadaManualmente: boolean
}

/** Fuso do navegador: a API usa para saber o "hoje" do usuário ao garantir as ocorrências das receitas fixas. */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

function hoje() {
  const d = new Date()
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}

function formatarData(iso: string) {
  const [ano, mes, dia] = iso.split('-')
  return `${dia}/${mes}/${ano}`
}

/** "2027-02" → "02/2027". */
function formatarMes(aaaaMm: string) {
  const [ano, mes] = aaaaMm.split('-')
  return `${mes}/${ano}`
}

async function mensagemDeErro(resposta: Response) {
  const problema = await resposta.json().catch(() => undefined)
  return problema?.detail ?? 'Não foi possível concluir a operação'
}

async function buscarReceitas(mes: string): Promise<Receita[]> {
  const resposta = await fetch(mes ? `/receitas?mes=${mes}` : '/receitas', { headers: { 'X-Fuso-Horario': FUSO } })
  return resposta.ok ? resposta.json() : []
}

/** Envia também o fuso: com "Repetir todo mês", a API usa o "hoje" do usuário (mês atual). */
function enviarJson(url: string, method: string, corpo: unknown) {
  return fetch(url, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-Fuso-Horario': FUSO },
    body: JSON.stringify(corpo),
  })
}

/** Aceita vírgula ou ponto como separador decimal. Vazio vira null; texto não numérico, NaN. */
function lerValor(texto: string): number | null {
  const limpo = texto.trim().replace(',', '.')
  return limpo === '' ? null : Number(limpo)
}

const FORM_VAZIO = {
  descricao: '',
  categoriaId: '',
  valor: '',
  data: hoje(),
  status: 'Prevista' as Status,
  mesReferencia: '',
}

/** Erros da API mostrados junto do campo (os demais vão para o aviso do topo). */
const CAMPOS_COM_ERRO = ['data', 'mesReferencia', 'repetirAte', 'regraDoDia']

export default function Receitas({ aoGerenciarRecorrencia }: { aoGerenciarRecorrencia?: (id: string) => void }) {
  const [categorias, setCategorias] = useState<Categoria[]>([])
  const [receitas, setReceitas] = useState<Receita[]>([])
  const [mes, setMes] = useState(hoje().slice(0, 7))
  const [form, setForm] = useState(FORM_VAZIO)
  const [repeticao, setRepeticao] = useState(REPETICAO_VAZIA)
  const [editando, setEditando] = useState<string | null>(null)
  const [erro, setErro] = useState('')
  const [erroCampo, setErroCampo] = useState<ErroDaApi | null>(null)
  const erroDe = (campo: string) => (erroCampo?.campo === campo ? erroCampo.mensagem : undefined)

  // Número da busca mais recente: uma resposta que chega depois de outra busca mais nova (ex.: a carga do mês
  // atual terminando depois da busca de outro mês) é descartada, para não sobrescrever a lista com outro filtro.
  const ultimaBusca = useRef(0)
  // Mês do filtro no momento da busca: recarregar depois de salvar ou excluir usa o mês escolhido AGORA, e não o
  // de quando a operação começou (o usuário pode ter trocado de mês enquanto ela respondia).
  const mesDoFiltro = useRef(mes)
  useEffect(() => {
    mesDoFiltro.current = mes
  }, [mes])

  async function carregar() {
    const busca = ++ultimaBusca.current
    const lista = await buscarReceitas(mesDoFiltro.current)
    if (busca === ultimaBusca.current) setReceitas(lista)
  }

  useEffect(() => {
    fetch('/categorias')
      .then((r) => (r.ok ? r.json() : []))
      .then((todas: Categoria[]) => setCategorias(todas.filter((c) => c.tipo === 'Receita')))
  }, [])

  useEffect(() => {
    const busca = ++ultimaBusca.current
    buscarReceitas(mes).then((lista) => {
      if (busca === ultimaBusca.current) setReceitas(lista)
    })
  }, [mes])

  function alterar<K extends keyof typeof FORM_VAZIO>(campo: K, valor: (typeof FORM_VAZIO)[K]) {
    setForm((f) => ({ ...f, [campo]: valor }))
  }

  function limpar() {
    setForm({ ...FORM_VAZIO, data: hoje() })
    setRepeticao(REPETICAO_VAZIA)
    setErroCampo(null)
    setEditando(null)
  }

  async function salvar() {
    setErro('')
    setErroCampo(null)
    const valor = lerValor(form.valor)
    if (Number.isNaN(valor)) return setErro('Informe um valor numérico.')

    const corpo = {
      descricao: form.descricao,
      categoriaId: form.categoriaId || null,
      valor,
      data: form.data || null,
      status: form.status,
      mesReferencia: form.mesReferencia || null,
    }
    // "Repetir todo mês" só existe ao criar; o mês de referência define a regra da recorrência.
    const resposta = editando
      ? await enviarJson(`/receitas/${editando}`, 'PUT', corpo)
      : await enviarJson('/receitas', 'POST', { ...corpo, ...camposDaRepeticao(repeticao, true) })
    if (!resposta.ok) {
      const falha = await lerErro(resposta)
      return falha.campo && CAMPOS_COM_ERRO.includes(falha.campo) ? setErroCampo(falha) : setErro(falha.mensagem)
    }
    limpar()
    await carregar()
  }

  async function excluir(id: string) {
    setErro('')
    const resposta = await fetch(`/receitas/${id}`, { method: 'DELETE' })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    if (editando === id) limpar()
    await carregar()
  }

  function comecarEdicao(r: Receita) {
    setErro('')
    setErroCampo(null)
    setRepeticao(REPETICAO_VAZIA)
    setEditando(r.id)
    setForm({
      descricao: r.descricao,
      categoriaId: r.categoriaId,
      valor: String(r.valor).replace('.', ','),
      data: r.data,
      status: r.status,
      mesReferencia: r.mesReferencia ?? '',
    })
  }

  const nomeCategoria = (id: string) => categorias.find((c) => c.id === id)?.nome ?? '—'

  return (
    <section aria-labelledby="titulo-receitas" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-receitas">Receitas</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}

      <div className="grade">
      <div className="card card-lista">
      <p className="filtros">
        <label>Mês <input type="month" value={mes} onChange={(e) => setMes(e.target.value)} /></label>{' '}
        <button type="button" onClick={() => setMes('')}>Ver todas</button>
      </p>

      {receitas.length === 0 ? (
        <p className="vazio">Nenhuma receita {mes ? 'neste mês' : 'cadastrada'}.</p>
      ) : (
        <div className="tabela">
        <ul aria-label="Lista de receitas" className="lista">
          {receitas.map((r) => (
            <li key={r.id}>
              <span className="item-info">
                <span className="item-titulo">{r.descricao}</span>
                {r.recorrenciaId && <>{' '}<span className="badge" data-testid="selo-recorrente">Recorrente</span></>}
                <span className="sep">{' · '}</span>{nomeCategoria(r.categoriaId)}
                {' · '}<span className="item-valor">{moeda.format(r.valor)}</span>
                {' · '}{formatarData(r.data)}
                {' · '}<span>Referência: {formatarMes(r.mesEfetivo)}</span>
              </span>
              <span className="sep">{' · '}</span><span className={`badge ${r.status === 'Recebida' ? 'badge-pos' : 'badge-warn'}`}>{r.status}</span>{' '}
              <span className="item-acoes">
                <button type="button" aria-label={`Editar ${r.descricao}`} onClick={() => comecarEdicao(r)}>Editar</button>{' '}
                <button type="button" aria-label={`Excluir ${r.descricao}`} onClick={() => excluir(r.id)}>Excluir</button>
                {r.recorrenciaId && aoGerenciarRecorrencia && (
                  <>{' '}<button type="button" aria-label={`Gerenciar recorrência de ${r.descricao}`}
                    onClick={() => aoGerenciarRecorrencia(r.recorrenciaId!)}>Gerenciar recorrência</button></>
                )}
              </span>
            </li>
          ))}
        </ul>
        </div>
      )}
      </div>

      <div className="card card-form">
      <form onSubmit={(e) => { e.preventDefault(); salvar() }} aria-label={editando ? 'Editar receita' : 'Nova receita'}>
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
          <label>Data <input type="date" value={form.data} onChange={(e) => alterar('data', e.target.value)}
            aria-invalid={erroDe('data') ? true : undefined} aria-describedby={erroDe('data') ? 'erro-receita-data' : undefined} /></label>
          <ErroDoCampo id="erro-receita-data" mensagem={erroDe('data')} />
        </p>
        <p>
          <label>Status{' '}
            <select value={form.status} onChange={(e) => alterar('status', e.target.value as Status)}>
              <option value="Prevista">Prevista</option>
              <option value="Recebida">Recebida</option>
            </select>
          </label>
        </p>
        <p>
          <label>Mês de referência{' '}
            <input type="month" value={form.mesReferencia} onChange={(e) => alterar('mesReferencia', e.target.value)}
              aria-invalid={erroDe('mesReferencia') ? true : undefined}
              aria-describedby={erroDe('mesReferencia') ? 'erro-receita-mes-referencia' : undefined} />
          </label>{' '}
          <small>Opcional. Em branco, vale o mês da data.</small>
          <ErroDoCampo id="erro-receita-mes-referencia" mensagem={erroDe('mesReferencia')} />
        </p>
        {!editando && (
          <CamposRepeticao id="repeticao-receita" valor={repeticao} aoMudar={setRepeticao} data={form.data} comRegra
            erroAte={erroDe('repetirAte')} erroRegra={erroDe('regraDoDia')} />
        )}
        {!editando && repeticao.repetir && (
          <p><small>
            Com o mês de referência em branco ou igual ao mês da data, cada receita conta no mesmo mês; no mês seguinte
            ao da data, conta no mês seguinte.
          </small></p>
        )}
        <button type="submit">{editando ? 'Salvar alterações' : 'Adicionar receita'}</button>
        {editando && <>{' '}<button type="button" onClick={() => { setErro(''); limpar() }}>Cancelar</button></>}
      </form>
      </div>
      </div>
    </section>
  )
}
