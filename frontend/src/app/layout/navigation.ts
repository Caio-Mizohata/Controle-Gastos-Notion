export interface NavItem {
  readonly label: string;
  readonly path: string;
  readonly icon: string;
  readonly exact: boolean;
}

export const PRIMARY_NAV_ITEMS: readonly NavItem[] = [
  { label: 'Visão geral', path: '/', icon: 'lucideLayoutDashboard', exact: true },
  { label: 'Movimentações', path: '/movimentacoes', icon: 'lucideArrowLeftRight', exact: false },
  { label: 'Receitas', path: '/receitas', icon: 'lucideTrendingUp', exact: false },
  { label: 'Despesas', path: '/despesas', icon: 'lucideTrendingDown', exact: false },
  { label: 'Empréstimos', path: '/emprestimos', icon: 'lucideHandshake', exact: false },
];

export const MANAGEMENT_NAV_ITEMS: readonly NavItem[] = [
  { label: 'Categorias', path: '/categorias', icon: 'lucideTag', exact: false },
  { label: 'Configurações', path: '/configuracoes', icon: 'lucideSettings', exact: false },
];
