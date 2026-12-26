import { useEffect, useState } from 'react'

type Cartao = { id: string; nome: string; diaFechamento: number; diaVencimento: number; ativo: boolean }

async function mensagemDeErro(resposta: Response) {
  const problema = await resposta.json().catch(() => undefined)
  return problema?.detail ?? 'Não foi possível concluir a operação'
}

function api(url: string, method = 'GET', corpo?: unknown) {
  const headers: Record<string, string> = {}
  if (corpo !== undefined) headers['Content-Type'] = 'application/json'
  return fetch(url, { method, headers, body: corpo === undefined ? undefined : JSON.stringify(corpo) })
}

async function buscarCartoes(): Promise<Cartao[]> {
  const resposta = await api('/cartoes')
  return resposta.ok ? resposta.json() : []
}

/** Vazio vira null (a API responde "informe o dia"); texto não inteiro, NaN. */
function lerDia(texto: string): number | null {
  const limpo = texto.trim()
  if (limpo === '') return null
  return /^\d+$/.test(limpo) ? Number(limpo) : NaN
}

const FORM_VAZIO = { nome: '', diaFechamento: '', diaVencimento: '' }

export default function Cartoes() {
  const [cartoes, setCartoes] = useState<Cartao[]>([])
  const [form, setForm] = useState(FORM_VAZIO)
  const [editando, setEditando] = useState<string | null>(null)
  const [erro, setErro] = useState('')

  async function carregar() {
    setCartoes(await buscarCartoes())
  }

  useEffect(() => {
    buscarCartoes().then(setCartoes)
  }, [])

  function alterar<K extends keyof typeof FORM_VAZIO>(campo: K, valor: string) {
    setForm((f) => ({ ...f, [campo]: valor }))
  }

  function limpar() {
    setForm(FORM_VAZIO)
    setEditando(null)
  }

  async function salvar() {
    setErro('')
    const diaFechamento = lerDia(form.diaFechamento)
    const diaVencimento = lerDia(form.diaVencimento)
    if (Number.isNaN(diaFechamento)) return setErro('Informe o dia de fechamento, de 1 a 31.')
    if (Number.isNaN(diaVencimento)) return setErro('Informe o dia de vencimento, de 1 a 31.')

    const corpo = { nome: form.nome, diaFechamento, diaVencimento }
    const resposta = editando
      ? await api(`/cartoes/${editando}`, 'PUT', corpo)
      : await api('/cartoes', 'POST', corpo)
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    limpar()
    await carregar()
  }

  async function executar(url: string, method: string) {
    setErro('')
    const resposta = await api(url, method)
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    await carregar()
  }

  async function excluir(id: string) {
    await executar(`/cartoes/${id}`, 'DELETE')
    if (editando === id) limpar()
  }

  function comecarEdicao(c: Cartao) {
    setErro('')
    setEditando(c.id)
    setForm({ nome: c.nome, diaFechamento: String(c.diaFechamento), diaVencimento: String(c.diaVencimento) })
  }

  return (
    <section aria-labelledby="titulo-cartoes" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-cartoes">Cartões</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}

      <div className="grade">
        <div className="card card-lista">
          {cartoes.length === 0 ? (
            <p className="vazio">Nenhum cartão cadastrado.</p>
          ) : (
            <div className="tabela">
              <ul aria-label="Lista de cartões" className="lista">
                {cartoes.map((c) => (
                  <li key={c.id}>
                    <span className="item-info">
                      <span className="item-titulo">{c.nome}</span>
                      <span className="sep">{' · '}</span>{'fecha dia '}{c.diaFechamento}
                      {' · vence dia '}{c.diaVencimento}
                    </span>
                    {!c.ativo && <><span className="sep">{' · '}</span><strong className="badge">Inativo</strong></>}{' '}
                    <span className="item-acoes">
                      <button type="button" aria-label={`Editar ${c.nome}`} onClick={() => comecarEdicao(c)}>Editar</button>{' '}
                      {c.ativo ? (
                        <button type="button" aria-label={`Inativar ${c.nome}`} onClick={() => executar(`/cartoes/${c.id}/inativar`, 'POST')}>Inativar</button>
                      ) : (
                        <button type="button" aria-label={`Reativar ${c.nome}`} onClick={() => executar(`/cartoes/${c.id}/reativar`, 'POST')}>Reativar</button>
                      )}{' '}
                      <button type="button" aria-label={`Excluir ${c.nome}`} onClick={() => excluir(c.id)}>Excluir</button>
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>

        <div className="card card-form">
      <form noValidate onSubmit={(e) => { e.preventDefault(); salvar() }} aria-label={editando ? 'Editar cartão' : 'Novo cartão'}>
        <p><label>Nome do cartão <input value={form.nome} onChange={(e) => alterar('nome', e.target.value)} maxLength={100} /></label></p>
        <p>
          <label>Dia de fechamento{' '}
            <input type="number" min={1} max={31} step={1} value={form.diaFechamento} onChange={(e) => alterar('diaFechamento', e.target.value)} />
          </label>
        </p>
        <p>
          <label>Dia de vencimento{' '}
            <input type="number" min={1} max={31} step={1} value={form.diaVencimento} onChange={(e) => alterar('diaVencimento', e.target.value)} />
          </label>
        </p>
        <p><small>Se o dia não existir no mês (ex.: 31 em fevereiro), vale o último dia do mês.</small></p>
        <button type="submit">{editando ? 'Salvar alterações' : 'Adicionar cartão'}</button>
        {editando && <>{' '}<button type="button" onClick={() => { setErro(''); limpar() }}>Cancelar</button></>}
      </form>
        </div>
      </div>
    </section>
  )
}
