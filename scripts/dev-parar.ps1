<#
.SYNOPSIS
    Encerra o ambiente local de desenvolvimento: API, Vite e banco.
.DESCRIPTION
    Encerra as janelas abertas por dev-iniciar.ps1 (pelos PIDs registrados na pasta temporária) e
    qualquer processo DO PROJETO que ainda escute nas portas 5000 e 5173 (no Windows o Vite pode
    continuar na porta). Processos de outros programas nessas portas não são tocados, só avisados.
    Depois para o banco com "docker compose stop db" (nunca apaga dados nem volumes).
    Sem erro se nada estiver rodando.
.PARAMETER ManterBanco
    Não para o container do banco.
.EXAMPLE
    .\scripts\dev-parar.ps1
.EXAMPLE
    .\scripts\dev-parar.ps1 -ManterBanco
#>
[CmdletBinding()]
param(
    [switch]$ManterBanco
)

$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'dev-comum.ps1')

$falhou = $false
Write-Host "FinancialControl - parando o ambiente local" -ForegroundColor White

# ---------------------------------------------------------------- Janelas registradas
Escrever-Passo 'API e Vite pelos PIDs registrados'
$estado = Ler-Estado
$encerrados = 0
if ($estado) {
    foreach ($item in @(@{ Nome = 'API'; Id = $estado.ApiPid }, @{ Nome = 'Vite'; Id = $estado.VitePid })) {
        if ($item.Id -and (Parar-ArvoreDeProcessos ([int]$item.Id))) {
            Escrever-Ok "$($item.Nome) encerrado (PID $($item.Id))."
            $encerrados++
        }
    }
}
if ($encerrados -eq 0) { Escrever-Ok 'Nenhuma janela registrada em execução.' }

# ---------------------------------------------------------------- Sobras nas portas
Escrever-Passo "Portas $PortaApi e $PortaVite"
foreach ($porta in @($PortaApi, $PortaVite)) {
    $processo = Obter-ProcessoNaPorta $porta
    if (-not $processo) { Escrever-Ok "Porta $porta livre."; continue }
    if (Testar-ProcessoDoProjeto $processo) {
        Parar-ArvoreDeProcessos $processo.Id | Out-Null
        if (Esperar-PortaLivre $porta) { Escrever-Ok "Porta ${porta}: encerrado $(Descrever-Processo $processo)." }
        else { Escrever-Erro "A porta $porta continua ocupada por $(Descrever-Processo $processo)."; $falhou = $true }
    } else {
        Escrever-Aviso "A porta $porta está com outro programa, que não é do projeto: $(Descrever-Processo $processo). Não foi encerrado."
    }
}

Remove-Item $ArquivoPids -ErrorAction SilentlyContinue

# ---------------------------------------------------------------- Banco
Escrever-Passo 'Banco'
if ($ManterBanco) {
    Escrever-Ok 'Mantido no ar (-ManterBanco).'
} elseif (-not (Testar-Docker)) {
    Escrever-Ok 'Docker não está em execução: o banco já está parado.'
} else {
    Push-Location $Raiz
    $saida = docker compose stop db 2>&1 | Out-String
    $codigo = $LASTEXITCODE
    Pop-Location
    if ($codigo -eq 0) { Escrever-Ok 'Banco parado (docker compose stop db; dados preservados).' }
    else { Escrever-Erro "Não consegui parar o banco: $($saida.Trim())"; $falhou = $true }
}

if ($falhou) { exit 1 }
Write-Host 'Ambiente encerrado.' -ForegroundColor Green
exit 0
