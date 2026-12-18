import { useEffect, useState } from 'react'
import Categorias from './Categorias'
import Receitas from './Receitas'
import Despesas from './Despesas'
import Saldo from './Saldo'

type Modo = 'entrar' | 'cadastrar'
type Tela = 'inicio' | 'categorias' | 'receitas' | 'despesas'

const SENHA_FRACA =
  'A senha deve ter ao menos 6 caracteres, com letra maiúscula, letra minúscula, número e símbolo'

function mensagemDeCadastro(erros: Record<string, string[]> | undefined) {
  const codigos = Object.keys(erros ?? {})
  if (codigos.some((c) => c === 'DuplicateEmail' || c === 'DuplicateUserName'))
    return 'Este e-mail já está cadastrado'
  if (codigos.some((c) => c.startsWith('Password'))) return SENHA_FRACA
  if (codigos.includes('InvalidEmail')) return 'E-mail inválido'
  return 'Não foi possível criar a conta'
}

async function buscarUsuario(): Promise<string> {
  const me = await fetch('/me')
  return me.ok ? (await me.json()).email : ''
}

export default function App() {
  const [modo, setModo] = useState<Modo>('entrar')
  const [email, setEmail] = useState('')
  const [senha, setSenha] = useState('')
  const [usuario, setUsuario] = useState('')
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState('')
  const [tela, setTela] = useState<Tela>('inicio')

  useEffect(() => {
    buscarUsuario().then(setUsuario).finally(() => setCarregando(false))
  }, [])

  async function login(): Promise<boolean> {
    const resposta = await fetch('/auth/login?useCookies=true', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password: senha }),
    })
    if (!resposta.ok) return false
    setUsuario(await buscarUsuario())
    return true
  }

  async function entrar() {
    setErro('')
    if (!(await login())) setErro('E-mail ou senha inválidos')
  }

  async function cadastrar() {
    setErro('')
    const resposta = await fetch('/auth/register', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password: senha }),
    })
    if (!resposta.ok) {
      const problema = await resposta.json().catch(() => undefined)
      return setErro(mensagemDeCadastro(problema?.errors))
    }
    if (!(await login())) setErro('Conta criada, mas não foi possível entrar')
  }

  async function sair() {
    await fetch('/auth/logout', { method: 'POST' })
    setUsuario('')
    setSenha('')
    setModo('entrar')
    setTela('inicio')
  }

  function trocarModo(novo: Modo) {
    setModo(novo)
    setErro('')
  }

  if (carregando) return null

  if (usuario)
    return (
      <main>
        <h1>Olá, {usuario}</h1>
        <button type="button" onClick={sair}>Sair</button>
        <nav aria-label="Seções">
          <button type="button" aria-pressed={tela === 'inicio'} onClick={() => setTela('inicio')}>Início</button>{' '}
          <button type="button" aria-pressed={tela === 'categorias'} onClick={() => setTela('categorias')}>Categorias</button>{' '}
          <button type="button" aria-pressed={tela === 'receitas'} onClick={() => setTela('receitas')}>Receitas</button>{' '}
          <button type="button" aria-pressed={tela === 'despesas'} onClick={() => setTela('despesas')}>Despesas</button>
        </nav>
        {tela === 'inicio' ? <Saldo />
          : tela === 'categorias' ? <Categorias />
          : tela === 'receitas' ? <Receitas />
          : <Despesas />}
      </main>
    )

  const cadastro = modo === 'cadastrar'

  return (
    <form onSubmit={(e) => { e.preventDefault(); if (cadastro) cadastrar(); else entrar() }}>
      <h1>{cadastro ? 'Criar conta' : 'Entrar'}</h1>
      <p><label>E-mail <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required /></label></p>
      <p><label>Senha <input type="password" value={senha} onChange={(e) => setSenha(e.target.value)} required /></label></p>
      {cadastro && <p><small>{SENHA_FRACA}.</small></p>}
      <button type="submit">{cadastro ? 'Cadastrar' : 'Entrar'}</button>
      {erro && <p role="alert">{erro}</p>}
      <p>
        {cadastro
          ? <button type="button" onClick={() => trocarModo('entrar')}>Já tenho conta</button>
          : <button type="button" onClick={() => trocarModo('cadastrar')}>Criar conta</button>}
      </p>
    </form>
  )
}
