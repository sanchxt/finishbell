# Real install, start, connect-free run and uninstall for the current user. Run it in a normal terminal. Leaves nothing behind.
$ErrorActionPreference='Continue'; $env:FINISHBELL_HOME=$null; $root=Split-Path $PSScriptRoot; $out="$root\.scratch\install.txt"; $d="$env:LOCALAPPDATA\Programs\Finishbell"; $lnk="$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Finishbell.lnk"
function Say($t){ $t | Tee-Object -FilePath $out -Append }; '' | Set-Content $out
function PathRaw { (Get-Item 'HKCU:\Environment').GetValue('Path','','DoNotExpandEnvironmentNames') }
$path0=PathRaw; $kind0=(Get-Item 'HKCU:\Environment').GetValueKind('Path'); $c="$env:USERPROFILE\.claude\settings.json"; $h0=(Get-FileHash $c).Hash; $home0=Test-Path "$env:LOCALAPPDATA\Finishbell"
if (Test-Path $d) { Say "already installed, not touching it"; exit }
$t=Get-Date; Start-Process "$root\dist\FinishbellSetup.exe" '/silent' -Wait; Say "installed in $([math]::Round(((Get-Date)-$t).TotalSeconds,1)) s: exe $(Test-Path "$d\Finishbell.exe"), start menu $(Test-Path $lnk), path $((PathRaw) -like '*Programs\Finishbell\bin*'), listed $((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Finishbell').DisplayVersion)"
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\Finishbell" | Out-Null; '{"welcomed":true}' | Set-Content "$env:LOCALAPPDATA\Finishbell\settings.json"
Start-Process $lnk; Start-Sleep 3; & "$d\bin\finishbell.exe" status; Say "running: status exit $LASTEXITCODE, process $((Get-Process Finishbell -ea 0 | ? Path -eq "$d\Finishbell.exe").Count)"
& "$d\bin\finishbell.exe" cmd /c "ping -n 2 127.0.0.1 >nul"; Say "wrapper exit $LASTEXITCODE"
Start-Process "$root\dist\FinishbellSetup.exe" '/silent' -Wait; Say "update over a running copy: exe $(Test-Path "$d\Finishbell.exe"), leftovers $(@(Get-ChildItem $d -Recurse -Filter '*.replaced-*').Count)"
Start-Process $lnk; Start-Sleep 2; Start-Process "$d\Finishbell.exe" '--uninstall --silent' -Wait; Start-Sleep 6
Say "after uninstall: folder $(Test-Path $d), start menu $(Test-Path $lnk), listed $(Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Finishbell'), process $(@(Get-Process Finishbell -ea 0 | ? Path -eq "$d\Finishbell.exe").Count)"
Say "path as before $((PathRaw) -ceq $path0), kind $kind0 -> $((Get-Item 'HKCU:\Environment').GetValueKind('Path')); claude settings untouched $((Get-FileHash $c).Hash -eq $h0)"
if (-not $home0) { Say "left in data folder: $(@(Get-ChildItem "$env:LOCALAPPDATA\Finishbell" -Recurse -Name) -join ', ')"; if (@(Get-ChildItem "$env:LOCALAPPDATA\Finishbell" -Recurse -File).Count -eq 0) { Remove-Item "$env:LOCALAPPDATA\Finishbell" -Recurse } }
Say "finished"
