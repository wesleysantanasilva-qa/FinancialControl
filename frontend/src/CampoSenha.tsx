import { useId, useState } from 'react'
import Icone from './Icones'

type Props = {
  rotulo: string
  valor: string
  aoMudar: (valor: string) => void
  autoComplete: 'current-password' | 'new-password'
  required?: boolean
}

/**
 * Campo de senha com botão de mostrar/ocultar dentro dele, à direita.
 * Começa oculto e não guarda o estado: ao sair da tela, volta a ocultar.
 * O rótulo fica fora do campo (htmlFor) para o nome do botão não entrar no nome do campo.
 */
export default function CampoSenha({ rotulo, valor, aoMudar, autoComplete, required }: Props) {
  const id = useId()
  const [visivel, setVisivel] = useState(false)

  return (
    <p>
      <label htmlFor={id}>{rotulo}</label>
      <span className="campo-senha">
        <input
          id={id}
          type={visivel ? 'text' : 'password'}
          autoComplete={autoComplete}
          value={valor}
          onChange={(e) => aoMudar(e.target.value)}
          required={required}
        />
        <button
          type="button"
          className="campo-senha-botao"
          aria-label={visivel ? 'Ocultar senha' : 'Mostrar senha'}
          aria-pressed={visivel}
          onClick={() => setVisivel((v) => !v)}
        >
          <Icone nome={visivel ? 'olho-riscado' : 'olho'} />
        </button>
      </span>
    </p>
  )
}
