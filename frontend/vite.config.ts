import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      '/auth': 'http://localhost:5000',
      '/me': 'http://localhost:5000',
      '/categorias': 'http://localhost:5000',
      '/receitas': 'http://localhost:5000',
      '/despesas': 'http://localhost:5000',
      '/saldo': 'http://localhost:5000',
      '/planejamento': 'http://localhost:5000',
      '/cartoes': 'http://localhost:5000',
      '/compras': 'http://localhost:5000',
      '/faturas': 'http://localhost:5000',
      '/recorrencias': 'http://localhost:5000',
      '/admin': 'http://localhost:5000',
      '/health': 'http://localhost:5000',
    },
  },
})