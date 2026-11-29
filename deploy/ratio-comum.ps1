$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$Ratio = "C:\Ratio"
$Versoes = "$Ratio\versoes"
$Dados = "C:\ProgramData\Ratio"
$Logs = "$Dados\logs"
$ArquivoEstado = "$Ratio\estado.json"
$ChaveRatio = "HKLM:\SOFTWARE\Ratio"
$Site = "Ratio"
$Slots = @{ A = 5001; B = 5002 }
$script:AoFalhar = $null

function Etapa([string] $texto) { Write-Host ""; Write-Host "== $texto" -ForegroundColor Cyan }
function Ok([string] $texto) { Write-Host "   OK     $texto" -ForegroundColor Green }
function Info([string] $texto) { Write-Host "   ...    $texto" }
function Aviso([string] $texto) { Write-Host "   AVISO  $texto" -ForegroundColor Yellow }
function Falha([string] $texto) {
    if ($script:AoFalhar) {
        $acao = $script:AoFalhar
        $script:AoFalhar = $null
        try { & $acao } catch { Write-Host "   (falha ao desfazer: $($_.Exception.Message))" -ForegroundColor Red }
    }
    Write-Host ""
    Write-Host "   ERRO   $texto" -ForegroundColor Red
    Write-Host ""
    Write-Host "A operacao NAO foi concluida. Corrija o problema acima e execute de novo." -ForegroundColor Red
    if ($script:LogExecucao) { Write-Host "Log desta execucao: $script:LogExecucao" }
    try { Stop-Transcript | Out-Null } catch {}
    exit 1
}

function Iniciar-Log([string] $prefixo) {
    New-Item -ItemType Directory -Force $Ratio, $Versoes, $Logs | Out-Null
    $script:LogExecucao = "$Logs\$prefixo-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date)
    Start-Transcript -Path $script:LogExecucao | Out-Null
}
function Encerrar-Log { try { Stop-Transcript | Out-Null } catch {} }

function Exigir-Administrador {
    $p = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Falha "execute como administrador" }
}

function Servico-Do-Slot([string] $slot) { "RatioApi-$slot" }
function Outro-Slot([string] $slot) { if ($slot -eq "A") { "B" } else { "A" } }

function Ler-Estado {
    if (Test-Path $ArquivoEstado) { return Get-Content $ArquivoEstado -Raw | ConvertFrom-Json }
    return $null
}
function Salvar-Estado($ativo, $anterior) {
    [pscustomobject]@{
        ativo = $ativo
        anterior = $anterior
        atualizadoEm = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    } | ConvertTo-Json -Depth 4 | Set-Content $ArquivoEstado -Encoding UTF8
}
function Novo-Registro([string] $versao, [string] $slot, [string] $pasta) { [pscustomobject]@{ versao = $versao; slot = $slot; pasta = $pasta } }
function Pasta-Do-Registro($registro) {
    if ($registro.pasta) { return $registro.pasta }
    return "$Versoes\$($registro.versao)-$($registro.slot)"
}

function Codigo-Http([string] $url, [int] $segundos = 10) {
    $c = & curl.exe -s -o NUL -m $segundos -w "%{http_code}" $url
    if (-not $c) { return 0 }
    return [int]$c
}
function Ler-Ready([int] $porta) {
    $url = "http://127.0.0.1:$porta/health/ready"
    [pscustomobject]@{ Codigo = (Codigo-Http $url); Corpo = "$(& curl.exe -s -m 10 $url)" }
}
function Esperar-Saude([int] $porta, [string] $servico, [int] $segundos = 90) {
    $ate = (Get-Date).AddSeconds($segundos)
    do {
        Start-Sleep 2
        if ((Codigo-Http "http://127.0.0.1:$porta/health" 5) -eq 200) { return $true }
        if ((Get-Service $servico -ErrorAction SilentlyContinue).Status -eq "Stopped") { return $false }
    } until ((Get-Date) -gt $ate)
    return $false
}
function Ultimas-Linhas-Log([string] $slot, [datetime] $desde = [datetime]::MinValue, [int] $n = 12) {
    $ultimo = Get-ChildItem $Logs -Filter "ratio-$slot-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $ultimo -or $ultimo.LastWriteTime -lt $desde) {
        Write-Host "   A API nao chegou a gravar log (arquivos da versao corrompidos ou incompletos?)."
        return
    }
    if ($ultimo) {
        Write-Host "   Ultimas linhas do log da API (slot $slot):"
        Get-Content $ultimo.FullName -Tail $n | ForEach-Object { Write-Host "          $_" }
    }
}

function Ler-Conexao {
    if (Test-Path $ChaveRatio) { return (Get-ItemProperty $ChaveRatio -Name ConexaoBanco -ErrorAction SilentlyContinue).ConexaoBanco }
    return $null
}
function Salvar-Conexao([string] $conexao) {
    if (-not (Test-Path $ChaveRatio)) { New-Item $ChaveRatio -Force | Out-Null }
    Set-ItemProperty $ChaveRatio -Name ConexaoBanco -Value $conexao
    $acl = Get-Acl $ChaveRatio
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($quem in "BUILTIN\Administrators", "NT AUTHORITY\SYSTEM") {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule($quem, "FullControl", "ContainerInherit,ObjectInherit", "None", "Allow")))
    }
    Set-Acl $ChaveRatio $acl
}

function Configurar-Servico([string] $slot, [string] $pastaApi, [string] $conexao) {
    $servico = Servico-Do-Slot $slot
    $porta = $Slots[$slot]
    $exe = "$pastaApi\Ratio.Api.exe"
    if (Get-Service $servico -ErrorAction SilentlyContinue) {
        & sc.exe config $servico binPath= "`"$exe`"" start= demand | Out-Null
    } else {
        & sc.exe create $servico binPath= "`"$exe`"" start= demand obj= "NT SERVICE\$servico" DisplayName= "Ratio API (slot $slot)" | Out-Null
        & sc.exe failure $servico reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
    }
    & sc.exe description $servico "API do Ratio, slot $slot (127.0.0.1:$porta)" | Out-Null
    New-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$servico" -Name Environment -PropertyType MultiString -Force -Value @(
        "ASPNETCORE_ENVIRONMENT=Production",
        "ConnectionStrings__Ratio=$conexao",
        "Kestrel__Endpoints__Http__Url=http://127.0.0.1:$porta",
        "Serilog__WriteTo__0__Args__path=C:/ProgramData/Ratio/logs/ratio-$slot-.log"
    ) | Out-Null
    & icacls $Logs /grant "NT SERVICE\${servico}:(OI)(CI)M" /Q | Out-Null
    & icacls $pastaApi /grant "NT SERVICE\${servico}:(OI)(CI)RX" /T /Q | Out-Null
}
function Parar-Servico([string] $servico) {
    $s = Get-Service $servico -ErrorAction SilentlyContinue
    if ($s -and $s.Status -ne "Stopped") {
        Stop-Service $servico -Force
        $s.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(30))
    }
}
function Definir-Inicio([string] $servico, [string] $modo) {
    if ($modo -eq "auto") { & sc.exe config $servico start= delayed-auto | Out-Null } else { & sc.exe config $servico start= demand | Out-Null }
}

function Caminho-Site {
    Import-Module WebAdministration
    if (Get-Website -Name $Site) { return (Get-ItemProperty "IIS:\Sites\$Site" -Name physicalPath) }
    return $null
}
function Apontar-Site([string] $pastaWeb) {
    Import-Module WebAdministration
    Set-ItemProperty "IIS:\Sites\$Site" -Name physicalPath -Value $pastaWeb
}
function Falhas-Pelo-IIS([string] $base = "http://localhost") {
    $falhas = @()
    foreach ($caminho in "/", "/tema/1", "/health", "/api/themes") {
        $c = Codigo-Http "$base$caminho" 15
        if ($c -ne 200) { $falhas += "$base$caminho respondeu $c" }
    }
    return $falhas
}
$SitePrevia = "Ratio-previa"
$PortaPrevia = 8090
function Remover-Previa {
    Import-Module WebAdministration
    if (Get-Website -Name $SitePrevia) { Remove-Website -Name $SitePrevia }
}
function Falhas-Na-Previa([string] $pastaWeb) {
    Import-Module WebAdministration
    Remover-Previa
    New-Website -Name $SitePrevia -IPAddress "127.0.0.1" -Port $PortaPrevia -PhysicalPath $pastaWeb -ApplicationPool $Site | Out-Null
    Start-Website $SitePrevia -ErrorAction SilentlyContinue
    $falhas = @()
    foreach ($tentativa in 1..3) {
        Start-Sleep 2
        $falhas = @(Falhas-Pelo-IIS "http://127.0.0.1:$PortaPrevia")
        if (-not $falhas) { break }
    }
    Remover-Previa
    return $falhas
}
function Falhas-Apos-Troca {
    $falhas = @()
    foreach ($tentativa in 1..3) {
        Start-Sleep 1
        $falhas = @(Falhas-Pelo-IIS)
        if (-not $falhas) { break }
    }
    return $falhas
}
