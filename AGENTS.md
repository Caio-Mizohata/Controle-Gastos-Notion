# Agentes de IA

## Regra Zero: o mapa é a fonte da verdade

LEIA **SEMPRE** o mapa na raiz antes de qualquer coisa — **`GEMINI.md`** (para Gemini / Antigravity) ou **`CLAUDE.md`** (para Claude / demais agentes). Eles têm o mesmo mapa do projeto (rotas, endpoints, stores, componentes, comandos) e as regras para não varrer o repositório inteiro. Se o seu ambiente já carregou `GEMINI.md`, **não releia `CLAUDE.md`**.

- Quer saber quais arquivos abrir? Veja o mapa.
- Quer saber como o fluxo funciona? Veja o mapa.
- Quer saber quais arquivos já foram alterados? Veja o mapa.
- Quer saber o que falta fazer? Veja o mapa.

O mapa é atualizado a cada mudança significativa e é a única fonte da verdade para saber onde está o código e o que foi feito.

## Regra Zero.1: nunca faça alterações em arquivos não mapeados

Se um arquivo não estiver listado no mapa, ele **não deve ser alterado**, a menos que explicitamente autorizado pelo usuário. Isso inclui:

- Arquivos de configuração não mapeados
- Arquivos de utilitários não mapeados
- Arquivos de dependências não mapeados
- Qualquer arquivo que não esteja listado no mapa

Se precisar fazer uma alteração em um arquivo não mapeado, primeiro atualize o mapa para incluir o arquivo e a alteração.

## Regra Zero.2: nunca modifique o mapa sem pedir permissão

O mapa é atualizado automaticamente quando necessário, mas alterações manuais só devem ser feitas com permissão explícita do usuário. Antes de editar o mapa, pergunte: "Posso atualizar o mapa para incluir essa mudança?".

---

## Regra Um: antes de mexer no backend, leia `backend/CLAUDE.md`

O banco tem dados reais (**nunca leia `.env`**). O backend tem suas próprias regras, arquitetura e fluxo. Leia `backend/CLAUDE.md` antes de qualquer alteração.

Com o envio ao Notion ativado, rodar a API ou alterar transações também modifica a **base real do Notion**. Migrações de `backend/database/migrations/` são manuais e exigem aprovação do usuário.

## Regra Dois: antes de mexer no frontend, leia `frontend/GEMINI.md` ou `frontend/CLAUDE.md`

O frontend tem suas próprias regras, arquitetura e fluxo. Leia `frontend/GEMINI.md` (Gemini / Antigravity) ou `frontend/CLAUDE.md` (Claude / demais agentes) antes de qualquer alteração.

## Regra Três: não misture backend e frontend na mesma tarefa

- Se for frontend → só mexa no frontend
- Se for backend → só mexa no backend
- Se for ambos → divida a tarefa em duas

## Regra Quatro: não invente componentes, endpoints ou stores

Todos os componentes, endpoints e stores estão mapeados em `CLAUDE.md` / `GEMINI.md`. Se algo não estiver mapeado, ele **não existe**.

## Regra Cinco: quando mudar, atualize os mapas sincronizados

Após qualquer mudança (mesmo que pequena), atualize `CLAUDE.md` e `GEMINI.md` (e, se afetar padrões do frontend, `frontend/CLAUDE.md` e `frontend/GEMINI.md`) para refletir a mudança. O mapa deve ser a documentação viva do projeto.

---

## Boas práticas

### Para tarefas pequenas (uma rota, um endpoint, um componente)

1. Verifique o mapa: o que precisa ser alterado?
2. Leia apenas os arquivos indicados no mapa
3. Faça a alteração
4. Atualize o mapa (`CLAUDE.md` e `GEMINI.md`): adicione a alteração no local correto
5. Teste a mudança
6. Confirme a conclusão

### Para tarefas maiores (uma tela completa, uma feature)

1. Verifique o mapa: o que precisa ser alterado?
2. Leia todos os arquivos indicados no mapa
3. Faça todas as alterações necessárias
4. Atualize o mapa (`CLAUDE.md` e `GEMINI.md`): adicione todas as mudanças no local correto
5. Teste a mudança
6. Confirme a conclusão

---

## Resumo da hierarquia de leitura

```mermaid
graph TD
    A["CLAUDE.md / GEMINI.md (raiz)"] --> B["backend/CLAUDE.md"]
    A --> C["frontend/CLAUDE.md / frontend/GEMINI.md"]
```

1. **Sempre leia `GEMINI.md` ou `CLAUDE.md` primeiro** (se `GEMINI.md` já estiver carregado, não releia `CLAUDE.md`)
2. Se for backend → leia `backend/CLAUDE.md`
3. Se for frontend → leia `frontend/GEMINI.md` ou `frontend/CLAUDE.md`
4. Faça a alteração
5. **Sempre atualize `CLAUDE.md` e `GEMINI.md` juntos**

---

## Quando pedir ajuda ao usuário

- Antes de alterar `CLAUDE.md` / `GEMINI.md`
- Se encontrar arquivos não mapeados
- Se encontrar inconsistências no mapa
- Se precisar fazer mudanças fora do escopo mapeado
- Se não tiver certeza de qual arquivo alterar
