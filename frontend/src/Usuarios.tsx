import { useEffect, useState } from 'react'

type Papel = 'Admin' | 'Usuario'
type Usuario = { id: string; email: string; papel: Papel; bloqueado: boolean }

const REGRA_DE_SENHA =
  'A senha deve ter ao menos 6 caracteres, com letra maiúscula, letra minúscula, número e símbolo.'

const NOME_DO_PAPEL: Record<Papel, string> = { Admin: 'Administrador', Usuario: 'Usuário' }

async function mensagemDeErro(resposta: Response) {
  const problema = await resposta.json().catch(() => undefined)
  return problema?.detail ?? 'Não foi possível concluir a operação'
}

function enviarJson(url: string, method: string, corpo?: unknown) {
  return fetch(url, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: corpo === undefined ? undefined : JSON.stringify(corpo),
  })
}

/** Administração de usuários. Só aparece para o admin; a API recusa os demais com 403. */
export default function Usuarios({ emailLogado }: { emailLogado: string }) {
  const [usuarios, setUsuarios] = useState<Usuario[]>([])
  const [email, setEmail] = useState('')
  const [senha, setSenha] = useState('')
  const [papel, setPapel] = useState<Papel>('Usuario')
  const [redefinindo, setRedefinindo] = useState<Usuario | null>(null)
  const [novaSenha, setNovaSenha] = useState('')
  const [erro, setErro] = useState('')
  const [aviso, setAviso] = useState('')

  async function carregar() {
    const resposta = await fetch('/admin/usuarios')
    setUsuarios(resposta.ok ? await resposta.json() : [])
  }

  useEffect(() => {
    fetch('/admin/usuarios')
      .then((r) => (r.ok ? r.json() : []))
      .then(setUsuarios)
  }, [])

  function comecar() {
    setErro('')
    setAviso('')
  }

  async function criar() {
    comecar()
    const resposta = await enviarJson('/admin/usuarios', 'POST', { email, senha, papel })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setAviso(`Usuário ${email.trim()} criado. Passe a senha temporária para ele.`)
    setEmail('')
    setSenha('')
    setPapel('Usuario')
    await carregar()
  }

  async function acao(url: string, method: string, sucesso: string, corpo?: unknown) {
    comecar()
    const resposta = await enviarJson(url, method, corpo)
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setAviso(sucesso)
    await carregar()
  }

  async function redefinirSenha() {
    if (!redefinindo) return
    comecar()
    const resposta = await enviarJson(`/admin/usuarios/${redefinindo.id}/senha`, 'POST', { senha: novaSenha })
    if (!resposta.ok) return setErro(await mensagemDeErro(resposta))
    setAviso(`Senha de ${redefinindo.email} redefinida.`)
    setRedefinindo(null)
    setNovaSenha('')
  }

  return (
    <section aria-labelledby="titulo-usuarios" className="tela">
      <header className="tela-cabecalho">
        <h2 id="titulo-usuarios">Usuários</h2>
      </header>

      {erro && <p role="alert">{erro}</p>}
      {aviso && <p role="status">{aviso}</p>}

      <div className="grade">
        <div className="card card-lista">
          {redefinindo && (
            <form className="form-linha" onSubmit={(e) => { e.preventDefault(); redefinirSenha() }} aria-label={`Redefinir senha de ${redefinindo.email}`}>
              <p>
                <label>Nova senha temporária <input type="text" autoComplete="off" value={novaSenha} onChange={(e) => setNovaSenha(e.target.value)} /></label>{' '}
                <button type="submit">Salvar senha</button>{' '}
                <button type="button" onClick={() => { setRedefinindo(null); setNovaSenha(''); comecar() }}>Cancelar</button>
              </p>
            </form>
          )}

          <div className="tabela">
            <ul aria-label="Lista de usuários" className="lista">
              {usuarios.map((u) => {
                const souEu = u.email === emailLogado
                return (
                  <li key={u.id}>
                    <span className="item-info">
                      <span className="item-titulo">{u.email}</span>
                      <span className="sep">{' · '}</span>{NOME_DO_PAPEL[u.papel]}
                    </span>
                    <span className="sep">{' · '}</span>
                    <span className={`badge ${u.bloqueado ? 'badge-neg' : 'badge-pos'}`}>{u.bloqueado ? 'Bloqueado' : 'Ativo'}</span>{' '}
                    <span className="item-acoes">
                      {u.bloqueado ? (
                        <button type="button" aria-label={`Desbloquear ${u.email}`}
                          onClick={() => acao(`/admin/usuarios/${u.id}/desbloquear`, 'POST', `${u.email} desbloqueado.`)}>Desbloquear</button>
                      ) : (
                        !souEu && (
                          <button type="button" aria-label={`Bloquear ${u.email}`}
                            onClick={() => acao(`/admin/usuarios/${u.id}/bloquear`, 'POST', `${u.email} bloqueado.`)}>Bloquear</button>
                        )
                      )}{' '}
                      <button type="button" aria-label={`Redefinir senha de ${u.email}`}
                        onClick={() => { comecar(); setRedefinindo(u); setNovaSenha('') }}>Redefinir senha</button>{' '}
                      {u.papel === 'Admin' ? (
                        <button type="button" aria-label={`Tornar ${u.email} usuário comum`}
                          onClick={() => acao(`/admin/usuarios/${u.id}/papel`, 'PUT', `${u.email} agora é usuário comum.`, { papel: 'Usuario' })}>Tornar usuário comum</button>
                      ) : (
                        <button type="button" aria-label={`Tornar ${u.email} administrador`}
                          onClick={() => acao(`/admin/usuarios/${u.id}/papel`, 'PUT', `${u.email} agora é administrador.`, { papel: 'Admin' })}>Tornar administrador</button>
                      )}
                    </span>
                  </li>
                )
              })}
            </ul>
          </div>
        </div>

        <div className="card card-form">
      <form onSubmit={(e) => { e.preventDefault(); criar() }} aria-label="Novo usuário">
        <p><label>E-mail <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} /></label></p>
        <p>
          <label>Senha temporária <input type="text" autoComplete="off" value={senha} onChange={(e) => setSenha(e.target.value)} /></label>{' '}
          <small>{REGRA_DE_SENHA}</small>
        </p>
        <p>
          <label>Papel{' '}
            <select value={papel} onChange={(e) => setPapel(e.target.value as Papel)}>
              <option value="Usuario">Usuário</option>
              <option value="Admin">Administrador</option>
            </select>
          </label>
        </p>
        <button type="submit">Criar usuário</button>
      </form>
        </div>
      </div>
    </section>
  )
}
