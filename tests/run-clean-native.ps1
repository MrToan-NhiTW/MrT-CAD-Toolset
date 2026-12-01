$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$sandbox=Join-Path $root 'evidence\clean-native-profile'
New-Item -ItemType Directory -Path $sandbox -Force | Out-Null
$scr=Join-Path $sandbox 'clean.scr'
$dll=(Join-Path $root 'bin\CleanNativeRuntime.dll').Replace('\','/')
# The console runs in its own isolated profile (/isolate below). With SECURELOAD=1 it refuses
# NETLOAD from bin, so only that throwaway profile trusts the bin folder; the user's AutoCAD
# profile and its SECURELOAD are not touched.
$bin=(Join-Path $root 'bin').Replace('\','/')
Remove-Item -LiteralPath (Join-Path $root 'bin\CleanNative.txt') -ErrorAction SilentlyContinue
[IO.File]::WriteAllLines($scr,@(('(setvar "TRUSTEDPATHS" "'+$bin+'")'),'_NETLOAD',('"'+$dll+'"'),'MRTCLEANSETUP','MRTCLEANRUN','_.UNDO','1','MRTCLEANUNDOCHECK','MRTCLEANBLOCK','MRTCLEANWIDTH','_QUIT','_Y'),[Text.Encoding]::ASCII)
$psi=New-Object Diagnostics.ProcessStartInfo
$psi.FileName='C:\Program Files\Autodesk\AutoCAD 2024\accoreconsole.exe'
$psi.Arguments='/s "'+$scr+'" /l en-US /isolate MrTClean2030 "'+$sandbox+'"'
$psi.WorkingDirectory=$sandbox;$psi.UseShellExecute=$false;$psi.CreateNoWindow=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true;$psi.StandardOutputEncoding=[Text.Encoding]::Unicode
$psi.EnvironmentVariables['TEMP']=$sandbox;$psi.EnvironmentVariables['TMP']=$sandbox
$proc=[Diagnostics.Process]::Start($psi);$out=$proc.StandardOutput.ReadToEndAsync();$err=$proc.StandardError.ReadToEndAsync()
if(!$proc.WaitForExit(150000)){$proc.Kill();$proc.WaitForExit();Write-Output 'Native fixture timed out.'}
$log=$out.Result+[Environment]::NewLine+$err.Result
[IO.File]::WriteAllText((Join-Path $root 'evidence\clean-native-console.txt'),$log,[Text.UTF8Encoding]::new($true))
if(($log -match 'RESULT: PASS — clean') -and ($log -match 'RESULT: PASS — after') -and ($log -match 'RESULT: PASS UNDO') -and ($log -match 'RESULT: PASS — block') -and ($log -match 'RESULT: PASS — width') -and -not ($log -match 'RESULT: FAIL')){Write-Output 'Native clean fixture: PASS (Z=0, Lineweight, OVERKILL, PURGE, UNDO, Block Editor scope, Lineweight 0.00 and width 0)'}elseif($log -match 'registry keys|current profile'){Write-Output 'Native clean fixture could not start: AutoCAD profile/registry initialization failed.'}else{Write-Output ('Native clean fixture did not pass; exit code '+$proc.ExitCode)}
