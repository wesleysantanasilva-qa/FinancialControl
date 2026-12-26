# Funções usadas por dev-iniciar.ps1 e dev-parar.ps1. Não rode este arquivo sozinho.
# Só para o ambiente local de desenvolvimento: nada aqui mexe em git, em volumes ou em senhas.

$script:Raiz = Split-Path -Parent $PSScriptRoot
$script:PortaApi = 5000
$script:PortaVite = 5173
# Estado (PIDs e logs) fica na pasta temporária do usuário, fora do repositório.
$script:PastaEstado = Join-Path ([IO.Path]::GetTempPath()) 'FinancialControl-dev'
$script:ArquivoPids = Join-Path $script:PastaEstado 'pids.json'
$script:LogApi = Join-Path $script:PastaEstado 'api.log'
$script:LogVite = Join-Path $script:PastaEstado 'vite.log'

function Escrever-Passo([string]$texto) { Write-Host "==> $texto" -ForegroundColor Cyan }
function Escrever-Ok([string]$texto) { Write-Host "    OK: $texto" -ForegroundColor Green }
function Escrever-Aviso([string]$texto) { Write-Host "    AVISO: $texto" -ForegroundColor Yellow }
function Escrever-Erro([string]$texto) { Write-Host "ERRO: $texto" -ForegroundColor Red }

function Testar-Comando([string]$nome) { [bool](Get-Command $nome -ErrorAction SilentlyContinue) }

function Testar-Docker {
    if (-not (Testar-Comando 'docker')) { return $false }
    docker info --format '{{.ServerVersion}}' *> $null
    return $LASTEXITCODE -eq 0
}

# Processo que escuta na porta (ou $null), com nome, caminho e linha de comando.
function Obter-ProcessoNaPorta([int]$porta) {
    $conexao = Get-NetTCPConnection -LocalPort $porta -State Listen -ErrorAction SilentlyContinue |
        Where-Object { $_.OwningProcess -gt 0 } | Select-Object -First 1
    if (-not $conexao) { return $null }
    $id = [int]$conexao.OwningProcess
    $info = Get-CimInstance Win32_Process -Filter "ProcessId = $id" -ErrorAction SilentlyContinue
    [pscustomobject]@{
        Id          = $id
        Nome        = if ($info) { $info.Name } else { '(desconhecido)' }
        Caminho     = if ($info) { $info.ExecutablePath } else { $null }
        LinhaComando = if ($info) { $info.CommandLine } else { $null }
    }
}

# "Do projeto" = executável ou linha de comando dentro da raiz deste repositório
# (FinancialControl.Web.exe em src\...\bin, ou node rodando frontend\node_modules\vite).
function Testar-ProcessoDoProjeto($processo) {
    if (-not $processo) { return $false }
    $raiz = $script:Raiz.TrimEnd('\') + '\'
    foreach ($texto in @($processo.Caminho, $processo.LinhaComando)) {
        if ($texto -and $texto.IndexOf($raiz, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
    }
    return $false
}

function Descrever-Processo($processo) {
    $texto = "PID $($processo.Id) ($($processo.Nome))"
    if ($processo.Caminho) { $texto += " em $($processo.Caminho)" }
    return $texto
}

function Ler-Estado {
    if (-not (Test-Path $script:ArquivoPids)) { return $null }
    try { Get-Content $script:ArquivoPids -Raw | ConvertFrom-Json } catch { $null }
}

function Salvar-Estado($estado) {
    New-Item -ItemType Directory -Force $script:PastaEstado | Out-Null
    $estado | ConvertTo-Json | Set-Content $script:ArquivoPids -Encoding utf8
}

function Testar-ProcessoVivo($id) {
    if (-not $id) { return $false }
    [bool](Get-Process -Id $id -ErrorAction SilentlyContinue)
}

# Encerra o processo e todos os filhos (a janela do PowerShell, o dotnet/npm e o node/API).
function Parar-ArvoreDeProcessos([int]$id) {
    if (-not (Testar-ProcessoVivo $id)) { return $false }
    taskkill /PID $id /T /F *> $null
    Start-Sleep -Milliseconds 300
    if (Testar-ProcessoVivo $id) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    return $true
}

function Esperar-PortaLivre([int]$porta, [int]$segundos = 15) {
    $limite = (Get-Date).AddSeconds($segundos)
    while ((Get-Date) -lt $limite) {
        if (-not (Obter-ProcessoNaPorta $porta)) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return -not (Obter-ProcessoNaPorta $porta)
}

# Código HTTP da URL, ou 0 se não respondeu.
function Obter-CodigoHttp([string]$url) {
    try {
        $resposta = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
        return [int]$resposta.StatusCode
    } catch {
        if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode }
        return 0
    }
}

# IPv4 do adaptador com gateway padrão (Wi-Fi ou Ethernet), ignorando vEthernet (WSL/Hyper-V).
function Obter-IpDaRede {
    $config = Get-NetIPConfiguration -ErrorAction SilentlyContinue |
        Where-Object { $_.IPv4DefaultGateway -and $_.InterfaceAlias -notlike 'vEthernet*' -and $_.NetAdapter.Status -eq 'Up' } |
        Sort-Object { if ($_.InterfaceAlias -match 'Wi-?Fi|Wireless|WLAN') { 0 } else { 1 } } |
        Select-Object -First 1
    if (-not $config) { return $null }
    ($config.IPv4Address | Where-Object { $_.IPAddress -notlike '169.254.*' } | Select-Object -First 1).IPAddress
}
