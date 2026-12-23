param([string]$Report = 'ui.json')
$ErrorActionPreference = 'Stop'
$reportPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Report)
$work = Join-Path ([IO.Path]::GetTempPath()) ('awa-ui-' + [guid]::NewGuid().ToString('N'))
Push-Location "$PSScriptRoot/../.."
try {
    dotnet build src/AwA.RamMap -c Debug --no-restore -p:UiRegression=true
    if ($LASTEXITCODE) { throw 'UI build failed.' }
    dotnet run --project tests/PhysicalPages -- --ui-fixtures $work
    if ($LASTEXITCODE) { throw 'Fixture generation failed.' }
    $exe = Resolve-Path 'src/AwA.RamMap/bin/UiRegression/net10.0-windows/win-x64/AwA.RamMap.exe'
    $process = Start-Process -FilePath $exe.Path -ArgumentList "--open `"$work\first.awaram`"" -PassThru
    try {
        if (!$process.WaitForExit(120000)) { throw 'UI test timed out.' }
        if ($process.ExitCode -ne 0) { throw 'UI test failed.' }
        if (!(Get-Content "$work/ui.json" -Raw | ConvertFrom-Json).passed) { throw 'Incomplete UI report.' }
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
        if (Test-Path "$work/ui.json") {
            Copy-Item "$work/ui.json" $reportPath -Force
            Get-Content $reportPath
        }
    }
} finally {
    Pop-Location
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}
