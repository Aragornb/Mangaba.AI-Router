<#
.SYNOPSIS
    Instalador automático do plugin Mangaba Router (MCP) para o Google Antigravity (Windows).
.DESCRIPTION
    Solicita a chave da API de forma oculta, armazena criptografada via Windows DPAPI
    com ACL restrita ao usuário atual, instala todos os arquivos do plugin no Antigravity
    e valida o servidor MCP e a conexão com a API.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.gemini\config\plugins\mangaba-router'),
    [string]$VaultDir = (Join-Path $env:LOCALAPPDATA 'mangaba-router'),
    [string]$BaseUrl = 'https://mangabarouter.store/v1',
    [securestring]$ApiKey,
    [switch]$SkipConnectionTest
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security

$Utf8NoBom = [Text.UTF8Encoding]::new($false)

function Write-Step([string]$Message) {
    Write-Host "`n==> $Message" -ForegroundColor Cyan
}

function Write-Ok([string]$Message) {
    Write-Host "  [OK] $Message" -ForegroundColor Green
}

function Write-Warn([string]$Message) {
    Write-Host "  [AVISO] $Message" -ForegroundColor Yellow
}

function Write-Utf8File([string]$Path, [string]$Content) {
    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    [IO.File]::WriteAllText($Path, $Content, $Utf8NoBom)
}

function Redact-Secret([string]$Text, [string]$Secret) {
    if (-not $Text) { return '' }
    $safe = $Text
    if ($Secret) { $safe = $safe.Replace($Secret, '[REDACTED]') }
    $safe = [regex]::Replace($safe, 'Bearer\s+[A-Za-z0-9._-]+', 'Bearer [REDACTED]', 'IgnoreCase')
    $safe = [regex]::Replace($safe, '\bmr-[a-f0-9]{16,}\b', '[REDACTED]', 'IgnoreCase')
    return $safe
}

Write-Host '============================================================' -ForegroundColor DarkCyan
Write-Host '  Instalador Mangaba Router (MCP) para Google Antigravity   ' -ForegroundColor White
Write-Host '============================================================' -ForegroundColor DarkCyan

# 1. Validar Node.js 18+
Write-Step 'Verificando pré-requisitos (Node.js 18+)...'
$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if (-not $nodeCmd) {
    throw 'Node.js não encontrado no PATH. Instale o Node.js 18+ em https://nodejs.org/ e execute o instalador novamente.'
}

$nodeVersionRaw = (& node -v 2>$null).Trim()
if ($nodeVersionRaw -notmatch '^v(\d+)\.') {
    throw "Não foi possível identificar a versão do Node.js (saída: '$nodeVersionRaw')."
}
$nodeMajor = [int]$Matches[1]
if ($nodeMajor -lt 18) {
    throw "Node.js $nodeVersionRaw encontrado, mas é necessário Node.js 18 ou superior (https://nodejs.org/)."
}
Write-Ok "Node.js $nodeVersionRaw detectado."

# 2. Solicitar chave da API com entrada oculta
Write-Step 'Configurando credencial da API...'
if ($ApiKey) {
    $secureKey = $ApiKey
} else {
    Write-Host '  Obtenha sua chave em: https://mangabarouter.store/console/onboarding' -ForegroundColor Gray
    Write-Host '  (A digitação fica oculta e não é salva no histórico do terminal.)' -ForegroundColor Gray
    $secureKey = Read-Host -Prompt 'Cole sua chave da API do Mangaba Router' -AsSecureString
}
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureKey)
$apiKeyPlain = ''
try {
    $apiKeyPlain = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr).Trim()
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if (-not $apiKeyPlain) {
    throw 'Chave vazia. Instalação cancelada.'
}

# 3. Salvar chave criptografada via Windows DPAPI + ACL NTFS
Write-Step 'Salvando chave criptografada (Windows DPAPI)...'
New-Item -ItemType Directory -Path $VaultDir -Force | Out-Null
$vaultFile = Join-Path $VaultDir 'api_key.dpapi'

$keyBytes = [Text.Encoding]::UTF8.GetBytes($apiKeyPlain)
$encrypted = [Security.Cryptography.ProtectedData]::Protect(
    $keyBytes,
    $null,
    [Security.Cryptography.DataProtectionScope]::CurrentUser
)
[Array]::Clear($keyBytes, 0, $keyBytes.Length)
Write-Utf8File -Path $vaultFile -Content ([Convert]::ToBase64String($encrypted))

$me = (whoami).Trim()
icacls $VaultDir /inheritance:r /grant:r "${me}:(OI)(CI)F" | Out-Null
icacls $vaultFile /inheritance:r /grant:r "${me}:F" | Out-Null

# Remove eventual variável MANGABA_API_KEY em texto puro do ambiente do usuário (apenas no cofre padrão)
$defaultVaultDir = Join-Path $env:LOCALAPPDATA 'mangaba-router'
if ($VaultDir.TrimEnd('\') -ieq $defaultVaultDir.TrimEnd('\')) {
    [Environment]::SetEnvironmentVariable('MANGABA_API_KEY', $null, 'User')
}
Write-Ok "Chave criptografada salva em: $vaultFile"

# 4. Criar arquivos do plugin do Antigravity
Write-Step "Instalando plugin em: $InstallDir"

$cleanBaseUrl = $BaseUrl.Trim().TrimEnd('/')

$pluginJson = @'
{
  "name": "mangaba-router",
  "displayName": "Mangaba Router",
  "version": "1.1.0",
  "description": "Integração com o gateway de IA Mangaba Router (compatível com OpenAI e Anthropic) via servidor MCP local para listar modelos, chat completions, Responses API, Anthropic Messages, embeddings e rerank.",
  "homepage": "https://mangabarouter.store/console/onboarding",
  "suggestedPrompts": [
    "Liste os modelos disponíveis no Mangaba Router",
    "Peça uma segunda opinião ao Mangaba Router sobre este código",
    "Gere embeddings ou reordene documentos com rerank usando o Mangaba Router"
  ]
}
'@

$mcpConfigJson = @'
{
  "mcpServers": {
    "mangaba-router": {
      "command": "node",
      "type": "stdio",
      "args": [
        "${PLUGIN_ROOT}/mcp/server.mjs"
      ],
      "env": {
        "MANGABA_BASE_URL": "__BASE_URL__"
      }
    }
  }
}
'@.Replace('__BASE_URL__', $cleanBaseUrl)

$gitignoreContent = @'
*.dpapi
*.key
.env
.env.*
'@

$serverMjs = @'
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

const SERVER_INFO = { name: "mangaba-router", version: "1.2.0" };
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
      "Chave da API não encontrada. Execute o script scripts/set-key.ps1 do plugin para gravá-la criptografada via Windows DPAPI."
    );
  }

  const { authMode = "bearer", headers: extraHeaders = {}, ...fetchOptions } = options;
  const authHeaders =
    authMode === "anthropic"
      ? { "x-api-key": apiKey, "anthropic-version": "2023-06-01" }
      : { Authorization: `Bearer ${apiKey}` };

  const url = `${getBaseUrl()}${endpointPath}`;
  let res;
  try {
    res = await fetch(url, {
      ...fetchOptions,
      headers: {
        ...authHeaders,
        "Content-Type": "application/json",
        ...extraHeaders,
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
      "Envia um prompt ou lista de mensagens no formato OpenAI Chat Completions (POST /v1/chat/completions).",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo (ex.: mangaba-coder, mangaba-titan). Use list_models para ver os disponíveis.",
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
    name: "openai_responses",
    description:
      "Chama a OpenAI Responses API no Mangaba Router (POST /v1/responses).",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo (ex.: mangaba-coder, mangaba-fast).",
        },
        input: {
          type: "string",
          description: "Texto de entrada para o modelo.",
        },
        instructions: {
          type: "string",
          description: "Instrução de sistema opcional.",
        },
        temperature: { type: "number", description: "Temperatura de amostragem (0 a 2)." },
        max_output_tokens: { type: "integer", description: "Limite máximo de tokens na resposta." },
      },
      required: ["model", "input"],
      additionalProperties: false,
    },
  },
  {
    name: "anthropic_messages",
    description:
      "Chama a Anthropic Messages API no Mangaba Router (POST /v1/messages com x-api-key e anthropic-version).",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo (ex.: mangaba-coder, mangaba-fast).",
        },
        prompt: {
          type: "string",
          description: "Prompt simples do usuário (alternativa a messages).",
        },
        system: {
          type: "string",
          description: "Instrução de sistema opcional (enviada no campo system de topo).",
        },
        messages: {
          type: "array",
          description: "Lista de mensagens no formato Anthropic [{role, content}].",
          items: {
            type: "object",
            properties: {
              role: { type: "string", enum: ["user", "assistant"] },
              content: { type: "string" },
            },
            required: ["role", "content"],
          },
        },
        max_tokens: {
          type: "integer",
          description: "Limite máximo de tokens na resposta (padrão: 1024).",
        },
        temperature: { type: "number", description: "Temperatura de amostragem (0 a 1)." },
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
        model: { type: "string", description: "ID do modelo de embedding (ex.: Mangaba-embed, mangaba-embed-pro)." },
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
  {
    name: "rerank",
    description: "Reordena documentos por relevância para uma consulta (POST /v1/rerank).",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo de rerank (padrão: Mangaba-rerank).",
        },
        query: { type: "string", description: "Consulta de busca." },
        documents: {
          type: "array",
          items: { type: "string" },
          description: "Lista de documentos a reordenar por relevância.",
        },
        top_n: { type: "integer", description: "Quantidade máxima de resultados retornados." },
      },
      required: ["query", "documents"],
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

  if (name === "openai_responses") {
    if (!args.model || typeof args.model !== "string") {
      throw new Error("Parâmetro obrigatório 'model' ausente ou inválido.");
    }
    if (typeof args.input !== "string" || !args.input.trim()) {
      throw new Error("Parâmetro obrigatório 'input' ausente ou inválido.");
    }

    const payload = { model: args.model, input: args.input };
    if (typeof args.instructions === "string" && args.instructions.trim()) {
      payload.instructions = args.instructions;
    }
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    if (typeof args.max_output_tokens === "number") payload.max_output_tokens = args.max_output_tokens;

    const data = await mangabaFetch("/responses", {
      method: "POST",
      body: JSON.stringify(payload),
    });

    const textParts =
      typeof data?.output_text === "string"
        ? data.output_text
        : Array.isArray(data?.output)
          ? data.output
              .flatMap((item) => (Array.isArray(item?.content) ? item.content : []))
              .map((part) => part?.text)
              .filter((t) => typeof t === "string")
              .join("\n")
          : "";

    const output = textParts
      ? `${textParts}\n\n---\nmodel: ${data.model || args.model} | usage: ${JSON.stringify(data.usage || {})}`
      : JSON.stringify(data, null, 2);

    return { content: [{ type: "text", text: output }] };
  }

  if (name === "anthropic_messages") {
    if (!args.model || typeof args.model !== "string") {
      throw new Error("Parâmetro obrigatório 'model' ausente ou inválido.");
    }
    let messages = Array.isArray(args.messages) ? args.messages : null;
    if (!messages) {
      if (typeof args.prompt !== "string" || !args.prompt.trim()) {
        throw new Error("Informe 'prompt' ou 'messages'.");
      }
      messages = [{ role: "user", content: args.prompt }];
    }

    const payload = {
      model: args.model,
      max_tokens: typeof args.max_tokens === "number" ? args.max_tokens : 1024,
      messages,
    };
    if (typeof args.system === "string" && args.system.trim()) payload.system = args.system;
    if (typeof args.temperature === "number") payload.temperature = args.temperature;

    const data = await mangabaFetch("/messages", {
      method: "POST",
      authMode: "anthropic",
      body: JSON.stringify(payload),
    });

    const reply = Array.isArray(data?.content)
      ? data.content
          .filter((block) => block?.type === "text" && typeof block?.text === "string")
          .map((block) => block.text)
          .join("\n")
      : "";

    const output = reply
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

  if (name === "rerank") {
    if (typeof args.query !== "string" || !args.query.trim()) {
      throw new Error("Parâmetro obrigatório 'query' ausente ou inválido.");
    }
    if (!Array.isArray(args.documents) || args.documents.length === 0) {
      throw new Error("Parâmetro obrigatório 'documents' deve ser uma lista não vazia.");
    }
    const payload = {
      model: typeof args.model === "string" && args.model.trim() ? args.model.trim() : "Mangaba-rerank",
      query: args.query,
      documents: args.documents,
    };
    if (typeof args.top_n === "number") payload.top_n = args.top_n;

    const data = await mangabaFetch("/rerank", {
      method: "POST",
      body: JSON.stringify(payload),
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
'@

$setKeyPs1 = @'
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
'@

$skillMd = @'
---
name: mangaba-router
description: Chama modelos de IA do Mangaba Router (https://mangabarouter.store/v1) via MCP para listar modelos disponíveis, executar OpenAI Chat Completions, OpenAI Responses, Anthropic Messages, embeddings e rerank. Use quando o usuário pedir para consultar modelos do Mangaba Router, obter segunda opinião, gerar embeddings ou reordenar documentos pela API da Mangaba.
---

# Mangaba Router

Use as ferramentas do servidor MCP `mangaba-router_mangaba-router` para interagir com o gateway Mangaba Router:

- `list_models`: liste primeiro os modelos disponíveis quando o usuário não especificar um ID exato de modelo (`GET /v1/models`).
- `chat_completion`: envie `model` + `prompt` (com `system` opcional) ou `messages` no formato OpenAI (`POST /v1/chat/completions`).
- `openai_responses`: envie `model` + `input` (com `instructions` opcional) na OpenAI Responses API (`POST /v1/responses`).
- `anthropic_messages`: envie `model` + `prompt` ou `messages` (com `system` e `max_tokens` opcionais) na Anthropic Messages API (`POST /v1/messages`).
- `create_embeddings`: gere embeddings enviando `model` e `input` (`POST /v1/embeddings`).
- `rerank`: reordene `documents` por relevância para `query` (`POST /v1/rerank`, padrão `Mangaba-rerank`).

## Segurança e Autenticação
- **Nunca** leia, exiba, registre em log ou grave em arquivos a chave de API ou credenciais de login da conta.
- O servidor MCP lê a chave exclusivamente do cofre criptografado via Windows DPAPI (`%LOCALAPPDATA%\mangaba-router\api_key.dpapi`, restrito ao usuário atual) ou de `process.env.MANGABA_API_KEY`.
- Credenciais de login do console (e-mail/senha) **nunca** devem ser armazenadas no plugin.
- Para rotacionar a chave sem expô-la no chat ou histórico, oriente o usuário a executar `scripts/set-key.ps1` no PowerShell.
'@

Write-Utf8File -Path (Join-Path $InstallDir 'plugin.json') -Content $pluginJson
Write-Utf8File -Path (Join-Path $InstallDir 'mcp_config.json') -Content $mcpConfigJson
Write-Utf8File -Path (Join-Path $InstallDir '.gitignore') -Content $gitignoreContent
Write-Utf8File -Path (Join-Path $InstallDir 'mcp\server.mjs') -Content $serverMjs
Write-Utf8File -Path (Join-Path $InstallDir 'scripts\set-key.ps1') -Content $setKeyPs1
Write-Utf8File -Path (Join-Path $InstallDir 'skills\mangaba-router\SKILL.md') -Content $skillMd

Write-Ok 'Arquivos do plugin gravados com sucesso.'

# 5. Verificação automática do servidor MCP (stdio)
Write-Step 'Validando o servidor MCP local (tools/list)...'
$serverPath = Join-Path $InstallDir 'mcp\server.mjs'
$mcpResponseRaw = '{"jsonrpc":"2.0","id":1,"method":"tools/list"}' | & node $serverPath 2>$null
if (-not $mcpResponseRaw) {
    throw 'O servidor MCP não respondeu ao teste tools/list.'
}
$mcpResponse = $mcpResponseRaw | ConvertFrom-Json
$toolNames = @($mcpResponse.result.tools | ForEach-Object { $_.name })
foreach ($expected in @('list_models', 'chat_completion', 'openai_responses', 'anthropic_messages', 'create_embeddings', 'rerank')) {
    if ($toolNames -notcontains $expected) {
        throw "Ferramenta MCP esperada ausente na resposta: $expected"
    }
}
Write-Ok ("Servidor MCP respondeu corretamente com as ferramentas: " + ($toolNames -join ', '))

# 6. Teste opcional de conexão com a API do Mangaba Router
if (-not $SkipConnectionTest) {
    Write-Step "Testando conexão com $cleanBaseUrl/models ..."
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $resp = Invoke-RestMethod -Uri "$cleanBaseUrl/models" -Method Get -Headers @{
            Authorization = "Bearer $apiKeyPlain"
        } -TimeoutSec 15
        $count = if ($resp.data) { @($resp.data).Count } else { 0 }
        Write-Ok "Conexão validada com sucesso! ($count modelo(s) disponível(is))."
    } catch {
        $safeMsg = Redact-Secret -Text $_.Exception.Message -Secret $apiKeyPlain
        Write-Warn "Não foi possível validar a conexão agora: $safeMsg"
        Write-Warn "A instalação foi concluída. Se a chave estiver incorreta, atualize depois executando: $InstallDir\scripts\set-key.ps1"
    }
}

# Limpa referência da chave em memória
$apiKeyPlain = $null

Write-Host "`n============================================================" -ForegroundColor Green
Write-Host '  Instalação concluída com sucesso!' -ForegroundColor Green
Write-Host '============================================================' -ForegroundColor Green
Write-Host "Plugin instalado em : $InstallDir"
Write-Host "Cofre criptografado : $vaultFile"
Write-Host "`nPróximos passos:" -ForegroundColor Cyan
Write-Host '  1. Reinicie (ou recarregue) o Google Antigravity.'
Write-Host '  2. Confira em Additional Options (...) > MCP Servers se "mangaba-router" aparece ativo.'
Write-Host '  3. Teste no chat: "Liste os modelos disponíveis no Mangaba Router"'
Write-Host ''
