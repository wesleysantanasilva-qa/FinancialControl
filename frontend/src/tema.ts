/** Tema da interface: segue o sistema por padrão; a escolha fica no localStorage. */
export type Tema = 'sistema' | 'claro' | 'escuro'

const CHAVE = 'financialcontrol:tema'

export const PROXIMO_TEMA: Record<Tema, Tema> = { sistema: 'claro', claro: 'escuro', escuro: 'sistema' }
export const NOME_DO_TEMA: Record<Tema, string> = { sistema: 'Sistema', claro: 'Claro', escuro: 'Escuro' }

export function lerTema(): Tema {
  try {
    const salvo = localStorage.getItem(CHAVE)
    if (salvo === 'claro' || salvo === 'escuro' || salvo === 'sistema') return salvo
  } catch {
    // localStorage indisponível (ex.: modo privado restrito): segue o sistema.
  }
  return 'sistema'
}

export function aplicarTema(tema: Tema) {
  const html = document.documentElement
  if (tema === 'sistema') html.removeAttribute('data-theme')
  else html.setAttribute('data-theme', tema === 'claro' ? 'light' : 'dark')
}

export function salvarTema(tema: Tema) {
  try {
    localStorage.setItem(CHAVE, tema)
  } catch {
    // Sem localStorage a escolha vale só nesta visita.
  }
  aplicarTema(tema)
}
