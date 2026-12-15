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
