import { useEffect, useState } from 'react'

type Tipo = 'Receita' | 'Despesa'
type Categoria = { id: string; nome: string; tipo: Tipo; padrao: boolean }

const TIPOS: { tipo: Tipo; titulo: string }[] = [
  { tipo: 'Receita', titulo: 'Receitas' },
  { tipo: 'Despesa', titulo: 'Despesas' },
]

async function mensagemDeErro(resposta: Response) {
  const problema = await resposta.json().catch(() => undefined)
  return problema?.detail ?? 'Não foi possível concluir a operação'
}

async function buscarCategorias(): Promise<Categoria[]> {
  const resposta = await fetch('/categorias')
  return resposta.ok ? resposta.json() : []
}

function enviarJson(url: string, method: string, corpo: unknown) {
  return fetch(url, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(corpo) })
}

export default function Categorias() {
  const [categorias, setCategorias] = useState<Categoria[]>([])
  const [nome, setNome] = useState('')
  const [tipo, setTipo] = useState<Tipo>('Despesa')
  const [editando, setEditando] = useState<string | null>(null)
  const [novoNome, setNovoNome] = useState('')
  const [erro, setErro] = useState('')

  async function carregar() {
    setCategorias(await buscarCategorias())
  }

  useEffect(() => {
    buscarCategorias().then(setCategorias)
  }, [])

  async function executar(acao: () => Promise<Response>, depois?: () => void) {
    setErro('')
    const resposta = await acao()
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    depois?.()
    await carregar()
  }

  function criar() {
    return executar(() => enviarJson('/categorias', 'POST', { nome, tipo }), () => setNome(''))
  }

  function renomear(id: string) {
    return executar(() => enviarJson(`/categorias/${id}`, 'PUT', { nome: novoNome }), () => setEditando(null))
  }

  function excluir(id: string) {
    return executar(() => fetch(`/categorias/${id}`, { method: 'DELETE' }))
  }

  function comecarRenomear(categoria: Categoria) {
    setErro('')
    setEditando(categoria.id)
    setNovoNome(categoria.nome)
  }

  return (
    <section aria-labelledby="titulo-categorias" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-categorias">Categorias</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}

      <div className="grade">
        <div className="card card-lista">
          {TIPOS.map(({ tipo: t, titulo }) => (
            <section key={t} aria-labelledby={`titulo-${t}`} className="grupo-lista">
              <h3 id={`titulo-${t}`}>{titulo}</h3>
              <div className="tabela">
                <ul aria-label={titulo} className="lista lista-compacta">
                  {categorias.filter((c) => c.tipo === t).map((c) => (
                    <li key={c.id}>
                      {editando === c.id ? (
                        <form onSubmit={(e) => { e.preventDefault(); renomear(c.id) }}>
                          <label>Novo nome de {c.nome}{' '}
                            <input value={novoNome} onChange={(e) => setNovoNome(e.target.value)} maxLength={100} autoFocus />
                          </label>{' '}
                          <button type="submit">Salvar</button>{' '}
                          <button type="button" onClick={() => setEditando(null)}>Cancelar</button>
                        </form>
                      ) : (
                        <>
                          <span className="item-info"><span className="item-titulo">{c.nome}</span></span>
                          {c.padrao ? (
                            <small className="badge"> (padrão)</small>
                          ) : (
                            <>
                              {' '}
                              <span className="item-acoes">
                                <button type="button" aria-label={`Renomear ${c.nome}`} onClick={() => comecarRenomear(c)}>Renomear</button>{' '}
                                <button type="button" aria-label={`Excluir ${c.nome}`} onClick={() => excluir(c.id)}>Excluir</button>
                              </span>
                            </>
                          )}
                        </>
                      )}
                    </li>
                  ))}
                </ul>
              </div>
            </section>
          ))}
        </div>

        <div className="card card-form">
          <form onSubmit={(e) => { e.preventDefault(); criar() }}>
            <label>Nova categoria <input value={nome} onChange={(e) => setNome(e.target.value)} maxLength={100} /></label>{' '}
            <label>Tipo{' '}
              <select value={tipo} onChange={(e) => setTipo(e.target.value as Tipo)}>
                <option value="Despesa">Despesa</option>
                <option value="Receita">Receita</option>
              </select>
            </label>{' '}
            <button type="submit">Adicionar</button>
          </form>
        </div>
      </div>
    </section>
  )
}
