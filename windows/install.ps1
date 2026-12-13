# Run from a checkout with a native Rust toolchain or pass a cross-built release directory.
param([string] $Release, [string] $Model)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$dest = Join-Path $env:LOCALAPPDATA 'Roar'
$weights = Join-Path $dest 'models\en'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (Get-Process -Name RoarTray -ErrorAction SilentlyContinue) { throw 'Quit Roar from its tray menu first.' }

if (!$Release) {
    Push-Location $repo
    try {
        cargo build --locked --release
        if ($LASTEXITCODE) { throw 'Rust build failed' }
        $Release = Join-Path $repo 'target\release'
    } finally { Pop-Location }
}
New-Item -ItemType Directory -Force -Path $weights | Out-Null
if ($Model) {
    Copy-Item "$Model\*" $weights -Recurse -Force
} elseif (!(Test-Path "$weights\encoder.int8.onnx")) {
    $id = 'sherpa-onnx-nemotron-speech-streaming-en-0.6b-160ms-int8-2026-04-25'
    $archive = Join-Path $dest 'model.tar.bz2'
    curl.exe -fL --retry 3 -C - "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/$id.tar.bz2" -o $archive
    if ($LASTEXITCODE) { throw 'Model download failed' }
    if ((Get-FileHash $archive).Hash -ne '0ae73a41cd51599dc7cac9ac083d9d35de53d762ca45923505fde47a3751814b') {
        Remove-Item $archive
        throw 'Model checksum mismatch'
    }
    tar.exe -xjf $archive --strip-components 1 -C $weights
    if ($LASTEXITCODE) { throw 'Could not unpack the speech model' }
    Remove-Item $archive
}
Copy-Item "$Release\roar.exe","$Release\sherpa-onnx-c-api.dll","$Release\onnxruntime*.dll" $dest -Force
$tray = Join-Path $dest 'RoarTray.exe'
$sources = (Get-ChildItem "$PSScriptRoot\*.cs").FullName
& $csc /nologo /codepage:65001 /target:winexe /optimize+ "/out:$tray" $sources
if ($LASTEXITCODE) { throw 'Tray build failed' }
$check = Start-Process -FilePath $tray -ArgumentList '--check' -PassThru -Wait
if ($check.ExitCode -ne 0) { throw "Startup check failed ($($check.ExitCode))" }

$programs = [Environment]::GetFolderPath('Programs')
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $programs 'Roar.lnk'))
$link.TargetPath = $tray
$link.WorkingDirectory = $dest
$link.Save()
Write-Output 'Open Roar from Start. Use Ctrl + Alt + Space to start and finish.'
