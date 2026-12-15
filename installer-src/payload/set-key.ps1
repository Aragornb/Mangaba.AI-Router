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
