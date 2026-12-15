# Mangaba.AI for VS Code

Extensão oficial comunitária que registra o servidor MCP **Mangaba.AI** nativamente no VS Code (1.99+), liberando modelos compatíveis com OpenAI, Anthropic, Embeddings e Rerank sem dependências externas.

> Desenvolvido de forma independente por **Breno Aragão** como contribuição gratuita à comunidade **mangaba.ai**.

## Como usar
1. Certifique-se de ter **Node.js 18+** instalado no `PATH`.
2. Abra a paleta de comandos (`Ctrl+Shift+P`) e execute **`Mangaba.AI: Configurar Chave da API`**.
3. Cole sua chave da API gerada em `https://mangabarouter.store/console/onboarding` (armazenada no `SecretStorage` criptografado do VS Code).
4. O servidor MCP **Mangaba.AI** fica disponível automaticamente no chat/agentes do VS Code com 6 ferramentas (`list_models`, `chat_completion`, `openai_responses`, `anthropic_messages`, `create_embeddings` e `rerank`).
