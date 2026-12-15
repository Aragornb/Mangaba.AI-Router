# Mangaba.AI Router — Instalador e Plugin Multiplataforma

Instalador Windows (`.exe`), plugin MCP genérico e guia completo para integrar o **Mangaba.AI Router** (`https://mangabarouter.store/v1`) ao **Google Antigravity**, **GitHub Copilot (VS Code)**, **OpenAI Codex CLI** e **Claude Code** — com **`mangaba-auto`** configurado como orquestrador padrão.

> **Contribuição comunitária independente:** desenvolvido por **Breno Aragão** como contribuição gratuita à comunidade **mangaba.ai** (Rede Mangaba). Licença MIT.

---

## O que está incluído neste repositório

- **`MangabaRouterSetup.exe`** — Instalador gráfico Windows (arquivo único, sem dependências externas, identidade visual da Rede Mangaba):
  - Etapa obrigatória de **Termos de Uso e Transparência**.
  - Instalação automatizada para **Google Antigravity**, **GitHub Copilot (VS Code)**, **OpenAI Codex CLI** e **Claude Code**.
  - Armazenamento da chave de API criptografada com **Windows DPAPI** + ACL NTFS restrita ao usuário atual.
  - Teste de comunicação e validação automática com os agentes Mangaba (`mangaba-auto`, `mangaba-agente`, `mangaba-agente-rapido`, `mangaba-coder`, `mangaba-raciocinio`, `mangaba-titan`, `mangaba-fast`) e configuração de **`mangaba-auto`** como orquestrador padrão.
- **`mangaba-ai/`** — Pacote multiplataforma pronto para publicação nas bibliotecas de plugins de **Antigravity**, **VS Code Marketplace**, **Claude Code Plugin Marketplace** e **Codex CLI** (veja [mangaba-ai/PUBLISHING.md](./mangaba-ai/PUBLISHING.md)).
- **`install-mangaba-router.ps1` + `instalar.bat`** — Instalador PowerShell alternativo para o plugin do Google Antigravity.
- **`GUIA_INSTALACAO_MCP_ANTIGRAVITY.md`** — Guia passo a passo completo (automático e manual).
- **`installer-src/`** — Código-fonte C# (`MangabaRouterSetup.cs`), ícone multi-resolução (`mangaba.ico`) e payload embutido do instalador.

---

## Como usar rapidamente (Windows)

1. Baixe e execute **`MangabaRouterSetup.exe`**.
2. Leia e aceite os **Termos de Uso e Aviso Legal**.
3. Escolha as integrações desejadas (**Antigravity**, **GitHub Copilot**, **Codex CLI**, **Claude Code**).
4. Cole sua chave da API gerada em [mangabarouter.store/console/onboarding](https://mangabarouter.store/console/onboarding) e clique em **Testar chave e agentes Mangaba** (ou avance direto para **Instalar**).
5. Reinicie o Antigravity / VS Code ou abra um novo terminal para usar `codex-mangaba` e `claude-mangaba`.

---

## Licença

MIT — consulte [mangaba-ai/LICENSE](./mangaba-ai/LICENSE).
