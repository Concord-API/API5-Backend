param([switch] $Sim)
. "$PSScriptRoot\ratio-comum.ps1"

Iniciar-Log "voltar-versao"
Write-Host "Ratio - voltar para a versao anterior, sem parar o sistema" -ForegroundColor White
Write-Host "Log: $script:LogExecucao"

Etapa "1/4 Conferindo as versoes"
Exigir-Administrador
$estado = Ler-Estado
if (-not $estado) { Falha "nao encontrei nenhuma instalacao do Ratio neste servidor" }
if (-not $estado.anterior) { Falha "nao ha versao anterior guardada (a versao $($estado.ativo.versao) foi a primeira instalada)" }
$atual = $estado.ativo
$anterior = $estado.anterior
$pastaAnterior = Pasta-Do-Registro $anterior
if (-not (Test-Path "$pastaAnterior\api\Ratio.Api.exe") -or -not (Test-Path "$pastaAnterior\web\index.html")) { Falha "os arquivos da versao anterior nao estao mais em $pastaAnterior" }
Ok "no ar: $($atual.versao) (slot $($atual.slot))"
Ok "anterior: $($anterior.versao) (slot $($anterior.slot))"
if (-not $Sim) {
    Write-Host ""
    $r = Read-Host "   Voltar o Ratio da versao $($atual.versao) para a $($anterior.versao)? (S/N)"
    if ($r -notmatch '^[sS]') {
        Write-Host "Cancelado. Nada foi alterado."
        Encerrar-Log
        exit 0
    }
}

$servicoAnterior = Servico-Do-Slot $anterior.slot
$servicoAtual = Servico-Do-Slot $atual.slot
$portaAnterior = $Slots[$anterior.slot]

Etapa "2/4 Ligando a versao $($anterior.versao) (a $($atual.versao) continua no ar)"
Configurar-Servico $anterior.slot "$pastaAnterior\api" (Ler-Conexao)
$inicioServico = Get-Date
try { Start-Service $servicoAnterior } catch { Info "o servico nao iniciou: $($_.Exception.Message)" }
if (-not (Esperar-Saude $portaAnterior $servicoAnterior)) {
    Ultimas-Linhas-Log $anterior.slot $inicioServico
    Parar-Servico $servicoAnterior
    Falha "a versao $($anterior.versao) nao subiu. A versao $($atual.versao) continua no ar, sem nenhuma alteracao."
}
Ok "versao $($anterior.versao) no ar no slot $($anterior.slot)"

Etapa "3/4 Trocando o site para a versao $($anterior.versao)"
$falhas = @(Falhas-Na-Previa "$pastaAnterior\web")
if ($falhas) {
    $falhas | ForEach-Object { Write-Host "          $_" }
    Parar-Servico $servicoAnterior
    Falha "a versao $($anterior.versao) nao funcionou pelo IIS na pre-visualizacao. A versao $($atual.versao) continua no ar, sem nenhuma alteracao."
}
Ok "pre-visualizacao respondeu: pagina, rotas e API"
$webAtual = Caminho-Site
$script:AoFalhar = {
    Write-Host "   ...    voltando o site para a versao $($atual.versao)" -ForegroundColor Yellow
    Apontar-Site $webAtual
    Parar-Servico $servicoAnterior
}
Apontar-Site "$pastaAnterior\web"
$falhas = @(Falhas-Apos-Troca)
if ($falhas) {
    $falhas | ForEach-Object { Write-Host "          $_" }
    Falha "a versao $($anterior.versao) nao respondeu pelo IIS. O site continua na versao $($atual.versao)."
}
$script:AoFalhar = $null
Definir-Inicio $servicoAnterior "auto"
Info "aguardando 10 s para as requisicoes em andamento terminarem"
Start-Sleep 10
Parar-Servico $servicoAtual
Definir-Inicio $servicoAtual "manual"
Salvar-Estado $anterior $atual
Ok "site na versao $($anterior.versao); a $($atual.versao) ficou guardada (para voltar a ela, rode este arquivo de novo)"

Etapa "4/4 Verificacao final"
$falhas = @(Falhas-Pelo-IIS)
if ($falhas) { $falhas | ForEach-Object { Write-Host "          $_" }; Falha "o site parou de responder na verificacao final" }
Ok "pagina inicial, rotas do frontend e API respondem pelo IIS"

Write-Host ""
Write-Host "==============================================================" -ForegroundColor Green
Write-Host " RATIO DE VOLTA NA VERSAO $($anterior.versao)" -ForegroundColor Green
Write-Host "==============================================================" -ForegroundColor Green
Write-Host "Log desta execucao: $script:LogExecucao"
Encerrar-Log
exit 0
