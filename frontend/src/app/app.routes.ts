import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    title: 'Visão geral | Controle de Gastos',
    loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.Dashboard),
  },
  {
    path: 'movimentacoes',
    title: 'Movimentações | Controle de Gastos',
    loadComponent: () =>
      import('./features/transactions/transactions').then((m) => m.Transactions),
  },
  {
    path: 'receitas',
    title: 'Receitas | Controle de Gastos',
    loadComponent: () => import('./features/income/income').then((m) => m.Income),
  },
  {
    path: 'despesas',
    title: 'Despesas | Controle de Gastos',
    loadComponent: () => import('./features/expenses/expenses').then((m) => m.Expenses),
  },
  {
    path: 'emprestimos',
    title: 'Empréstimos | Controle de Gastos',
    loadComponent: () => import('./features/loans/loans').then((m) => m.Loans),
  },
  {
    path: 'categorias',
    title: 'Categorias | Controle de Gastos',
    loadComponent: () => import('./features/categories/categories').then((m) => m.Categories),
  },
  {
    path: 'configuracoes',
    title: 'Configurações | Controle de Gastos',
    loadComponent: () => import('./features/settings/settings').then((m) => m.Settings),
  },
  {
    path: '**',
    redirectTo: '',
  },
];
