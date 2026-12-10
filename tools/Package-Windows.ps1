# Run with Python 3, Git, and the .NET 10 SDK.
param([string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'), [switch]$Test)
$ErrorActionPreference = 'Stop'
$packArgs = @((Join-Path $PSScriptRoot 'package-windows.py'), $Destination)
if ($Test) { $packArgs += '--test' }
python @packArgs
if ($LASTEXITCODE -ne 0) { throw 'Windows packaging failed.' }
