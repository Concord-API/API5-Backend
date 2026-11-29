param(
    [Parameter(Mandatory)] [string] $Destino,
    [string] $Versao
)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Origem = $PSScriptRoot
$log = Join-Path $env:TEMP ("ratio-envio-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
Start-Transcript -Path $log | Out-Null

function Etapa([string] $texto) { Write-Host ""; Write-Host "== $texto" -ForegroundColor Cyan }
function Ok([string] $texto) { Write-Host "   OK  $texto" -ForegroundColor Green }
function Falha([string] $texto) {
    Write-Host ""
    Write-Host "   ERRO  $texto" -ForegroundColor Red
    Write-Host "   Log: $log"
    Stop-Transcript | Out-Null
    exit 1
}

Write-Host "Ratio - envio dos arquivos de instalacao" -ForegroundColor White
Write-Host "Origem:  $Origem"
Write-Host "Destino: $Destino"

Etapa "1/4 Conferindo a pasta de origem"
foreach ($item in "instalador\instalar-ratio.bat", "instalador\instalar-ratio.ps1", "instalador\voltar-versao.bat", "instalador\voltar-versao.ps1", "instalador\ratio-comum.ps1", "instalador\web.config", "pre-requisitos") {
    if (-not (Test-Path (Join-Path $Origem $item))) { Falha "nao encontrei '$item' em $Origem" }
}
$versoes = Get-ChildItem $Origem -Directory | Where-Object Name -match '^v\d+\.\d+\.\d+$' |
    Sort-Object { [version]$_.Name.Substring(1) } -Descending
if (-not $versoes) { Falha "nenhuma pasta de versao (ex.: v1.1.0) em $Origem" }
if ($Versao) {
    $pastaVersao = $versoes | Where-Object Name -eq $Versao
    if (-not $pastaVersao) { Falha "a versao $Versao nao existe em $Origem (existem: $($versoes.Name -join ', '))" }
} else { $pastaVersao = $versoes[0] }
$Versao = $pastaVersao.Name
foreach ($filtro in "ratio-api-*-win-x64.zip", "ratio-web-*.zip") {
    $zips = @(Get-ChildItem $pastaVersao.FullName -Filter $filtro)
    if ($zips.Count -ne 1) { Falha "esperava um arquivo $filtro em $($pastaVersao.FullName) (encontrados: $($zips.Count))" }
    if (-not (Test-Path "$($zips[0].FullName).sha256")) { Falha "falta $($zips[0].Name).sha256" }
}
Ok "versao a enviar: $Versao"

Etapa "2/4 Conferindo o destino"
try {
    if (-not (Test-Path $Destino)) { New-Item -ItemType Directory $Destino | Out-Null }
    $teste = Join-Path $Destino ".teste-escrita"
    Set-Content $teste "ok"
    Remove-Item $teste
} catch { Falha "nao consegui gravar em $Destino. Confira se a pasta existe, esta compartilhada e se esta conta tem permissao de escrita. Detalhe: $($_.Exception.Message)" }
Ok "destino acessivel e com permissao de escrita"

Etapa "3/4 Copiando os arquivos"
$copias = @(
    @{ De = Join-Path $Origem "instalador"; Para = $Destino },
    @{ De = $pastaVersao.FullName; Para = Join-Path $Destino $Versao },
    @{ De = Join-Path $Origem "pre-requisitos"; Para = Join-Path $Destino "pre-requisitos" }
)
foreach ($c in $copias) {
    & robocopy.exe $c.De $c.Para /E /Z /R:3 /W:5 /NP /NJH /NJS /NDL | Out-Null
    if ($LASTEXITCODE -ge 8) { Falha "a copia de $($c.De) falhou (robocopy codigo $LASTEXITCODE)" }
    Ok "$(Split-Path $c.De -Leaf) -> $($c.Para)"
}

Etapa "4/4 Conferindo a integridade no destino"
foreach ($c in $copias) {
    foreach ($arq in Get-ChildItem $c.De -File -Recurse) {
        $relativo = $arq.FullName.Substring($c.De.Length).TrimStart("\")
        $alvo = Join-Path $c.Para $relativo
        if (-not (Test-Path $alvo)) { Falha "nao chegou: $alvo" }
        if ((Get-FileHash $arq.FullName).Hash -ne (Get-FileHash $alvo).Hash) { Falha "chegou diferente da origem: $alvo. Rode o envio de novo." }
    }
}
foreach ($zip in Get-ChildItem (Join-Path $Destino $Versao) -Filter *.zip) {
    $esperado = (Get-Content "$($zip.FullName).sha256" -Raw).Split(" ")[0].Trim().ToLower()
    if ((Get-FileHash $zip.FullName).Hash.ToLower() -ne $esperado) { Falha "$($zip.Name) nao confere com o .sha256 da release" }
}
Ok "todos os arquivos conferem com a origem e com o .sha256 da release"

Write-Host ""
Write-Host "Envio concluido: versao $Versao em $Destino" -ForegroundColor Green
Write-Host "Proximo passo: na maquina de producao, abrir a pasta de destino e executar instalar-ratio.bat"
Stop-Transcript | Out-Null
exit 0
