import { useEffect, useState } from 'react'
import Categorias from './Categorias'
import Receitas from './Receitas'
import Despesas from './Despesas'
import Cartoes from './Cartoes'
import Compras from './Compras'
import Faturas from './Faturas'
import Recorrencias from './Recorrencias'
import Saldo from './Saldo'
import Usuarios from './Usuarios'
import Icone from './Icones'
import { lerTema, NOME_DO_TEMA, PROXIMO_TEMA, salvarTema, type Tema } from './tema'

type Tela = 'inicio' | 'categorias' | 'receitas' | 'despesas' | 'cartoes' | 'compras' | 'faturas' | 'recorrencias' | 'usuarios'
type Usuario = { email: string; papel: 'Admin' | 'Usuario' | null }

async function buscarUsuario(): Promise<Usuario | null> {
  const me = await fetch('/me')
  return me.ok ? await me.json() : null
}

export default function App() {
  const [email, setEmail] = useState('')
  const [senha, setSenha] = useState('')
  const [usuario, setUsuario] = useState<Usuario | null>(null)
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState('')
  const [tela, setTela] = useState<Tela>('inicio')

  useEffect(() => {
    buscarUsuario().then(setUsuario).finally(() => setCarregando(false))
  }, [])

  async function entrar() {
    setErro('')
    const resposta = await fetch('/auth/login?useCookies=true', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password: senha }),
    })
    if (!resposta.ok) return setErro('E-mail ou senha inválidos')
    setUsuario(await buscarUsuario())
  }

  async function sair() {
    await fetch('/auth/logout', { method: 'POST' })
    setUsuario(null)
    setSenha('')
    setTela('inicio')
  }

  if (carregando) return null

  if (usuario) {
    const admin = usuario.papel === 'Admin'
    const item = (destino: Tela, rotulo: string) => (
      <button type="button" aria-pressed={tela === destino} onClick={() => setTela(destino)}>
        <Icone nome={destino} />{rotulo}
      </button>
    )
    return (
      <div className="app">
        <aside className="menu">
          <Marca />
          <nav aria-label="Seções">
            {item('inicio', 'Início')}
            {item('categorias', 'Categorias')}
            {item('receitas', 'Receitas')}
            {item('despesas', 'Despesas')}
            {item('cartoes', 'Cartões')}
            {item('compras', 'Compras no cartão')}
            {item('faturas', 'Faturas')}
            {item('recorrencias', 'Recorrências')}
            {admin && item('usuarios', 'Usuários')}
          </nav>
          <div className="menu-rodape">
            <span className="menu-usuario" title={usuario.email}>{usuario.email}</span>
            <AlternarTema />
            <button type="button" onClick={sair}><Icone nome="sair" />Sair</button>
          </div>
        </aside>
        <main className="conteudo">
          <h1 title={usuario.email}>Olá, {usuario.email}</h1>
          {tela === 'inicio' ? <Saldo />
            : tela === 'categorias' ? <Categorias />
            : tela === 'receitas' ? <Receitas />
            : tela === 'despesas' ? <Despesas />
            : tela === 'cartoes' ? <Cartoes />
            : tela === 'compras' ? <Compras />
            : tela === 'faturas' ? <Faturas />
            : tela === 'recorrencias' ? <Recorrencias />
            : admin ? <Usuarios emailLogado={usuario.email} />
            : <Saldo />}
        </main>
      </div>
    )
  }

  return (
    <div className="login">
      <section className="login-hero">
        <Marca />
        <p className="login-frase">Saiba quanto vai sobrar antes do mês acabar.</p>
      </section>
      <main className="login-area">
        <form onSubmit={(e) => { e.preventDefault(); entrar() }}>
          <h1>Entrar</h1>
          <p><label>E-mail <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required /></label></p>
          <p><label>Senha <input type="password" value={senha} onChange={(e) => setSenha(e.target.value)} required /></label></p>
          <button type="submit">Entrar</button>
          {erro && <p role="alert">{erro}</p>}
          <p><small>Não tem conta? Peça ao administrador.</small></p>
        </form>
      </main>
    </div>
  )
}

function Marca() {
  return (
    <div className="marca">
      <span className="marca-simbolo"><Icone nome="marca" /></span>
      FinancialControl
    </div>
  )
}

/** Alterna sistema → claro → escuro. A escolha fica no localStorage. */
function AlternarTema() {
  const [tema, setTema] = useState<Tema>(lerTema)

  function alternar() {
    const proximo = PROXIMO_TEMA[tema]
    salvarTema(proximo)
    setTema(proximo)
  }

  return (
    <div className="menu-tema">
      <span>Tema: {NOME_DO_TEMA[tema]}</span>
      <button type="button" className="botao-icone" aria-label="Alternar tema" title="Alternar tema" onClick={alternar}>
        <Icone nome={tema} />
      </button>
    </div>
  )
}
