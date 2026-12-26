/** Tipos e funções de "Repetir todo mês", usados por Repeticao.tsx e pelos formulários. */

export type RegraDoDia = 'DiaFixo' | 'UltimoDiaUtil'

export type Repeticao = { repetir: boolean; regra: RegraDoDia; ate: string }

export const REPETICAO_VAZIA: Repeticao = { repetir: false, regra: 'DiaFixo', ate: '' }

/** Erro da API: a mensagem e, quando houver, o campo do corpo a que ela se refere (ex.: "data", "repetirAte"). */
export type ErroDaApi = { mensagem: string; campo: string | null }

export async function lerErro(resposta: Response): Promise<ErroDaApi> {
  const problema = await resposta.json().catch(() => undefined)
  return {
    mensagem: problema?.detail ?? 'Não foi possível concluir a operação',
    campo: typeof problema?.campo === 'string' ? problema.campo : null,
  }
}

/** Campos enviados no POST; sem a caixa marcada, nada (o corpo fica igual ao de antes). */
export function camposDaRepeticao(r: Repeticao, comRegra: boolean) {
  if (!r.repetir) return {}
  return { repetirTodoMes: true, regraDoDia: comRegra ? r.regra : null, repetirAte: r.ate || null }
}

/** Último dia do mês da data (AAAA-MM-DD) que não é sábado nem domingo (sem feriados), como a regra da API. */
export function ultimoDiaUtil(iso: string): string | null {
  const [ano, mes] = iso.split('-').map(Number)
  if (!ano || !mes) return null
  const d = new Date(ano, mes, 0)
  while (d.getDay() === 0 || d.getDay() === 6) d.setDate(d.getDate() - 1)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}
