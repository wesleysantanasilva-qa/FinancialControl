/** Ícones de traço, decorativos: ficam fora da árvore de acessibilidade. */
type Props = { nome: NomeIcone }

export type NomeIcone =
  | 'inicio' | 'categorias' | 'receitas' | 'despesas' | 'cartoes' | 'compras' | 'faturas' | 'recorrencias' | 'usuarios'
  | 'sair' | 'anterior' | 'proximo' | 'sistema' | 'claro' | 'escuro' | 'marca'

const CAMINHOS: Record<NomeIcone, string> = {
  inicio: 'M3 11l9-7 9 7M5 10v10h5v-6h4v6h5V10',
  categorias: 'M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z',
  receitas: 'M12 19V5M6 11l6-6 6 6',
  despesas: 'M12 5v14M6 13l6 6 6-6',
  cartoes: 'M3 6h18v12H3zM3 10h18M7 15h4',
  compras: 'M5 7h14l-1.5 12h-11zM9 7a3 3 0 0 1 6 0',
  faturas: 'M6 3h12v18l-3-2-3 2-3-2-3 2zM9 8h6M9 12h6M9 16h3',
  recorrencias: 'M20 11a8 8 0 0 0-14.6-4.5M4 13a8 8 0 0 0 14.6 4.5M5 3v4h4M19 21v-4h-4',
  usuarios: 'M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM2 21a7 7 0 0 1 14 0M17 3.5a4 4 0 0 1 0 7.5M22 21a7 7 0 0 0-4-6.3',
  sair: 'M15 4h4v16h-4M10 8l-4 4 4 4M6 12h11',
  anterior: 'M15 5l-7 7 7 7',
  proximo: 'M9 5l7 7-7 7',
  sistema: 'M3 5h18v11H3zM8 20h8M12 16v4',
  claro: 'M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4',
  escuro: 'M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z',
  marca: 'M4 17l5-5 4 4 7-8M15 8h5v5',
}

export default function Icone({ nome }: Props) {
  return (
    <svg className="icone" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d={CAMINHOS[nome]} />
    </svg>
  )
}
