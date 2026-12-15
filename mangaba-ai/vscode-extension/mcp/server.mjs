#!/usr/bin/env node
/**
 * Mangaba.AI Router MCP Server (stdio, JSON-RPC 2.0, zero external dependencies).
 * Security:
 * - Reads API key from process.env.MANGABA_API_KEY or Windows DPAPI vault
 *   (%LOCALAPPDATA%\mangaba-router\api_key.dpapi, encrypted per-user).
 * - Never stores or uses console email/password.
 * - Redacts tokens/Bearer headers from all error messages before returning.
 * - Uses mangaba-auto as default orchestrator model (MANGABA_DEFAULT_MODEL).
 */
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import readline from "node:readline";

const SERVER_INFO = { name: "mangaba-ai", version: "1.3.0" };
const DEFAULT_BASE_URL = "https://mangabarouter.store/v1";
const DEFAULT_ORCHESTRATOR_MODEL = (process.env.MANGABA_DEFAULT_MODEL || "mangaba-auto").trim();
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
      "Chave da API não encontrada. Configure MANGABA_API_KEY ou execute o instalador MangabaRouterSetup.exe / scripts/set-key.ps1 (Windows DPAPI)."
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
    throw new Error(`Falha de rede no Mangaba.AI: ${redactSecrets(err.message, apiKey)}`);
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
    throw new Error(`Mangaba.AI HTTP ${res.status}: ${redactSecrets(msg, apiKey)}`);
  }
  return data;
}

const TOOLS = [
  {
    name: "list_models",
    description: "Lista os modelos e agentes de IA disponíveis na sua conta do Mangaba.AI (GET /v1/models).",
    inputSchema: {
      type: "object",
      properties: {},
      additionalProperties: false,
    },
  },
  {
    name: "chat_completion",
    description:
      "Envia um prompt ou lista de mensagens no formato OpenAI Chat Completions (POST /v1/chat/completions). Usa mangaba-auto como orquestrador padrão.",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo/agente (padrão orquestrador: mangaba-auto). Use list_models para ver os disponíveis.",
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
      required: [],
      additionalProperties: false,
    },
  },
  {
    name: "openai_responses",
    description:
      "Chama a OpenAI Responses API no Mangaba.AI (POST /v1/responses). Usa mangaba-auto como orquestrador padrão.",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo/agente (padrão orquestrador: mangaba-auto).",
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
      required: ["input"],
      additionalProperties: false,
    },
  },
  {
    name: "anthropic_messages",
    description:
      "Chama a Anthropic Messages API no Mangaba.AI (POST /v1/messages com x-api-key e anthropic-version). Usa mangaba-auto como orquestrador padrão.",
    inputSchema: {
      type: "object",
      properties: {
        model: {
          type: "string",
          description: "ID do modelo/agente (padrão orquestrador: mangaba-auto).",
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
      required: [],
      additionalProperties: false,
    },
  },
  {
    name: "create_embeddings",
    description: "Gera vetores de embeddings via Mangaba.AI (POST /v1/embeddings).",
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
    const model = (typeof args.model === "string" && args.model.trim()) ? args.model.trim() : DEFAULT_ORCHESTRATOR_MODEL;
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

    const payload = { model, messages };
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    if (typeof args.max_tokens === "number") payload.max_tokens = args.max_tokens;

    const data = await mangabaFetch("/chat/completions", {
      method: "POST",
      body: JSON.stringify(payload),
    });

    const reply = data?.choices?.[0]?.message?.content;
    const output =
      typeof reply === "string"
        ? `${reply}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}`
        : JSON.stringify(data, null, 2);

    return { content: [{ type: "text", text: output }] };
  }

  if (name === "openai_responses") {
    const model = (typeof args.model === "string" && args.model.trim()) ? args.model.trim() : DEFAULT_ORCHESTRATOR_MODEL;
    if (typeof args.input !== "string" || !args.input.trim()) {
      throw new Error("Parâmetro obrigatório 'input' ausente ou inválido.");
    }

    const payload = { model, input: args.input };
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
      ? `${textParts}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}`
      : JSON.stringify(data, null, 2);

    return { content: [{ type: "text", text: output }] };
  }

  if (name === "anthropic_messages") {
    const model = (typeof args.model === "string" && args.model.trim()) ? args.model.trim() : DEFAULT_ORCHESTRATOR_MODEL;
    let messages = Array.isArray(args.messages) ? args.messages : null;
    if (!messages) {
      if (typeof args.prompt !== "string" || !args.prompt.trim()) {
        throw new Error("Informe 'prompt' ou 'messages'.");
      }
      messages = [{ role: "user", content: args.prompt }];
    }

    const payload = {
      model,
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
      ? `${reply}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}`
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
