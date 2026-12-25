$ErrorActionPreference = 'Stop'

if (-not $env:WINDIR) { throw 'This project requires Windows.' }
$framework = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$compiler = Join-Path $env:WINDIR "Microsoft.NET\$framework\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw '.NET Framework 4.x C# compiler was not found.'
}

$projectRoot = $PSScriptRoot
$binaryDirectory = Join-Path $projectRoot 'bin'
New-Item -Path $binaryDirectory -ItemType Directory -Force | Out-Null
$output = Join-Path $binaryDirectory ('{0}.exe' -f '微软拼音模式助手')

Push-Location -LiteralPath $projectRoot
try {
    $compilerArguments = @(
        '/nologo', '/codepage:65001', '/target:winexe', '/platform:anycpu',
        '/optimize+', '/warn:4', '/warnaserror+', '/debug-',
        '/win32manifest:Program.manifest', '/win32icon:Program.ico',
        '/resource:Chinese.ico,Chinese.ico', '/resource:English.ico,English.ico',
        "/out:$output",
        'Tsf.cs', 'Monitor.cs', 'Tray.cs', 'Shortcuts.cs'
    )
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw "C# compiler exited with code $LASTEXITCODE." }
}
finally {
    Pop-Location
}

Write-Output $output
