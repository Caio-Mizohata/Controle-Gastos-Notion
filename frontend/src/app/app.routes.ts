import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    title: 'Entrar | Controle de Gastos',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login').then((m) => m.Login),
  },
  {
    path: 'registro',
    title: 'Criar conta | Controle de Gastos',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/register').then((m) => m.Register),
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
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
    ],
  },
];
