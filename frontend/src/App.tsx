import { useEffect, useRef, useState } from 'react'
import CampoSenha from './CampoSenha'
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
  }

  if (carregando) return null

  if (usuario) return <AreaLogada usuario={usuario} sair={sair} />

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
          <CampoSenha rotulo="Senha" valor={senha} aoMudar={setSenha} autoComplete="current-password" required />
          <button type="submit">Entrar</button>
          {erro && <p role="alert">{erro}</p>}
          <p><small>Não tem conta? Peça ao administrador.</small></p>
        </form>
      </main>
    </div>
  )
}

/** Mesma largura do @media do menu em index.css: acima dela o menu é lateral e sempre visível. */
const TELA_LARGA = '(min-width: 901px)'
const SELETOR_FOCAVEL = 'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'

function AreaLogada({ usuario, sair }: { usuario: Usuario; sair: () => void }) {
  const [tela, setTela] = useState<Tela>('inicio')
  // Recorrência a destacar quando a tela de Recorrências é aberta por "Gerenciar recorrência".
  const [recorrenciaDestacada, setRecorrenciaDestacada] = useState<string | null>(null)
  const [menuAberto, setMenuAberto] = useState(false)
  const botaoMenu = useRef<HTMLButtonElement>(null)
  const painel = useRef<HTMLElement>(null)
  const admin = usuario.papel === 'Admin'

  function fecharMenu(devolverFoco: boolean) {
    setMenuAberto(false)
    if (devolverFoco) botaoMenu.current?.focus()
  }

  // Ao voltar para a tela larga, o menu lateral volta a valer: fecha o painel do celular.
  useEffect(() => {
    const larga = window.matchMedia(TELA_LARGA)
    const aoMudar = () => { if (larga.matches) setMenuAberto(false) }
    larga.addEventListener('change', aoMudar)
    return () => larga.removeEventListener('change', aoMudar)
  }, [])

  // Só com o painel aberto: foco no primeiro item, página de trás sem rolagem, Esc fecha e Tab não sai do menu.
  useEffect(() => {
    if (!menuAberto) return
    painel.current?.querySelector<HTMLElement>('nav button')?.focus()
    const rolagemAnterior = document.body.style.overflow
    document.body.style.overflow = 'hidden'

    function aoTeclar(e: KeyboardEvent) {
      if (e.key === 'Escape') {
        e.preventDefault()
        fecharMenu(true)
        return
      }
      if (e.key !== 'Tab' || !painel.current || !botaoMenu.current) return
      const focaveis = [botaoMenu.current, ...painel.current.querySelectorAll<HTMLElement>(SELETOR_FOCAVEL)]
      const primeiro = focaveis[0]
      const ultimo = focaveis[focaveis.length - 1]
      const atual = document.activeElement as HTMLElement | null
      if (!atual || !focaveis.includes(atual)) {
        e.preventDefault()
        primeiro.focus()
      } else if (e.shiftKey && atual === primeiro) {
        e.preventDefault()
        ultimo.focus()
      } else if (!e.shiftKey && atual === ultimo) {
        e.preventDefault()
        primeiro.focus()
      }
    }
    document.addEventListener('keydown', aoTeclar)
    return () => {
      document.removeEventListener('keydown', aoTeclar)
      document.body.style.overflow = rolagemAnterior
    }
  }, [menuAberto])

  /** "Gerenciar recorrência" nas listas: abre a tela de Recorrências com a recorrência destacada. */
  function gerenciarRecorrencia(id: string) {
    setRecorrenciaDestacada(id)
    setTela('recorrencias')
  }

  const item = (destino: Tela, rotulo: string) => (
    <button type="button" aria-pressed={tela === destino} onClick={() => { setTela(destino); setRecorrenciaDestacada(null); if (menuAberto) fecharMenu(true) }}>
      <Icone nome={destino} />{rotulo}
    </button>
  )

  return (
    <div className="app">
      <header className="barra-topo">
        <Marca />
        <button
          ref={botaoMenu}
          type="button"
          className="botao-icone"
          aria-label={menuAberto ? 'Fechar menu' : 'Abrir menu'}
          aria-expanded={menuAberto}
          aria-controls="menu-painel"
          onClick={() => (menuAberto ? fecharMenu(true) : setMenuAberto(true))}
        >
          <Icone nome={menuAberto ? 'fechar' : 'menu'} />
        </button>
      </header>
      {menuAberto && <div className="menu-fundo" aria-hidden="true" onClick={() => fecharMenu(true)} />}
      <aside className="menu" id="menu-painel" ref={painel} data-aberto={menuAberto}>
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
      <main className="conteudo" inert={menuAberto}>
        <h1 title={usuario.email}>Olá, {usuario.email}</h1>
        {tela === 'inicio' ? <Saldo aoAbrir={setTela} />
          : tela === 'categorias' ? <Categorias />
          : tela === 'receitas' ? <Receitas aoGerenciarRecorrencia={gerenciarRecorrencia} />
          : tela === 'despesas' ? <Despesas aoGerenciarRecorrencia={gerenciarRecorrencia} />
          : tela === 'cartoes' ? <Cartoes />
          : tela === 'compras' ? <Compras aoGerenciarRecorrencia={gerenciarRecorrencia} />
          : tela === 'faturas' ? <Faturas />
          : tela === 'recorrencias' ? <Recorrencias destaque={recorrenciaDestacada} />
          : admin ? <Usuarios emailLogado={usuario.email} />
          : <Saldo />}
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
