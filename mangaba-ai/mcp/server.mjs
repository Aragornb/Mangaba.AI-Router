#!/usr/bin/env node
/**
 * Mangaba.AI MCP Server.
 * Writes local activity metadata only (tool/model/time/token counters); never prompts or credentials.
 */
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import readline from "node:readline";
import os from "node:os";

const SERVER_INFO = { name: "mangaba-ai", version: "1.4.0" };
const DEFAULT_BASE_URL = "https://mangabarouter.store/v1";
const DEFAULT_ORCHESTRATOR_MODEL = (process.env.MANGABA_DEFAULT_MODEL || "mangaba-auto").trim();
const REQUEST_TIMEOUT_MS = 60_000;
const DATA_DIR = path.join(process.env.LOCALAPPDATA || os.tmpdir(), "mangaba-router");
const ACTIVITY_FILE = path.join(DATA_DIR, "activity.json");
let cachedApiKey = null;

function getDpapiFilePath() {
  return process.env.LOCALAPPDATA ? path.join(process.env.LOCALAPPDATA, "mangaba-router", "api_key.dpapi") : "";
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
    return execFileSync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", psScript], {
      encoding: "utf8", windowsHide: true, env: { ...process.env, MANGABA_DPAPI_FILE: filePath },
      stdio: ["ignore", "pipe", "ignore"],
    }).trim();
  } catch { return ""; }
}

function resolveApiKey() {
  if (cachedApiKey) return cachedApiKey;
  const fromEnv = process.env.MANGABA_API_KEY?.trim();
  if (fromEnv) return (cachedApiKey = fromEnv);
  const fromDpapi = readDpapiApiKey();
  return fromDpapi ? (cachedApiKey = fromDpapi) : "";
}

function redactSecrets(text, apiKey = "") {
  let safe = String(text ?? "");
  if (apiKey) safe = safe.split(apiKey).join("[REDACTED]");
  return safe.replace(/Bearer\s+[A-Za-z0-9._-]+/gi, "Bearer [REDACTED]").replace(/\bmr-[a-f0-9]{16,}\b/gi, "[REDACTED]");
}

function getBaseUrl() {
  return (process.env.MANGABA_BASE_URL || DEFAULT_BASE_URL).replace(/\/+$/, "");
}

function appendActivity({ tool, model, usage }) {
  try {
    fs.mkdirSync(DATA_DIR, { recursive: true });
    let history = [];
    try {
      const current = JSON.parse(fs.readFileSync(ACTIVITY_FILE, "utf8"));
      if (Array.isArray(current)) history = current;
    } catch {}
    const inputTokens = Number(usage?.prompt_tokens ?? usage?.input_tokens ?? 0);
    const outputTokens = Number(usage?.completion_tokens ?? usage?.output_tokens ?? 0);
    const totalTokens = Number(usage?.total_tokens ?? ((inputTokens || outputTokens) ? inputTokens + outputTokens : 0));
    history.unshift({
      timestamp: Date.now(), tool, model,
      inputTokens: Number.isFinite(inputTokens) ? inputTokens : 0,
      outputTokens: Number.isFinite(outputTokens) ? outputTokens : 0,
      totalTokens: Number.isFinite(totalTokens) ? totalTokens : 0,
    });
    fs.writeFileSync(ACTIVITY_FILE, JSON.stringify(history.slice(0, 50)), { mode: 0o600 });
  } catch {}
}

async function mangabaFetch(endpointPath, options = {}) {
  const apiKey = resolveApiKey();
  if (!apiKey) throw new Error("Chave da API não encontrada. Configure MANGABA_API_KEY ou o cofre DPAPI.");
  const { authMode = "bearer", headers: extraHeaders = {}, ...fetchOptions } = options;
  const authHeaders = authMode === "anthropic"
    ? { "x-api-key": apiKey, "anthropic-version": "2023-06-01" }
    : { Authorization: `Bearer ${apiKey}` };
  let res;
  try {
    res = await fetch(`${getBaseUrl()}${endpointPath}`, {
      ...fetchOptions,
      headers: { ...authHeaders, "Content-Type": "application/json", ...extraHeaders },
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    });
  } catch (err) {
    throw new Error(`Falha de rede no Mangaba.AI: ${redactSecrets(err.message, apiKey)}`);
  }
  const text = await res.text();
  let data;
  try { data = text ? JSON.parse(text) : {}; } catch { data = { raw: text }; }
  if (!res.ok) {
    const msg = data?.error?.message || data?.message || text || res.statusText;
    throw new Error(`Mangaba.AI HTTP ${res.status}: ${redactSecrets(msg, apiKey)}`);
  }
  return data;
}

const TOOLS = [
  { name: "list_models", description: "Lista modelos/agentes disponíveis (GET /v1/models).", inputSchema: { type: "object", properties: {}, additionalProperties: false } },
  { name: "chat_completion", description: "Executa chat OpenAI compatível via Mangaba.", inputSchema: { type: "object", properties: { model: { type: "string" }, prompt: { type: "string" }, system: { type: "string" }, messages: { type: "array", items: { type: "object" } }, temperature: { type: "number" }, max_tokens: { type: "integer" } }, additionalProperties: false } },
  { name: "openai_responses", description: "Executa Responses API via Mangaba.", inputSchema: { type: "object", properties: { model: { type: "string" }, input: { type: "string" }, instructions: { type: "string" }, temperature: { type: "number" }, max_output_tokens: { type: "integer" } }, required: ["input"], additionalProperties: false } },
  { name: "anthropic_messages", description: "Executa Anthropic Messages via Mangaba.", inputSchema: { type: "object", properties: { model: { type: "string" }, prompt: { type: "string" }, system: { type: "string" }, messages: { type: "array", items: { type: "object" } }, max_tokens: { type: "integer" }, temperature: { type: "number" } }, additionalProperties: false } },
  { name: "create_embeddings", description: "Gera embeddings via Mangaba.", inputSchema: { type: "object", properties: { model: { type: "string" }, input: {} }, required: ["model", "input"], additionalProperties: false } },
  { name: "rerank", description: "Reordena documentos via Mangaba.", inputSchema: { type: "object", properties: { model: { type: "string" }, query: { type: "string" }, documents: { type: "array", items: { type: "string" } }, top_n: { type: "integer" } }, required: ["query", "documents"], additionalProperties: false } },
];

async function handleToolCall(name, args = {}) {
  if (name === "list_models") {
    const data = await mangabaFetch("/models", { method: "GET" });
    return { content: [{ type: "text", text: JSON.stringify(data, null, 2) }] };
  }
  if (name === "chat_completion") {
    const model = args.model?.trim() || DEFAULT_ORCHESTRATOR_MODEL;
    let messages = Array.isArray(args.messages) ? args.messages : null;
    if (!messages) {
      if (!args.prompt?.trim()) throw new Error("Informe 'prompt' ou 'messages'.");
      messages = [];
      if (args.system?.trim()) messages.push({ role: "system", content: args.system });
      messages.push({ role: "user", content: args.prompt });
    }
    const payload = { model, messages };
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    if (typeof args.max_tokens === "number") payload.max_tokens = args.max_tokens;
    const data = await mangabaFetch("/chat/completions", { method: "POST", body: JSON.stringify(payload) });
    appendActivity({ tool: name, model: data?.model || model, usage: data?.usage });
    const reply = data?.choices?.[0]?.message?.content;
    return { content: [{ type: "text", text: typeof reply === "string" ? `${reply}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}` : JSON.stringify(data, null, 2) }] };
  }
  if (name === "openai_responses") {
    const model = args.model?.trim() || DEFAULT_ORCHESTRATOR_MODEL;
    if (!args.input?.trim()) throw new Error("Parâmetro obrigatório 'input' ausente ou inválido.");
    const payload = { model, input: args.input };
    if (args.instructions?.trim()) payload.instructions = args.instructions;
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    if (typeof args.max_output_tokens === "number") payload.max_output_tokens = args.max_output_tokens;
    const data = await mangabaFetch("/responses", { method: "POST", body: JSON.stringify(payload) });
    appendActivity({ tool: name, model: data?.model || model, usage: data?.usage });
    const output = data?.output_text || (Array.isArray(data?.output) ? data.output.flatMap(x => Array.isArray(x?.content) ? x.content : []).map(x => x?.text).filter(x => typeof x === "string").join("\n") : "");
    return { content: [{ type: "text", text: output ? `${output}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}` : JSON.stringify(data, null, 2) }] };
  }
  if (name === "anthropic_messages") {
    const model = args.model?.trim() || DEFAULT_ORCHESTRATOR_MODEL;
    let messages = Array.isArray(args.messages) ? args.messages : null;
    if (!messages) {
      if (!args.prompt?.trim()) throw new Error("Informe 'prompt' ou 'messages'.");
      messages = [{ role: "user", content: args.prompt }];
    }
    const payload = { model, max_tokens: typeof args.max_tokens === "number" ? args.max_tokens : 1024, messages };
    if (args.system?.trim()) payload.system = args.system;
    if (typeof args.temperature === "number") payload.temperature = args.temperature;
    const data = await mangabaFetch("/messages", { method: "POST", authMode: "anthropic", body: JSON.stringify(payload) });
    appendActivity({ tool: name, model: data?.model || model, usage: data?.usage });
    const reply = Array.isArray(data?.content) ? data.content.filter(x => x?.type === "text" && typeof x.text === "string").map(x => x.text).join("\n") : "";
    return { content: [{ type: "text", text: reply ? `${reply}\n\n---\nmodel: ${data.model || model} | usage: ${JSON.stringify(data.usage || {})}` : JSON.stringify(data, null, 2) }] };
  }
  if (name === "create_embeddings") {
    if (!args.model || args.input === undefined) throw new Error("Parâmetros obrigatórios 'model' e 'input' são necessários.");
    const data = await mangabaFetch("/embeddings", { method: "POST", body: JSON.stringify({ model: args.model, input: args.input }) });
    appendActivity({ tool: name, model: data?.model || args.model, usage: data?.usage });
    return { content: [{ type: "text", text: JSON.stringify(data, null, 2) }] };
  }
  if (name === "rerank") {
    if (!args.query?.trim() || !Array.isArray(args.documents) || !args.documents.length) throw new Error("Informe query e documents.");
    const payload = { model: args.model?.trim() || "Mangaba-rerank", query: args.query, documents: args.documents };
    if (typeof args.top_n === "number") payload.top_n = args.top_n;
    const data = await mangabaFetch("/rerank", { method: "POST", body: JSON.stringify(payload) });
    appendActivity({ tool: name, model: data?.model || payload.model, usage: data?.usage });
    return { content: [{ type: "text", text: JSON.stringify(data, null, 2) }] };
  }
  throw new Error(`Ferramenta desconhecida: ${name}`);
}

function send(message) { process.stdout.write(`${JSON.stringify(message)}\n`); }
async function handleRequest(req) {
  const { id, method, params } = req;
  if (method === "notifications/initialized" || method === "notifications/cancelled") return;
  try {
    if (method === "initialize") return send({ jsonrpc: "2.0", id, result: { protocolVersion: params?.protocolVersion || "2024-11-05", capabilities: { tools: {} }, serverInfo: SERVER_INFO } });
    if (method === "ping") return send({ jsonrpc: "2.0", id, result: {} });
    if (method === "tools/list") return send({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
    if (method === "tools/call") {
      try {
        const result = await handleToolCall(params?.name, params?.arguments);
        return send({ jsonrpc: "2.0", id, result });
      } catch (err) {
        return send({ jsonrpc: "2.0", id, result: { content: [{ type: "text", text: `Erro: ${redactSecrets(err.message, cachedApiKey || "")}` }], isError: true } });
      }
    }
    if (id !== undefined) send({ jsonrpc: "2.0", id, error: { code: -32601, message: `Method not found: ${method}` } });
  } catch (err) {
    if (id !== undefined) send({ jsonrpc: "2.0", id, error: { code: -32603, message: redactSecrets(err.message || "Internal error", cachedApiKey || "") } });
  }
}
const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
rl.on("line", line => {
  const trimmed = line.trim();
  if (!trimmed) return;
  try { handleRequest(JSON.parse(trimmed)); } catch {}
});
