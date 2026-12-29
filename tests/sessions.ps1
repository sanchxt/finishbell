Add-Type -A System.Runtime.WindowsRuntime
$m=[Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager,Windows.Media.Control,ContentType=WindowsRuntime]
$g=([WindowsRuntimeSystemExtensions].GetMethods()|?{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0].MakeGenericMethod($m)
$t=$g.Invoke($null,@($m::RequestAsync())); $t.Wait(); $t.Result.GetSessions()|%{ $_.SourceAppUserModelId + ' ' + $_.GetPlaybackInfo().PlaybackStatus }
