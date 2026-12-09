# Run from PowerShell on Windows with .NET 10 SDK and Visual Studio C++ Build Tools.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $output = Join-Path $root 'out'
    $dist = Join-Path $root 'dist'
    New-Item -ItemType Directory -Force -Path $output, $dist | Out-Null
    if (Get-ChildItem -LiteralPath $output) { throw 'The out directory must be empty.' }
    dotnet publish src/Undercroft.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:UseAppHost=false -p:DebugType=none -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $vs) { throw 'Visual Studio C++ Build Tools (x64) not found.' }
    Import-Module (Join-Path $vs 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll')
    Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null

    $res = Join-Path $dist 'undercroft-launcher.res'
    $obj = Join-Path $dist 'undercroft-launcher.obj'
    $exe = Join-Path $output 'Undercroft Receiver.exe'
    rc.exe /nologo "/fo$res" tools/launcher.rc
    if ($LASTEXITCODE -ne 0) { throw 'Compiling the launcher icon failed.' }
    cl.exe /nologo /O2 /W4 /WX /Zl /DUNICODE /D_UNICODE "/Fo$obj" tools/launcher.c $res /link /NODEFAULTLIB /ENTRY:ReceiverEntry /SUBSYSTEM:WINDOWS /DYNAMICBASE /HIGHENTROPYVA /NXCOMPAT kernel32.lib user32.lib shell32.lib "/OUT:$exe"
    if ($LASTEXITCODE -ne 0) { throw 'Compiling the executable launcher failed.' }
    $imports = dumpbin.exe /dependents $exe
    if ($LASTEXITCODE -ne 0 -or ($imports -match '(?i)vcruntime|ucrtbase|msvcp|coreclr|hostfxr|hostpolicy')) {
        throw 'The launcher must not depend on a bundled C or .NET runtime.'
    }

    $unexpected = Get-ChildItem -LiteralPath $output -Recurse -File | Where-Object {
        $_.Name -notmatch '^(Undercroft Receiver\.(exe|dll|deps\.json|runtimeconfig\.json)|ZstdSharp\.dll|NAudio([.][a-zA-Z0-9]+)*\.dll)$'
    }
    if ($unexpected) { throw ('Review unexpected packaged files: ' + (($unexpected | ForEach-Object Name) -join ', ')) }
    $notices = @('LICENSE','THIRD-PARTY-KIWIDX.txt','THIRD-PARTY-NAUDIO.txt','THIRD-PARTY-ZSTDSHARP.txt','docs/THIRD-PARTY.md','docs/PRIVACY.md','docs/RECEIVERS.md','tools/README-FIRST.txt')
    foreach ($file in $notices) { Copy-Item -LiteralPath $file -Destination $output }
    $zip = Join-Path $dist 'Undercroft-Receiver-Windows-x64.zip'
    Compress-Archive -Path (Join-Path $output '*') -DestinationPath $zip -Force
    $sum = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath (Join-Path $dist 'Undercroft-Receiver-Windows-x64.sha256') -Value "$sum  Undercroft-Receiver-Windows-x64.zip" -Encoding ascii
    Write-Output "Package verified: $zip"
} finally {
    Pop-Location
}
