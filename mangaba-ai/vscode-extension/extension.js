const path = require("path");
const vscode = require("vscode");

const SECRET_KEY = "mangaba-ai.apiKey";

/**
 * @param {vscode.ExtensionContext} context
 */
function activate(context) {
  const didChangeEmitter = new vscode.EventEmitter();

  const setKeyCmd = vscode.commands.registerCommand("mangaba-ai.setApiKey", async () => {
    const value = await vscode.window.showInputBox({
      title: "Mangaba.AI — Configurar Chave da API",
      prompt: "Cole sua chave da API do Mangaba.AI (armazenada no SecretStorage criptografado do VS Code)",
      password: true,
      ignoreFocusOut: true,
      placeHolder: "mr-...",
    });
    if (!value || !value.trim()) return;
    await context.secrets.store(SECRET_KEY, value.trim());
    didChangeEmitter.fire();
    vscode.window.showInformationMessage("Chave da API do Mangaba.AI salva com segurança.");
  });

  const clearKeyCmd = vscode.commands.registerCommand("mangaba-ai.clearApiKey", async () => {
    await context.secrets.delete(SECRET_KEY);
    didChangeEmitter.fire();
    vscode.window.showInformationMessage("Chave da API do Mangaba.AI removida do SecretStorage.");
  });

  context.subscriptions.push(setKeyCmd, clearKeyCmd, didChangeEmitter);

  if (vscode.lm && typeof vscode.lm.registerMcpServerDefinitionProvider === "function") {
    const provider = {
      onDidChangeMcpServerDefinitions: didChangeEmitter.event,
      provideMcpServerDefinitions: async () => {
        const cfg = vscode.workspace.getConfiguration("mangabaAi");
        const baseUrl = (cfg.get("baseUrl") || "https://mangabarouter.store/v1").trim();
        const serverScript = path.join(context.extensionPath, "mcp", "server.mjs");

        return [
          new vscode.McpStdioServerDefinition(
            "Mangaba.AI",
            "node",
            [serverScript],
            { MANGABA_BASE_URL: baseUrl },
            "1.0.0"
          ),
        ];
      },
      resolveMcpServerDefinition: async (server) => {
        const storedKey = await context.secrets.get(SECRET_KEY);
        if (storedKey && server.env) {
          server.env.MANGABA_API_KEY = storedKey;
        }
        return server;
      },
    };

    context.subscriptions.push(
      vscode.lm.registerMcpServerDefinitionProvider("mangaba-ai.mcpProvider", provider)
    );
  }
}

function deactivate() {}

module.exports = { activate, deactivate };
