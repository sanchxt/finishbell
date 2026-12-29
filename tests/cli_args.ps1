# What a wrapped command line must do: behave exactly like the bare one.
$M="$PSScriptRoot\..\src\Finishbell\bin\Debug\net10.0-windows10.0.22621.0\win-x64\bin\finishbell.exe"; $env:FINISHBELL_HOME="$PSScriptRoot\..\.scratch\home"
$cases=@(@('cmd','/c','ping -n 1 127.0.0.1 >nul'),@('cmd','/c','exit 7'),@('cmd','/c','echo a|find "a"'),@('npm','--version'),@('python','-c','print("x y"); import sys; sys.exit(5)'),@('C:\Windows\..\Windows','x'),@('cmd','/c','echo <"*?|>" ok'))
foreach($c in $cases){ $r=$c[1..9]; $a=(& $c[0] @r 2>$null|Out-String).Trim(); $x=$LASTEXITCODE; $b=(& $M $c[0] @r 2>$null|Out-String).Trim(); $y=$LASTEXITCODE; "{0} exit {1}/{2} output {3}  {4}" -f $(if($x -eq $y -and $a -eq $b){'same'}else{'DIFF'}),$x,$y,($a -eq $b),($c -join ' ') }
