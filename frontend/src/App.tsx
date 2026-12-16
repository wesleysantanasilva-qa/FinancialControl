import { useState } from 'react'

export default function App() {
  const [email, setEmail] = useState('')
  const [senha, setSenha] = useState('')
  const [usuario, setUsuario] = useState('')
  const [erro, setErro] = useState('')

  async function entrar() {
    setErro('')
    const login = await fetch('/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password: senha }),
    })
    if (!login.ok) return setErro('E-mail ou senha inválidos')

    const { accessToken } = await login.json()
    const me = await fetch('/me', { headers: { Authorization: `Bearer ${accessToken}` } })
    setUsuario((await me.json()).email)
  }

  if (usuario) return <h1>Olá, {usuario}</h1>

  return (
    <form onSubmit={(e) => { e.preventDefault(); entrar() }}>
      <h1>Entrar</h1>
      <p><label>E-mail <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required /></label></p>
      <p><label>Senha <input type="password" value={senha} onChange={(e) => setSenha(e.target.value)} required /></label></p>
      <button type="submit">Entrar</button>
      {erro && <p role="alert">{erro}</p>}
    </form>
  )
}