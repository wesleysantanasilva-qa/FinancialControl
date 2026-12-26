<#
.SYNOPSIS
    Sobe o ambiente local de desenvolvimento: banco, migrations, API (5000) e Vite (5173).
.DESCRIPTION
    Só para desenvolvimento local, nunca em produção. Idempotente: o que já estiver no ar não é
    duplicado. API e Vite abrem em janelas próprias do PowerShell (minimizadas) e também gravam o
    log na pasta temporária do usuário. Para encerrar tudo: scripts\dev-parar.ps1.
.PARAMETER Rede
    Sobe o Vite com --host (npm run dev:rede) para acessar pelo celular na rede local de confiança.
.PARAMETER SemNavegador
    Não abre o navegador ao final.
.EXAMPLE
    .\scripts\dev-iniciar.ps1
.EXAMPLE
    .\scripts\dev-iniciar.ps1 -Rede -SemNavegador
#>
[CmdletBinding()]
param(
    [switch]$Rede,
    [switch]$SemNavegador
)

$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'dev-comum.ps1')

$urlApi = "http://localhost:$PortaApi"
$urlLocal = "http://localhost:$PortaVite"

function Sair-ComErro([string]$texto, [string[]]$detalhes = @()) {
    Escrever-Erro $texto
    foreach ($linha in $detalhes) { Write-Host "       $linha" }
    exit 1
}

# Comando de uma janela nova do PowerShell, passado codificado para não sofrer com aspas e espaços.
function Iniciar-Janela([string]$titulo, [string]$pasta, [string]$comando, [string]$log) {
    $aspas = { param($t) "'" + $t.Replace("'", "''") + "'" }
    $codigoFonte = @"
`$Host.UI.RawUI.WindowTitle = $(& $aspas $titulo)
Set-Location -LiteralPath $(& $aspas $pasta)
`$env:ASPNETCORE_ENVIRONMENT = 'Development'
Write-Host 'Log também em: $($log.Replace("'", "''"))'
$comando 2>&1 | Tee-Object -FilePath $(& $aspas $log)
"@
    $codificado = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($codigoFonte))
    $exe = (Get-Process -Id $PID).Path
    $processo = Start-Process -FilePath $exe -ArgumentList '-NoLogo', '-NoExit', '-NoProfile', '-EncodedCommand', $codificado `
        -WindowStyle Minimized -PassThru
    return $processo.Id
}

function Mostrar-FimDoLog([string]$log) {
    if (Test-Path $log) {
        Write-Host "       Últimas linhas de ${log}:"
        Get-Content $log -Tail 15 | ForEach-Object { Write-Host "       | $_" }
    }
}

Write-Host "FinancialControl - ambiente local de desenvolvimento" -ForegroundColor White
Write-Host "Raiz: $Raiz"

# ---------------------------------------------------------------- Pré-checagens
Escrever-Passo 'Pré-checagens'
$problemas = @()
if (-not (Testar-Comando 'docker')) { $problemas += 'Docker não encontrado. Instale o Docker Desktop.' }
elseif (-not (Testar-Docker)) { $problemas += 'O Docker não está em execução. Abra o Docker Desktop e espere ele ficar pronto.' }
if (-not (Testar-Comando 'dotnet')) { $problemas += 'dotnet não encontrado. Instale o SDK do .NET 10.' }
if (-not (Testar-Comando 'node')) { $problemas += 'node não encontrado. Instale o Node.js (LTS).' }
if (-not (Testar-Comando 'npm')) { $problemas += 'npm não encontrado. Ele vem com o Node.js.' }

$apiNoAr = $false
$viteNoAr = $false
foreach ($item in @(@{ Porta = $PortaApi; Nome = 'API' }, @{ Porta = $PortaVite; Nome = 'Vite' })) {
    $processo = Obter-ProcessoNaPorta $item.Porta
    if (-not $processo) { continue }
    if (Testar-ProcessoDoProjeto $processo) {
        if ($item.Nome -eq 'API') { $apiNoAr = $true } else { $viteNoAr = $true }
    } else {
        $problemas += "A porta $($item.Porta) ($($item.Nome)) está ocupada por outro programa: $(Descrever-Processo $processo). Feche-o você mesmo; o script não encerra processos de fora do projeto."
    }
}

if (-not $apiNoAr -and (Testar-Comando 'dotnet')) {
    dotnet ef --version *> $null
    if ($LASTEXITCODE -ne 0) { $problemas += 'Ferramenta dotnet-ef não encontrada. Instale com: dotnet tool install --global dotnet-ef --version "10.*"' }
}

if ($problemas.Count -gt 0) { Sair-ComErro 'Não dá para subir o ambiente:' $problemas }
Escrever-Ok 'Docker, dotnet e node disponíveis; portas livres ou já com o projeto no ar.'

$estado = Ler-Estado
if ($viteNoAr -and $estado -and $null -ne $estado.Rede -and [bool]$estado.Rede -ne [bool]$Rede) {
    $modo = if ($estado.Rede) { 'de rede (-Rede)' } else { 'local' }
    Escrever-Aviso "O Vite já está no ar no modo $modo. Para trocar de modo, rode scripts\dev-parar.ps1 -ManterBanco e suba de novo."
}

# ---------------------------------------------------------------- Dependências do front
if (-not (Test-Path (Join-Path $Raiz 'frontend\node_modules'))) {
    Escrever-Passo 'Instalando dependências do front (npm ci, só na primeira vez)'
    Push-Location (Join-Path $Raiz 'frontend')
    npm ci
    $codigo = $LASTEXITCODE
    Pop-Location
    if ($codigo -ne 0) { Sair-ComErro 'npm ci falhou. Veja a saída acima.' }
}

# ---------------------------------------------------------------- Banco
Escrever-Passo 'Banco (docker compose up -d db)'
Push-Location $Raiz
$saida = docker compose up -d db 2>&1 | Out-String
$codigo = $LASTEXITCODE
Pop-Location
if ($codigo -ne 0) {
    Sair-ComErro 'Não consegui subir o banco.' (@($saida.Trim() -split "`r?`n") + 'Se a porta 5432 estiver ocupada, feche o outro PostgreSQL.')
}

$limiteBanco = (Get-Date).AddSeconds(60)
$bancoPronto = $false
Push-Location $Raiz
while ((Get-Date) -lt $limiteBanco) {
    docker compose exec -T db pg_isready -U financial -d financialcontrol *> $null
    if ($LASTEXITCODE -eq 0) { $bancoPronto = $true; break }
    Start-Sleep -Seconds 2
}
if (-not $bancoPronto) {
    $log = docker compose logs --tail 20 db 2>&1 | Out-String
    Pop-Location
    Sair-ComErro 'O banco não ficou pronto em 60 s (pg_isready).' ($log.Trim() -split "`r?`n")
}
Pop-Location
Escrever-Ok 'Banco aceitando conexões.'

# ---------------------------------------------------------------- Migrations
if ($apiNoAr) {
    Escrever-Passo 'Migrations'
    Escrever-Ok 'API já está no ar: migrations não reaplicadas (o build travaria nos arquivos em uso).'
} else {
    Escrever-Passo 'Migrations pendentes (dotnet ef database update, ambiente Development)'
    $ambienteAnterior = $env:ASPNETCORE_ENVIRONMENT
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    Push-Location $Raiz
    $saida = dotnet ef database update --project src/FinancialControl.Infrastructure --startup-project src/FinancialControl.Web 2>&1 | Out-String
    $codigo = $LASTEXITCODE
    Pop-Location
    $env:ASPNETCORE_ENVIRONMENT = $ambienteAnterior
    if ($codigo -ne 0) {
        Sair-ComErro 'Falha ao aplicar as migrations.' (($saida.Trim() -split "`r?`n") | Select-Object -Last 25)
    }
    if ($saida -match 'already up to date') { Escrever-Ok 'Nenhuma migration pendente.' }
    else { Escrever-Ok 'Migrations aplicadas.' }
}

# ---------------------------------------------------------------- API e Vite
New-Item -ItemType Directory -Force $PastaEstado | Out-Null
$novoEstado = [ordered]@{
    Raiz      = $Raiz
    ApiPid    = if ($estado) { $estado.ApiPid } else { $null }
    VitePid   = if ($estado) { $estado.VitePid } else { $null }
    Rede      = if ($estado -and $viteNoAr) { [bool]$estado.Rede } else { [bool]$Rede }
    Iniciado  = (Get-Date).ToString('s')
}
$subiuAlgo = $false

Escrever-Passo "API (porta $PortaApi, Development)"
if ($apiNoAr) {
    Escrever-Ok 'Já estava no ar.'
} else {
    Remove-Item $LogApi -ErrorAction SilentlyContinue
    $novoEstado.ApiPid = Iniciar-Janela "FinancialControl - API ($PortaApi)" $Raiz `
        'dotnet run --project src/FinancialControl.Web --launch-profile http' $LogApi
    Escrever-Ok "Janela da API aberta (minimizada), PID $($novoEstado.ApiPid)."
    $subiuAlgo = $true
}

Escrever-Passo "Vite (porta $PortaVite)"
if ($viteNoAr) {
    Escrever-Ok 'Já estava no ar.'
} else {
    Remove-Item $LogVite -ErrorAction SilentlyContinue
    $comandoVite = if ($Rede) { 'npm run dev:rede' } else { 'npm run dev' }
    $novoEstado.VitePid = Iniciar-Janela "FinancialControl - Vite ($PortaVite)" (Join-Path $Raiz 'frontend') $comandoVite $LogVite
    Escrever-Ok "Janela do Vite aberta (minimizada), PID $($novoEstado.VitePid)."
    $subiuAlgo = $true
}
Salvar-Estado $novoEstado

# ---------------------------------------------------------------- Esperar responderem
function Esperar-Url([string]$nome, [string]$url, [int]$segundos, $pidJanela, [string]$log) {
    $limite = (Get-Date).AddSeconds($segundos)
    $ultimo = 0
    while ((Get-Date) -lt $limite) {
        $ultimo = Obter-CodigoHttp $url
        if ($ultimo -eq 200) { return }
        if ($pidJanela -and -not (Testar-ProcessoVivo $pidJanela)) {
            Mostrar-FimDoLog $log
            Sair-ComErro "A janela do $nome foi fechada antes de ele responder."
        }
        Start-Sleep -Seconds 2
    }
    Mostrar-FimDoLog $log
    $codigoTexto = if ($ultimo -eq 0) { 'sem resposta' } else { "HTTP $ultimo" }
    Sair-ComErro "$nome não respondeu 200 em $segundos s em $url ($codigoTexto)." @(
        "Veja a janela '$nome' na barra de tarefas ou o log $log.",
        'Para limpar o que subiu: scripts\dev-parar.ps1')
}

Escrever-Passo "Esperando a API responder ($urlApi/health)"
Esperar-Url 'API' "$urlApi/health" 180 $(if ($apiNoAr) { $null } else { $novoEstado.ApiPid }) $LogApi
Escrever-Ok 'API respondeu 200 (API e banco ok).'

Escrever-Passo "Esperando o Vite responder ($urlLocal)"
Esperar-Url 'Vite' $urlLocal 60 $(if ($viteNoAr) { $null } else { $novoEstado.VitePid }) $LogVite
Escrever-Ok 'Vite respondeu 200.'

# ---------------------------------------------------------------- Resumo
$ip = Obter-IpDaRede
Write-Host ''
if ($subiuAlgo) { Write-Host 'Ambiente pronto.' -ForegroundColor Green }
else { Write-Host 'Tudo já estava no ar; nada foi duplicado.' -ForegroundColor Green }
Write-Host "  Local:   $urlLocal"
if ($novoEstado.Rede) {
    if ($ip) { Write-Host "  Rede:    http://${ip}:$PortaVite  (celular na mesma rede de confiança)" }
    else { Write-Host '  Rede:    não achei o IP do Wi-Fi/Ethernet; veja os endereços "Network" na janela do Vite.' }
} else {
    $exemplo = if ($ip) { "http://${ip}:$PortaVite" } else { 'http://<ip>:5173' }
    Write-Host "  Rede:    desligada ($exemplo só funciona com -Rede)"
}
Write-Host "  API:     $urlApi (só em localhost)"
Write-Host "  Logs:    $LogApi e $LogVite"
Write-Host '  Login do admin: e-mail e senha de Admin:Email/Admin:Senha (user-secrets da API ou Admin__Email/Admin__Senha).'
Write-Host '  Para encerrar: .\scripts\dev-parar.ps1  (ou -ManterBanco para deixar o banco no ar)'

if ($subiuAlgo -and -not $SemNavegador) { Start-Process $urlLocal }
exit 0
