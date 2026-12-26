import { useEffect, useState } from 'react'
import { useCargaPorFiltro } from './useCargaPorFiltro'
import CamposRepeticao, { ErroDoCampo } from './Repeticao'
import { camposDaRepeticao, lerErro, REPETICAO_VAZIA, type ErroDaApi } from './regrasDeRepeticao'

type Status = 'Pendente' | 'Atrasada' | 'Paga'
type Categoria = { id: string; nome: string; tipo: 'Receita' | 'Despesa' }
type Despesa = {
  id: string
  descricao: string
  categoriaId: string
  valor: number
  vencimento: string
  status: Status
  dataPagamento: string | null
  /** Recorrência que gerou a despesa (ocorrência); nulo numa despesa avulsa. */
  recorrenciaId: string | null
}

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para saber o "hoje" do usuário (atrasada x pendente, pagamento padrão). */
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

async function buscarDespesas(mes: string, sinal: AbortSignal): Promise<Despesa[]> {
  const resposta = await api(mes ? `/despesas?mes=${mes}` : '/despesas', 'GET', undefined, sinal)
  if (!resposta.ok) throw new Error('falha ao listar despesas')
  return resposta.json()
}

const NENHUMA_DESPESA: Despesa[] = []

/** Aceita vírgula ou ponto como separador decimal. Vazio vira null; texto não numérico, NaN. */
function lerValor(texto: string): number | null {
  const limpo = texto.trim().replace(',', '.')
  return limpo === '' ? null : Number(limpo)
}

const FORM_VAZIO = { descricao: '', categoriaId: '', valor: '', vencimento: hoje() }

/** Erros da API mostrados junto do campo (os demais vão para o aviso do topo). */
const CAMPOS_COM_ERRO = ['vencimento', 'repetirAte', 'regraDoDia']

export default function Despesas({ aoGerenciarRecorrencia }: { aoGerenciarRecorrencia?: (id: string) => void }) {
  const [categorias, setCategorias] = useState<Categoria[]>([])
  const [mes, setMes] = useState(hoje().slice(0, 7))
  // Só a resposta da busca mais recente vale; carregar() usa o mês escolhido no momento da carga.
  const { dados: despesas, carregando, erro: erroDaCarga, recarregar: carregar } =
    useCargaPorFiltro(mes, buscarDespesas, NENHUMA_DESPESA, 'Não foi possível carregar as despesas')
  const [form, setForm] = useState(FORM_VAZIO)
  const [repeticao, setRepeticao] = useState(REPETICAO_VAZIA)
  const [editando, setEditando] = useState<string | null>(null)
  const [pagando, setPagando] = useState<{ id: string; data: string } | null>(null)
  const [erro, setErro] = useState('')
  const [erroCampo, setErroCampo] = useState<ErroDaApi | null>(null)
  const erroDe = (campo: string) => (erroCampo?.campo === campo ? erroCampo.mensagem : undefined)

  useEffect(() => {
    fetch('/categorias')
      .then((r) => (r.ok ? r.json() : []))
      .then((todas: Categoria[]) => setCategorias(todas.filter((c) => c.tipo === 'Despesa')))
  }, [])

  function alterar<K extends keyof typeof FORM_VAZIO>(campo: K, valor: (typeof FORM_VAZIO)[K]) {
    setForm((f) => ({ ...f, [campo]: valor }))
  }

  function limpar() {
    setForm({ ...FORM_VAZIO, vencimento: hoje() })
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
      vencimento: form.vencimento || null,
    }
    // "Repetir todo mês" só existe ao criar.
    const resposta = editando
      ? await api(`/despesas/${editando}`, 'PUT', corpo)
      : await api('/despesas', 'POST', { ...corpo, ...camposDaRepeticao(repeticao, true) })
    if (!resposta.ok) {
      const falha = await lerErro(resposta)
      return falha.campo && CAMPOS_COM_ERRO.includes(falha.campo) ? setErroCampo(falha) : setErro(falha.mensagem)
    }
    limpar()
    await carregar()
  }

  async function excluir(id: string) {
    setErro('')
    const resposta = await api(`/despesas/${id}`, 'DELETE')
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    if (editando === id) limpar()
    if (pagando?.id === id) setPagando(null)
    await carregar()
  }

  async function confirmarPagamento() {
    if (!pagando) return
    setErro('')
    const resposta = await api(`/despesas/${pagando.id}/pagamento`, 'POST', { dataPagamento: pagando.data || null })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setPagando(null)
    await carregar()
  }

  async function desfazerPagamento(id: string) {
    setErro('')
    const resposta = await api(`/despesas/${id}/pagamento`, 'DELETE')
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    await carregar()
  }

  function comecarEdicao(d: Despesa) {
    setErro('')
    setErroCampo(null)
    setRepeticao(REPETICAO_VAZIA)
    setEditando(d.id)
    setForm({
      descricao: d.descricao,
      categoriaId: d.categoriaId,
      valor: String(d.valor).replace('.', ','),
      vencimento: d.vencimento,
    })
  }

  const nomeCategoria = (id: string) => categorias.find((c) => c.id === id)?.nome ?? '—'

  return (
    <section aria-labelledby="titulo-despesas" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-despesas">Despesas</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}
      {erroDaCarga && <p role="alert">{erroDaCarga}</p>}

      <div className="grade">
        <div className="card card-lista" aria-busy={carregando}>
          <p className="filtros">
            <label>Mês <input type="month" value={mes} onChange={(e) => setMes(e.target.value)} /></label>{' '}
            <button type="button" onClick={() => setMes('')}>Ver todas</button>
          </p>

          {erroDaCarga ? null : despesas.length === 0 ? (
            <p className="vazio">Nenhuma despesa {mes ? 'neste mês' : 'cadastrada'}.</p>
          ) : (
            <div className="tabela">
              <ul aria-label="Lista de despesas" className="lista">
                {despesas.map((d) => (
                  <li key={d.id}>
                    <span className="item-info">
                      <span className="item-titulo">{d.descricao}</span>
                      {d.recorrenciaId && <>{' '}<span className="badge" data-testid="selo-recorrente">Recorrente</span></>}
                      <span className="sep">{' · '}</span>{nomeCategoria(d.categoriaId)}
                      {' · '}<span className="item-valor">{moeda.format(d.valor)}</span>
                      {' · vence '}{formatarData(d.vencimento)}
                    </span>
                    <span className="sep">{' · '}</span>
                    <span className="item-situacao">
                      <strong className={`badge ${CLASSE_DA_SITUACAO[d.status]}`}>{d.status}</strong>
                      {d.dataPagamento && <>{' em '}{formatarData(d.dataPagamento)}</>}
                    </span>{' '}
                    <span className="item-acoes">
                      <button type="button" aria-label={`Editar ${d.descricao}`} onClick={() => comecarEdicao(d)}>Editar</button>{' '}
                      <button type="button" aria-label={`Excluir ${d.descricao}`} onClick={() => excluir(d.id)}>Excluir</button>{' '}
                      {d.recorrenciaId && aoGerenciarRecorrencia && (
                        <>
                          <button type="button" aria-label={`Gerenciar recorrência de ${d.descricao}`}
                            onClick={() => aoGerenciarRecorrencia(d.recorrenciaId!)}>Gerenciar recorrência</button>{' '}
                        </>
                      )}
                      {d.status === 'Paga' ? (
                        <button type="button" aria-label={`Desfazer pagamento de ${d.descricao}`} onClick={() => desfazerPagamento(d.id)}>
                          Desfazer pagamento
                        </button>
                      ) : pagando?.id === d.id ? (
                        <span role="group" aria-label={`Pagamento de ${d.descricao}`}>
                          <label>Data do pagamento <input type="date" value={pagando.data} max={hoje()} onChange={(e) => setPagando({ id: d.id, data: e.target.value })} /></label>{' '}
                          <button type="button" className="botao-primario" onClick={confirmarPagamento}>Confirmar pagamento</button>{' '}
                          <button type="button" onClick={() => setPagando(null)}>Cancelar pagamento</button>
                        </span>
                      ) : (
                        <button type="button" aria-label={`Marcar ${d.descricao} como paga`} onClick={() => { setErro(''); setPagando({ id: d.id, data: hoje() }) }}>
                          Marcar como paga
                        </button>
                      )}
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>

        <div className="card card-form">
      <form onSubmit={(e) => { e.preventDefault(); salvar() }} aria-label={editando ? 'Editar despesa' : 'Nova despesa'}>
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
          <label>Vencimento <input type="date" value={form.vencimento} onChange={(e) => alterar('vencimento', e.target.value)}
            aria-invalid={erroDe('vencimento') ? true : undefined}
            aria-describedby={erroDe('vencimento') ? 'erro-despesa-vencimento' : undefined} /></label>
          <ErroDoCampo id="erro-despesa-vencimento" mensagem={erroDe('vencimento')} />
        </p>
        {!editando && (
          <CamposRepeticao id="repeticao-despesa" valor={repeticao} aoMudar={setRepeticao} data={form.vencimento} comRegra
            erroAte={erroDe('repetirAte')} erroRegra={erroDe('regraDoDia')} />
        )}
        <button type="submit">{editando ? 'Salvar alterações' : 'Adicionar despesa'}</button>
        {editando && <>{' '}<button type="button" onClick={() => { setErro(''); limpar() }}>Cancelar</button></>}
      </form>
        </div>
      </div>
    </section>
  )
}

const CLASSE_DA_SITUACAO: Record<Status, string> = { Paga: 'badge-pos', Pendente: 'badge-warn', Atrasada: 'badge-neg' }
