import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'

/** Busca da tela: recebe o filtro e o sinal de cancelamento (repasse-o ao fetch). Lança erro se a resposta falhar. */
export type Busca<F, T> = (filtro: F, sinal: AbortSignal) => Promise<T>

/**
 * Carrega dados que dependem de um filtro (mês, cartão...) e garante que só a requisição MAIS RECENTE atualiza a
 * tela: cada carga nova cancela a anterior (AbortController), e uma resposta cancelada não mexe nos dados, no
 * "carregando" nem no erro, e não gera mensagem no console.
 *
 * - Carrega sozinho ao montar e sempre que o filtro muda (comparado pelo conteúdo, não pela referência).
 * - `recarregar()` (ex.: depois de salvar) usa o filtro ATUAL no momento da carga, nunca o de quando a operação
 *   começou: o usuário pode ter trocado o filtro enquanto ela respondia.
 * - Se a carga falha, os dados voltam a `inicial` (a tela não mostra a lista de outro filtro junto do erro).
 * - `busca` e `inicial` devem ser estáveis (definidos fora do componente).
 */
export function useCargaPorFiltro<F, T>(filtro: F, busca: Busca<F, T>, inicial: T, mensagemDeErro: string) {
  const [dados, setDados] = useState<T>(inicial)
  const [carregando, setCarregando] = useState(true)
  const [erro, setErro] = useState('')

  // Sincronizado no layout effect: já vale quando o código após um "await" (salvar, excluir) chama recarregar().
  const filtroAtual = useRef(filtro)
  useLayoutEffect(() => {
    filtroAtual.current = filtro
  })
  const controlador = useRef<AbortController | null>(null)

  const recarregar = useCallback(async () => {
    controlador.current?.abort()
    const atual = new AbortController()
    controlador.current = atual
    setCarregando(true)
    try {
      const resultado = await busca(filtroAtual.current, atual.signal)
      if (atual.signal.aborted) return
      setDados(resultado)
      setErro('')
    } catch {
      if (atual.signal.aborted) return
      // A lista na tela é de outro filtro (ou desatualizada): some junto com o aviso de erro.
      setDados(inicial)
      setErro(mensagemDeErro)
    } finally {
      if (!atual.signal.aborted) setCarregando(false)
    }
  }, [busca, inicial, mensagemDeErro])

  const chave = JSON.stringify(filtro)
  useEffect(() => {
    // Sincroniza com a rede (sistema externo): marcar "carregando" ao disparar a busca é o objetivo do efeito.
    // oxlint-disable-next-line react/set-state-in-effect
    recarregar()
  }, [chave, recarregar])

  // Ao sair da tela, cancela o que estiver pendente.
  useEffect(() => () => controlador.current?.abort(), [])

  return { dados, carregando, erro, recarregar }
}
