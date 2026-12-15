# Mangaba.AI — Plugin Multiplataforma (MCP)

Plugin comunitário genérico para conectar **Google Antigravity**, **VS Code**, **OpenAI Codex CLI** e **Claude Code** ao gateway **Mangaba.AI** (`https://mangabarouter.store/v1`).

> Desenvolvido de forma independente por **Breno Aragão** como contribuição gratuita à comunidade **mangaba.ai**. Licença MIT.

## Ferramentas MCP incluídas (Node.js 18+, zero dependências)
- `list_models` (`GET /v1/models`)
- `chat_completion` (`POST /v1/chat/completions` — OpenAI Chat)
- `openai_responses` (`POST /v1/responses` — OpenAI Responses)
- `anthropic_messages` (`POST /v1/messages` — Anthropic Messages)
- `create_embeddings` (`POST /v1/embeddings`)
- `rerank` (`POST /v1/rerank`)

## Instalação por plataforma

### 1. Google Antigravity
Copie a pasta `mangaba-ai/` para `~/.gemini/config/plugins/mangaba-ai/` (Windows: `%USERPROFILE%\.gemini\config\plugins\mangaba-ai\`), configure sua chave e reinicie o Antigravity.

### 2. VS Code
Instale a extensão a partir de `vscode-extension/` (via VS Code Marketplace ou `.vsix`), abra a paleta de comandos (`Ctrl+Shift+P`) e execute **Mangaba.AI: Configurar Chave da API** (salva no `SecretStorage` criptografado do VS Code).

### 3. Claude Code
Após publicar este repositório no GitHub:
```text
/plugin marketplace add <SEU-USUARIO>/mangaba-ai
/plugin install mangaba-ai
```
Defina `MANGABA_API_KEY` no ambiente (ou use o cofre DPAPI no Windows com `scripts/set-key.ps1`).

### 4. OpenAI Codex CLI
Copie `codex/config.toml.example` para `~/.codex/config.toml` e exporte `MANGABA_API_KEY`.

## Publicação nas lojas e bibliotecas oficiais
Consulte [PUBLISHING.md](./PUBLISHING.md) para os comandos exatos de publicação em cada plataforma.
