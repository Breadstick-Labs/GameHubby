$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../../src/GameHubby.Client'
dotnet build $project -c BladeAcceptance -p:ClientTarget=net11.0-windows10.0.19041.0 -p:WindowsAppSDKSelfContained=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$exe = Get-ChildItem (Join-Path $project 'bin/BladeAcceptance') -Recurse -Filter GameHubby.Client.exe | Select-Object -First 1
$start = [Diagnostics.ProcessStartInfo]::new($exe.FullName)
$start.WorkingDirectory = $exe.DirectoryName
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$evidence = Join-Path $exe.DirectoryName 'blade-evidence'
$proof = Join-Path $evidence 'controller.json'
$errorFile = Join-Path $evidence 'failure.txt'
foreach ($file in $proof,$errorFile) {
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
}
$app = [Diagnostics.Process]::Start($start)
try {
    if (!$app.WaitForExit(150000)) { throw 'Native WebView2 acceptance timed out' }
    if (Test-Path -LiteralPath $errorFile) { throw (Get-Content -Raw -LiteralPath $errorFile) }
    if ($app.ExitCode -ne 0) { throw "Native app exited $($app.ExitCode)" }
    Get-Content -Raw -LiteralPath $proof
} finally {
    if (!$app.HasExited) { $app.Kill() }
    $app.Dispose()
}
