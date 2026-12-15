# Guia de Publicação — Mangaba.AI (4 Bibliotecas)

A pasta `mangaba-ai/` já está estruturada como repositório único pronto para publicação nas bibliotecas de plugins do **Google Antigravity**, **VS Code**, **Claude Code** e **OpenAI Codex CLI**.

---

## Passo 0 — Publicar o repositório no GitHub (base para todas as plataformas)

1. Crie um repositório público no GitHub (ex.: `https://github.com/<SEU-USUARIO>/mangaba-ai`).
2. Atualize `"publisher"` e `"repository.url"` em `vscode-extension/package.json` com seus dados reais.
3. Envie o conteúdo da pasta `mangaba-ai/` para o repositório:
   ```bash
   cd mangaba-ai
   git init
   git add .
   git commit -m "feat: release Mangaba.AI v1.0.0 multi-platform plugin"
   git branch -M main
   git remote add origin https://github.com/<SEU-USUARIO>/mangaba-ai.git
   git push -u origin main
   ```

---

## 1. Google Antigravity (Plugin / Marketplace)
- Os arquivos na raiz (`plugin.json`, `mcp_config.json`, `skills/mangaba-ai/SKILL.md`, `mcp/server.mjs`, `assets/logo.png`) seguem exatamente a especificação de plugins do Antigravity.
- **Instalação direta por usuários:** clonar/extrair em `~/.gemini/config/plugins/mangaba-ai/` (Windows: `%USERPROFILE%\.gemini\config\plugins\mangaba-ai\`).
- **Listagem no Marketplace oficial do Antigravity:** submeta a URL do repositório GitHub público no processo de submissão de parceiros/comunidade do Antigravity Agent Marketplace.

---

## 2. VS Code Marketplace (e Open VSX)
1. Crie um **Publisher ID** em [marketplace.visualstudio.com/manage](https://marketplace.visualstudio.com/manage) e gere um Personal Access Token (PAT) no Azure DevOps com escopo `Marketplace (Manage)`.
2. Atualize `"publisher"` em `vscode-extension/package.json`.
3. Empacote e publique:
   ```bash
   cd vscode-extension
   npx @vscode/vsce package          # gera mangaba-ai-1.0.0.vsix (instalável offline)
   npx @vscode/vsce login <SEU-PUBLISHER-ID>
   npx @vscode/vsce publish
   ```
4. *(Opcional — Cursor, Windsurf, VSCodium)* Publique também no Open VSX:
   ```bash
   npx ovsx publish mangaba-ai-1.0.0.vsix -p <SEU-OVSX-TOKEN>
   ```

---

## 3. Claude Code Plugin Marketplace
- Os arquivos `.claude-plugin/marketplace.json`, `.claude-plugin/plugin.json` e `.mcp.json` já estão prontos na raiz do repositório.
- Assim que o repositório estiver público no GitHub, **qualquer usuário do Claude Code** instala com dois comandos:
  ```text
  /plugin marketplace add <SEU-USUARIO>/mangaba-ai
  /plugin install mangaba-ai
  ```

---

## 4. OpenAI Codex CLI
- O Codex CLI carrega provedores e servidores MCP via `~/.codex/config.toml` e skills via `.agents/skills/` ou `~/.codex/skills/`.
- **Instalação por usuários:**
  1. Copie `codex/config.toml.example` para `~/.codex/config.toml` ajustando o caminho de `mcp/server.mjs`.
  2. Copie `skills/mangaba-ai/` para `~/.codex/skills/mangaba-ai/`.
  3. Defina `MANGABA_API_KEY` no ambiente (ou use o instalador `MangabaRouterSetup.exe` no Windows).
