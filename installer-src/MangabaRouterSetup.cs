using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Mangaba.AI Router Setup")]
[assembly: AssemblyDescription("Instalador comunitário independente do Mangaba.AI Router para Google Antigravity, GitHub Copilot (VS Code), OpenAI Codex CLI e Claude Code")]
[assembly: AssemblyCompany("Breno Aragão — Contribuição independente à comunidade mangaba.ai")]
[assembly: AssemblyProduct("Mangaba.AI Router")]
[assembly: AssemblyVersion("1.4.4.0")]
[assembly: AssemblyFileVersion("1.4.4.0")]

namespace MangabaRouterSetup
{
    internal class InstallOptions
    {
        public string ApiKey = "";
        public string BaseUrlV1 = "https://mangabarouter.store/v1";
        public string OrchestratorModel = "mangaba-auto";
        public bool InstallAntigravity = true;
        public bool InstallCopilot = true;
        public bool InstallCodex = true;
        public bool InstallClaudeCode = true;
        public string UserProfileRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public string LocalAppDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public string AppDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public bool ModifyUserPath = true;
        public bool TestConnection = true;
    }

    internal static class InstallerEngine
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        private static void BroadcastEnvironmentChange()
        {
            try
            {
                UIntPtr result;
                SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero, "Environment", 0x0002, 2000, out result);
            }
            catch { }
        }

        private static readonly string[] CoreMangabaAgents = new string[]
        {
            "mangaba-auto",
            "mangaba-agente",
            "mangaba-agente-rapido",
            "mangaba-coder",
            "mangaba-raciocinio",
            "mangaba-titan",
            "mangaba-fast"
        };

        public static string NormalizeBaseUrlV1(string raw)
        {
            string url = (raw ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(url)) url = "https://mangabarouter.store/v1";
            if (!url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                url = url + "/v1";
            }
            return url;
        }

        public static string GetBaseUrlRoot(string baseUrlV1)
        {
            string v1 = NormalizeBaseUrlV1(baseUrlV1);
            if (v1.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                return v1.Substring(0, v1.Length - 3);
            }
            return v1;
        }

        public static string RedactSecrets(string text, string apiKey)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string safe = text;
            if (!string.IsNullOrEmpty(apiKey)) safe = safe.Replace(apiKey, "[REDACTED]");
            safe = Regex.Replace(safe, @"Bearer\s+[A-Za-z0-9._-]+", "Bearer [REDACTED]", RegexOptions.IgnoreCase);
            safe = Regex.Replace(safe, @"\bmr-[a-f0-9]{16,}\b", "[REDACTED]", RegexOptions.IgnoreCase);
            return safe;
        }

        public static string ReadEmbeddedText(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new InvalidOperationException("Recurso embutido ausente: " + resourceName);
                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
        }

        public static Image LoadEmbeddedImage(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream s = asm.GetManifestResourceStream(resourceName);
            if (s == null) return null;
            return Image.FromStream(s);
        }

        private static void WriteUtf8(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(filePath, content, Utf8NoBom);
        }

        private static string JsonEscape(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static int RunProcess(string fileName, string arguments, string stdinText, out string stdoutText, out string stderrText, int timeoutMs)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fileName;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = stdinText != null;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process p = Process.Start(psi))
            {
                if (stdinText != null)
                {
                    p.StandardInput.WriteLine(stdinText);
                    p.StandardInput.Close();
                }
                stdoutText = p.StandardOutput.ReadToEnd();
                stderrText = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    throw new TimeoutException("Tempo limite excedido ao executar: " + fileName);
                }
                return p.ExitCode;
            }
        }

        public static List<string> FetchCatalogModels(string baseUrlV1, string apiKey)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            string url = NormalizeBaseUrlV1(baseUrlV1) + "/models";
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 15000;
            req.Headers["Authorization"] = "Bearer " + apiKey;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string body = sr.ReadToEnd();
                List<string> ids = new List<string>();
                MatchCollection matches = Regex.Matches(body, "\"id\"\\s*:\\s*\"([^\"]+)\"");
                foreach (Match m in matches)
                {
                    string id = m.Groups[1].Value;
                    if (!ids.Contains(id)) ids.Add(id);
                }
                return ids;
            }
        }

        private static bool PingChatModel(string baseUrlV1, string apiKey, string modelId, out long elapsedMs, out string detail)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                string url = NormalizeBaseUrlV1(baseUrlV1) + "/chat/completions";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.Timeout = 15000;
                req.ContentType = "application/json";
                req.Headers["Authorization"] = "Bearer " + apiKey;

                string payload = "{\"model\":\"" + JsonEscape(modelId) + "\",\"messages\":[{\"role\":\"user\",\"content\":\"Responda apenas: OK\"}],\"max_tokens\":8}";
                byte[] bodyBytes = Encoding.UTF8.GetBytes(payload);
                req.ContentLength = bodyBytes.Length;
                using (Stream rs = req.GetRequestStream())
                {
                    rs.Write(bodyBytes, 0, bodyBytes.Length);
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    sr.ReadToEnd();
                    sw.Stop();
                    elapsedMs = sw.ElapsedMilliseconds;
                    detail = "HTTP " + ((int)resp.StatusCode) + " OK (" + elapsedMs + " ms)";
                    return true;
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                elapsedMs = sw.ElapsedMilliseconds;
                detail = RedactSecrets(ex.Message, apiKey);
                return false;
            }
        }

        public static string ValidateAllMangabaAgents(string baseUrlV1, string apiKey, Action<string> onLine)
        {
            List<string> catalog = FetchCatalogModels(baseUrlV1, apiKey);
            if (onLine != null)
            {
                onLine(string.Format("[OK] Catálogo /v1/models acessível: {0} modelo(s) disponível(is).", catalog.Count));
            }

            List<string> targets = new List<string>();
            foreach (string agent in CoreMangabaAgents)
            {
                if (catalog.Count == 0 || catalog.Contains(agent))
                {
                    targets.Add(agent);
                }
            }
            if (targets.Count == 0) targets.Add("mangaba-auto");

            int okCount = 0;
            bool autoOk = false;
            foreach (string agent in targets)
            {
                long ms;
                string detail;
                bool ok = PingChatModel(baseUrlV1, apiKey, agent, out ms, out detail);
                if (ok)
                {
                    okCount++;
                    if (agent == "mangaba-auto") autoOk = true;
                }
                string tag = ok ? "[OK]" : "[AVISO]";
                string role = (agent == "mangaba-auto") ? " (ORQUESTRADOR)" : "";
                if (onLine != null)
                {
                    onLine(string.Format("  {0} {1}{2}: {3}", tag, agent, role, detail));
                }
            }

            string orchestratorNote = autoOk
                ? "Orquestrador 'mangaba-auto' validado e definido como padrão."
                : "Orquestrador 'mangaba-auto' definido como padrão (verifique disponibilidade na conta).";
            if (onLine != null) onLine("[OK] " + orchestratorNote);

            return string.Format("{0}/{1} agentes validados | {2}", okCount, targets.Count, orchestratorNote);
        }

        private static void MergeCopilotMcpJson(string mcpJsonPath, string serverMjsPath, string baseUrlV1, string orchestratorModel, Action<string> log)
        {
            if (File.Exists(mcpJsonPath))
            {
                string backup = mcpJsonPath + ".bak";
                File.Copy(mcpJsonPath, backup, true);
                if (log != null) log("[OK] Backup do VS Code/Copilot criado em: " + backup);
            }

            string entryJson =
                "    \"mangaba-ai\": {\n" +
                "      \"type\": \"stdio\",\n" +
                "      \"command\": \"node\",\n" +
                "      \"args\": [\n" +
                "        \"" + JsonEscape(serverMjsPath) + "\"\n" +
                "      ],\n" +
                "      \"env\": {\n" +
                "        \"MANGABA_BASE_URL\": \"" + JsonEscape(baseUrlV1) + "\",\n" +
                "        \"MANGABA_DEFAULT_MODEL\": \"" + JsonEscape(orchestratorModel) + "\"\n" +
                "      }\n" +
                "    }";

            string existing = File.Exists(mcpJsonPath) ? File.ReadAllText(mcpJsonPath, Encoding.UTF8).Trim() : "";
            if (!string.IsNullOrEmpty(existing) && existing.Contains("\"servers\""))
            {
                // Se já existe entrada mangaba-ai ou se há outros servidores, faz merge limpo via Node.js
                string mergeScript =
                    "const fs = require('fs');" +
                    "const p = process.argv[1];" +
                    "let obj = {};" +
                    "try { obj = JSON.parse(fs.readFileSync(p, 'utf8')); } catch { obj = {}; }" +
                    "if (!obj || typeof obj !== 'object') obj = {};" +
                    "if (!obj.servers || typeof obj.servers !== 'object') obj.servers = {};" +
                    "obj.servers['mangaba-ai'] = {" +
                    "  type: 'stdio'," +
                    "  command: 'node'," +
                    "  args: [process.argv[2]]," +
                    "  env: { MANGABA_BASE_URL: process.argv[3], MANGABA_DEFAULT_MODEL: process.argv[4] }" +
                    "};" +
                    "fs.writeFileSync(p, JSON.stringify(obj, null, 2) + '\\n', 'utf8');";
                string sOut, sErr;
                int code = RunProcess("node",
                    string.Format("-e \"{0}\" \"{1}\" \"{2}\" \"{3}\" \"{4}\"",
                        mergeScript.Replace("\"", "\\\""),
                        mcpJsonPath, serverMjsPath, baseUrlV1, orchestratorModel),
                    null, out sOut, out sErr, 8000);
                if (code == 0) return;
            }

            string freshJson = "{\n  \"servers\": {\n" + entryJson + "\n  }\n}\n";
            WriteUtf8(mcpJsonPath, freshJson);
        }

        public static List<string> RunInstall(InstallOptions opts, Action<int, string> report)
        {
            List<string> summary = new List<string>();
            string baseUrlV1 = NormalizeBaseUrlV1(opts.BaseUrlV1);
            string baseUrlRoot = GetBaseUrlRoot(baseUrlV1);
            string orchestrator = string.IsNullOrWhiteSpace(opts.OrchestratorModel) ? "mangaba-auto" : opts.OrchestratorModel.Trim();

            if (string.IsNullOrWhiteSpace(opts.ApiKey))
            {
                throw new InvalidOperationException("A chave da API não pode estar vazia.");
            }
            if (!opts.InstallAntigravity && !opts.InstallCopilot && !opts.InstallCodex && !opts.InstallClaudeCode)
            {
                throw new InvalidOperationException("Selecione pelo menos uma integração para instalar.");
            }

            // 1. Salvar chave no cofre DPAPI
            report(8, "Salvando chave da API criptografada (Windows DPAPI)...");
            string vaultDir = Path.Combine(opts.LocalAppDataRoot, "mangaba-router");
            Directory.CreateDirectory(vaultDir);
            string vaultFile = Path.Combine(vaultDir, "api_key.dpapi");

            byte[] plainBytes = Encoding.UTF8.GetBytes(opts.ApiKey.Trim());
            byte[] encrypted = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
            Array.Clear(plainBytes, 0, plainBytes.Length);
            WriteUtf8(vaultFile, Convert.ToBase64String(encrypted));

            string currentUser = Environment.UserDomainName + "\\" + Environment.UserName;
            string sOut, sErr;
            try
            {
                RunProcess("icacls.exe", string.Format("\"{0}\" /inheritance:r /grant:r \"{1}:(OI)(CI)F\"", vaultDir, currentUser), null, out sOut, out sErr, 10000);
                RunProcess("icacls.exe", string.Format("\"{0}\" /inheritance:r /grant:r \"{1}:F\"", vaultFile, currentUser), null, out sOut, out sErr, 10000);
            }
            catch
            {
                report(12, "[AVISO] Não foi possível ajustar ACL NTFS automaticamente; cofre DPAPI segue protegido por usuário.");
            }
            report(15, "[OK] Cofre criptografado salvo em: " + vaultFile);

            // Verifica Node.js 18+ se Antigravity ou Copilot forem selecionados
            if (opts.InstallAntigravity || opts.InstallCopilot)
            {
                report(20, "Verificando Node.js 18+ para o servidor MCP...");
                int nodeCode;
                try
                {
                    nodeCode = RunProcess("node", "-v", null, out sOut, out sErr, 8000);
                }
                catch
                {
                    throw new InvalidOperationException("Node.js não encontrado no PATH. Instale Node.js 18+ em https://nodejs.org/ e tente novamente.");
                }
                string nodeVer = (sOut ?? "").Trim();
                Match m = Regex.Match(nodeVer, @"^v(\d+)\.");
                if (nodeCode != 0 || !m.Success || int.Parse(m.Groups[1].Value) < 18)
                {
                    throw new InvalidOperationException("Node.js 18+ é obrigatório para o servidor MCP (encontrado: " + nodeVer + ").");
                }
                report(25, "[OK] Node.js " + nodeVer + " detectado.");
            }

            string serverMjs = ReadEmbeddedText("server.mjs");
            string sharedMcpPath = Path.Combine(vaultDir, @"mcp\server.mjs");

            // 2. Google Antigravity (Plugin MCP)
            if (opts.InstallAntigravity)
            {
                string pluginDir = Path.Combine(opts.UserProfileRoot, @".gemini\config\plugins\mangaba-router");
                report(32, "Instalando plugin do Google Antigravity em: " + pluginDir);

                string pluginJson = ReadEmbeddedText("plugin.json");
                string setKeyPs1 = ReadEmbeddedText("set-key.ps1");
                string skillMd = ReadEmbeddedText("SKILL.md");
                string mcpConfigJson =
                    "{\n" +
                    "  \"mcpServers\": {\n" +
                    "    \"mangaba-router\": {\n" +
                    "      \"command\": \"node\",\n" +
                    "      \"type\": \"stdio\",\n" +
                    "      \"args\": [\n" +
                    "        \"${PLUGIN_ROOT}/mcp/server.mjs\"\n" +
                    "      ],\n" +
                    "      \"env\": {\n" +
                    "        \"MANGABA_BASE_URL\": \"" + baseUrlV1 + "\",\n" +
                    "        \"MANGABA_DEFAULT_MODEL\": \"" + orchestrator + "\"\n" +
                    "      }\n" +
                    "    }\n" +
                    "  }\n" +
                    "}\n";
                string gitignore = "*.dpapi\n*.key\n.env\n.env.*\n";

                WriteUtf8(Path.Combine(pluginDir, "plugin.json"), pluginJson);
                WriteUtf8(Path.Combine(pluginDir, "mcp_config.json"), mcpConfigJson);
                WriteUtf8(Path.Combine(pluginDir, ".gitignore"), gitignore);
                WriteUtf8(Path.Combine(pluginDir, @"mcp\server.mjs"), serverMjs);
                WriteUtf8(Path.Combine(pluginDir, @"scripts\set-key.ps1"), setKeyPs1);
                WriteUtf8(Path.Combine(pluginDir, @"skills\mangaba-router\SKILL.md"), skillMd);

                report(40, "Validando servidor MCP local (tools/list)...");
                string serverPath = Path.Combine(pluginDir, @"mcp\server.mjs");
                int mcpCode = RunProcess("node", "\"" + serverPath + "\"", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", out sOut, out sErr, 10000);
                if (mcpCode != 0 || string.IsNullOrWhiteSpace(sOut) ||
                    !sOut.Contains("list_models") || !sOut.Contains("chat_completion") ||
                    !sOut.Contains("openai_responses") || !sOut.Contains("anthropic_messages") ||
                    !sOut.Contains("create_embeddings") || !sOut.Contains("rerank"))
                {
                    throw new InvalidOperationException("Falha no teste tools/list do servidor MCP.");
                }
                report(46, "[OK] Antigravity MCP validado (6 ferramentas, orquestrador: " + orchestrator + ").");
                summary.Add("Google Antigravity: Plugin MCP instalado em " + pluginDir + " (orquestrador: " + orchestrator + ")");
            }

            // 3. GitHub Copilot (VS Code MCP)
            if (opts.InstallCopilot)
            {
                report(52, "Configurando GitHub Copilot / VS Code MCP (%APPDATA%\\Code\\User\\mcp.json)...");
                WriteUtf8(sharedMcpPath, serverMjs);
                string vscodeUserDir = Path.Combine(opts.AppDataRoot, @"Code\User");
                Directory.CreateDirectory(vscodeUserDir);
                string mcpJsonPath = Path.Combine(vscodeUserDir, "mcp.json");
                MergeCopilotMcpJson(mcpJsonPath, sharedMcpPath, baseUrlV1, orchestrator, delegate(string msg) { report(55, msg); });
                report(58, "[OK] GitHub Copilot (VS Code) configurado em: " + mcpJsonPath + " (orquestrador: " + orchestrator + ").");
                summary.Add("GitHub Copilot (VS Code): " + mcpJsonPath + " (servidor MCP 'mangaba-ai', orquestrador: " + orchestrator + ")");
            }

            string binDir = Path.Combine(vaultDir, "bin");
            bool createdCliLauncher = false;

            // 4. OpenAI Codex (Perfil isolado [profiles.mangaba] + MCP [mcp_servers.mangaba-ai] — preserva modelos OpenAI no Codex App)
            if (opts.InstallCodex)
            {
                report(64, "Configurando OpenAI Codex (perfil [profiles.mangaba] + MCP sem sobrescrever OpenAI)...");
                WriteUtf8(sharedMcpPath, serverMjs);
                string codexDir = Path.Combine(opts.UserProfileRoot, ".codex");
                Directory.CreateDirectory(codexDir);
                string configPath = Path.Combine(codexDir, "config.toml");
                string existingToml = "";
                if (File.Exists(configPath))
                {
                    string backupPath = configPath + ".bak";
                    File.Copy(configPath, backupPath, true);
                    report(66, "[OK] Backup criado em: " + backupPath);
                    existingToml = File.ReadAllText(configPath, Encoding.UTF8);
                    // Remove apenas blocos antigos do Mangaba, preservando OpenAI, [plugins.*], [desktop], etc.
                    existingToml = Regex.Replace(existingToml, @"(?m)^#\s*Gerado pelo Instalador Mangaba(?:\.AI)? Router\r?\n", "");
                    existingToml = Regex.Replace(existingToml, @"(?m)^#\s*Mangaba\.AI[^\r\n]*\r?\n", "");
                    existingToml = Regex.Replace(existingToml, @"(?m)^model\s*=\s*""mangaba-[^""]*""\r?\n", "");
                    existingToml = Regex.Replace(existingToml, @"(?m)^model_provider\s*=\s*""mangaba""\r?\n", "");
                    existingToml = Regex.Replace(existingToml, @"(?ms)^\[model_providers\.mangaba\].*?(?=^\[|\z)", "");
                    existingToml = Regex.Replace(existingToml, @"(?ms)^\[profiles\.mangaba(?:-[a-z0-9-]+)?\].*?(?=^\[|\z)", "");
                    existingToml = Regex.Replace(existingToml, @"(?ms)^\[mcp_servers\.mangaba-ai(?:\.env)?\].*?(?=^\[|\z)", "");
                    existingToml = existingToml.Trim();
                }

                string escapedSharedMcp = JsonEscape(sharedMcpPath);
                string mangabaToml =
                    "# Mangaba.AI (Perfis isolados + MCP — preserva modelos OpenAI no Codex Desktop App)\n" +
                    "[model_providers.mangaba]\n" +
                    "name = \"Mangaba.AI\"\n" +
                    "base_url = \"" + baseUrlV1 + "\"\n" +
                    "env_key = \"MANGABA_API_KEY\"\n" +
                    "wire_api = \"responses\"\n\n" +
                    "[profiles.mangaba]\n" +
                    "model = \"" + orchestrator + "\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-coder]\n" +
                    "model = \"mangaba-coder\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-titan]\n" +
                    "model = \"mangaba-titan\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-raciocinio]\n" +
                    "model = \"mangaba-raciocinio\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-agente]\n" +
                    "model = \"mangaba-agente\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-longo]\n" +
                    "model = \"mangaba-longo\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-fast]\n" +
                    "model = \"mangaba-fast\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[profiles.mangaba-mini]\n" +
                    "model = \"mangaba-mini\"\n" +
                    "model_provider = \"mangaba\"\n\n" +
                    "[mcp_servers.mangaba-ai]\n" +
                    "command = \"node\"\n" +
                    "args = [\"" + escapedSharedMcp + "\"]\n\n" +
                    "[mcp_servers.mangaba-ai.env]\n" +
                    "MANGABA_BASE_URL = \"" + baseUrlV1 + "\"\n" +
                    "MANGABA_DEFAULT_MODEL = \"" + orchestrator + "\"\n";

                string finalToml = string.IsNullOrEmpty(existingToml)
                    ? mangabaToml
                    : existingToml + "\n\n" + mangabaToml;
                WriteUtf8(configPath, finalToml);

                Directory.CreateDirectory(binDir);
                string cliScriptsDir = Path.Combine(vaultDir, "scripts");
                Directory.CreateDirectory(cliScriptsDir);
                string codexPs1 =
                    "$ErrorActionPreference = 'Stop'\n" +
                    "Add-Type -AssemblyName System.Security\n" +
                    "$vaultFile = Join-Path $env:LOCALAPPDATA 'mangaba-router\\api_key.dpapi'\n" +
                    "if (-not (Test-Path $vaultFile)) { throw 'Chave do Mangaba.AI não encontrada. Execute o instalador novamente.' }\n" +
                    "$b64 = [IO.File]::ReadAllText($vaultFile).Trim()\n" +
                    "$dec = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($b64), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)\n" +
                    "$env:MANGABA_API_KEY = [Text.Encoding]::UTF8.GetString($dec).Trim()\n" +
                    "$hasProfile = $false\n" +
                    "foreach ($a in $args) { if ($a -eq '-p' -or $a -eq '--profile') { $hasProfile = $true; break } }\n" +
                    "if ($hasProfile) { & codex @args } else { & codex -p mangaba @args }\n";
                string codexCmd =
                    "@echo off\r\n" +
                    "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0..\\scripts\\run-codex.ps1\" %*\r\n";

                WriteUtf8(Path.Combine(cliScriptsDir, "run-codex.ps1"), codexPs1);
                WriteUtf8(Path.Combine(binDir, "codex-mangaba.cmd"), codexCmd);
                try { File.Delete(Path.Combine(binDir, "codex-mangaba.ps1")); } catch { }
                createdCliLauncher = true;

                if (opts.ModifyUserPath)
                {
                    Environment.SetEnvironmentVariable("MANGABA_API_KEY", opts.ApiKey.Trim(), EnvironmentVariableTarget.User);
                    BroadcastEnvironmentChange();
                    report(69, "[OK] Variável de ambiente do usuário MANGABA_API_KEY configurada.");
                }

                report(70, "[OK] Codex configurado (modelos OpenAI preservados + perfil 'codex-mangaba' + MCP 'mangaba-ai').");
                summary.Add("OpenAI Codex: " + configPath + " (OpenAI preservado no App + MCP 'mangaba-ai' + CLI 'codex-mangaba')");
            }

            // 5. Claude Code (Anthropic Messages API)
            if (opts.InstallClaudeCode)
            {
                report(76, "Configurando launcher do Claude Code (claude-mangaba)...");
                Directory.CreateDirectory(binDir);
                string cliScriptsDir2 = Path.Combine(vaultDir, "scripts");
                Directory.CreateDirectory(cliScriptsDir2);

                string claudePs1 =
                    "$ErrorActionPreference = 'Stop'\n" +
                    "Add-Type -AssemblyName System.Security\n" +
                    "$vaultFile = Join-Path $env:LOCALAPPDATA 'mangaba-router\\api_key.dpapi'\n" +
                    "if (-not (Test-Path $vaultFile)) { throw 'Chave do Mangaba.AI não encontrada. Execute o instalador novamente.' }\n" +
                    "$b64 = [IO.File]::ReadAllText($vaultFile).Trim()\n" +
                    "$dec = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($b64), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)\n" +
                    "$env:ANTHROPIC_BASE_URL = '" + baseUrlRoot + "'\n" +
                    "$env:ANTHROPIC_AUTH_TOKEN = [Text.Encoding]::UTF8.GetString($dec).Trim()\n" +
                    "$env:ANTHROPIC_MODEL = '" + orchestrator + "'\n" +
                    "$env:ANTHROPIC_DEFAULT_SONNET_MODEL = '" + orchestrator + "'\n" +
                    "$env:ANTHROPIC_DEFAULT_OPUS_MODEL = '" + orchestrator + "'\n" +
                    "$env:ANTHROPIC_SMALL_FAST_MODEL = 'mangaba-mini'\n" +
                    "$env:ANTHROPIC_DEFAULT_HAIKU_MODEL = 'mangaba-mini'\n" +
                    "$env:API_TIMEOUT_MS = '600000'\n" +
                    "$env:CLAUDE_CODE_MAX_CONTEXT_TOKENS = '200000'\n" +
                    "$env:CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC = '1'\n" +
                    "$hasToolsFlag = $false\n" +
                    "foreach ($a in $args) { if ($a -eq '--tools') { $hasToolsFlag = $true; break } }\n" +
                    "if ($hasToolsFlag) { & claude @args } else { & claude --tools '' @args }\n";

                string claudeCmd =
                    "@echo off\r\n" +
                    "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0..\\scripts\\run-claude.ps1\" %*\r\n";

                WriteUtf8(Path.Combine(cliScriptsDir2, "run-claude.ps1"), claudePs1);
                WriteUtf8(Path.Combine(binDir, "claude-mangaba.cmd"), claudeCmd);
                try { File.Delete(Path.Combine(binDir, "claude-mangaba.ps1")); } catch { }
                createdCliLauncher = true;

                report(82, "[OK] Claude Code configurado (orquestrador: " + orchestrator + ", comando: 'claude-mangaba').");
                summary.Add("Claude Code: launcher em " + Path.Combine(binDir, "claude-mangaba.cmd") + " (execute 'claude-mangaba', orquestrador: " + orchestrator + ")");
            }

            // 6. PATH do usuário
            if (createdCliLauncher && opts.ModifyUserPath)
            {
                report(85, "Atualizando PATH do usuário para comandos CLI...");
                string userPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
                bool alreadyInPath = false;
                foreach (string entry in userPath.Split(';'))
                {
                    if (entry.Trim().TrimEnd('\\').Equals(binDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyInPath = true;
                        break;
                    }
                }
                if (!alreadyInPath)
                {
                    string newPath = string.IsNullOrWhiteSpace(userPath)
                        ? binDir
                        : userPath.TrimEnd(';') + ";" + binDir;
                    Environment.SetEnvironmentVariable("Path", newPath, EnvironmentVariableTarget.User);
                    BroadcastEnvironmentChange();
                    report(87, "[OK] Adicionado ao PATH do usuário: " + binDir);
                }
                else
                {
                    report(87, "[OK] Pasta já presente no PATH do usuário.");
                }
            }

            // 7. Teste de comunicação e validação com os agentes Mangaba + orquestrador mangaba-auto
            if (opts.TestConnection)
            {
                report(90, "Validando comunicação com todos os agentes Mangaba (orquestrador: " + orchestrator + ")...");
                try
                {
                    string validationSummary = ValidateAllMangabaAgents(baseUrlV1, opts.ApiKey.Trim(), delegate(string line)
                    {
                        report(95, line);
                    });
                    summary.Add("Validação dos agentes Mangaba: " + validationSummary);
                }
                catch (Exception ex)
                {
                    string safe = RedactSecrets(ex.Message, opts.ApiKey);
                    report(96, "[AVISO] Não foi possível validar os agentes agora: " + safe);
                    summary.Add("Validação dos agentes: pendente (" + safe + ")");
                }
            }

            report(100, "Instalação concluída com mangaba-auto definido como orquestrador!");
            return summary;
        }
    }

    internal class WizardForm : Form
    {
        private const int TotalSteps = 5;
        private int currentStep = 0;
        private readonly Panel[] stepPanels = new Panel[TotalSteps];
        private readonly Label[] stepIndicators = new Label[TotalSteps];

        private Button btnBack;
        private Button btnNext;
        private Button btnCancel;

        // Step 0 (Termos)
        private CheckBox chkAcceptTerms;

        // Step 1 (Integrações)
        private CheckBox chkAntigravity;
        private CheckBox chkCopilot;
        private CheckBox chkCodex;
        private CheckBox chkClaudeCode;

        // Step 2 (Chave da API + Validação de Agentes)
        private TextBox txtApiKey;
        private CheckBox chkShowKey;
        private TextBox txtBaseUrl;
        private Button btnTestKey;
        private TextBox txtTestLog;

        // Step 3 (Instalação)
        private ProgressBar progressBar;
        private TextBox txtLog;

        // Step 4 (Concluído)
        private TextBox txtSummary;

        private bool isInstalling = false;

        // Paleta oficial da Rede Mangaba (https://mangaba.walisson.dev/projetos)
        private static readonly Color PaperBg = Color.FromArgb(251, 250, 247);          // --paper: #fbfaf7
        private static readonly Color SidebarBg = Color.FromArgb(243, 241, 234);        // warm parchment tint
        private static readonly Color CardBg = Color.FromArgb(255, 254, 250);           // --card: #fffefa
        private static readonly Color InkColor = Color.FromArgb(51, 44, 32);            // --ink: #332c20
        private static readonly Color MutedColor = Color.FromArgb(110, 105, 94);        // --muted: #6e695e
        private static readonly Color LineColor = Color.FromArgb(222, 219, 210);        // --line: #dedbd2
        private static readonly Color AccentTerracotta = Color.FromArgb(137, 81, 38);   // --accent: #895126
        private static readonly Color MossColor = Color.FromArgb(72, 83, 53);           // --moss: #485335
        private static readonly Color BtnPrimaryBg = Color.FromArgb(65, 87, 49);        // --button-surface: #415731
        private static readonly Color BtnPrimaryHover = Color.FromArgb(48, 69, 37);     // --button-wash: #304525
        private static readonly Color BtnPrimaryText = Color.FromArgb(255, 254, 248);   // --button-text: #fffef8
        private static readonly Color BtnSecondaryBg = Color.FromArgb(255, 254, 247);   // #fffef7
        private static readonly Color BtnSecondaryHover = Color.FromArgb(226, 233, 215);// #e2e9d7
        private static readonly Color BtnSecondaryText = Color.FromArgb(54, 70, 47);    // #36462f
        private static readonly Color TerminalBg = Color.FromArgb(43, 38, 30);          // warm espresso terminal
        private static readonly Color TerminalFg = Color.FromArgb(246, 244, 238);       // warm ivory

        public WizardForm()
        {
            Text = "Mangaba.AI Router · Instalador Comunitário";
            ClientSize = new Size(790, 560);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = PaperBg;
            ForeColor = InkColor;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            BuildLayout();
            ShowStep(0);
        }

        private Panel CreateCard(int x, int y, int w, int h)
        {
            Panel outer = new Panel();
            outer.Location = new Point(x, y);
            outer.Size = new Size(w, h);
            outer.BackColor = LineColor;
            outer.Padding = new Padding(1);

            Panel inner = new Panel();
            inner.Dock = DockStyle.Fill;
            inner.BackColor = CardBg;
            outer.Controls.Add(inner);
            return outer;
        }

        private void StylePrimaryButton(Button btn)
        {
            btn.BackColor = BtnPrimaryBg;
            btn.ForeColor = BtnPrimaryText;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = BtnPrimaryHover;
            btn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btn.Cursor = Cursors.Hand;
        }

        private void StyleSecondaryButton(Button btn)
        {
            btn.BackColor = BtnSecondaryBg;
            btn.ForeColor = BtnSecondaryText;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = LineColor;
            btn.FlatAppearance.MouseOverBackColor = BtnSecondaryHover;
            btn.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            btn.Cursor = Cursors.Hand;
        }

        private void BuildLayout()
        {
            // Left Sidebar
            Panel sidebar = new Panel();
            sidebar.Location = new Point(0, 0);
            sidebar.Size = new Size(226, 560);
            sidebar.BackColor = SidebarBg;
            Controls.Add(sidebar);

            Panel sidebarLine = new Panel();
            sidebarLine.Location = new Point(225, 0);
            sidebarLine.Size = new Size(1, 560);
            sidebarLine.BackColor = LineColor;
            sidebar.Controls.Add(sidebarLine);

            PictureBox logo = new PictureBox();
            logo.Location = new Point(20, 22);
            logo.Size = new Size(44, 44);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Image = InstallerEngine.LoadEmbeddedImage("mangaba-icon.png");
            sidebar.Controls.Add(logo);

            Label lblBrand = new Label();
            lblBrand.Text = "Mangaba.AI\nRouter";
            lblBrand.ForeColor = InkColor;
            lblBrand.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            lblBrand.Location = new Point(72, 20);
            lblBrand.Size = new Size(142, 48);
            sidebar.Controls.Add(lblBrand);

            Label lblBadge = new Label();
            lblBadge.Text = "REDE MANGABA · v1.4";
            lblBadge.ForeColor = AccentTerracotta;
            lblBadge.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lblBadge.Location = new Point(22, 76);
            lblBadge.Size = new Size(184, 18);
            sidebar.Controls.Add(lblBadge);

            Panel sideSep = new Panel();
            sideSep.Location = new Point(22, 102);
            sideSep.Size = new Size(180, 1);
            sideSep.BackColor = LineColor;
            sidebar.Controls.Add(sideSep);

            string[] stepNames = new string[]
            {
                "1. Termos e Aviso Legal",
                "2. Integrações",
                "3. Chave e Agentes",
                "4. Instalação",
                "5. Concluído"
            };
            for (int i = 0; i < TotalSteps; i++)
            {
                Label lbl = new Label();
                lbl.Text = stepNames[i];
                lbl.Location = new Point(22, 122 + (i * 38));
                lbl.Size = new Size(186, 26);
                lbl.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
                lbl.ForeColor = MutedColor;
                sidebar.Controls.Add(lbl);
                stepIndicators[i] = lbl;
            }

            Label lblOrch = new Label();
            lblOrch.Text = "Orquestrador padrão:\nmangaba-auto";
            lblOrch.ForeColor = MossColor;
            lblOrch.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            lblOrch.Location = new Point(22, 396);
            lblOrch.Size = new Size(184, 38);
            sidebar.Controls.Add(lblOrch);

            Panel creditSep = new Panel();
            creditSep.Location = new Point(22, 474);
            creditSep.Size = new Size(180, 1);
            creditSep.BackColor = LineColor;
            sidebar.Controls.Add(creditSep);

            Label lblCredit = new Label();
            lblCredit.Text = "Desenvolvido de forma\nindependente por Breno Aragão\npara a comunidade mangaba.ai";
            lblCredit.ForeColor = MutedColor;
            lblCredit.Font = new Font("Segoe UI", 8f);
            lblCredit.Location = new Point(22, 484);
            lblCredit.Size = new Size(188, 56);
            sidebar.Controls.Add(lblCredit);

            // Bottom Footer Bar
            Panel footer = new Panel();
            footer.Location = new Point(226, 496);
            footer.Size = new Size(564, 64);
            footer.BackColor = SidebarBg;
            Controls.Add(footer);

            Panel divider = new Panel();
            divider.Location = new Point(0, 0);
            divider.Size = new Size(564, 1);
            divider.BackColor = LineColor;
            footer.Controls.Add(divider);

            btnCancel = new Button();
            btnCancel.Text = "Cancelar";
            btnCancel.Size = new Size(96, 34);
            btnCancel.Location = new Point(24, 15);
            StyleSecondaryButton(btnCancel);
            btnCancel.Click += delegate { Close(); };
            footer.Controls.Add(btnCancel);

            btnBack = new Button();
            btnBack.Text = "< Voltar";
            btnBack.Size = new Size(100, 34);
            btnBack.Location = new Point(324, 15);
            StyleSecondaryButton(btnBack);
            btnBack.Click += delegate { if (!isInstalling && currentStep > 0) ShowStep(currentStep - 1); };
            footer.Controls.Add(btnBack);

            btnNext = new Button();
            btnNext.Text = "Avançar >";
            btnNext.Size = new Size(112, 34);
            btnNext.Location = new Point(432, 15);
            StylePrimaryButton(btnNext);
            btnNext.Click += OnNextClick;
            footer.Controls.Add(btnNext);

            for (int i = 0; i < TotalSteps; i++)
            {
                Panel p = new Panel();
                p.Location = new Point(226, 0);
                p.Size = new Size(564, 496);
                p.BackColor = PaperBg;
                p.Visible = false;
                Controls.Add(p);
                stepPanels[i] = p;
            }

            BuildStep0Terms(stepPanels[0]);
            BuildStep1Integrations(stepPanels[1]);
            BuildStep2ApiKey(stepPanels[2]);
            BuildStep3Install(stepPanels[3]);
            BuildStep4Done(stepPanels[4]);
        }

        private Label CreateEyebrow(string text)
        {
            Label lbl = new Label();
            lbl.Text = text.ToUpperInvariant();
            lbl.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lbl.ForeColor = AccentTerracotta;
            lbl.Location = new Point(28, 20);
            lbl.Size = new Size(508, 18);
            return lbl;
        }

        private Label CreateTitle(string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
            lbl.ForeColor = InkColor;
            lbl.Location = new Point(28, 38);
            lbl.Size = new Size(508, 32);
            return lbl;
        }

        private Label CreateSubtitle(string text, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 9.5f);
            lbl.ForeColor = MutedColor;
            lbl.Location = new Point(28, y);
            lbl.Size = new Size(508, 40);
            return lbl;
        }

        private void BuildStep0Terms(Panel p)
        {
            p.Controls.Add(CreateEyebrow("Transparência e Proteção Jurídica"));
            p.Controls.Add(CreateTitle("Termos de Uso e O que este Instalador Faz"));
            p.Controls.Add(CreateSubtitle("Leia atentamente antes de prosseguir. Todas as alterações ocorrem apenas no perfil do seu usuário.", 72));

            Panel card = CreateCard(28, 118, 508, 312);
            Panel inner = (Panel)card.Controls[0];

            TextBox txtTerms = new TextBox();
            txtTerms.Multiline = true;
            txtTerms.ReadOnly = true;
            txtTerms.ScrollBars = ScrollBars.Vertical;
            txtTerms.BorderStyle = BorderStyle.None;
            txtTerms.BackColor = CardBg;
            txtTerms.ForeColor = InkColor;
            txtTerms.Font = new Font("Segoe UI", 9f);
            txtTerms.Location = new Point(12, 10);
            txtTerms.Size = new Size(482, 290);
            txtTerms.Text =
                "1. AUTORIA INDEPENDENTE E CONTRIBUIÇÃO COMUNITÁRIA\r\n" +
                "Este instalador foi desenvolvido de forma independente por Breno Aragão como contribuição voluntária e gratuita à comunidade mangaba.ai (Rede Mangaba). Não se trata de um produto oficial, nem possui vínculo empregatício, endosso formal ou garantia corporativa da mangaba.ai, Google (Antigravity), Microsoft/GitHub (Copilot/VS Code), OpenAI (Codex) ou Anthropic (Claude Code).\r\n\r\n" +
                "2. O QUE ESTE INSTALADOR FAZ NO SEU COMPUTADOR (TRANSPARÊNCIA)\r\n" +
                "• Cofre de credenciais: criptografa sua chave da API utilizando Windows DPAPI (restrito ao seu usuário atual) em %LOCALAPPDATA%\\mangaba-router\\api_key.dpapi com ACL NTFS restrita. A chave nunca é gravada em texto puro nos scripts ou arquivos de configuração.\r\n" +
                "• Orquestrador padrão: configura 'mangaba-auto' como orquestrador padrão e executa um teste de comunicação com os agentes Mangaba disponíveis na sua conta.\r\n" +
                "• Google Antigravity (opcional): grava o plugin MCP em %USERPROFILE%\\.gemini\\config\\plugins\\mangaba-router\\ e valida tools/list via Node.js.\r\n" +
                "• GitHub Copilot / VS Code (opcional): cria backup (.bak) se existir e registra o servidor MCP 'mangaba-ai' em %APPDATA%\\Code\\User\\mcp.json.\r\n" +
                "• OpenAI Codex (opcional): grava %USERPROFILE%\\.codex\\config.toml (com backup .bak), registra a variável de usuário MANGABA_API_KEY (exigida pela extensão/app do Codex) e cria o comando 'codex-mangaba'.\r\n" +
                "• Claude Code (opcional): cria o comando seguro 'claude-mangaba' apontando para a Anthropic Messages API (base sem /v1).\r\n" +
                "• PATH do usuário: adiciona %LOCALAPPDATA%\\mangaba-router\\bin ao PATH apenas do usuário atual (sem exigir Administrador).\r\n\r\n" +
                "3. ISENÇÃO DE GARANTIAS E LIMITAÇÃO DE RESPONSABILIDADE\r\n" +
                "Este software é fornecido \"NO ESTADO EM QUE SE ENCONTRA\" (\"AS IS\"), sem garantias expressas ou implícitas. O usuário é o único responsável pela guarda de sua chave de API, pelo consumo de tokens/limites e pelo cumprimento dos termos de serviço da mangaba.ai e das ferramentas integradas. O autor independente (Breno Aragão) não se responsabiliza por danos diretos, indiretos, perda de dados, indisponibilidades ou uso indevido de credenciais.\r\n\r\n" +
                "4. REMOÇÃO E REVERSIBILIDADE\r\n" +
                "Você pode remover tudo excluindo %USERPROFILE%\\.gemini\\config\\plugins\\mangaba-router\\ e %LOCALAPPDATA%\\mangaba-router\\, e restaurando os backups .bak em ~/.codex/config.toml e %APPDATA%\\Code\\User\\mcp.json.";
            inner.Controls.Add(txtTerms);
            p.Controls.Add(card);

            chkAcceptTerms = new CheckBox();
            chkAcceptTerms.Text = "Li, compreendi o que o instalador faz e aceito os Termos de Uso e o Aviso Legal.";
            chkAcceptTerms.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            chkAcceptTerms.ForeColor = InkColor;
            chkAcceptTerms.Location = new Point(28, 444);
            chkAcceptTerms.Size = new Size(508, 28);
            chkAcceptTerms.CheckedChanged += delegate
            {
                if (currentStep == 0)
                {
                    btnNext.Enabled = chkAcceptTerms.Checked;
                    btnNext.BackColor = chkAcceptTerms.Checked ? BtnPrimaryBg : LineColor;
                    btnNext.ForeColor = chkAcceptTerms.Checked ? BtnPrimaryText : MutedColor;
                }
            };
            p.Controls.Add(chkAcceptTerms);
        }

        private void BuildStep1Integrations(Panel p)
        {
            p.Controls.Add(CreateEyebrow("Configuração · Orquestrador mangaba-auto"));
            p.Controls.Add(CreateTitle("Escolha as integrações"));
            p.Controls.Add(CreateSubtitle("Selecione as ferramentas que deseja configurar com o Mangaba.AI Router (orquestrador: mangaba-auto).", 72));

            // Card 1: Antigravity
            Panel c1 = CreateCard(28, 118, 508, 82);
            Panel i1 = (Panel)c1.Controls[0];
            chkAntigravity = new CheckBox();
            chkAntigravity.Text = "Google Antigravity (Plugin MCP mangaba-router)";
            chkAntigravity.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            chkAntigravity.ForeColor = InkColor;
            chkAntigravity.Checked = true;
            chkAntigravity.Location = new Point(14, 10);
            chkAntigravity.Size = new Size(478, 22);
            i1.Controls.Add(chkAntigravity);

            Label d1 = new Label();
            d1.Text = "Servidor MCP local com 6 ferramentas (OpenAI, Anthropic, Embeddings e Rerank) e mangaba-auto como orquestrador. Requer Node.js 18+.";
            d1.ForeColor = MutedColor;
            d1.Location = new Point(34, 36);
            d1.Size = new Size(458, 36);
            i1.Controls.Add(d1);
            p.Controls.Add(c1);

            // Card 2: GitHub Copilot (VS Code)
            Panel c2 = CreateCard(28, 210, 508, 82);
            Panel i2 = (Panel)c2.Controls[0];
            chkCopilot = new CheckBox();
            chkCopilot.Text = "GitHub Copilot (VS Code MCP — Code\\User\\mcp.json)";
            chkCopilot.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            chkCopilot.ForeColor = InkColor;
            chkCopilot.Checked = true;
            chkCopilot.Location = new Point(14, 10);
            chkCopilot.Size = new Size(478, 22);
            i2.Controls.Add(chkCopilot);

            Label d2 = new Label();
            d2.Text = "Registra o servidor MCP 'mangaba-ai' no VS Code / GitHub Copilot (com backup .bak) lendo a chave do cofre DPAPI.";
            d2.ForeColor = MutedColor;
            d2.Location = new Point(34, 36);
            d2.Size = new Size(458, 36);
            i2.Controls.Add(d2);
            p.Controls.Add(c2);

            // Card 3: Codex
            Panel c3 = CreateCard(28, 302, 508, 82);
            Panel i3 = (Panel)c3.Controls[0];
            chkCodex = new CheckBox();
            chkCodex.Text = "OpenAI Codex CLI (~/.codex/config.toml + codex-mangaba)";
            chkCodex.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            chkCodex.ForeColor = InkColor;
            chkCodex.Checked = true;
            chkCodex.Location = new Point(14, 10);
            chkCodex.Size = new Size(478, 22);
            i3.Controls.Add(chkCodex);

            Label d3 = new Label();
            d3.Text = "Configura o provedor Mangaba na Responses API (model = mangaba-auto, backup .bak) e o comando seguro 'codex-mangaba'.";
            d3.ForeColor = MutedColor;
            d3.Location = new Point(34, 36);
            d3.Size = new Size(458, 36);
            i3.Controls.Add(d3);
            p.Controls.Add(c3);

            // Card 4: Claude Code
            Panel c4 = CreateCard(28, 394, 508, 82);
            Panel i4 = (Panel)c4.Controls[0];
            chkClaudeCode = new CheckBox();
            chkClaudeCode.Text = "Claude Code (comando claude-mangaba — Anthropic API)";
            chkClaudeCode.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            chkClaudeCode.ForeColor = InkColor;
            chkClaudeCode.Checked = true;
            chkClaudeCode.Location = new Point(14, 10);
            chkClaudeCode.Size = new Size(478, 22);
            i4.Controls.Add(chkClaudeCode);

            Label d4 = new Label();
            d4.Text = "Cria o launcher 'claude-mangaba' na Messages API (base sem /v1, orquestrador mangaba-auto) lendo a chave do cofre DPAPI.";
            d4.ForeColor = MutedColor;
            d4.Location = new Point(34, 36);
            d4.Size = new Size(458, 36);
            i4.Controls.Add(d4);
            p.Controls.Add(c4);
        }

        private void BuildStep2ApiKey(Panel p)
        {
            p.Controls.Add(CreateEyebrow("Autenticação e Validação dos Agentes"));
            p.Controls.Add(CreateTitle("Cole sua chave da API"));
            p.Controls.Add(CreateSubtitle("Teste a comunicação com todos os agentes Mangaba e confirme o orquestrador mangaba-auto antes ou durante a instalação.", 72));

            Panel card = CreateCard(28, 118, 508, 356);
            Panel inner = (Panel)card.Controls[0];

            Label lblKey = new Label();
            lblKey.Text = "Chave da API do Mangaba.AI (ex.: mr-...):";
            lblKey.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblKey.ForeColor = InkColor;
            lblKey.Location = new Point(16, 14);
            lblKey.Size = new Size(474, 20);
            inner.Controls.Add(lblKey);

            txtApiKey = new TextBox();
            txtApiKey.Location = new Point(16, 38);
            txtApiKey.Size = new Size(474, 26);
            txtApiKey.UseSystemPasswordChar = true;
            txtApiKey.BackColor = PaperBg;
            txtApiKey.ForeColor = InkColor;
            inner.Controls.Add(txtApiKey);

            chkShowKey = new CheckBox();
            chkShowKey.Text = "Mostrar chave";
            chkShowKey.ForeColor = MutedColor;
            chkShowKey.Location = new Point(16, 70);
            chkShowKey.Size = new Size(130, 22);
            chkShowKey.CheckedChanged += delegate { txtApiKey.UseSystemPasswordChar = !chkShowKey.Checked; };
            inner.Controls.Add(chkShowKey);

            LinkLabel lnkConsole = new LinkLabel();
            lnkConsole.Text = "Obter chave no console mangabarouter.store";
            lnkConsole.LinkColor = AccentTerracotta;
            lnkConsole.ActiveLinkColor = MossColor;
            lnkConsole.Location = new Point(210, 72);
            lnkConsole.Size = new Size(280, 22);
            lnkConsole.TextAlign = ContentAlignment.TopRight;
            lnkConsole.LinkClicked += delegate
            {
                try { Process.Start("https://mangabarouter.store/console/onboarding"); } catch { }
            };
            inner.Controls.Add(lnkConsole);

            Label lblBase = new Label();
            lblBase.Text = "URL base da API (padrão recomendado):";
            lblBase.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblBase.ForeColor = InkColor;
            lblBase.Location = new Point(16, 104);
            lblBase.Size = new Size(474, 20);
            inner.Controls.Add(lblBase);

            txtBaseUrl = new TextBox();
            txtBaseUrl.Text = "https://mangabarouter.store/v1";
            txtBaseUrl.Location = new Point(16, 126);
            txtBaseUrl.Size = new Size(474, 26);
            txtBaseUrl.BackColor = PaperBg;
            txtBaseUrl.ForeColor = InkColor;
            inner.Controls.Add(txtBaseUrl);

            btnTestKey = new Button();
            btnTestKey.Text = "Testar chave e agentes Mangaba";
            btnTestKey.Size = new Size(224, 32);
            btnTestKey.Location = new Point(16, 164);
            StyleSecondaryButton(btnTestKey);
            btnTestKey.Click += OnTestConnectionClick;
            inner.Controls.Add(btnTestKey);

            txtTestLog = new TextBox();
            txtTestLog.Location = new Point(16, 206);
            txtTestLog.Size = new Size(474, 134);
            txtTestLog.Multiline = true;
            txtTestLog.ReadOnly = true;
            txtTestLog.ScrollBars = ScrollBars.Vertical;
            txtTestLog.BackColor = TerminalBg;
            txtTestLog.ForeColor = TerminalFg;
            txtTestLog.Font = new Font("Consolas", 8.5f);
            txtTestLog.Text = "Clique em 'Testar chave e agentes Mangaba' para validar a comunicação com mangaba-auto e os agentes antes de instalar (também executado automaticamente na instalação).";
            inner.Controls.Add(txtTestLog);

            p.Controls.Add(card);
        }

        private void BuildStep3Install(Panel p)
        {
            p.Controls.Add(CreateEyebrow("Execução e Validação"));
            p.Controls.Add(CreateTitle("Instalando e validando agentes..."));
            p.Controls.Add(CreateSubtitle("Gravando integrações, configurando mangaba-auto como orquestrador e validando os agentes Mangaba.", 72));

            progressBar = new ProgressBar();
            progressBar.Location = new Point(28, 120);
            progressBar.Size = new Size(508, 22);
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            p.Controls.Add(progressBar);

            Panel logCard = CreateCard(28, 156, 508, 316);
            Panel logInner = (Panel)logCard.Controls[0];
            logInner.BackColor = TerminalBg;

            txtLog = new TextBox();
            txtLog.Location = new Point(10, 10);
            txtLog.Size = new Size(486, 294);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = TerminalBg;
            txtLog.ForeColor = TerminalFg;
            txtLog.Font = new Font("Consolas", 9f);
            logInner.Controls.Add(txtLog);
            p.Controls.Add(logCard);
        }

        private void BuildStep4Done(Panel p)
        {
            p.Controls.Add(CreateEyebrow("Pronto para uso"));
            p.Controls.Add(CreateTitle("Instalação concluída"));
            p.Controls.Add(CreateSubtitle("Suas integrações com o Mangaba.AI Router foram configuradas com mangaba-auto como orquestrador.", 72));

            Panel card = CreateCard(28, 120, 508, 352);
            Panel inner = (Panel)card.Controls[0];

            txtSummary = new TextBox();
            txtSummary.Location = new Point(14, 12);
            txtSummary.Size = new Size(478, 326);
            txtSummary.Multiline = true;
            txtSummary.ReadOnly = true;
            txtSummary.BorderStyle = BorderStyle.None;
            txtSummary.ScrollBars = ScrollBars.Vertical;
            txtSummary.BackColor = CardBg;
            txtSummary.ForeColor = InkColor;
            txtSummary.Font = new Font("Segoe UI", 9.5f);
            inner.Controls.Add(txtSummary);
            p.Controls.Add(card);
        }

        private void ShowStep(int step)
        {
            currentStep = step;
            for (int i = 0; i < TotalSteps; i++)
            {
                stepPanels[i].Visible = (i == step);
                if (i == step)
                {
                    stepIndicators[i].ForeColor = InkColor;
                    stepIndicators[i].Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                }
                else if (i < step)
                {
                    stepIndicators[i].ForeColor = MossColor;
                    stepIndicators[i].Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
                }
                else
                {
                    stepIndicators[i].ForeColor = MutedColor;
                    stepIndicators[i].Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
                }
            }

            btnBack.Visible = (step == 1 || step == 2);
            btnCancel.Visible = (step < 4);

            if (step == 0)
            {
                btnNext.Text = "Avançar >";
                btnNext.Enabled = chkAcceptTerms.Checked;
                btnNext.BackColor = chkAcceptTerms.Checked ? BtnPrimaryBg : LineColor;
                btnNext.ForeColor = chkAcceptTerms.Checked ? BtnPrimaryText : MutedColor;
            }
            else if (step == 1)
            {
                btnNext.Text = "Avançar >";
                btnNext.Enabled = true;
                btnNext.BackColor = BtnPrimaryBg;
                btnNext.ForeColor = BtnPrimaryText;
            }
            else if (step == 2)
            {
                btnNext.Text = "Instalar";
                btnNext.Enabled = true;
                btnNext.BackColor = BtnPrimaryBg;
                btnNext.ForeColor = BtnPrimaryText;
                txtApiKey.Focus();
            }
            else if (step == 3)
            {
                btnNext.Text = "Instalando...";
                btnNext.Enabled = false;
                btnNext.BackColor = LineColor;
                btnNext.ForeColor = MutedColor;
                btnCancel.Enabled = false;
            }
            else if (step == 4)
            {
                btnNext.Text = "Concluir";
                btnNext.Enabled = true;
                btnNext.BackColor = BtnPrimaryBg;
                btnNext.ForeColor = BtnPrimaryText;
            }
        }

        private void OnTestConnectionClick(object sender, EventArgs e)
        {
            string key = (txtApiKey.Text ?? "").Trim();
            string baseUrl = (txtBaseUrl.Text ?? "").Trim();
            if (string.IsNullOrEmpty(key))
            {
                txtTestLog.Text = "[AVISO] Cole sua chave da API antes de testar.";
                return;
            }
            btnTestKey.Enabled = false;
            txtTestLog.Text = "Iniciando validação dos agentes Mangaba..." + Environment.NewLine;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    InstallerEngine.ValidateAllMangabaAgents(baseUrl, key, delegate(string line)
                    {
                        BeginInvoke((Action)delegate
                        {
                            txtTestLog.AppendText(line + Environment.NewLine);
                        });
                    });
                    BeginInvoke((Action)delegate { btnTestKey.Enabled = true; });
                }
                catch (Exception ex)
                {
                    string safe = InstallerEngine.RedactSecrets(ex.Message, key);
                    BeginInvoke((Action)delegate
                    {
                        txtTestLog.AppendText("[ERRO] " + safe + Environment.NewLine);
                        btnTestKey.Enabled = true;
                    });
                }
            });
        }

        private void OnNextClick(object sender, EventArgs e)
        {
            if (currentStep == 0)
            {
                if (!chkAcceptTerms.Checked)
                {
                    MessageBox.Show("Aceite os Termos de Uso e o Aviso Legal para prosseguir.", "Mangaba.AI Router", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                ShowStep(1);
                return;
            }

            if (currentStep == 1)
            {
                if (!chkAntigravity.Checked && !chkCopilot.Checked && !chkCodex.Checked && !chkClaudeCode.Checked)
                {
                    MessageBox.Show("Selecione pelo menos uma integração para continuar.", "Mangaba.AI Router", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                ShowStep(2);
                return;
            }

            if (currentStep == 2)
            {
                if (string.IsNullOrWhiteSpace(txtApiKey.Text))
                {
                    MessageBox.Show("Cole sua chave da API do Mangaba.AI para continuar.", "Mangaba.AI Router", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtApiKey.Focus();
                    return;
                }
                StartInstallation();
                return;
            }

            if (currentStep == 4)
            {
                Close();
            }
        }

        private void StartInstallation()
        {
            InstallOptions opts = new InstallOptions();
            opts.ApiKey = txtApiKey.Text.Trim();
            opts.BaseUrlV1 = txtBaseUrl.Text.Trim();
            opts.OrchestratorModel = "mangaba-auto";
            opts.InstallAntigravity = chkAntigravity.Checked;
            opts.InstallCopilot = chkCopilot.Checked;
            opts.InstallCodex = chkCodex.Checked;
            opts.InstallClaudeCode = chkClaudeCode.Checked;

            txtLog.Clear();
            progressBar.Value = 0;
            isInstalling = true;
            ShowStep(3);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<string> summary = InstallerEngine.RunInstall(opts, delegate(int pct, string msg)
                    {
                        BeginInvoke((Action)delegate
                        {
                            progressBar.Value = Math.Max(0, Math.Min(100, pct));
                            txtLog.AppendText(msg + Environment.NewLine);
                        });
                    });

                    BeginInvoke((Action)delegate
                    {
                        isInstalling = false;
                        txtApiKey.Clear();

                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine("Integrações configuradas com sucesso (Orquestrador: mangaba-auto):");
                        sb.AppendLine();
                        foreach (string item in summary)
                        {
                            sb.AppendLine("• " + item);
                        }
                        sb.AppendLine();
                        sb.AppendLine("Próximos passos:");
                        if (opts.InstallAntigravity)
                        {
                            sb.AppendLine("• Antigravity: reinicie o app e teste \"Liste os modelos disponíveis no Mangaba Router\".");
                        }
                        if (opts.InstallCopilot)
                        {
                            sb.AppendLine("• GitHub Copilot (VS Code): recarregue o VS Code e habilite as ferramentas MCP 'mangaba-ai' no chat.");
                        }
                        if (opts.InstallCodex)
                        {
                            sb.AppendLine("• OpenAI Codex: feche e reabra o Codex / VS Code (para carregar MANGABA_API_KEY) ou execute 'codex-mangaba' em um novo terminal.");
                        }
                        if (opts.InstallClaudeCode)
                        {
                            sb.AppendLine("• Claude Code: abra um novo terminal e execute 'claude-mangaba'.");
                        }
                        sb.AppendLine();
                        sb.AppendLine("Segurança: chave criptografada via Windows DPAPI em %LOCALAPPDATA%\\mangaba-router\\api_key.dpapi.");
                        sb.AppendLine("— Desenvolvido de forma independente por Breno Aragão como contribuição à comunidade mangaba.ai.");

                        txtSummary.Text = sb.ToString();
                        ShowStep(4);
                    });
                }
                catch (Exception ex)
                {
                    string safe = InstallerEngine.RedactSecrets(ex.Message, opts.ApiKey);
                    BeginInvoke((Action)delegate
                    {
                        isInstalling = false;
                        txtLog.AppendText(Environment.NewLine + "[ERRO] " + safe + Environment.NewLine);
                        btnBack.Visible = true;
                        btnBack.Enabled = true;
                        btnCancel.Enabled = true;
                        MessageBox.Show("Erro durante a instalação:\n\n" + safe, "Mangaba.AI Router", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length >= 2 && args[0] == "--self-test")
            {
                return RunSelfTest(args[1]);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new WizardForm());
            return 0;
        }

        private static int RunSelfTest(string tempRoot)
        {
            try
            {
                string userRoot = Path.Combine(tempRoot, "userprofile");
                string localAppRoot = Path.Combine(tempRoot, "localappdata");
                string appDataRoot = Path.Combine(tempRoot, "appdata");
                Directory.CreateDirectory(userRoot);
                Directory.CreateDirectory(localAppRoot);
                Directory.CreateDirectory(appDataRoot);

                InstallOptions opts = new InstallOptions();
                opts.ApiKey = "mr-11112222333344445555666677778888";
                opts.BaseUrlV1 = "https://mangabarouter.store/v1";
                opts.OrchestratorModel = "mangaba-auto";
                opts.InstallAntigravity = true;
                opts.InstallCopilot = true;
                opts.InstallCodex = true;
                opts.InstallClaudeCode = true;
                opts.UserProfileRoot = userRoot;
                opts.LocalAppDataRoot = localAppRoot;
                opts.AppDataRoot = appDataRoot;
                opts.ModifyUserPath = false;
                opts.TestConnection = false;

                List<string> summary = InstallerEngine.RunInstall(opts, delegate(int pct, string msg)
                {
                    Console.WriteLine(string.Format("[{0,3}%] {1}", pct, msg));
                });

                string[] expected = new string[]
                {
                    Path.Combine(localAppRoot, @"mangaba-router\api_key.dpapi"),
                    Path.Combine(localAppRoot, @"mangaba-router\mcp\server.mjs"),
                    Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\plugin.json"),
                    Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\mcp_config.json"),
                    Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\mcp\server.mjs"),
                    Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\scripts\set-key.ps1"),
                    Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\skills\mangaba-router\SKILL.md"),
                    Path.Combine(appDataRoot, @"Code\User\mcp.json"),
                    Path.Combine(userRoot, @".codex\config.toml"),
                    Path.Combine(localAppRoot, @"mangaba-router\scripts\run-codex.ps1"),
                    Path.Combine(localAppRoot, @"mangaba-router\bin\codex-mangaba.cmd"),
                    Path.Combine(localAppRoot, @"mangaba-router\scripts\run-claude.ps1"),
                    Path.Combine(localAppRoot, @"mangaba-router\bin\claude-mangaba.cmd"),
                };
                foreach (string f in expected)
                {
                    if (!File.Exists(f)) throw new Exception("Arquivo esperado ausente: " + f);
                }

                // Verify DPAPI round-trip
                string b64 = File.ReadAllText(Path.Combine(localAppRoot, @"mangaba-router\api_key.dpapi")).Trim();
                byte[] dec = ProtectedData.Unprotect(Convert.FromBase64String(b64), null, DataProtectionScope.CurrentUser);
                if (Encoding.UTF8.GetString(dec) != opts.ApiKey) throw new Exception("DPAPI mismatch");

                // Verify zero plaintext API key
                foreach (string f in expected)
                {
                    if (f.EndsWith(".dpapi")) continue;
                    string txt = File.ReadAllText(f);
                    if (txt.Contains(opts.ApiKey)) throw new Exception("Chave encontrada em texto puro em: " + f);
                }

                // Verify mangaba-auto orchestrator in all 4 integrations
                if (!File.ReadAllText(Path.Combine(userRoot, @".gemini\config\plugins\mangaba-router\mcp_config.json")).Contains("mangaba-auto"))
                    throw new Exception("mangaba-auto ausente no Antigravity");
                if (!File.ReadAllText(Path.Combine(appDataRoot, @"Code\User\mcp.json")).Contains("mangaba-auto"))
                    throw new Exception("mangaba-auto ausente no Copilot/VS Code");
                string codexTomlOut = File.ReadAllText(Path.Combine(userRoot, @".codex\config.toml"));
                if (!codexTomlOut.Contains("[profiles.mangaba]") || !codexTomlOut.Contains("model = \"mangaba-auto\"") || !codexTomlOut.Contains("[mcp_servers.mangaba-ai]"))
                    throw new Exception("Perfil/MCP do Mangaba ausente no Codex");
                string claudePs1 = File.ReadAllText(Path.Combine(localAppRoot, @"mangaba-router\scripts\run-claude.ps1"));
                if (!claudePs1.Contains("ANTHROPIC_BASE_URL = 'https://mangabarouter.store'") || !claudePs1.Contains("ANTHROPIC_MODEL = 'mangaba-auto'"))
                    throw new Exception("Configuração incorreta no Claude Code");

                Console.WriteLine("SELF_TEST_ALL_4_INTEGRATIONS_AND_ORCHESTRATOR_OK (" + summary.Count + " integracoes)");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("SELF_TEST_FAILED: " + ex.Message);
                return 1;
            }
        }
    }
}
