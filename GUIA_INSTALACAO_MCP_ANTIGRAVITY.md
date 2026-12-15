# Guia de Instalação: Mangaba Router no MCP do Google Antigravity

Este guia mostra como integrar o gateway de IA **Mangaba Router** (`https://mangabarouter.store/v1`) ao **Google Antigravity** usando um servidor **MCP (Model Context Protocol)** local em Node.js, sem dependências externas (`npm install` não é necessário).

---

## O que esta integração oferece

Após a configuração, o agente do Antigravity ganha acesso direto a 6 ferramentas MCP:

| Ferramenta | Endpoint | Descrição |
| :--- | :--- | :--- |
| `list_models` | `GET /v1/models` | Lista os modelos de IA disponíveis na sua conta do Mangaba Router. |
| `chat_completion` | `POST /v1/chat/completions` | Envia prompts ou histórico no formato **OpenAI Chat Completions**. |
| `openai_responses` | `POST /v1/responses` | Chama a **OpenAI Responses API** (`input` + `instructions` opcional). |
| `anthropic_messages` | `POST /v1/messages` | Chama a **Anthropic Messages API** (`x-api-key` + `anthropic-version: 2023-06-01`). |
| `create_embeddings` | `POST /v1/embeddings` | Gera vetores de embeddings para um texto ou lista de textos. |
| `rerank` | `POST /v1/rerank` | Reordena documentos por relevância para uma consulta (RAG). |

---

## Pré-requisitos

1. **Google Antigravity** instalado.
2. **Node.js 18 ou superior** disponível no `PATH` (verifique com `node -v` no terminal).
3. Uma conta no [Mangaba Router](https://mangabarouter.store/console/onboarding) e uma **chave de API** gerada no painel.

> **Segurança:** utilize apenas a **chave de API** (`Bearer`). Nunca informe ou armazene e-mail e senha de login do console em arquivos de configuração ou prompts.

---

## Instalação Automática (Windows — Recomendada)

Se você usa Windows, o instalador automatiza todo o processo: verifica o Node.js 18+, pede sua chave de API de forma oculta, salva no cofre criptografado (DPAPI + ACL NTFS), cria todos os arquivos do plugin no Antigravity e testa o servidor MCP e a conexão.

1. Dê um duplo clique em `instalar.bat` **ou** execute no PowerShell:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-mangaba-router.ps1
   ```
2. Cole sua chave da API do Mangaba Router quando solicitado e pressione `Enter`.
3. Reinicie o Google Antigravity e teste no chat: *"Liste os modelos disponíveis no Mangaba Router"*.

Se preferir fazer a instalação manualmente (ou estiver no macOS/Linux), siga as opções abaixo.

---

## Opção A — Instalação Manual como Plugin do Antigravity

Instalar como plugin agrupa o servidor MCP, a skill de instruções e o script de credenciais em uma única pasta gerenciável pelo Antigravity.

### 1. Crie a estrutura de pastas do plugin

Crie a pasta `mangaba-router` dentro do diretório global de plugins do Antigravity:

- **Windows:** `%USERPROFILE%\.gemini\config\plugins\mangaba-router\`
- **macOS / Linux:** `~/.gemini/config/plugins/mangaba-router/`

Estrutura final esperada:

```text
mangaba-router/
├── plugin.json
├── mcp_config.json
├── mcp/
│   └── server.mjs
├── scripts/
│   └── set-key.ps1          # (Windows — armazenamento criptografado com DPAPI)
└── skills/
    └── mangaba-router/
        └── SKILL.md         # (Opcional — orienta o agente a usar as ferramentas)
```

### 2. Crie o arquivo `plugin.json`

```json
{
  "name": "mangaba-router",
  "displayName": "Mangaba Router",
  "version": "1.0.0",
  "description": "Integração com o gateway de IA Mangaba Router (compatível com OpenAI) via servidor MCP local para listar modelos, executar chat completions e gerar embeddings.",
  "homepage": "https://mangabarouter.store/console/onboarding",
  "suggestedPrompts": [
    "Liste os modelos disponíveis no Mangaba Router",
    "Peça uma segunda opinião ao Mangaba Router sobre este código",
    "Gere embeddings de texto usando o Mangaba Router"
  ]
}
```

### 3. Crie o arquivo `mcp_config.json`

```json
{
  "mcpServers": {
    "mangaba-router": {
      "command": "node",
      "type": "stdio",
      "args": [
        "${PLUGIN_ROOT}/mcp/server.mjs"
      ],
      "env": {
        "MANGABA_BASE_URL": "https://mangabarouter.store/v1"
      }
    }
  }
}
```

### 4. Crie o servidor MCP `mcp/server.mjs`

Este servidor usa apenas módulos nativos do Node.js (`node:child_process`, `node:fs`, `node:path`, `node:readline` e `fetch` nativo) e mascara automaticamente qualquer token em mensagens de erro.

```javascript
#!/usr/bin/env node
/**
 * Mangaba Router MCP Server (stdio, JSON-RPC 2.0, zero external dependencies).
 * Security:
 * - Reads API key from process.env.MANGABA_API_KEY or Windows DPAPI vault
 *   (%LOCALAPPDATA%\mangaba-router\api_key.dpapi, encrypted per-user).
 * - Never stores or uses console email/password.
 * - Redacts tokens/Bearer headers from all error messages before returning.
 */
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import readline from "node:readline";

const SERVER_INFO = { name: "mangaba-router", version: "1.1.0" };
const DEFAULT_BASE_URL = "https://mangabarouter.store/v1";
const REQUEST_TIMEOUT_MS = 60_000;

let cachedApiKey = null;

function getDpapiFilePath() {
  const localAppData = process.env.LOCALAPPDATA;
  return localAppData ? path.join(localAppData, "mangaba-router", "api_key.dpapi") : "";
}

function readDpapiApiKey() {
  if (process.platform !== "win32") return "";
  const filePath = getDpapiFilePath();
  if (!filePath || !fs.existsSync(filePath)) return "";

  const psScript = [
    "Add-Type -AssemblyName System.Security",
    "$b64 = [IO.File]::ReadAllText($env:MANGABA_DPAPI_FILE).Trim()",
    "$enc = [Convert]::FromBase64String($b64)",
    "$dec = [Security.Cryptography.ProtectedData]::Unprotect($enc, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)",
    "[Console]::Out.Write([Text.Encoding]::UTF8.GetString($dec))",
  ].join("; ");

  try {
    const out = execFileSync(
      "powershell.exe",
      ["-NoProfile", "-NonInteractive", "-Command", psScript],
      {
        encoding: "utf8",
        windowsHide: true,
        env: { ...process.env, MANGABA_DPAPI_FILE: filePath },
        stdio: ["ignore", "pipe", "ignore"],
      }
    );
    return out.trim();
  } catch {
    return "";
  }
}

function resolveApiKey() {
  if (cachedApiKey) return cachedApiKey;
  const fromEnv = process.env.MANGABA_API_KEY?.trim();
  if (fromEnv) {
    cachedApiKey = fromEnv;
    return cachedApiKey;
  }
  const fromDpapi = readDpapiApiKey();
  if (fromDpapi) {
    cachedApiKey = fromDpapi;
    return cachedApiKey;
  }
  return "";
}

function redactSecrets(text, apiKey = "") {
  let safe = String(text ?? "");
  if (apiKey) safe = safe.split(apiKey).join("[REDACTED]");
  safe = safe.replace(/Bearer\s+[A-Za-z0-9._-]+/gi, "Bearer [REDACTED]");
  safe = safe.replace(/\bmr-[a-f0-9]{16,}\b/gi, "[REDACTED]");
  return safe;
}

function getBaseUrl() {
  return (process.env.MANGABA_BASE_URL || DEFAULT_BASE_URL).replace(/\/+$/, "");
}

async function mangabaFetch(endpointPath, options = {}) {
  const apiKey = resolveApiKey();
  if (!apiKey) {
    throw new Error(
      "Chave da API não encontrada. Configure MANGABA_API_KEY ou execute scripts/set-key.ps1 (Windows DPAPI)."
    );
  }

  const url = `${getBaseUrl()}${endpointPath}`;
  let res;
  try {
    res = await fetch(url, {
      ...options,
      headers: {
        Authorization: `Bearer ${apiKey}`,
        "Content-Type": "application/json",
        ...(options.headers || {}),
      },
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    });
  } catch (err) {
    throw new Error(`Falha de rede no Mangaba Router: ${redactSecrets(err.message, apiKey)}`);
  }

  const text = await res.text();
  let data;
  try {
    data = text ? JSON.parse(text) : {};
  } catch {
    data = { raw: text };
  }

  if (!res.ok) {
    const msg = data?.error?.message || data?.message || text || res.statusText;
    throw new Error(`Mangaba Router HTTP ${res.status}: ${redactSecrets(msg, apiKey)}`);
  }
  return data;
}

const TOOLS = [
  {
    name: "list_models",
    description: "Lista os modelos de IA disponíveis na sua conta do Mangaba Router (GET /v1/models).",
    inputSchema: {
      type: "object",
      properties: {},
      additionalProperties: false,
    },
  },
  {
    name: "chat_completion",
    description:
      "Envia um prompt ou lista de mensagens para um modelo no Mangaba Router (POST /v1/chat/completions).",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo (ex.: mangaba-titan). Use list_models para ver os disponíveis.",
        },
        prompt: {
          type: "string",
          description: "Prompt simples do usuário (alternativa a messages).",
        },
        system: {
          type: "string",
          description: "Instrução de sistema opcional (usada quando prompt é fornecido).",
        },
        messages: {
          type: "array",
          description: "Lista de mensagens no formato OpenAI [{role, content}].",
          items: {
            type: "object",
            properties: {
              role: { type: "string", enum: ["system", "user", "assistant"] },
              content: { type: "string" },
            },
            required: ["role", "content"],
          },
        },
        temperature: { type: "number", description: "Temperatura de amostragem (0 a 2)." },
        max_tokens: { type: "integer", description: "Limite máximo de tokens na resposta." },
      },
      required: ["model"],
      additionalProperties: false,
    },
  },
  {
    name: "create_embeddings",
    description: "Gera vetores de embeddings via Mangaba Router (POST /v1/embeddings).",
    inputSchema: {
      type: "object",
      properties: {
        model: { type: "string", description: "ID do modelo de embedding." },
        input: {
          oneOf: [
            { type: "string" },
            { type: "array", items: { type: "string" } },
          ],
          description: "Texto ou lista de textos para gerar embeddings.",
        },
      },
      required: ["model", "input"],
      additionalProperties: false,
    },
  },
];

async function handleToolCall(name, args = {}) {
  if (name === "list_models") {
    const data = await mangabaFetch("/models", { method: "GET" });
    return { content: [{ type: "text", text: JSON.stringify(data, null, 2) }] };
  }

  if (name === "chat_completion") {
    if (!args.model || typeof args.model !== "string") {
      throw new Error("Parâmetro obrigatório 'model' ausente ou inválido.");
    }
    let messages = Array.isArray(args.messages) ? args.messages : null;
    if (!messages) {
      if (typeof args.prompt !== "string" || !args.prompt.trim()) {
        throw new Error("Informe 'prompt' ou 'messages'.");
      }
      messages = [];
      if (typeof args.system === "string" && args.system.trim()) {
        messages.push({ role: "system", content: args.system });
      }
      messages.push({ role: "user", content: args.prompt });
    }

    const payload = { model: args.model, messages };
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    if (typeof args.max_tokens === "number") payload.max_tokens = args.max_tokens;

    const data = await mangabaFetch("/chat/completions", {
      method: "POST",
      body: JSON.stringify(payload),
    });

    const reply = data?.choices?.[0]?.message?.content;
    const output =
      typeof reply === "string"
        ? `${reply}\n\n---\nmodel: ${data.model || args.model} | usage: ${JSON.stringify(data.usage || {})}`
        : JSON.stringify(data, null, 2);

    return { content: [{ type: "text", text: output }] };
  }

  if (name === "create_embeddings") {
    if (!args.model || args.input === undefined) {
      throw new Error("Parâmetros obrigatórios 'model' e 'input' são necessários.");
    }
    const data = await mangabaFetch("/embeddings", {
      method: "POST",
      body: JSON.stringify({ model: args.model, input: args.input }),
    });
    return { content: [{ type: "text", text: JSON.stringify(data, null, 2) }] };
  }

  throw new Error(`Ferramenta desconhecida: ${name}`);
}

function send(message) {
  process.stdout.write(`${JSON.stringify(message)}\n`);
}

async function handleRequest(req) {
  const { id, method, params } = req;

  if (method === "notifications/initialized" || method === "notifications/cancelled") {
    return;
  }

  try {
    if (method === "initialize") {
      return send({
        jsonrpc: "2.0",
        id,
        result: {
          protocolVersion: params?.protocolVersion || "2024-11-05",
          capabilities: { tools: {} },
          serverInfo: SERVER_INFO,
        },
      });
    }

    if (method === "ping") {
      return send({ jsonrpc: "2.0", id, result: {} });
    }

    if (method === "tools/list") {
      return send({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
    }

    if (method === "tools/call") {
      try {
        const result = await handleToolCall(params?.name, params?.arguments);
        return send({ jsonrpc: "2.0", id, result });
      } catch (err) {
        return send({
          jsonrpc: "2.0",
          id,
          result: {
            content: [{ type: "text", text: `Erro: ${redactSecrets(err.message, cachedApiKey || "")}` }],
            isError: true,
          },
        });
      }
    }

    if (id !== undefined) {
      send({
        jsonrpc: "2.0",
        id,
        error: { code: -32601, message: `Method not found: ${method}` },
      });
    }
  } catch (err) {
    if (id !== undefined) {
      send({
        jsonrpc: "2.0",
        id,
        error: { code: -32603, message: redactSecrets(err.message || "Internal error", cachedApiKey || "") },
      });
    }
  }
}

const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
rl.on("line", (line) => {
  const trimmed = line.trim();
  if (!trimmed) return;
  let parsed;
  try {
    parsed = JSON.parse(trimmed);
  } catch {
    return;
  }
  handleRequest(parsed);
});
```

### 5. (Opcional) Crie a skill `skills/mangaba-router/SKILL.md`

Este arquivo ensina o Antigravity quando e como acionar as ferramentas do Mangaba Router:

```markdown
---
name: mangaba-router
description: Chama modelos de IA do Mangaba Router (https://mangabarouter.store/v1) via MCP para listar modelos disponíveis, executar chat completions e gerar embeddings. Use quando o usuário pedir para consultar modelos do Mangaba Router, obter segunda opinião ou gerar embeddings pela API da Mangaba.
---

# Mangaba Router

Use as ferramentas do servidor MCP `mangaba-router_mangaba-router` para interagir com o gateway Mangaba Router:

- `list_models`: liste primeiro os modelos disponíveis quando o usuário não especificar um ID exato de modelo.
- `chat_completion`: envie `model` + `prompt` (com `system` opcional) ou `messages` no formato OpenAI.
- `create_embeddings`: gere embeddings enviando `model` e `input` (string ou array de strings).

## Segurança e Autenticação
- **Nunca** leia, exiba, registre em log ou grave em arquivos a chave de API ou credenciais de login da conta.
- O servidor MCP lê a chave do cofre criptografado via Windows DPAPI (`%LOCALAPPDATA%\mangaba-router\api_key.dpapi`) ou de `process.env.MANGABA_API_KEY`.
- Credenciais de login do console (e-mail/senha) **nunca** devem ser armazenadas no plugin.
```

---

## Opção B — Instalação Direta via `mcp_config.json` Global (Sem Plugin)

Se preferir não criar um plugin completo, salve apenas o arquivo `server.mjs` em uma pasta local de sua escolha e registre o servidor diretamente no arquivo global de MCP do Antigravity:

- **Windows:** `%USERPROFILE%\.gemini\config\mcp_config.json`
- **macOS / Linux:** `~/.gemini/config/mcp_config.json`

Adicione a entrada `mangaba-router` dentro de `mcpServers`:

```json
{
  "mcpServers": {
    "mangaba-router": {
      "command": "node",
      "type": "stdio",
      "args": [
        "C:/Users/<SEU_USUARIO>/mcp-servers/mangaba-router/server.mjs"
      ],
      "env": {
        "MANGABA_BASE_URL": "https://mangabarouter.store/v1"
      }
    }
  }
}
```

> Em macOS/Linux, substitua o caminho em `args` por algo como `/Users/<SEU_USUARIO>/mcp-servers/mangaba-router/server.mjs` ou `/home/<SEU_USUARIO>/mcp-servers/mangaba-router/server.mjs`.

---

## Configurando a Chave de API com Segurança

O `server.mjs` procura a chave nesta ordem:
1. Variável de ambiente `MANGABA_API_KEY`.
2. Cofre criptografado **Windows DPAPI** em `%LOCALAPPDATA%\mangaba-router\api_key.dpapi`.

### Windows (Recomendado — Cofre DPAPI criptografado por usuário)

Crie o script `scripts/set-key.ps1` com o conteúdo abaixo:

```powershell
# Salva ou rotaciona a chave da API do Mangaba Router criptografada com Windows DPAPI (CurrentUser).
# A chave é digitada de forma oculta (não vai para o histórico do terminal nem para o chat).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security

$secure = Read-Host -Prompt 'Cole a nova chave da API do Mangaba Router' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
  $plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr).Trim()
} finally {
  [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if (-not $plain) {
  throw 'Chave vazia. Operação cancelada.'
}

$vaultDir = Join-Path $env:LOCALAPPDATA 'mangaba-router'
New-Item -ItemType Directory -Path $vaultDir -Force | Out-Null
$vaultFile = Join-Path $vaultDir 'api_key.dpapi'

$bytes = [Text.Encoding]::UTF8.GetBytes($plain)
$encrypted = [Security.Cryptography.ProtectedData]::Protect(
  $bytes,
  $null,
  [Security.Cryptography.DataProtectionScope]::CurrentUser
)
[IO.File]::WriteAllText($vaultFile, [Convert]::ToBase64String($encrypted))

# Restringe permissão NTFS apenas ao usuário atual (pasta e arquivo)
$me = (whoami).Trim()
icacls $vaultDir /inheritance:r /grant:r "${me}:(OI)(CI)F" | Out-Null
icacls $vaultFile /inheritance:r /grant:r "${me}:F" | Out-Null

# Remove eventual variável em texto puro do ambiente do usuário
[Environment]::SetEnvironmentVariable('MANGABA_API_KEY', $null, 'User')

Write-Host "Chave salva com criptografia DPAPI em: $vaultFile" -ForegroundColor Green
```

Execute no PowerShell (a entrada fica oculta e não é salva no histórico):

```powershell
& "$env:USERPROFILE\.gemini\config\plugins\mangaba-router\scripts\set-key.ps1"
```

Para **rotacionar a chave** no futuro, basta executar o mesmo comando novamente.

### macOS / Linux (ou via Variável de Ambiente)

Defina `MANGABA_API_KEY` no perfil do seu shell (`~/.zshrc`, `~/.bashrc`, etc.) antes de iniciar o Antigravity:

```bash
export MANGABA_API_KEY="mr-sua-chave-aqui"
```

Como alternativa (menos recomendada, pois mantém a chave em texto puro no arquivo), você pode incluí-la no bloco `"env"` do `mcp_config.json` — desde que esse arquivo **nunca** seja versionado em Git nem compartilhado.

---

## Verificação e Teste

### 1. Recarregue o Antigravity

Reinicie o Antigravity (ou abra uma nova sessão) e verifique na interface:
- Acesse **Additional Options (`...`) > MCP Servers** e confirme que o servidor `mangaba-router` aparece ativo com as 6 ferramentas (`list_models`, `chat_completion`, `openai_responses`, `anthropic_messages`, `create_embeddings`, `rerank`).

### 2. Teste no chat do Antigravity

Experimente os prompts abaixo:

- **Listar modelos:**
  > "Liste os modelos disponíveis no Mangaba Router."
- **Segunda opinião / chat completion:**
  > "Use o Mangaba Router para revisar esta função e sugerir melhorias."
- **Embeddings:**
  > "Gere embeddings via Mangaba Router para a frase: 'Integração MCP no Antigravity'."

### 3. (Opcional) Teste rápido do protocolo MCP no terminal

Para validar se o `server.mjs` responde corretamente via `stdio` antes de abrir o Antigravity:

```powershell
'{"jsonrpc":"2.0","id":1,"method":"tools/list"}' | node "$env:USERPROFILE\.gemini\config\plugins\mangaba-router\mcp\server.mjs"
```

A saída deve ser um JSON contendo as definições de `list_models`, `chat_completion` e `create_embeddings`.

---

## Solução de Problemas

| Sintoma | Causa provável | Como resolver |
| :--- | :--- | :--- |
| `Chave da API não encontrada` | Variável `MANGABA_API_KEY` vazia e arquivo `api_key.dpapi` ausente. | Execute `scripts/set-key.ps1` (Windows) ou exporte `MANGABA_API_KEY` (macOS/Linux) e reinicie o Antigravity. |
| Servidor não inicia | `node` não está no `PATH` ou versão < 18. | Instale Node.js 18+ e confira `node -v`. |
| `Mangaba Router HTTP 401` ou `403` | Chave inválida, revogada ou sem permissão para o modelo. | Gere uma nova chave no console do Mangaba Router e atualize com `scripts/set-key.ps1`. |
| Plugin/MCP não aparece | Caminho do arquivo incorreto ou JSON inválido. | Valide a sintaxe JSON de `plugin.json` e `mcp_config.json` e confirme o caminho exato em `~/.gemini/config/`. |
| Timeout após 60 segundos | Modelo demorou mais de 60s para responder. | Tente um modelo mais rápido ou ajuste `REQUEST_TIMEOUT_MS` em `mcp/server.mjs`. |
