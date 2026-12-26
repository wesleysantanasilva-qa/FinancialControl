/**
 * Percentuais do painel do mês, em pt-BR. A API já devolve o percentual com 2 casas; aqui é só a apresentação:
 * até 1 casa decimal, sem zero à direita (60,00 -> "60%"; 33,33 -> "33,3%"; 46,02 -> "46%").
 * Valores de 0,01 a 0,04 (que virariam "0%" ou "0,1%" por arredondamento) aparecem como "<0,1%".
 */
const UMA_CASA = new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 1 })

export function formatarPercentual(valor: number) {
  const absoluto = Math.abs(valor)
  if (absoluto > 0 && absoluto < 0.05) return valor < 0 ? '-<0,1%' : '<0,1%'
  // O "-" do Intl é o hífen-menos (U+002D) em pt-BR; o zero negativo vira "0".
  return `${UMA_CASA.format(valor === 0 ? 0 : valor)}%`
}

/** Variação com sinal explícito, usando hífen-menos: "+25%", "-16,7%". Zero fica "0%". */
export function formatarVariacao(valor: number) {
  if (valor === 0) return '0%'
  return valor > 0 ? `+${formatarPercentual(valor)}` : formatarPercentual(valor)
}
