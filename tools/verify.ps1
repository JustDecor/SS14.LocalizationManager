# Restore, build and test the solution. Output is also saved to VERIFY-REPORT.txt.
# Run: powershell -ExecutionPolicy Bypass -File tools\verify.ps1
$ErrorActionPreference = 'Continue'
Set-Location (Join-Path $PSScriptRoot '..')
$report = Join-Path (Get-Location).Path 'VERIFY-REPORT.txt'
Start-Transcript -Path $report -Force | Out-Null

Write-Host ('Date: ' + (Get-Date -Format o))
Write-Host ('dotnet: ' + (& dotnet --version))

$failed = New-Object System.Collections.ArrayList

function Step([string]$name, [scriptblock]$body) {
    Write-Host ''
    Write-Host ('=== ' + $name + ' ===')
    $global:LASTEXITCODE = 0
    & $body
    $code = $global:LASTEXITCODE
    Write-Host ('--- ' + $name + ' exit code: ' + $code)
    if ($code -ne 0) { [void]$failed.Add($name) }
}

Step 'restore' { dotnet restore SS14.LocalizationManager.sln }
Step 'build' { dotnet build SS14.LocalizationManager.sln -c Release --no-restore }
Step 'test' { dotnet test SS14.LocalizationManager.sln -c Release --no-build }

Write-Host ''
if ($failed.Count -eq 0) {
    Write-Host 'VERIFY: SUCCESS'
} else {
    Write-Host ('VERIFY: FAILED steps: ' + ($failed -join ', '))
}
Stop-Transcript | Out-Null
if ($failed.Count -eq 0) { exit 0 } else { exit 1 }
