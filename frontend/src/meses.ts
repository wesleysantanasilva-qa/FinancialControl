/** Meses no formato "AAAA-MM", usados pelos seletores de mês (Início e Faturas). */

const pad = (n: number) => String(n).padStart(2, '0')

/** Mês atual no fuso do navegador. */
export function mesAtual() {
  const d = new Date()
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}`
}

/** Soma (ou subtrai) meses a "AAAA-MM" sem passar por Date, para não depender de fuso. */
export function somarMeses(mes: string, quantidade: number) {
  const [ano, numero] = mes.split('-').map(Number)
  const total = ano * 12 + (numero - 1) + quantidade
  return `${Math.floor(total / 12)}-${pad((total % 12) + 1)}`
}

const NOMES_DOS_MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto',
  'setembro', 'outubro', 'novembro', 'dezembro']

/** "2026-12" vira "dezembro de 2026". */
export function nomeDoMes(mes: string) {
  const [ano, numero] = mes.split('-').map(Number)
  return `${NOMES_DOS_MESES[numero - 1]} de ${ano}`
}
