/**
 * "Repetir todo mês" nos formulários de Receitas, Despesas e Compras no cartão: a caixa, "Quando cai" (só receita e
 * despesa) e "Repetir até". O registro criado vira a primeira ocorrência de uma recorrência (a API cria as duas juntas).
 */

import { ultimoDiaUtil, type RegraDoDia, type Repeticao } from './regrasDeRepeticao'

function formatarData(iso: string) {
  const [ano, mes, dia] = iso.split('-')
  return `${dia}/${mes}/${ano}`
}

type Props = {
  /** Prefixo dos ids (um por formulário). */
  id: string
  valor: Repeticao
  aoMudar: (r: Repeticao) => void
  /** Data do registro (AAAA-MM-DD), para as dicas. */
  data: string
  /** Mostra "Quando cai" (receita e despesa; a compra só repete no dia fixo). */
  comRegra: boolean
  /** Caixa desabilitada, com a dica do motivo. */
  desabilitadoPor?: string
  /** Mensagem de erro da API para "Repetir até". */
  erroAte?: string
  /** Mensagem de erro da API para "Quando cai". */
  erroRegra?: string
}

export default function CamposRepeticao({ id, valor, aoMudar, data, comRegra, desabilitadoPor, erroAte, erroRegra }: Props) {
  const idDica = `${id}-dica-caixa`
  const idDicaRegra = `${id}-dica-regra`
  const idErroRegra = `${id}-erro-regra`
  const idDicaAte = `${id}-dica-ate`
  const idErroAte = `${id}-erro-ate`
  const correta = data ? ultimoDiaUtil(data) : null
  const dia = data ? Number(data.split('-')[2]) : null

  return (
    <div className="repeticao">
      <p>
        <label className="campo-caixa">
          <input type="checkbox" checked={valor.repetir} disabled={desabilitadoPor !== undefined}
            aria-describedby={desabilitadoPor ? idDica : undefined}
            onChange={(e) => aoMudar({ ...valor, repetir: e.target.checked })} />
          Repetir todo mês
        </label>
        {desabilitadoPor && <small id={idDica}>{desabilitadoPor}</small>}
      </p>
      {valor.repetir && (
        <>
          {comRegra && (
            <p>
              <label>Quando cai{' '}
                <select value={valor.regra} aria-describedby={[idDicaRegra, erroRegra ? idErroRegra : ''].join(' ').trim()}
                  aria-invalid={erroRegra ? true : undefined}
                  onChange={(e) => aoMudar({ ...valor, regra: e.target.value as RegraDoDia })}>
                  <option value="DiaFixo">Dia fixo</option>
                  <option value="UltimoDiaUtil">Último dia útil</option>
                </select>
              </label>
              <small id={idDicaRegra}>
                {valor.regra === 'DiaFixo'
                  ? `Todo dia ${dia ?? '(o dia da data)'}. Se o dia não existir no mês, vale o último dia do mês.`
                  : `A data precisa ser o último dia útil do mês, sem sábado nem domingo (feriados não são considerados)${correta ? `: ${formatarData(correta)}` : ''}.`}
              </small>
              {erroRegra && <small id={idErroRegra} className="erro-campo" role="alert">{erroRegra}</small>}
            </p>
          )}
          <p>
            <label>Repetir até{' '}
              <input type="date" value={valor.ate} min={data || undefined}
                aria-describedby={[idDicaAte, erroAte ? idErroAte : ''].join(' ').trim()}
                aria-invalid={erroAte ? true : undefined}
                onChange={(e) => aoMudar({ ...valor, ate: e.target.value })} />
            </label>
            <small id={idDicaAte}>Opcional. Em branco, repete sem data de fim.</small>
            {erroAte && <small id={idErroAte} className="erro-campo" role="alert">{erroAte}</small>}
          </p>
        </>
      )}
    </div>
  )
}

/** Mensagem de erro de um campo, ligada a ele por aria-describedby. */
export function ErroDoCampo({ id, mensagem }: { id: string; mensagem?: string }) {
  if (!mensagem) return null
  return <small id={id} className="erro-campo" role="alert">{mensagem}</small>
}
