import { useEffect, useRef, useState } from 'react'

/** O que o estorno faria agora (GET /compras/{id}/estorno/previa). */
type Previa = {
  parcelasRemovidas: number
  valorRemovido: number
  parcelasCobradas: number
  credito: number
  /** Nula quando o crédito é zero. */
  faturaDestino: { cartaoId: string; vencimento: string } | null
}

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })

/** Fuso do navegador: a API usa para saber o "hoje" do usuário (data do estorno). */
const FUSO = Intl.DateTimeFormat().resolvedOptions().timeZone

function formatarData(iso: string) {
  const [ano, mes, dia] = iso.split('-')
  return `${dia}/${mes}/${ano}`
}

/** O "detail" do problema devolvido pela API, se houver. */
async function detalheDoErro(resposta: Response): Promise<string | undefined> {
  const problema = await resposta.json().catch(() => undefined)
  return typeof problema?.detail === 'string' ? problema.detail : undefined
}

/**
 * Diálogo de confirmação do estorno total de uma compra. Abre com a prévia calculada pela API (nada é gravado até
 * confirmar). Usa o &lt;dialog&gt; nativo em modo modal: o resto da página fica inerte, o foco entra no diálogo e Esc
 * fecha. Quem abre devolve o foco ao botão "Estornar" em aoFechar.
 */
export default function DialogoEstorno({ compraId, descricao, aoFechar, aoEstornar }: {
  compraId: string
  descricao: string
  /** Fechou sem estornar (Cancelar ou Esc). */
  aoFechar: () => void
  /** O estorno foi gravado. */
  aoEstornar: () => void
}) {
  const dialogo = useRef<HTMLDialogElement>(null)
  const cancelar = useRef<HTMLButtonElement>(null)
  const [previa, setPrevia] = useState<Previa | null>(null)
  const [erroPrevia, setErroPrevia] = useState('')
  const [erro, setErro] = useState('')
  const [enviando, setEnviando] = useState(false)

  useEffect(() => {
    const d = dialogo.current
    if (d && !d.open) d.showModal()
    cancelar.current?.focus()
    return () => d?.close()
  }, [])

  useEffect(() => {
    const controle = new AbortController()
    fetch(`/compras/${compraId}/estorno/previa`, { headers: { 'X-Fuso-Horario': FUSO }, signal: controle.signal })
      .then(async (r) => {
        if (!r.ok) throw new Error(await detalheDoErro(r) ?? '')
        setPrevia(await r.json())
      })
      .catch((e: unknown) => {
        if (controle.signal.aborted) return
        setErroPrevia(e instanceof Error && e.message && e.message !== 'Failed to fetch'
          ? `Não foi possível carregar a prévia do estorno. ${e.message}`
          : 'Não foi possível carregar a prévia do estorno.')
      })
    return () => controle.abort()
  }, [compraId])

  async function confirmar() {
    setErro('')
    setEnviando(true)
    try {
      const resposta = await fetch(`/compras/${compraId}/estorno`, { method: 'POST', headers: { 'X-Fuso-Horario': FUSO } })
      if (!resposta.ok) return setErro(await detalheDoErro(resposta) ?? 'Não foi possível estornar a compra.')
      aoEstornar()
    } catch {
      setErro('Não foi possível estornar a compra.')
    } finally {
      setEnviando(false)
    }
  }

  return (
    <dialog ref={dialogo} role="dialog" aria-modal="true" aria-labelledby="titulo-estorno"
      aria-describedby="corpo-estorno" className="dialogo"
      onCancel={(e) => { e.preventDefault(); aoFechar() }}>
      <h2 id="titulo-estorno">Estornar compra</h2>
      <div id="corpo-estorno" className="dialogo-corpo" aria-busy={!previa && !erroPrevia}>
        <p className="dialogo-compra">{descricao}</p>
        {erroPrevia ? (
          <p role="alert">{erroPrevia}</p>
        ) : !previa ? (
          <p>Calculando o estorno…</p>
        ) : (
          <>
            {previa.valorRemovido > 0 && (
              <p data-testid="estorno-removido">
                {moeda.format(previa.valorRemovido)} serão removidos de faturas ainda não fechadas.
              </p>
            )}
            {previa.credito > 0 && previa.faturaDestino && (
              <p data-testid="estorno-credito">
                {moeda.format(previa.credito)} voltarão como crédito na fatura que vence em{' '}
                {formatarData(previa.faturaDestino.vencimento)}.
              </p>
            )}
            <p><strong>Esta ação não pode ser desfeita.</strong></p>
          </>
        )}
        {erro && <p role="alert">{erro}</p>}
      </div>
      <p className="dialogo-acoes">
        <button type="button" className="botao-perigo" onClick={confirmar} disabled={!previa || enviando}>
          Estornar compra
        </button>{' '}
        <button type="button" ref={cancelar} onClick={aoFechar}>Cancelar</button>
      </p>
    </dialog>
  )
}
