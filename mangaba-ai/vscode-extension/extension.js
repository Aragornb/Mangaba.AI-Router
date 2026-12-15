const path = require("path");
const fs = require("fs");
const vscode = require("vscode");

const SECRET_KEY = "mangaba-ai.apiKey";
const DEFAULT_BASE_URL = "https://mangabarouter.store/v1";
const HISTORY_KEY = "mangaba-ai.activity";
const MAX_HISTORY = 20;
const ACTIVITY_FILE = path.join(process.env.LOCALAPPDATA || process.env.TEMP || "", "mangaba-router", "activity.json");

function activate(context) {
  const didChangeEmitter = new vscode.EventEmitter();
  const activityProvider = new MangabaActivityProvider(context);
  const activityView = vscode.window.registerTreeDataProvider("mangaba-ai.activity", activityProvider);

  const setKeyCmd = vscode.commands.registerCommand("mangaba-ai.setApiKey", async () => {
    const value = await vscode.window.showInputBox({
      title: "Mangaba.AI — Configurar Chave da API",
      prompt: "Cole sua chave da API (armazenada no SecretStorage criptografado do VS Code)",
      password: true,
      ignoreFocusOut: true,
      placeHolder: "mr-...",
    });
    if (!value || !value.trim()) return;
    await context.secrets.store(SECRET_KEY, value.trim());
    didChangeEmitter.fire();
    activityProvider.refresh();
    vscode.window.showInformationMessage("Chave da API do Mangaba.AI salva com segurança.");
  });

  const clearKeyCmd = vscode.commands.registerCommand("mangaba-ai.clearApiKey", async () => {
    await context.secrets.delete(SECRET_KEY);
    didChangeEmitter.fire();
    activityProvider.refresh();
    vscode.window.showInformationMessage("Chave da API do Mangaba.AI removida do SecretStorage.");
  });

  const refreshCmd = vscode.commands.registerCommand("mangaba-ai.refreshActivity", () => activityProvider.refresh());
  const clearActivityCmd = vscode.commands.registerCommand("mangaba-ai.clearActivity", async () => {
    try { fs.unlinkSync(ACTIVITY_FILE); } catch {}
    await context.globalState.update(HISTORY_KEY, []);
    activityProvider.refresh();
  });

  context.subscriptions.push(setKeyCmd, clearKeyCmd, refreshCmd, clearActivityCmd, activityView, activityProvider, didChangeEmitter);

  if (vscode.lm && typeof vscode.lm.registerMcpServerDefinitionProvider === "function") {
    const provider = {
      onDidChangeMcpServerDefinitions: didChangeEmitter.event,
      provideMcpServerDefinitions: async () => {
        const cfg = vscode.workspace.getConfiguration("mangabaAi");
        const baseUrl = (cfg.get("baseUrl") || DEFAULT_BASE_URL).trim();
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
        if (storedKey && server.env) server.env.MANGABA_API_KEY = storedKey;
        return server;
      },
    };
    context.subscriptions.push(vscode.lm.registerMcpServerDefinitionProvider("mangaba-ai.mcpProvider", provider));
  }

  const watcher = vscode.workspace.createFileSystemWatcher(
    new vscode.RelativePattern(vscode.Uri.file(path.dirname(ACTIVITY_FILE)), "activity.json")
  );
  watcher.onDidChange(() => activityProvider.refresh());
  watcher.onDidCreate(() => activityProvider.refresh());
  context.subscriptions.push(watcher);
}

class MangabaActivityProvider {
  constructor(context) {
    this.context = context;
    this.emitter = new vscode.EventEmitter();
    this.onDidChangeTreeData = this.emitter.event;
    this.timer = setInterval(() => this.refresh(), 5000);
  }

  refresh() { this.emitter.fire(undefined); }

  async getChildren(element) {
    if (element) return [];
    const keyConfigured = !!(await this.context.secrets.get(SECRET_KEY));
    const history = this.readActivity();
    const last = history[0];
    const activeWindowMs = 2 * 60 * 1000;
    const recent = last && Date.now() - last.timestamp < activeWindowMs;
    const rows = [
      new ActivityItem("Mangaba Router", keyConfigured ? "Chave configurada" : "Chave não configurada"),
      new ActivityItem("Atividade", recent ? "Chamada Mangaba recente" : "Sem chamada recente observada"),
      new ActivityItem("Agentes/modelos", history.length ? [...new Set(history.map(x => x.model).filter(Boolean))].join(", ") : "Nenhum registrado"),
    ];
    if (history.length) {
      const total = history.reduce((sum, item) => sum + (item.totalTokens || 0), 0);
      const input = history.reduce((sum, item) => sum + (item.inputTokens || 0), 0);
      const output = history.reduce((sum, item) => sum + (item.outputTokens || 0), 0);
      const known = history.filter(x => x.totalTokens > 0).length;
      rows.push(new ActivityItem("Tokens registrados", known ? `${total.toLocaleString()} total · ${input.toLocaleString()} entrada · ${output.toLocaleString()} saída` : "API não informou contagem de tokens"));
      rows.push(new ActivityItem("Chamadas guardadas", `${history.length} (máx. ${MAX_HISTORY})`));
      for (const item of history.slice(0, 8)) {
        rows.push(new ActivityItem(item.model || "Modelo não informado", `${item.tool} · ${item.totalTokens > 0 ? item.totalTokens.toLocaleString() + " tokens" : "tokens não informados"} · ${new Date(item.timestamp).toLocaleTimeString()}`));
      }
    }
    rows.push(new ActivityItem("Atualizar", "Atualiza a leitura do histórico"));
    return rows;
  }

  readActivity() {
    try {
      const data = JSON.parse(fs.readFileSync(ACTIVITY_FILE, "utf8"));
      return Array.isArray(data) ? data.slice(0, MAX_HISTORY) : [];
    } catch {
      return this.context.globalState.get(HISTORY_KEY, []);
    }
  }

  getTreeItem(item) {
    const tree = new vscode.TreeItem(item.label, vscode.TreeItemCollapsibleState.None);
    tree.description = item.description;
    tree.tooltip = item.description;
    if (item.label === "Atualizar") {
      tree.command = { command: "mangaba-ai.refreshActivity", title: "Atualizar" };
      tree.iconPath = new vscode.ThemeIcon("refresh");
    } else if (item.label === "Atividade") {
      tree.iconPath = new vscode.ThemeIcon("radio-tower", item.description.startsWith("Chamada") ? new vscode.ThemeColor("testing.iconPassed") : new vscode.ThemeColor("disabledForeground"));
    }
    return tree;
  }

  dispose() {
    clearInterval(this.timer);
    this.emitter.dispose();
  }
}

class ActivityItem {
  constructor(label, description) {
    this.label = label;
    this.description = description;
  }
}

module.exports = { activate, deactivate() {}, MangabaActivityProvider };
