# Instala la tarjeta de mentira y compara los dos modos de abrirla, con Arena avisando cambios sin parar.
param($exe)
$ErrorActionPreference = "Stop"
$d = "C:\asiofalso"; mkdir $d -Force | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
cmd /c "`"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && cl /nologo /O2 /EHsc /LD tests\AsioFalso\asiofalso.cpp /Fo$d\ /Fe$d\asiofalso.dll /link /DEF:tests\AsioFalso\asiofalso.def ole32.lib"
if ($LASTEXITCODE) { exit 1 }
$id = "{7A1F3C52-90AB-4D1E-8C11-5E2D6B7F0001}"
New-Item "HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32" -Force -Value "$d\asiofalso.dll" | Out-Null
New-ItemProperty "HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32" -Name ThreadingModel -Value Apartment -Force | Out-Null
New-Item "HKLM:\SOFTWARE\ASIO\Tarjeta de mentira" -Force | Out-Null
New-ItemProperty "HKLM:\SOFTWARE\ASIO\Tarjeta de mentira" -Name CLSID -Value $id -Force | Out-Null
$pruebas = "tests/Pruebas/bin/Release/net10.0/Pruebas.dll"
dotnet $pruebas --ltc "$d\ltc.raw" 120
$arena = Start-Process dotnet -ArgumentList $pruebas,"--servir-pesado","18190" -PassThru
$falla = $false
foreach ($anterior in "true","false") {
  $c = "$pwd\medir-$anterior"; mkdir $c -Force | Out-Null
  [IO.File]::WriteAllText("$c\show.json", "{`"version`":2,`"arenaHost`":`"127.0.0.1`",`"arenaPuerto`":18190,`"entrada`":{`"api`":`"ASIO`",`"nombre`":`"Tarjeta de mentira`",`"canal`":1},`"salida`":{`"api`":`"ASIO`",`"nombre`":`"Tarjeta de mentira`",`"canal`":5},`"escenaActual`":`"e1`",`"escenas`":[{`"id`":`"e1`",`"nombre`":`"Prueba`"}],`"canciones`":[]}")
  Remove-Item "$d\tarjeta.txt" -ErrorAction SilentlyContinue
  $env:CUELINE_TODOS_LOS_CANALES = if ($anterior -eq "true") { "1" } else { "" }
  $p = Start-Process $exe -ArgumentList "--carpeta",$c,"--medir","45" -PassThru
  Start-Sleep 12
  $hijos = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | Where-Object CommandLine -match "--lector").Count
  if (-not $p.WaitForExit(90000)) { $p.Kill(); Write-Host "ASIO| no cerró a tiempo"; $falla = $true }
  Start-Sleep 2
  $quedan = @(Get-CimInstance Win32_Process | Where-Object CommandLine -match "--lector").Count
  $modo = if ($anterior -eq "true") { "anterior" } else { "nuevo" }
  Write-Host "ASIO| === modo $modo === lectores aparte: $hijos; al cerrar quedan: $quedan"
  Get-Content "$d\tarjeta.txt" | ForEach-Object { Write-Host "ASIO| tarjeta: $_" }
  $r = Get-Content "$c\registro-*.txt"
  $r | Where-Object { $_ -match "Abierto solo|Modo anterior|MEDIDA|Error|Entrada abierta|Arena conectado" } | Select-Object -First 12 | ForEach-Object { Write-Host "ASIO| $_" }
  $r | Where-Object { $_ -match "salt|tarde" } | Select-Object -First 6 | ForEach-Object { Write-Host "ASIO| $_" }
  $t = Get-Content "$d\tarjeta.txt" -Raw; $m = $r | Where-Object { $_ -match "MEDIDA" }
  if ($m -notmatch "señal True" -or $quedan -ne 0) { $falla = $true }
  if ($modo -eq "nuevo" -and ($t -notmatch "abiertos: 1 de 128 entradas y 0 de 128 salidas" -or $hijos -ne 1)) { $falla = $true }
}
# si CueLine se cae de golpe, el lector suelta la tarjeta solo; si se cae el lector, CueLine lo abre otra vez
Remove-Item "$d\tarjeta.txt"
"si" | Set-Content "$d\perder.txt"     # y de paso, una tarjeta que pierde un bloque cada 4 segundos
$p = Start-Process $exe -ArgumentList "--carpeta","$pwd\medir-false" -PassThru; Start-Sleep 18
$l = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | Where-Object CommandLine -match "--lector"
Stop-Process -Id $l.ProcessId -Force; Start-Sleep 9
$l2 = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | Where-Object CommandLine -match "--lector")
Stop-Process -Id $p.Id -Force; Start-Sleep 3
$l3 = @(Get-CimInstance Win32_Process | Where-Object CommandLine -match "--lector").Count
Write-Host "ASIO| lector caído: volvió $($l2.Count). CueLine caída: quedan $l3 lectores"
$causas = @(Get-Content "$pwd\medir-false\registro-*.txt" | Where-Object { $_ -match "Causa del salto" })
$sin = @($causas | Where-Object { $_ -notmatch "la tarjeta no entregó" }).Count
$audios = @(Get-ChildItem "$pwd\medir-false\saltos" -Filter *.wav -ErrorAction SilentlyContinue).Count
Write-Host "ASIO| bloques perdidos a propósito: $($causas.Count) saltos explicados, $sin con otra causa, $audios audios guardados"
$causas | Select-Object -First 3 | ForEach-Object { Write-Host "ASIO| $_" }
if ($causas.Count -lt 2 -or $sin -gt 0 -or $audios -ne $causas.Count) { $falla = $true }
if ($l2.Count -ne 1 -or $l3 -ne 0) { $falla = $true }
$arena.Kill()
if ($falla) { exit 1 }
