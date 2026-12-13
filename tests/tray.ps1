$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dir = New-Item -ItemType Directory (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
try {
    $sources = (Get-ChildItem "$root\windows\*.cs").FullName
    $exe = Join-Path $dir 'roar.exe'
    & $csc /nologo /codepage:65001 /main:TestEntry "/out:$exe" $sources "$PSScriptRoot\TrayTests.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    & $exe
    if ($LASTEXITCODE) { throw 'Tray tests failed' }
} finally { Remove-Item $dir -Recurse -Force }
