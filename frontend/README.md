# Frontend do Controle de Gastos

Angular 22 + Tailwind CSS 4 + spartan/ui, com versão desktop em Electron. Instalação completa, banco e Notion: [README da raiz](../README.md).

## Comandos

A API precisa estar rodando em `http://localhost:5130`.

| Comando | O que faz |
|---|---|
| `npm install` | Instala as dependências |
| `npm start` | Abre a versão web em `http://localhost:4200`, com `/api` redirecionado para a API |
| `npm test` | Roda os testes (Vitest); use `npm test -- --watch=false` para rodar uma vez só |
| `npm run test:electron` | Roda os testes da sessão do app desktop |
| `npm run build` | Gera a versão de produção em `dist/` |
| `npm run desktop:dev` | Abre o app desktop em modo de desenvolvimento |
| `npm run desktop:build` | Gera o app desktop sem instalador, em `release/` |
| `npm run desktop:dist` | Gera o instalador, em `release/` |

## Organização

- `src/app/core/`: modelos, chamadas HTTP, stores com signals e formatação de datas e dinheiro.
- `src/app/features/`: uma pasta por tela.
- `src/app/layout/`: menu lateral e cabeçalho.
- `src/app/shared/`: componentes reutilizados e gráficos em SVG próprio.
- `libs/ui/`: componentes do spartan/ui. Para adicionar: `npx ng g @spartan-ng/cli:ui <nome>`.
- `electron/`: janela desktop, atualização automática e ícones.

## Ícones

`public/favicon.ico` (web), `electron/icon.ico` (Windows), `electron/icon.png` (Linux) e `electron/icon.icns` (macOS) devem ser o mesmo desenho. Ao trocar um, troque os outros.

## Release

Veja [Publicar uma versão desktop](../README.md#publicar-uma-versão-desktop).

Convenções de código: [`CLAUDE.md`](CLAUDE.md).
