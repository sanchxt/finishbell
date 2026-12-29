# Shows commands that take a while in Finishbell. Loaded from your PowerShell profile; switch it off in Finishbell > Settings > Connections.
# It passes each command line you run to one small helper, on this PC only. Set FINISHBELL_NO_TRACK=1 to skip a window.
if ($global:__mw -or $env:FINISHBELL_NO_TRACK -or $Host.Name -ne 'ConsoleHost' -or [Console]::IsInputRedirected -or [Console]::IsOutputRedirected -or -not (Test-Path Function:\PSConsoleHostReadLine)) { return }
$global:__mw = @{ Exe = Join-Path (Split-Path $PSScriptRoot) 'bin\finishbell.exe'; Read = $function:PSConsoleHostReadLine; Helper = $null; Running = $false }

function global:__mw_tell([string]$text) {
    try {
        $m = $global:__mw
        if (-not $m.Helper -or $m.Helper.HasExited) {
            if (-not (Test-Path -LiteralPath $m.Exe)) { return }
            $i = New-Object Diagnostics.ProcessStartInfo $m.Exe, "shell $PID"; $i.UseShellExecute = $false; $i.RedirectStandardInput = $true
            $m.Helper = [Diagnostics.Process]::Start($i)
        }
        $m.Helper.StandardInput.WriteLine($text); $m.Helper.StandardInput.Flush()
    } catch { }
}

function global:PSConsoleHostReadLine {
    $ok = $?; $code = $global:LASTEXITCODE; $m = $global:__mw
    if ($m.Running) { $m.Running = $false; __mw_tell "E $(if ($ok) { 0 } elseif ($code) { $code } else { 1 })" }
    $global:LASTEXITCODE = $code
    if (-not $ok) { Write-Error 'x' -ErrorAction Ignore } # hands the original function the same $? it would have seen
    if ($env:FINISHBELL_AGAIN) {
        # You chose to run this again after a restart: it is typed for you, once.
        $line = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($env:FINISHBELL_AGAIN)); $env:FINISHBELL_AGAIN = $null; [Console]::WriteLine($line)
        try { [Microsoft.PowerShell.PSConsoleReadLine]::AddToHistory($line) } catch { }
    } else { $line = & $m.Read }
    if ("$line".Trim()) { $m.Running = $true; __mw_tell "S $([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$line"))) $([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$PWD")))" }
    $global:LASTEXITCODE = $code
    $line
}
