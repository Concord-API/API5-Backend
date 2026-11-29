param(
    [string] $Versao,
    [string] $BancoServidor,
    [int] $BancoPorta = 0,
    [string] $BancoNome,
    [string] $BancoUsuario,
    [string] $BancoSenha,
    [switch] $ReconfigurarBanco,
    [switch] $ForcarEdge,
    [switch] $Reinstalar
)
. "$PSScriptRoot\ratio-comum.ps1"
$Pacote = $PSScriptRoot
$EdgeMinimo = [version]"111.0"
$PgMinimo = 16

Iniciar-Log "instalacao"
Write-Host "Ratio - instalacao e atualizacao sem parar o sistema" -ForegroundColor White
Write-Host "Pacote: $Pacote"
Write-Host "Log:    $script:LogExecucao"

Etapa "1/8 Servidor"
Exigir-Administrador
$so = Get-CimInstance Win32_OperatingSystem
if ($so.ProductType -eq 1) { Falha "este instalador e para Windows Server (encontrado: $($so.Caption))" }
if ([int]$so.BuildNumber -lt 17763) { Falha "Windows Server 2019 ou mais novo e necessario (encontrado: $($so.Caption))" }
Ok "$($so.Caption) (build $($so.BuildNumber))"
$livre = (Get-PSDrive C).Free / 1GB
if ($livre -lt 5) { Falha ("pouco espaco livre em C: ({0:N1} GB). Sao necessarios 5 GB." -f $livre) }
Ok ("espaco livre em C: {0:N1} GB" -f $livre)
if (Get-Service RatioApi -ErrorAction SilentlyContinue) { Falha "existe uma instalacao no formato antigo (servico 'RatioApi'). Fale com a equipe do Ratio." }
$estado = Ler-Estado
if ($estado) { Ok "versao no ar: $($estado.ativo.versao) (slot $($estado.ativo.slot))" } else { Ok "primeira instalacao neste servidor" }

Etapa "2/8 Navegador do servidor (Microsoft Edge $EdgeMinimo ou mais novo)"
function Versao-Edge {
    foreach ($p in "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") {
        if (Test-Path $p) { return [version](Get-Item $p).VersionInfo.ProductVersion }
    }
    return $null
}
function Instalar-Msi([string] $msi) {
    $p = Start-Process msiexec.exe -Wait -PassThru -ArgumentList "/i `"$msi`" /qn /norestart"
    if ($p.ExitCode -notin 0, 3010, 1638) { Falha "a instalacao de $(Split-Path $msi -Leaf) falhou (codigo $($p.ExitCode))" }
}
$edge = Versao-Edge
if ($edge -and $edge -ge $EdgeMinimo -and -not $ForcarEdge) {
    Ok "Edge $edge"
} else {
    if ($ForcarEdge) { Info "reinstalando o Edge do pacote (-ForcarEdge)" }
    elseif ($edge) { Info "Edge $edge esta abaixo do minimo; instalando a versao do pacote" }
    else { Info "Edge nao encontrado; instalando a versao do pacote" }
    $msi = Join-Path $Pacote "pre-requisitos\MicrosoftEdgeEnterpriseX64.msi"
    if (-not (Test-Path $msi)) { Falha "nao encontrei $msi" }
    Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force
    Instalar-Msi $msi
    $edge = Versao-Edge
    if (-not $edge -or $edge -lt $EdgeMinimo) { Falha "o Edge continua abaixo do minimo depois da instalacao (versao: $edge)" }
    Ok "Edge $edge instalado"
}

Etapa "3/8 Arquivos da versao"
$pastas = Get-ChildItem $Pacote -Directory | Where-Object Name -match '^v\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name.Substring(1) } -Descending
if (-not $pastas) { Falha "nenhuma pasta de versao (ex.: v1.1.0) em $Pacote. Rode o enviar-ratio.bat antes." }
if ($Versao) {
    $pasta = $pastas | Where-Object Name -eq $Versao
    if (-not $pasta) { Falha "a versao $Versao nao esta em $Pacote (disponiveis: $($pastas.Name -join ', '))" }
} else { $pasta = $pastas[0] }
$Versao = $pasta.Name
function Um-Zip([string] $filtro) {
    $z = @(Get-ChildItem $pasta.FullName -Filter $filtro)
    if ($z.Count -ne 1) { Falha "esperava um arquivo $filtro em $($pasta.FullName) (encontrados: $($z.Count))" }
    if (-not (Test-Path "$($z[0].FullName).sha256")) { Falha "falta $($z[0].Name).sha256" }
    $esperado = (Get-Content "$($z[0].FullName).sha256" -Raw).Split(" ")[0].Trim().ToLower()
    if ((Get-FileHash $z[0].FullName -Algorithm SHA256).Hash.ToLower() -ne $esperado) { Falha "$($z[0].Name) esta corrompido (sha256 nao confere). Envie os arquivos de novo." }
    return $z[0].FullName
}
$zipApi = Um-Zip "ratio-api-*-win-x64.zip"
$zipWeb = Um-Zip "ratio-web-*.zip"
foreach ($f in "web.config", "voltar-versao.bat", "voltar-versao.ps1", "pre-requisitos\rewrite_amd64_en-US.msi", "pre-requisitos\requestRouter_amd64.msi") {
    if (-not (Test-Path (Join-Path $Pacote $f))) { Falha "falta $f em $Pacote" }
}
Ok "versao $Versao ($(Split-Path $zipApi -Leaf), $(Split-Path $zipWeb -Leaf)), arquivos integros"
if ($estado -and $estado.ativo.versao -eq $Versao -and -not $Reinstalar) {
    Write-Host ""
    Write-Host "A versao $Versao ja esta no ar. Nada a fazer." -ForegroundColor Green
    Write-Host "(para instalar a mesma versao de novo: instalar-ratio.bat -Reinstalar)"
    Encerrar-Log
    exit 0
}

Etapa "4/8 Banco de dados (PostgreSQL $PgMinimo, fornecido pelo cliente)"
function Valor([string] $cs, [string] $chave) { ($cs -split ";" | Where-Object { $_ -like "$chave=*" } | ForEach-Object { $_.Substring($chave.Length + 1) }) | Select-Object -First 1 }
$conexaoGravada = Ler-Conexao
$informado = $BancoServidor -or $BancoSenha
if ($conexaoGravada -and -not $ReconfigurarBanco -and -not $informado) {
    $BancoServidor = Valor $conexaoGravada "Host"; $BancoPorta = [int](Valor $conexaoGravada "Port")
    $BancoNome = Valor $conexaoGravada "Database"; $BancoUsuario = Valor $conexaoGravada "Username"; $BancoSenha = Valor $conexaoGravada "Password"
    Info "usando a conexao ja configurada: $BancoUsuario@${BancoServidor}:$BancoPorta/$BancoNome"
} else {
    function Perguntar([string] $rotulo, [string] $padrao) {
        $r = Read-Host "   $rotulo [$padrao]"
        if ([string]::IsNullOrWhiteSpace($r)) { $padrao } else { $r.Trim() }
    }
    if (-not $BancoServidor) { $BancoServidor = Perguntar "Servidor do banco" "127.0.0.1" }
    if (-not $BancoPorta) { $BancoPorta = [int](Perguntar "Porta" "5432") }
    if (-not $BancoNome) { $BancoNome = Perguntar "Nome do banco" "ratio" }
    if (-not $BancoUsuario) { $BancoUsuario = Perguntar "Usuario" "ratio_api" }
    if (-not $BancoSenha) {
        $seg = Read-Host "   Senha do usuario $BancoUsuario" -AsSecureString
        $BancoSenha = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($seg))
    }
}
if ($BancoSenha -match "[;'`"]") { Falha "a senha do banco nao pode ter ; nem aspas" }
$conexao = "Host=$BancoServidor;Port=$BancoPorta;Database=$BancoNome;Username=$BancoUsuario;Password=$BancoSenha"
$tcp = New-Object Net.Sockets.TcpClient
try { $alcancou = $tcp.ConnectAsync($BancoServidor, $BancoPorta).Wait(5000) } catch { $alcancou = $false } finally { $tcp.Close() }
if (-not $alcancou) { Falha "nao consegui conectar em ${BancoServidor}:$BancoPorta. Confira se o PostgreSQL esta no ar e se aceita conexoes deste servidor." }
Ok "${BancoServidor}:$BancoPorta responde"
$psql = Get-ChildItem "$env:ProgramFiles\PostgreSQL\*\bin\psql.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
if ($psql) {
    $env:PGPASSWORD = $BancoSenha
    $consulta = "SELECT current_setting('server_version_num')::int / 10000, (SELECT string_agg(extname, ',') FROM pg_extension WHERE extname IN ('unaccent','pg_trgm')), has_database_privilege(current_database(), 'CREATE')::text"
    $ErrorActionPreference = "Continue"
    $r = (& $psql.FullName -h $BancoServidor -p $BancoPorta -U $BancoUsuario -d $BancoNome -At -F "|" -c $consulta 2>&1 | ForEach-Object { "$_" }) -join " "
    $codigoPsql = $LASTEXITCODE
    $ErrorActionPreference = "Stop"
    Remove-Item Env:\PGPASSWORD
    if ($codigoPsql -ne 0) {
        if ($r -match "password authentication failed") { Falha "a senha do usuario $BancoUsuario esta errada (o banco recusou o login)" }
        if ($r -match "does not exist") { Falha "o banco ou o usuario informado nao existe: $r" }
        Falha "o banco recusou a conexao com $BancoUsuario em ${BancoNome}: $r"
    }
    $partes = "$r".Split("|")
    if ([int]$partes[0] -lt $PgMinimo) { Falha "PostgreSQL $($partes[0]) encontrado; e necessario o $PgMinimo ou mais novo" }
    foreach ($ext in "unaccent", "pg_trgm") { if ($partes[1] -notmatch $ext) { Falha "a extensao $ext nao esta instalada no banco $BancoNome (CREATE EXTENSION $ext; com um superusuario)" } }
    if ($partes[2] -ne "true") { Falha "o usuario $BancoUsuario nao pode criar objetos no banco $BancoNome (ele precisa ser o dono do banco)" }
    Ok "PostgreSQL $($partes[0]), extensoes unaccent e pg_trgm, usuario $BancoUsuario com permissao de criar tabelas"
} else {
    Aviso "psql nao encontrado neste servidor; versao, extensoes e permissoes serao conferidas quando a API subir"
}

Etapa "5/8 IIS"
$recursos = "Web-Server", "Web-Static-Content", "Web-Default-Doc", "Web-Http-Errors", "Web-Http-Logging", "Web-Stat-Compression", "Web-Filtering", "Web-Mgmt-Console"
$faltando = $recursos | Where-Object { -not (Get-WindowsFeature $_).Installed }
if ($faltando) {
    Info "instalando o IIS (alguns minutos)"
    $r = Install-WindowsFeature $faltando
    if (-not $r.Success) { Falha "a instalacao do IIS falhou" }
}
if (-not (Test-Path "$env:windir\System32\inetsrv\rewrite.dll")) { Info "instalando o URL Rewrite"; Instalar-Msi (Join-Path $Pacote "pre-requisitos\rewrite_amd64_en-US.msi") }
if (-not (Test-Path "$env:ProgramFiles\IIS\Application Request Routing\requestRouter.dll")) { Info "instalando o Application Request Routing"; Instalar-Msi (Join-Path $Pacote "pre-requisitos\requestRouter_amd64.msi") }
& "$env:windir\System32\inetsrv\appcmd.exe" set config -section:system.webServer/proxy /enabled:"True" /preserveHostHeader:"True" /reverseRewriteHostInResponseHeaders:"False" /commit:apphost | Out-Null
if ($LASTEXITCODE -ne 0) { Falha "nao consegui ligar o repasse de requisicoes do IIS (ARR)" }
Import-Module WebAdministration
if (Get-Website -Name "Default Web Site") {
    Stop-Website "Default Web Site" -ErrorAction SilentlyContinue
    Set-ItemProperty "IIS:\Sites\Default Web Site" serverAutoStart False
}
if (-not (Test-Path "IIS:\AppPools\$Site")) {
    New-WebAppPool $Site | Out-Null
    Set-ItemProperty "IIS:\AppPools\$Site" managedRuntimeVersion ""
}
Enable-NetFirewallRule -Name IIS-WebServerRole-HTTP-In-TCP
Ok "IIS, URL Rewrite e Application Request Routing prontos; porta 80 liberada"

$slotNovo = if ($estado) { Outro-Slot $estado.ativo.slot } else { "A" }
$servicoNovo = Servico-Do-Slot $slotNovo
$portaNova = $Slots[$slotNovo]
Etapa "6/8 Subindo a versao $Versao no slot $slotNovo (porta interna $portaNova), sem mexer na versao em uso"
Parar-Servico $servicoNovo
$destino = "$Versoes\$Versao-$slotNovo-{0:yyyyMMdd-HHmmss}" -f (Get-Date)
New-Item -ItemType Directory -Force "$destino\api", "$destino\web" | Out-Null
Expand-Archive $zipApi -DestinationPath "$destino\api" -Force
Expand-Archive $zipWeb -DestinationPath "$destino\web" -Force
if (-not (Test-Path "$destino\api\Ratio.Api.exe")) { Falha "o pacote da API nao tem Ratio.Api.exe" }
if (-not (Test-Path "$destino\web\index.html")) { Falha "o pacote do frontend nao tem index.html" }
(Get-Content (Join-Path $Pacote "web.config") -Raw).Replace("__PORTA_API__", "$portaNova") | Set-Content "$destino\web\web.config" -Encoding UTF8
Info "arquivos extraidos em $destino"
$desfazerSlot = {
    Parar-Servico $servicoNovo
    $guardada = if ($estado -and $estado.anterior -and $estado.anterior.slot -eq $slotNovo) { Pasta-Do-Registro $estado.anterior } else { $null }
    if ($guardada -and (Test-Path "$guardada\api\Ratio.Api.exe")) {
        Configurar-Servico $slotNovo "$guardada\api" (Ler-Conexao)
        Write-Host "   ...    slot $slotNovo devolvido para a versao guardada $($estado.anterior.versao)" -ForegroundColor Yellow
    }
    Remove-Item -Recurse -Force $destino -ErrorAction SilentlyContinue
}
$script:AoFalhar = $desfazerSlot
$naoMudou = if ($estado) { " A versao $($estado.ativo.versao) continua no ar, sem nenhuma alteracao." } else { "" }
Configurar-Servico $slotNovo "$destino\api" $conexao
$inicioServico = Get-Date
try { Start-Service $servicoNovo } catch { Info "o servico nao iniciou: $($_.Exception.Message)" }
if (-not (Esperar-Saude $portaNova $servicoNovo)) {
    Ultimas-Linhas-Log $slotNovo $inicioServico
    Falha "a versao $Versao nao subiu (a causa costuma estar nas linhas acima: conexao com o banco, extensao faltando, permissao, arquivo corrompido).$naoMudou"
}
$ready = Ler-Ready $portaNova
$semCarga = $ready.Corpo -match "sem carga publicada"
if ($ready.Codigo -ne 200 -and -not $semCarga) {
    Write-Host "   Resposta: $($ready.Corpo)"; Ultimas-Linhas-Log $slotNovo $inicioServico
    Falha "a versao $Versao subiu mas nao esta pronta (motivo acima).$naoMudou"
}
if ($semCarga -and $estado -and (Ler-Ready $Slots[$estado.ativo.slot]).Codigo -eq 200) {
    Falha "a versao nova nao enxerga os dados que a versao em uso enxerga (banco diferente?).$naoMudou"
}
Ok "versao $Versao no ar no slot $slotNovo"
if ($semCarga) { Aviso "o banco ainda nao tem a carga de dados (normal ate a primeira carga)" }

Etapa "7/8 Trocando o site para a versao $Versao"
$webNovo = "$destino\web"
Info "testando a versao nova num site de pre-visualizacao (so dentro do servidor)"
$falhas = @(Falhas-Na-Previa $webNovo)
if ($falhas) {
    $falhas | ForEach-Object { Write-Host "          $_" }
    Falha "a versao $Versao nao funcionou pelo IIS na pre-visualizacao.$naoMudou"
}
Ok "pre-visualizacao respondeu: pagina, rotas e API"
if (-not (Get-Website -Name $Site)) {
    New-Website -Name $Site -Port 80 -PhysicalPath $webNovo -ApplicationPool $Site | Out-Null
    Start-Website $Site -ErrorAction SilentlyContinue
    if ((Get-Website -Name $Site).State -ne "Started") { Falha "o site Ratio nao iniciou no IIS (a porta 80 pode estar em uso por outro site)" }
    Ok "site Ratio criado na porta 80"
} else {
    $webAntigo = Caminho-Site
    $script:AoFalhar = {
        Write-Host "   ...    voltando o site para a versao anterior" -ForegroundColor Yellow
        Apontar-Site $webAntigo
        & $desfazerSlot
    }
    Apontar-Site $webNovo
    Info "site apontando para a versao nova; testando pelo IIS"
}
$falhas = @(Falhas-Apos-Troca)
if ($falhas) {
    $falhas | ForEach-Object { Write-Host "          $_" }
    if ($estado) { Falha "a versao $Versao nao respondeu pelo IIS. O site voltou para a versao $($estado.ativo.versao), que continua no ar." }
    Falha "o site nao respondeu pelo IIS depois da instalacao."
}
$script:AoFalhar = $null
Ok "site respondendo com a versao $Versao"
Definir-Inicio $servicoNovo "auto"
if ($estado) {
    $servicoAntigo = Servico-Do-Slot $estado.ativo.slot
    Info "aguardando 10 s para as requisicoes em andamento terminarem na versao anterior"
    Start-Sleep 10
    Parar-Servico $servicoAntigo
    Definir-Inicio $servicoAntigo "manual"
    Ok "versao $($estado.ativo.versao) desligada e guardada para rollback (slot $($estado.ativo.slot))"
}
$anterior = if ($estado) { $estado.ativo } else { $null }
Salvar-Estado (Novo-Registro $Versao $slotNovo $destino) $anterior
Salvar-Conexao $conexao
Copy-Item (Join-Path $Pacote "voltar-versao.bat"), (Join-Path $Pacote "voltar-versao.ps1"), (Join-Path $Pacote "ratio-comum.ps1") $Ratio -Force
$manter = @($destino) + @(if ($anterior) { Pasta-Do-Registro $anterior })
Get-ChildItem $Versoes -Directory | Where-Object { $_.FullName -notin $manter } | ForEach-Object {
    Remove-Item -Recurse -Force $_.FullName
    Info "versao antiga removida: $($_.Name)"
}

Etapa "8/8 Verificacao final"
$falhas = @(Falhas-Pelo-IIS)
if ($falhas) { $falhas | ForEach-Object { Write-Host "          $_" }; Falha "o site parou de responder na verificacao final" }
Ok "pagina inicial, rotas do frontend e API respondem pelo IIS"
$svc = Get-Service $servicoNovo
if ($svc.Status -ne "Running" -or $svc.StartType -ne "Automatic") { Falha "o servico $servicoNovo nao esta rodando com inicio automatico" }
Ok "servico $servicoNovo rodando, com inicio automatico"
$expostas = Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -in $Slots.Values -and $_.LocalAddress -notin "127.0.0.1", "::1" }
if ($expostas) { Falha "a API esta escutando fora do localhost" }
Ok "a API so aceita conexoes do proprio servidor"

$ips = Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" } | Select-Object -ExpandProperty IPAddress
Write-Host ""
Write-Host "==============================================================" -ForegroundColor Green
Write-Host " RATIO $Versao NO AR" -ForegroundColor Green
Write-Host "   http://$env:COMPUTERNAME/" -ForegroundColor Green
foreach ($ip in $ips) { Write-Host "   http://$ip/" -ForegroundColor Green }
Write-Host "==============================================================" -ForegroundColor Green
if ($anterior) { Write-Host "Versao anterior guardada: $($anterior.versao). Para voltar a ela: C:\Ratio\voltar-versao.bat" }
if ($semCarga) { Write-Host "O sistema esta no ar; as buscas trazem resultados depois da carga de dados, feita pela TI do cliente, seguindo a documentacao do Deploy." -ForegroundColor Yellow }
Write-Host "Log desta execucao: $script:LogExecucao"
Encerrar-Log
exit 0
