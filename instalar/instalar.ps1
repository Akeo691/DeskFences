# Instala o DeskFences para o usuario atual (sem pedir administrador).
param([string]$Destino = "$env:LOCALAPPDATA\Programs\DeskFences", [switch]$SemAtalhos, [int]$Esperar = 0)
$ErrorActionPreference = 'Stop'
$origem = Join-Path $PSScriptRoot 'app'
if (-not (Test-Path (Join-Path $origem 'DeskFences.exe'))) { Write-Host 'Extraia o arquivo .zip inteiro antes de instalar.'; exit 1 }
if ($Esperar) {
    # atualização: espera o programa fechar, troca os arquivos e abre de novo
    Wait-Process -Id $Esperar -Timeout 60 -ErrorAction SilentlyContinue
    Start-Sleep 1
    # se a cópia falhar, abre assim mesmo o que estiver instalado
    try { New-Item -ItemType Directory -Force $Destino | Out-Null; Copy-Item "$origem\*" $Destino -Recurse -Force }
    finally { Start-Process (Join-Path $Destino 'DeskFences.exe') }
    exit 0
}
if (-not $SemAtalhos -and (Get-Process DeskFences -ErrorAction SilentlyContinue)) { Write-Host 'Feche o DeskFences (icone perto do relogio, Sair) e rode de novo.'; exit 1 }
New-Item -ItemType Directory -Force $Destino | Out-Null
Copy-Item "$origem\*" $Destino -Recurse -Force
if ($SemAtalhos) { exit 0 }
$shell = New-Object -ComObject WScript.Shell
foreach ($pasta in [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs')) {
    $atalho = $shell.CreateShortcut((Join-Path $pasta 'DeskFences.lnk'))
    $atalho.TargetPath = Join-Path $Destino 'DeskFences.exe'
    $atalho.WorkingDirectory = $Destino
    $atalho.Save()
}
Start-Process (Join-Path $Destino 'DeskFences.exe')
