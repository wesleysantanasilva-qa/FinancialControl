import { useEffect, useState } from 'react'
import Categorias from './Categorias'
import Receitas from './Receitas'
import Despesas from './Despesas'
import Cartoes from './Cartoes'
import Compras from './Compras'
import Saldo from './Saldo'
import Usuarios from './Usuarios'

type Tela = 'inicio' | 'categorias' | 'receitas' | 'despesas' | 'cartoes' | 'compras' | 'usuarios'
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
    return (
      <main>
        <h1>Olá, {usuario.email}</h1>
        <button type="button" onClick={sair}>Sair</button>
        <nav aria-label="Seções">
          <button type="button" aria-pressed={tela === 'inicio'} onClick={() => setTela('inicio')}>Início</button>{' '}
          <button type="button" aria-pressed={tela === 'categorias'} onClick={() => setTela('categorias')}>Categorias</button>{' '}
          <button type="button" aria-pressed={tela === 'receitas'} onClick={() => setTela('receitas')}>Receitas</button>{' '}
          <button type="button" aria-pressed={tela === 'despesas'} onClick={() => setTela('despesas')}>Despesas</button>{' '}
          <button type="button" aria-pressed={tela === 'cartoes'} onClick={() => setTela('cartoes')}>Cartões</button>{' '}
          <button type="button" aria-pressed={tela === 'compras'} onClick={() => setTela('compras')}>Compras no cartão</button>
          {admin && <>{' '}<button type="button" aria-pressed={tela === 'usuarios'} onClick={() => setTela('usuarios')}>Usuários</button></>}
        </nav>
        {tela === 'inicio' ? <Saldo />
          : tela === 'categorias' ? <Categorias />
          : tela === 'receitas' ? <Receitas />
          : tela === 'despesas' ? <Despesas />
          : tela === 'cartoes' ? <Cartoes />
          : tela === 'compras' ? <Compras />
          : admin ? <Usuarios emailLogado={usuario.email} />
          : <Saldo />}
      </main>
    )
  }

  return (
    <form onSubmit={(e) => { e.preventDefault(); entrar() }}>
      <h1>Entrar</h1>
      <p><label>E-mail <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required /></label></p>
      <p><label>Senha <input type="password" value={senha} onChange={(e) => setSenha(e.target.value)} required /></label></p>
      <button type="submit">Entrar</button>
      {erro && <p role="alert">{erro}</p>}
      <p><small>Não tem conta? Peça ao administrador.</small></p>
    </form>
  )
}
